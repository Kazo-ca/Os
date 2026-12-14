using System.Diagnostics;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Kazo.Os.UI.E2E.Tests;

/// <summary>
/// ADR 0252 and its adjustments (ADR 0290), in the browser, on an OS without Os-x86: the Terminal
/// still starts and leaves a program to the shell's route (ADR 0251), a full-screen command gets
/// Ctrl+C even with a selection, and Ctrl+Pause stops it with code 130.
/// </summary>
public sealed class TerminalGuestProgramTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Without_os_x86_the_terminal_leaves_programs_to_the_route_and_ctrl_c_and_ctrl_pause_work()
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

            await E2ESupport.OpenAppAsync(page, "Terminal", output);
            ILocator rows = page.Locator("[data-terminal-panel] .xterm-rows").First;
            ILocator screen = page.Locator("[data-terminal-panel] .xterm-screen").First;
            await WaitForTextAsync(rows, text => text.Contains('$', StringComparison.Ordinal), "the shell prompt");
            await screen.ClickAsync();

            // No Os-x86: the Terminal's program host steps aside, and the route of ADR 0251 answers
            // as before (no app runs .exe, so the binary file is refused).
            await RunAsync(page, "printf 'MZ\\000\\000' > guest.exe; chmod +x guest.exe; ./guest.exe; echo \"route=$?\"");
            string routed = await WaitForTextAsync(rows, text => text.Contains("route=126", StringComparison.Ordinal), "the route's exit code");
            Assert.Contains("cannot execute binary file", routed, StringComparison.Ordinal);
            output.WriteLine("[test] ./guest.exe went to the route: 126.");

            // ADR 0252 §4: in full screen, Ctrl+C goes to the program even with a selection.
            await RunAsync(page, "top");
            await WaitForTextAsync(rows, text => text.Contains("Tasks:", StringComparison.Ordinal), "top's screen");
            await SelectSomeTextAsync(page, screen);
            await page.Keyboard.PressAsync("Control+c");
            // What is typed before top has left the screen still goes to top.
            await WaitForTextAsync(rows, text => !text.Contains("Tasks:", StringComparison.Ordinal), "the prompt after top");
            await RunAsync(page, "echo \"top=$?\"");
            await WaitForTextAsync(rows, text => text.Contains("top=0", StringComparison.Ordinal), "top ended by its own Ctrl+C");
            output.WriteLine("[test] Ctrl+C with a selection reached top, which quit.");

            // Ctrl+Pause stops the full-screen command, as Ctrl+C at the prompt: code 130.
            await RunAsync(page, "top");
            await WaitForTextAsync(rows, text => text.Contains("Tasks:", StringComparison.Ordinal), "top's screen again");
            await page.Keyboard.PressAsync("Control+Pause");
            await WaitForTextAsync(rows, text => !text.Contains("Tasks:", StringComparison.Ordinal), "the prompt after Ctrl+Pause");
            await RunAsync(page, "echo \"stopped=$?\"");
            await WaitForTextAsync(rows, text => text.Contains("stopped=130", StringComparison.Ordinal), "the code of a command stopped by Ctrl+Pause");
            output.WriteLine("[test] Ctrl+Pause stopped top with 130.");
        }
        finally
        {
            E2ESupport.StopProcess(server);
        }
    }

    private static async Task RunAsync(IPage page, string line)
    {
        await page.Keyboard.TypeAsync(line);
        await page.Keyboard.PressAsync("Enter");
    }

    /// <summary>Drags across the first rows of the terminal, as a person selecting text.</summary>
    private static async Task SelectSomeTextAsync(IPage page, ILocator screen)
    {
        LocatorBoundingBoxResult box = await screen.BoundingBoxAsync()
            ?? throw new InvalidOperationException("The terminal has no box.");
        await page.Mouse.MoveAsync(box.X + 5, box.Y + 5);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(box.X + (box.Width / 2), box.Y + 40, new MouseMoveOptions { Steps = 5 });
        await page.Mouse.UpAsync();
    }

    /// <summary>Polls the terminal's rendered rows until <paramref name="done"/> holds.</summary>
    private async Task<string> WaitForTextAsync(ILocator rows, Func<string, bool> done, string what)
    {
        Stopwatch elapsed = Stopwatch.StartNew();
        string text = string.Empty;
        while (elapsed.Elapsed < TimeSpan.FromSeconds(30))
        {
            // Long lines wrap at the terminal's width: the rows are read as one text.
            text = (await rows.InnerTextAsync()).Replace(' ', ' ').Replace("\n", string.Empty, StringComparison.Ordinal);
            if (done(text))
            {
                return text;
            }

            await Task.Delay(200);
        }

        output.WriteLine(text);
        throw new TimeoutException($"The terminal never showed {what}.");
    }
}
