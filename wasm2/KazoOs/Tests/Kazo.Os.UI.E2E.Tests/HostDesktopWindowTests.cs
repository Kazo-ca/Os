using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Kazo.Os.UI.E2E.Tests;

/// <summary>
/// A window on the computer's desktop (ADR 0294 §3, §4, §8) in a real Chromium: the Text Editor goes
/// into its own browser window with its typed text, without the OS chrome, under the window's title
/// and with a favicon; it still takes the keyboard there; closing the browser window brings it back
/// into Kazo OS with its text. The first test sends the window with the test panel's « Host desktop »
/// button; the second goes through the menus and the shortcut (ADR 0294 §6).
/// </summary>
public sealed class HostDesktopWindowTests(ITestOutputHelper output)
{
    [Fact]
    public async Task An_app_goes_to_its_own_browser_window_and_comes_back_when_it_closes()
    {
        string solutionDirectory = E2ESupport.FindSolutionDirectory();
        int port = E2ESupport.ReservePort();
        string address = $"http://127.0.0.1:{port}";
        using Process server = E2ESupport.StartHarness(solutionDirectory, address, testDemo: true, output);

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
            string windowId = (await editor.GetAttributeAsync("data-window-id"))!;
            await page.Locator("#editor-textarea").FillAsync("typed in Kazo OS");
            // Typing marks the document as changed ("*"); the title read after it is the one the popup must show.
            await page.WaitForFunctionAsync(
                "id => document.getElementById(document.querySelector(`article.window-host[data-window-id='${id}']`).getAttribute('aria-labelledby'))?.textContent?.trim().startsWith('*')",
                windowId);
            string title = await editor.EvaluateAsync<string>("host => document.getElementById(host.getAttribute('aria-labelledby'))?.textContent?.trim() ?? ''");
            int[] content = await editor.Locator(".window-content").EvaluateAsync<int[]>(
                "element => { const r = element.getBoundingClientRect(); return [Math.round(r.width), Math.round(r.height)]; }");

            // Out: one popup at the size of the window's content, with the window alone inside.
            IPage outside = await page.RunAndWaitForPopupAsync(() => page.Locator("#btn-test-host-desktop").ClickAsync());
            E2ESupport.AttachDiagnostics(outside, output);
            await Assertions.Expect(page.Locator("#test-demo-status")).ToHaveTextAsync("HostDesktop:Opened", new() { Timeout = 15000 });
            ILocator hosted = outside.Locator($".host-desktop-window article.window-host.is-hosted[data-window-id='{windowId}']");
            await Assertions.Expect(hosted).ToBeVisibleAsync(new() { Timeout = 20000 });
            await Assertions.Expect(page.Locator($"article.window-host[data-window-id='{windowId}']")).ToHaveCountAsync(0);
            await Assertions.Expect(hosted.Locator(".window-chrome")).ToHaveCountAsync(0);
            await Assertions.Expect(outside).ToHaveTitleAsync(title);
            string? icon = await outside.EvaluateAsync<string?>("() => document.querySelector(\"link[rel~='icon']\")?.href ?? null");
            Assert.False(string.IsNullOrEmpty(icon));
            int[] size = await outside.EvaluateAsync<int[]>("() => [innerWidth, innerHeight]");
            Assert.InRange(size[0], content[0] - 2, content[0] + 2);
            Assert.InRange(size[1], content[1] - 2, content[1] + 2);
            int[] fill = await hosted.EvaluateAsync<int[]>(
                "host => { const r = host.getBoundingClientRect(); return [Math.round(r.left), Math.round(r.top), Math.round(r.width), Math.round(r.height)]; }");
            Assert.Equal([0, 0, size[0], size[1]], fill);
            output.WriteLine($"[test] « {title} » is in its own window, {size[0]}×{size[1]}, icon {icon}.");

            // Same app instance: the text is there, and the keyboard still reaches it.
            ILocator textarea = outside.Locator("#editor-textarea");
            await Assertions.Expect(textarea).ToHaveValueAsync("typed in Kazo OS");
            await textarea.ClickAsync();
            await outside.Keyboard.PressAsync("End");
            await outside.Keyboard.TypeAsync(", then outside");
            await Assertions.Expect(textarea).ToHaveValueAsync("typed in Kazo OS, then outside");

            // Closing the browser window brings the app back into Kazo OS, with its text and its chrome.
            await outside.CloseAsync(new PageCloseOptions { RunBeforeUnload = true });
            ILocator back = page.Locator($"article.window-host[data-window-id='{windowId}']");
            await Assertions.Expect(back).ToBeVisibleAsync(new() { Timeout = 15000 });
            await Assertions.Expect(back).Not.ToHaveClassAsync(new Regex("is-hosted"));
            await Assertions.Expect(back.Locator(".window-chrome")).ToHaveCountAsync(1);
            await Assertions.Expect(page.Locator("#editor-textarea")).ToHaveValueAsync("typed in Kazo OS, then outside");
            output.WriteLine("[test] closing the browser window brought the app back with its text.");
        }
        finally
        {
            E2ESupport.StopProcess(server);
        }
    }

    [Fact]
    public async Task The_window_menus_the_taskbar_and_the_shortcut_send_the_window_out_and_back()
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
            string windowId = (await editor.GetAttributeAsync("data-window-id"))!;
            ILocator button = page.Locator($".taskbar-item[data-taskbar-window-id='{windowId}']");
            await Assertions.Expect(button).Not.ToHaveClassAsync(new Regex("is-on-host-desktop"));

            // The window menu has the entry beside « Autre écran », with its shortcut.
            await editor.Locator(".chrome-button-menu").ClickAsync(new() { Button = MouseButton.Right });
            ILocator windowMenu = page.Locator("[data-context-menu='window-menu'][data-menu-level='0']");
            ILocator show = windowMenu.Locator("[data-menu-item='window.toggle-host-desktop']");
            await Assertions.Expect(show).ToContainTextAsync("Show on the computer's desktop");
            await Assertions.Expect(show).ToContainTextAsync("Ctrl+Alt+Shift+Up");
            await Assertions.Expect(windowMenu.Locator("[data-menu-item='window.other-screen']")).ToBeVisibleAsync();
            await page.Keyboard.PressAsync("Escape");

            // Out from the Maximize button's menu.
            await editor.Locator(".chrome-button-maximize").ClickAsync(new() { Button = MouseButton.Right });
            ILocator maximizeMenu = page.Locator("[data-context-menu='window-maximize-menu'][data-menu-level='0']");
            IPage outside = await page.RunAndWaitForPopupAsync(
                () => maximizeMenu.Locator("[data-menu-item='window.toggle-host-desktop']").ClickAsync());
            E2ESupport.AttachDiagnostics(outside, output);
            await Assertions.Expect(outside.Locator($"article.window-host.is-hosted[data-window-id='{windowId}']")).ToBeVisibleAsync(new() { Timeout = 20000 });

            // The taskbar button stays, marked; its menu brings the window back.
            await Assertions.Expect(button).ToHaveClassAsync(new Regex("is-on-host-desktop"));
            await Assertions.Expect(button.Locator(".item-host-desktop-mark")).ToHaveCountAsync(1);
            await Assertions.Expect(button).ToHaveAttributeAsync("aria-label", new Regex("on the computer's desktop"));
            await button.ClickAsync(new() { Button = MouseButton.Right });
            ILocator taskbarMenu = page.Locator("[data-context-menu='taskbar-window-menu'][data-menu-level='0']");
            ILocator bringBack = taskbarMenu.Locator("[data-menu-item='window.return-to-desktop']");
            await Assertions.Expect(bringBack).ToContainTextAsync("Bring back into Kazo OS");
            await Assertions.Expect(taskbarMenu.Locator("[data-menu-item='window.toggle-maximize']")).ToHaveAttributeAsync("aria-disabled", "true");
            await bringBack.ClickAsync();
            await WaitClosedAsync(outside);
            ILocator back = page.Locator($"article.window-host[data-window-id='{windowId}']");
            await Assertions.Expect(back).ToBeVisibleAsync(new() { Timeout = 15000 });
            await Assertions.Expect(back).Not.ToHaveClassAsync(new Regex("is-hosted"));
            await Assertions.Expect(button).Not.ToHaveClassAsync(new Regex("is-on-host-desktop"));
            output.WriteLine("[test] the Maximize menu sent the window out, the taskbar menu brought it back.");

            // The shortcut sends the focused window out, and brings it back.
            await back.Locator("header h2").ClickAsync();
            IPage again = await page.RunAndWaitForPopupAsync(() => page.Keyboard.PressAsync("Control+Alt+Shift+ArrowUp"));
            await Assertions.Expect(again.Locator($"article.window-host.is-hosted[data-window-id='{windowId}']")).ToBeVisibleAsync(new() { Timeout = 20000 });
            // Pressed in the browser window itself: the display surfaces relay its keys to the OS.
            await again.Locator("#editor-textarea").ClickAsync();
            try
            {
                await again.Keyboard.PressAsync("Control+Alt+Shift+ArrowUp");
            }
            catch (PlaywrightException) when (again.IsClosed)
            {
                // The shortcut closes this very browser window before the key-up reaches it: that is the expected result.
            }

            await WaitClosedAsync(again);
            await Assertions.Expect(back).ToBeVisibleAsync(new() { Timeout = 15000 });
            output.WriteLine("[test] Ctrl+Alt+Shift+Up sent the window out, and brought it back when pressed outside.");
        }
        finally
        {
            E2ESupport.StopProcess(server);
        }
    }

    /// <summary>Waits until the browser window of a window of the computer's desktop has closed.</summary>
    private static async Task WaitClosedAsync(IPage popup)
    {
        Stopwatch elapsed = Stopwatch.StartNew();
        while (!popup.IsClosed)
        {
            Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(15), "the browser window did not close");
            await Task.Delay(100);
        }
    }

    [Fact]
    public async Task An_app_goes_always_on_top_in_a_picture_in_picture_window_and_comes_back_when_it_closes()
    {
        string solutionDirectory = E2ESupport.FindSolutionDirectory();
        int port = E2ESupport.ReservePort();
        string address = $"http://127.0.0.1:{port}";
        using Process server = E2ESupport.StartHarness(solutionDirectory, address, testDemo: true, output);

        try
        {
            using IPlaywright playwright = await Playwright.CreateAsync();
            await using IBrowser browser = await ChromiumLauncher.LaunchAsync(playwright, new BrowserTypeLaunchOptions { Headless = true });
            await using IBrowserContext context = await browser.NewContextAsync();
            IPage page = await context.NewPageAsync();
            E2ESupport.AttachDiagnostics(page, output);

            await E2ESupport.NavigateWhenReadyAsync(page, address, output);
            await E2ESupport.CreateLocalProfileAndReachDesktopAsync(page, output);
            Assert.True(await page.EvaluateAsync<bool>("() => typeof window.documentPictureInPicture?.requestWindow === 'function'"));
            await E2ESupport.OpenAppAsync(page, "Text Editor", output);
            ILocator editor = page.Locator("article.window-host.is-focused");
            await Assertions.Expect(editor).ToBeVisibleAsync(new() { Timeout = 15000 });
            string windowId = (await editor.GetAttributeAsync("data-window-id"))!;
            await page.Locator("#editor-textarea").FillAsync("typed in Kazo OS");

            // Out: one Document Picture-in-Picture window, with the window alone inside and no OS chrome.
            IPage onTop = await context.RunAndWaitForPageAsync(() => page.Locator("#btn-test-always-on-top").ClickAsync());
            E2ESupport.AttachDiagnostics(onTop, output);
            await Assertions.Expect(page.Locator("#test-demo-status")).ToHaveTextAsync("HostDesktop:Opened", new() { Timeout = 15000 });
            ILocator hosted = onTop.Locator($".host-desktop-window article.window-host.is-hosted[data-window-id='{windowId}']");
            await Assertions.Expect(hosted).ToBeVisibleAsync(new() { Timeout = 20000 });
            await Assertions.Expect(page.Locator($"article.window-host[data-window-id='{windowId}']")).ToHaveCountAsync(0);
            await Assertions.Expect(hosted.Locator(".window-chrome")).ToHaveCountAsync(0);
            Assert.True(await page.EvaluateAsync<bool>("() => documentPictureInPicture.window !== null"));
            string? icon = await onTop.EvaluateAsync<string?>("() => document.querySelector('link[data-kazoos-icon]')?.href ?? null");
            Assert.Null(icon);
            output.WriteLine("[test] the Text Editor is always on top, in the Picture-in-Picture window.");

            // Same app instance: the text is there, and the keyboard still reaches it.
            ILocator textarea = onTop.Locator("#editor-textarea");
            await Assertions.Expect(textarea).ToHaveValueAsync("typed in Kazo OS");
            await textarea.ClickAsync();
            await onTop.Keyboard.PressAsync("End");
            await onTop.Keyboard.TypeAsync(", then on top");
            await Assertions.Expect(textarea).ToHaveValueAsync("typed in Kazo OS, then on top");

            // Closing the Picture-in-Picture window brings the app back into Kazo OS, with its text and its chrome.
            await onTop.CloseAsync();
            ILocator back = page.Locator($"article.window-host[data-window-id='{windowId}']");
            await Assertions.Expect(back).ToBeVisibleAsync(new() { Timeout = 15000 });
            await Assertions.Expect(back).Not.ToHaveClassAsync(new Regex("is-hosted"));
            await Assertions.Expect(back.Locator(".window-chrome")).ToHaveCountAsync(1);
            await Assertions.Expect(page.Locator("#editor-textarea")).ToHaveValueAsync("typed in Kazo OS, then on top");
            output.WriteLine("[test] closing the Picture-in-Picture window brought the app back with its text.");
        }
        finally
        {
            E2ESupport.StopProcess(server);
        }
    }
}
