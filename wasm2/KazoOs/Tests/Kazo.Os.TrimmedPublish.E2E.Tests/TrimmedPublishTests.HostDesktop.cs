using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Kazo.Os.TrimmedPublish.E2E.Tests;

public sealed partial class TrimmedPublishTests
{
    /// <summary>
    /// ADR 0294 on the trimmed publish: the window portal, the display surface module and the
    /// Document Picture-in-Picture module are reached only through JavaScript interop, which the
    /// trimmer cannot see. The Text Editor goes to a browser window of its own from the Maximize
    /// button's menu, keeps its text and the keyboard there, switches to « Toujours au-dessus » from
    /// its taskbar button's menu, and comes back into Kazo OS when the
    /// Picture-in-Picture window closes, with no console error.
    /// </summary>
    [TrimmedPublishFact]
    public async Task Trimmed_publish_shows_an_app_on_the_computers_desktop_and_always_on_top()
    {
        TrimmedPublishSettings settings = TrimmedPublishSettings.FromEnvironment()!;
        await using Session session = await Session.StartAsync(output);
        IPage page = session.Page;
        try
        {
            await NavigateWhenReadyAsync(page, settings.Url);
            await SignInAsync(page);
            await OpenAppAsync(page, "Text Editor");
            ILocator editor = page.Locator("article.window-host.is-focused");
            await editor.WaitForAsync();
            string windowId = (await editor.GetAttributeAsync("data-window-id"))!;
            await page.Locator("#editor-textarea").FillAsync("trimmed");

            // Out from the Maximize button's menu: a browser window with the window alone inside.
            await editor.Locator(".chrome-button-maximize").ClickAsync(new() { Button = MouseButton.Right });
            ILocator maximizeMenu = page.Locator("[data-context-menu='window-maximize-menu'][data-menu-level='0']");
            IPage outside = await page.RunAndWaitForPopupAsync(
                () => maximizeMenu.Locator("[data-menu-item='window.toggle-host-desktop']").ClickAsync());
            ILocator hosted = outside.Locator($".host-desktop-window article.window-host.is-hosted[data-window-id='{windowId}']");
            await Assertions.Expect(hosted).ToBeVisibleAsync(new() { Timeout = StepTimeoutMs });
            await Assertions.Expect(hosted.Locator(".window-chrome")).ToHaveCountAsync(0);
            string? icon = await outside.EvaluateAsync<string?>("() => document.querySelector(\"link[rel~='icon']\")?.href ?? null");
            Assert.False(string.IsNullOrEmpty(icon));
            ILocator textarea = outside.Locator("#editor-textarea");
            await Assertions.Expect(textarea).ToHaveValueAsync("trimmed");
            await textarea.ClickAsync();
            await outside.Keyboard.PressAsync("End");
            await outside.Keyboard.TypeAsync(" outside");
            await Assertions.Expect(textarea).ToHaveValueAsync("trimmed outside");
            Log("the Text Editor is in a browser window of its own, with its text and a favicon.");

            // « Toujours au-dessus » from the taskbar button's menu, in the Kazo OS tab: the browser asks
            // for a gesture in the tab that opens the Picture-in-Picture window, so a key pressed in the
            // browser window of the computer's desktop cannot do it.
            ILocator button = page.Locator($".taskbar-item[data-taskbar-window-id='{windowId}']");
            await button.ClickAsync(new() { Button = MouseButton.Right });
            ILocator taskbarMenu = page.Locator("[data-context-menu='taskbar-window-menu'][data-menu-level='0']");
            IPage onTop = await session.Context.RunAndWaitForPageAsync(
                () => taskbarMenu.Locator("[data-menu-item='window.toggle-always-on-top']").ClickAsync());
            await Assertions.Expect(onTop.Locator($"article.window-host.is-hosted[data-window-id='{windowId}']"))
                .ToBeVisibleAsync(new() { Timeout = StepTimeoutMs });
            await Assertions.Expect(onTop.Locator("#editor-textarea")).ToHaveValueAsync("trimmed outside");
            await WaitClosedAsync(outside);
            Log("the taskbar menu switched the window to always on top.");

            // Closing the Picture-in-Picture window brings the app back, with its chrome and its text.
            await onTop.CloseAsync();
            ILocator back = page.Locator($"article.window-host[data-window-id='{windowId}']");
            await Assertions.Expect(back).ToBeVisibleAsync(new() { Timeout = StepTimeoutMs });
            await Assertions.Expect(back).Not.ToHaveClassAsync(new Regex("is-hosted"));
            await Assertions.Expect(page.Locator("#editor-textarea")).ToHaveValueAsync("trimmed outside");
            session.AssertNoErrors("app on the computer's desktop");
            Log("closing the Picture-in-Picture window brought the Text Editor back.");
        }
        catch
        {
            await SaveScreenshotAsync(page, settings, "host-desktop");
            throw;
        }
    }

    /// <summary>Waits until a browser window of the computer's desktop has closed.</summary>
    private static async Task WaitClosedAsync(IPage popup)
    {
        Stopwatch elapsed = Stopwatch.StartNew();
        while (!popup.IsClosed)
        {
            Assert.True(elapsed.ElapsedMilliseconds < StepTimeoutMs, "the browser window did not close");
            await Task.Delay(100);
        }
    }
}
