using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Kazo.Os.UI.E2E.Tests;

/// <summary>
/// A window on the computer's desktop (ADR 0294 §3, §4, §8) in a real Chromium: the Text Editor goes
/// into its own browser window with its typed text, without the OS chrome, under the window's title
/// and with a favicon; it still takes the keyboard there; closing the browser window brings it back
/// into Kazo OS with its text. The menus that send a window out come with work item
/// host-desktop/3-menus: until then the test panel's « Host desktop » button sends the focused window.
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
