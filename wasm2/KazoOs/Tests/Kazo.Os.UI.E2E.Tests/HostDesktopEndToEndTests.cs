using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Kazo.Os.UI.E2E.Tests;

/// <summary>
/// The whole journey of the host-desktop series (ADR 0294) in a real Chromium, with no test panel:
/// only the shortcuts, the window menus and the taskbar a person uses. A window goes to a browser
/// window of its own, its new size is kept in <c>[host-windows]</c> and used the next time, it
/// switches to « Toujours au-dessus » from the taskbar, only one window is always on top at a time,
/// and closing the app from Kazo OS closes its browser window.
/// </summary>
public sealed class HostDesktopEndToEndTests(ITestOutputHelper output)
{
    private const string ShowShortcut = "Control+Alt+Shift+ArrowUp";
    private const string AlwaysOnTopShortcut = "Control+Alt+Shift+ArrowDown";

    [Fact]
    public async Task A_window_keeps_its_size_switches_modes_and_closes_with_its_app()
    {
        string solutionDirectory = E2ESupport.FindSolutionDirectory();
        int port = E2ESupport.ReservePort();
        string address = $"http://127.0.0.1:{port}";
        using Process server = E2ESupport.StartHarness(solutionDirectory, address, testDemo: false, output);

        try
        {
            using IPlaywright playwright = await Playwright.CreateAsync();
            await using IBrowser browser = await ChromiumLauncher.LaunchAsync(playwright, new BrowserTypeLaunchOptions { Headless = true });
            await using IBrowserContext context = await browser.NewContextAsync();
            IPage page = await context.NewPageAsync();
            E2ESupport.AttachDiagnostics(page, output);

            await E2ESupport.NavigateWhenReadyAsync(page, address, output);
            await E2ESupport.CreateLocalProfileAndReachDesktopAsync(page, output);
            await E2ESupport.OpenAppAsync(page, "Text Editor", output);
            ILocator editor = page.Locator("article.window-host.is-focused");
            await Assertions.Expect(editor).ToBeVisibleAsync(new() { Timeout = 15000 });
            string editorId = (await editor.GetAttributeAsync("data-window-id"))!;
            await page.Locator("#editor-textarea").FillAsync("one journey");

            // 1. Out with the shortcut; the person makes the browser window smaller.
            await editor.Locator("header h2").ClickAsync();
            IPage outside = await page.RunAndWaitForPopupAsync(() => page.Keyboard.PressAsync(ShowShortcut));
            E2ESupport.AttachDiagnostics(outside, output);
            await Assertions.Expect(Hosted(outside, editorId)).ToBeVisibleAsync(new() { Timeout = 20000 });
            await outside.SetViewportSizeAsync(640, 480);
            // The place is read every second and written to [host-windows] when it changes.
            await page.WaitForTimeoutAsync(2500);
            await outside.CloseAsync(new PageCloseOptions { RunBeforeUnload = true });
            await Assertions.Expect(InKazoOs(page, editorId)).ToBeVisibleAsync(new() { Timeout = 15000 });
            output.WriteLine("[test] the window went out, was resized to 640×480, and came back.");

            // 2. Out again: the browser window opens at the size kept for the app.
            await InKazoOs(page, editorId).Locator("header h2").ClickAsync();
            IPage again = await page.RunAndWaitForPopupAsync(() => page.Keyboard.PressAsync(ShowShortcut));
            E2ESupport.AttachDiagnostics(again, output);
            await Assertions.Expect(Hosted(again, editorId)).ToBeVisibleAsync(new() { Timeout = 20000 });
            int[] size = await again.EvaluateAsync<int[]>("() => [innerWidth, innerHeight]");
            Assert.InRange(size[0], 638, 642);
            Assert.InRange(size[1], 478, 482);
            output.WriteLine($"[test] the second time, the browser window opened at {size[0]}×{size[1]}.");

            // 3. From the taskbar button's menu: « Toujours au-dessus » replaces the browser window.
            ILocator editorButton = page.Locator($".taskbar-item[data-taskbar-window-id='{editorId}']");
            await editorButton.ClickAsync(new() { Button = MouseButton.Right });
            ILocator taskbarMenu = page.Locator("[data-context-menu='taskbar-window-menu'][data-menu-level='0']");
            IPage onTop = await context.RunAndWaitForPageAsync(
                () => taskbarMenu.Locator("[data-menu-item='window.toggle-always-on-top']").ClickAsync());
            E2ESupport.AttachDiagnostics(onTop, output);
            await Assertions.Expect(Hosted(onTop, editorId)).ToBeVisibleAsync(new() { Timeout = 20000 });
            await WaitClosedAsync(again);
            await Assertions.Expect(onTop.Locator("#editor-textarea")).ToHaveValueAsync("one journey");
            await Assertions.Expect(editorButton).ToHaveClassAsync(new Regex("is-on-host-desktop"));
            output.WriteLine("[test] the taskbar menu switched the window to always on top; its browser window closed.");

            // 4. Only one window is always on top: a second app takes the place, the first comes back.
            await E2ESupport.OpenAppAsync(page, "Kazo Paint", output);
            ILocator paint = page.Locator("article.window-host.is-focused");
            await Assertions.Expect(paint).ToBeVisibleAsync(new() { Timeout = 15000 });
            string paintId = (await paint.GetAttributeAsync("data-window-id"))!;
            Assert.NotEqual(editorId, paintId);
            await paint.Locator("header h2").ClickAsync();
            IPage paintOnTop = await context.RunAndWaitForPageAsync(() => page.Keyboard.PressAsync(AlwaysOnTopShortcut));
            E2ESupport.AttachDiagnostics(paintOnTop, output);
            await Assertions.Expect(Hosted(paintOnTop, paintId)).ToBeVisibleAsync(new() { Timeout = 20000 });
            await WaitClosedAsync(onTop);
            await Assertions.Expect(InKazoOs(page, editorId)).ToBeVisibleAsync(new() { Timeout = 15000 });
            await Assertions.Expect(page.Locator("#editor-textarea")).ToHaveValueAsync("one journey");
            await Assertions.Expect(editorButton).Not.ToHaveClassAsync(new Regex("is-on-host-desktop"));
            output.WriteLine("[test] Kazo Paint went always on top; the Text Editor came back with its text.");

            // 5. The app is closed from Kazo OS: its always-on-top window closes.
            ILocator paintButton = page.Locator($".taskbar-item[data-taskbar-window-id='{paintId}']");
            await paintButton.ClickAsync(new() { Button = MouseButton.Right });
            await taskbarMenu.Locator("[data-menu-item='window.close']").ClickAsync();
            await WaitClosedAsync(paintOnTop);
            await Assertions.Expect(paintButton).ToHaveCountAsync(0, new() { Timeout = 15000 });
            Assert.False(await page.EvaluateAsync<bool>("() => documentPictureInPicture.window !== null"));
            output.WriteLine("[test] closing Kazo Paint from the taskbar closed its always-on-top window.");
        }
        finally
        {
            E2ESupport.StopProcess(server);
        }
    }

    /// <summary>The window inside a browser window of the computer's desktop, without the OS chrome.</summary>
    private static ILocator Hosted(IPage popup, string windowId) =>
        popup.Locator($".host-desktop-window article.window-host.is-hosted[data-window-id='{windowId}']");

    /// <summary>The window back in Kazo OS, with its chrome.</summary>
    private static ILocator InKazoOs(IPage page, string windowId) =>
        page.Locator($"article.window-host[data-window-id='{windowId}']:not(.is-hosted)");

    /// <summary>Waits until a browser window of the computer's desktop has closed.</summary>
    private static async Task WaitClosedAsync(IPage popup)
    {
        Stopwatch elapsed = Stopwatch.StartNew();
        while (!popup.IsClosed)
        {
            Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(15), "the browser window did not close");
            await Task.Delay(100);
        }
    }
}
