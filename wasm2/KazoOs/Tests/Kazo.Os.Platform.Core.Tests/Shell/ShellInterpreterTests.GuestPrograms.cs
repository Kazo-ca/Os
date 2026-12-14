using Kazo.Os.AppSdk;
using Kazo.Os.Platform.Core.Lifecycle;

namespace Kazo.Os.Platform.Core.Tests.Shell;

/// <summary>ADR 0290 (answer 332 A): a window started from a terminal may show a program's console there.</summary>
public sealed partial class ShellInterpreterTests
{
    [Fact]
    public async Task A_window_started_with_the_terminal_screen_gets_it_through_its_console()
    {
        Fixture fixture = await Fixture.CreateAsync();
        RecordingScreen screen = new();

        AppLaunchResult launched = await fixture.Orchestrator.LaunchAsync(
            new AppLaunchRequest(Fixture.HostAppId, fixture.Principal, [], StandardOutput: new StringWriter()),
            screen);

        Assert.True(launched.IsSuccess, launched.ErrorMessage);
        Assert.Same(screen, launched.Context!.Console.Terminal);
        using (KazoExecutionContext.Enter(launched.Context))
        {
            Assert.Same(screen, KazoConsole.Terminal);
        }
    }

    [Fact]
    public async Task A_window_started_without_streams_has_no_terminal_screen()
    {
        Fixture fixture = await Fixture.CreateAsync();

        AppLaunchResult launched = await fixture.Orchestrator.LaunchAsync(
            new AppLaunchRequest(Fixture.HostAppId, fixture.Principal, []), new RecordingScreen());

        Assert.True(launched.IsSuccess, launched.ErrorMessage);
        Assert.False(launched.Context!.Console.IsAttached);
        Assert.Null(launched.Context.Console.Terminal);
    }

    /// <summary>A screen that only has to be recognized.</summary>
    private sealed class RecordingScreen : IFullScreenTerminalSession
    {
        public TerminalViewport Viewport => TerminalViewport.Create(80, 25);

        public ValueTask EnterAlternateScreenAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask RenderAsync(TerminalScreenFrame frame, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask<TerminalKeyEvent> ReadKeyAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new TerminalKeyEvent(TerminalKey.Enter));

        public ValueTask LeaveAlternateScreenAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}
