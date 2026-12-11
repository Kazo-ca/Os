using System.Collections.Concurrent;
using Kazo.Os.App.Abstractions;
using Kazo.Os.Platform.Core.Lifecycle;
using Kazo.Os.Platform.Core.Shell;
using Microsoft.Extensions.Logging;

namespace Kazo.Os.Platform.Core.Tests.Shell;

/// <summary>ADR 0253 and ADR 0291 (343 A, 344 A): what a shell marks on its launches, and what the OS logs.</summary>
public sealed partial class ShellInterpreterTests
{
    [Fact]
    public async Task A_program_typed_in_the_terminal_is_logged_with_the_shell_and_the_terminal_app()
    {
        Fixture fixture = await Fixture.CreateAsync();
        await fixture.WriteFileAsync("/home/alice/prog.exe", "ONE rest of the program");

        Output output = await fixture.RunAsync("./prog.exe");

        Assert.Equal(7, output.ExitCode);
        Assert.Contains(
            $"apps: launched org.test.runone by shell:{Fixture.HostAppId} user={fixture.Principal.UserId}",
            fixture.Logs.Lines);
    }

    [Fact]
    public async Task A_command_typed_in_the_terminal_is_not_logged()
    {
        Fixture fixture = await Fixture.CreateAsync();

        Output output = await fixture.RunAsync("echo hi | upper");

        Assert.Equal(0, output.ExitCode);
        Assert.DoesNotContain(fixture.Logs.Lines, line => line.Contains("org.test.echo", StringComparison.Ordinal));
        Assert.DoesNotContain(fixture.Logs.Lines, line => line.Contains("org.test.upper", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_launch_with_no_sender_is_logged_as_the_system()
    {
        // The fixture starts its terminal window the way the OS starts an app on its own.
        Fixture fixture = await Fixture.CreateAsync();

        Assert.Contains(
            $"apps: launched {Fixture.HostAppId} by system:{KazoIntentSender.SystemAppId} user={fixture.Principal.UserId}",
            fixture.Logs.Lines);
        Assert.Equal(KazoIntentSenderKind.System, fixture.Host.Sender!.Kind);
    }

    [Fact]
    public async Task The_commands_of_a_shell_are_sent_by_the_shell_and_the_app_that_holds_it()
    {
        Fixture fixture = await Fixture.CreateAsync();

        KazoIntentSender terminal = fixture.Session.CommandSender;
        KazoIntentSender detached = ShellSession.CreateDetached(
            fixture.Principal, workingDirectory: null, "kazoos", requestingAppId: "org.example.boxed").CommandSender;

        Assert.Equal(new KazoIntentSender(Fixture.HostAppId, fixture.Principal.UserId.ToString(), KazoIntentSenderKind.Shell), terminal);
        Assert.Equal(new KazoIntentSender("org.example.boxed", fixture.Principal.UserId.ToString(), KazoIntentSenderKind.Shell), detached);
    }

    /// <summary>Keeps what the orchestrator writes to <c>/var/log/syslog</c>, formatted.</summary>
    internal sealed class RecordingLogger : ILogger<AppLifecycleOrchestrator>
    {
        private readonly ConcurrentQueue<string> _lines = new();

        /// <summary>Gets the lines written so far.</summary>
        public IReadOnlyList<string> Lines => [.. _lines];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            _lines.Enqueue(formatter(state, exception));
    }

    private sealed partial class Fixture
    {
        /// <summary>What the orchestrator logs (ADR 0253 §2).</summary>
        public RecordingLogger Logs { get; } = new();
    }
}
