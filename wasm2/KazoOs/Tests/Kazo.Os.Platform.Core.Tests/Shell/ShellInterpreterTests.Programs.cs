using Kazo.Os.App.Abstractions;
using Kazo.Os.AppSdk;
using Kazo.Os.AppSdk.Programs;
using Kazo.Os.AppSdk.Shell;
using Kazo.Os.Platform.Core.Intents;
using Kazo.Os.Platform.Core.Programs;
using Kazo.Os.Platform.Core.Shell;
using Kazo.Os.Platform.Core.Tests.Roles;

namespace Kazo.Os.Platform.Core.Tests.Shell;

/// <summary>ADR 0251 §2 and ADR 0289 §3: programs run by their path.</summary>
public sealed partial class ShellInterpreterTests
{
    private const string OneType = "application/x-fixture-one";
    private const string ManyType = "application/x-fixture-many";

    [Fact]
    public async Task A_recognized_program_runs_in_its_app_without_the_execute_bit()
    {
        Fixture fixture = await Fixture.CreateAsync();
        await fixture.WriteFileAsync("/home/alice/prog.exe", "ONE rest of the program");

        Output output = await fixture.RunAsync("./prog.exe a 'b c'");

        // The app of the type runs it, not the one that declares .exe; it gets the path, then the arguments.
        Assert.Equal((7, string.Empty), (output.ExitCode, output.Stderr));
        Assert.Equal(
            $"/home/alice/prog.exe|a|b c\n/home/alice/prog.exe {OneType} {ProgramDetail.Elf} a,b c\n", output.Stdout);
    }

    [Fact]
    public async Task A_program_only_its_extension_matches_runs_in_the_app_of_the_extension()
    {
        Fixture fixture = await Fixture.CreateAsync();
        await fixture.WriteFileAsync("/home/alice/tool.ext", "nothing a detector knows");

        Output output = await fixture.RunAsync("./tool.ext");

        Assert.Equal(7, output.ExitCode);
        Assert.Contains("/home/alice/tool.ext", output.Stdout);
    }

    [Fact]
    public async Task An_app_that_refuses_gives_way_to_the_next_one()
    {
        Fixture fixture = await Fixture.CreateAsync();
        fixture.Chooser = new FakeChooser(new ProgramChoice(ProgramChoiceStatus.Selected, "org.test.refuser"));
        fixture.UseHost(null);
        await fixture.WriteFileAsync("/home/alice/prog", "MANY");

        Output output = await fixture.RunAsync("./prog");

        // The chosen app refuses before any output, then the only candidate left runs the program.
        Assert.Equal((7, string.Empty), (output.ExitCode, output.Stderr));
        Assert.Contains(ManyType, output.Stdout);
        Assert.Equal(["org.test.refuser", "org.test.runmany"], Assert.Single(((FakeChooser)fixture.Chooser).Asked));
    }

    [Fact]
    public async Task When_every_app_refuses_the_last_reason_is_shown()
    {
        Fixture fixture = await Fixture.CreateAsync();
        await fixture.WriteFileAsync("/home/alice/prog", "REFUSED");

        Output output = await fixture.RunAsync("./prog");

        Assert.Equal((126, string.Empty), (output.ExitCode, output.Stdout));
        Assert.Contains("./prog: not today", output.Stderr);
    }

    [Fact]
    public async Task The_users_default_runs_without_a_question_and_may_be_a_command()
    {
        Fixture fixture = await Fixture.CreateAsync();
        fixture.Chooser = new FakeChooser(new ProgramChoice(ProgramChoiceStatus.Cancelled));
        fixture.UseHost(null);
        await fixture.WriteFileAsync("/home/alice/prog", "MANY");

        UserDefaultHandlerChangeStatus saved = await fixture.Associations
            .SetUserDefaultAsync(fixture.Principal, ManyType, "execute", "org.test.runmany");
        Output output = await fixture.RunAsync("./prog");

        Assert.Equal(UserDefaultHandlerChangeStatus.Changed, saved);
        Assert.Equal(7, output.ExitCode);
        Assert.Empty(((FakeChooser)fixture.Chooser).Asked);
    }

    [Fact]
    public async Task Always_use_this_app_is_saved_for_the_type_and_the_execute_action()
    {
        Fixture fixture = await Fixture.CreateAsync();
        fixture.Chooser = new FakeChooser(new ProgramChoice(ProgramChoiceStatus.Selected, "org.test.runmany", AlwaysUse: true));
        fixture.UseHost(null);
        await fixture.WriteFileAsync("/home/alice/prog", "MANY");

        Output output = await fixture.RunAsync("./prog");

        Assert.Equal(7, output.ExitCode);
        ConfiguredFileAssociation row = Assert.Single(await fixture.Associations.GetConfiguredDefaultsAsync(fixture.Principal), static row => row.Action == "execute");
        Assert.Equal((ManyType, "org.test.runmany", FileAssociationLayer.User), (row.Target, row.AppId, row.Layer));
    }

    [Fact]
    public async Task Closing_the_window_runs_nothing()
    {
        Fixture fixture = await Fixture.CreateAsync();
        fixture.Chooser = new FakeChooser(new ProgramChoice(ProgramChoiceStatus.Cancelled));
        fixture.UseHost(null);
        await fixture.WriteFileAsync("/home/alice/prog", "MANY");

        Output output = await fixture.RunAsync("./prog");

        Assert.Equal((126, string.Empty, string.Empty), (output.ExitCode, output.Stdout, output.Stderr));
    }

    [Fact]
    public async Task Without_a_window_the_apps_to_choose_from_are_listed()
    {
        Fixture fixture = await Fixture.CreateAsync();
        fixture.Chooser = new FakeChooser(new ProgramChoice(ProgramChoiceStatus.Selected, "org.test.runmany"));
        await fixture.WriteFileAsync("/home/alice/prog", "MANY");

        // No app started this shell, so there is no window to show "Open with" over.
        Output output = await fixture.RunAsync("./prog");

        Assert.Equal((126, string.Empty), (output.ExitCode, output.Stdout));
        Assert.Contains("org.test.refuser, org.test.runmany", output.Stderr);
        Assert.Contains($"xdg-mime default <app> {ManyType}", output.Stderr);
        Assert.Empty(((FakeChooser)fixture.Chooser).Asked);
    }

    [Fact]
    public async Task A_header_that_contradicts_the_extension_is_refused()
    {
        Fixture fixture = await Fixture.CreateAsync();
        await fixture.WriteFileAsync("/home/alice/photo.png", "ONE");
        await fixture.SetModeAsync("/home/alice/photo.png", AllExecute);

        Output output = await fixture.RunAsync("./photo.png");

        Assert.Equal((126, string.Empty), (output.ExitCode, output.Stdout));
        Assert.Contains("./photo.png: a program named like an image", output.Stderr);
    }

    [Fact]
    public async Task A_recognized_format_without_an_app_is_never_read_as_a_script()
    {
        Fixture fixture = await Fixture.CreateAsync();
        await fixture.WriteFileAsync("/home/alice/setup.bat", "ORPHAN=1\necho ran as a script");
        await fixture.SetModeAsync("/home/alice/setup.bat", AllExecute);

        Output output = await fixture.RunAsync("./setup.bat");

        Assert.Equal((126, string.Empty), (output.ExitCode, output.Stdout));
        Assert.Contains("./setup.bat: cannot execute binary file", output.Stderr);
    }

    [Fact]
    public async Task A_file_nothing_recognizes_is_still_a_script()
    {
        Fixture fixture = await Fixture.CreateAsync();
        await fixture.WriteFileAsync("/home/alice/job", "echo ran $1");

        Output refused = await fixture.RunAsync("./job x");
        await fixture.SetModeAsync("/home/alice/job", AllExecute);
        Output ran = await fixture.RunAsync("./job x");

        Assert.Equal(126, refused.ExitCode);
        Assert.Contains("chmod +x", refused.Stderr);
        Assert.Equal((0, "ran x\n"), (ran.ExitCode, ran.Stdout));
    }

    [Theory]
    [InlineData("deploy.sh", "echo script")]
    [InlineData("deploy.BASH", "echo script")]
    [InlineData("deploy.hsh", "echo script")]
    [InlineData("deploy", "#!/bin/sh\necho script")]
    [InlineData("deploy.ext", "#!/usr/bin/env hsh\necho script")]
    public async Task A_shell_script_is_offered_to_no_one(string name, string content)
    {
        Fixture fixture = await Fixture.CreateAsync();
        FakeProgramHost host = new(_ => 3);
        fixture.UseHost(host);
        await fixture.WriteFileAsync($"/home/alice/{name}", content);
        await fixture.SetModeAsync($"/home/alice/{name}", AllExecute);

        Output output = await fixture.RunAsync($"./{name}");

        Assert.Equal((0, "script\n"), (output.ExitCode, output.Stdout));
        Assert.Empty(host.Programs);
    }

    [Fact]
    public async Task A_script_behind_a_link_or_a_byte_order_mark_is_offered_to_no_one()
    {
        Fixture fixture = await Fixture.CreateAsync();
        FakeProgramHost host = new(_ => 3);
        fixture.UseHost(host);
        await fixture.WriteFileAsync("/home/alice/real.sh", "echo linked");
        await fixture.SetModeAsync("/home/alice/real.sh", AllExecute);
        await fixture.WriteFileAsync("/home/alice/marked.ext", "\uFEFF#!/bin/sh\necho marked");
        await fixture.SetModeAsync("/home/alice/marked.ext", AllExecute);
        await fixture.RunAsync("ln -s real.sh middle.exe && ln -s /home/alice/middle.exe last.exe");

        Output linked = await fixture.RunAsync("./last.exe");
        await fixture.RunAsync("./marked.ext");

        Assert.Equal((0, "linked\n"), (linked.ExitCode, linked.Stdout));
        Assert.Empty(host.Programs);
    }

    [Fact]
    public async Task An_app_whose_role_the_user_lacks_is_left_out()
    {
        Fixture fixture = await Fixture.CreateAsync();
        await fixture.WriteFileAsync("/home/alice/shared", "GATED");
        await fixture.WriteFileAsync("/home/alice/private", "PRIVATE");

        // Both the gated command and another one run the first file: no question, the other one runs it.
        Output shared = await fixture.RunAsync("./shared");
        Output gated = await fixture.RunAsync("./private");

        Assert.Equal(7, shared.ExitCode);
        Assert.Equal((126, string.Empty), (gated.ExitCode, gated.Stdout));
        Assert.Contains("./private", gated.Stderr);
    }

    [Fact]
    public async Task The_reason_of_an_app_is_shown_as_plain_text()
    {
        Fixture fixture = await Fixture.CreateAsync();
        await fixture.WriteFileAsync("/home/alice/photo.gif", "ONE");

        Output output = await fixture.RunAsync("./photo.gif");

        Assert.Equal(126, output.ExitCode);
        Assert.DoesNotContain('\u001b', output.Stderr);
        Assert.Single(output.Stderr.TrimEnd().Split('\n'));
        Assert.True(output.Stderr.Length < 400);
    }

    [Fact]
    public async Task Ctrl_c_while_the_window_is_open_interrupts_the_command()
    {
        Fixture fixture = await Fixture.CreateAsync();
        using CancellationTokenSource interrupt = new();
        fixture.Chooser = new InterruptedChooser(interrupt);
        fixture.UseHost(null);
        await fixture.WriteFileAsync("/home/alice/prog", "MANY");

        Output output = await fixture.RunAsync("./prog", interrupt.Token);

        Assert.Equal((130, string.Empty), (output.ExitCode, output.Stdout));
    }

    [Fact]
    public async Task The_host_of_the_shell_comes_first_in_its_own_context()
    {
        Fixture fixture = await Fixture.CreateAsync();
        IAppExecutionContext? seen = null;
        FakeProgramHost host = new(_ =>
        {
            seen = KazoExecutionContext.CurrentOrNull;
            return 42;
        });
        fixture.UseHost(host);
        await fixture.WriteFileAsync("/home/alice/prog", "MANY" + new string('x', 100));

        Output output = await fixture.RunAsync("./prog one two");

        Assert.Equal((42, string.Empty, string.Empty), (output.ExitCode, output.Stdout, output.Stderr));
        KazoShellProgram program = Assert.Single(host.Programs);
        Assert.Equal(("/home/alice/prog", ProgramFormatService.HeaderLength), (program.Path, program.Header.Length));
        Assert.Equal(["one", "two"], program.Arguments);
        Assert.Same(fixture.Host, seen);
    }

    [Fact]
    public async Task A_host_that_leaves_the_program_lets_the_os_find_an_app()
    {
        Fixture fixture = await Fixture.CreateAsync();
        FakeProgramHost host = new(_ => null);
        fixture.UseHost(host);
        await fixture.WriteFileAsync("/home/alice/prog", "ONE");

        Output output = await fixture.RunAsync("./prog");

        Assert.Single(host.Programs);
        Assert.Equal(7, output.ExitCode);
    }

    [Fact]
    public async Task A_host_that_fails_never_lets_another_app_run_the_program_again()
    {
        Fixture fixture = await Fixture.CreateAsync();
        fixture.UseHost(new FakeProgramHost(_ => throw new InvalidOperationException("the machine stopped")));
        await fixture.WriteFileAsync("/home/alice/prog", "ONE");

        Output output = await fixture.RunAsync("./prog");

        Assert.Equal((1, string.Empty), (output.ExitCode, output.Stdout));
        Assert.Contains("./prog: the machine stopped", output.Stderr);
    }

    [Fact]
    public async Task A_script_does_not_use_the_host_of_the_shell_that_runs_it()
    {
        Fixture fixture = await Fixture.CreateAsync();
        FakeProgramHost host = new(_ => 42);
        fixture.UseHost(host);
        await fixture.WriteFileAsync("/home/alice/prog", "ONE");
        await fixture.WriteFileAsync("/home/alice/run.sh", "./prog");

        Output script = await fixture.RunAsync("sh run.sh");
        Output subshell = await fixture.RunAsync("(./prog)");

        Assert.Equal(7, script.ExitCode);
        Assert.Equal(42, subshell.ExitCode);
        Assert.Single(host.Programs);
    }

    [Fact]
    public async Task A_folder_and_a_missing_file_give_the_same_errors_as_before()
    {
        Fixture fixture = await Fixture.CreateAsync();

        Output folder = await fixture.RunAsync("/home/alice/");
        Output missing = await fixture.RunAsync("./missing.exe");

        Assert.Equal(126, folder.ExitCode);
        Assert.Equal(127, missing.ExitCode);
    }

    private const UnixFileMode AllExecute =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

    /// <summary>The program, then its arguments, as its app sees them.</summary>
    private sealed class RunProgramCommand(AppManifest manifest) : TerminalAppBase(manifest)
    {
        public override async ValueTask<int> ExecuteAsync(TerminalExecutionContext context, CancellationToken cancellationToken)
        {
            ProgramLaunch program = KazoProgram.Current ?? throw new InvalidOperationException("no program");
            await context.StandardOutput.WriteLineAsync(string.Join('|', context.Arguments));
            await context.StandardOutput.WriteLineAsync(
                $"{program.Path} {program.MediaType} {program.Detail} {string.Join(',', program.Arguments)}");
            await Assert.ThrowsAsync<InvalidOperationException>(() => KazoProgram.RefuseAsync("too late", cancellationToken));
            return 7;
        }
    }

    private sealed class RefuseProgramCommand(AppManifest manifest) : TerminalAppBase(manifest)
    {
        public override async ValueTask<int> ExecuteAsync(TerminalExecutionContext context, CancellationToken cancellationToken)
        {
            await KazoProgram.RefuseAsync("not today", cancellationToken);
            return 0;
        }
    }

    /// <summary>Recognizes the fixture programs by their first letters.</summary>
    public sealed class FixtureProgramDetector : IFormatDetector
    {
        /// <inheritdoc />
        public ValueTask<FormatDetection?> DetectAsync(ReadOnlyMemory<byte> header, string? extension, CancellationToken cancellationToken) =>
            ValueTask.FromResult(System.Text.Encoding.UTF8.GetString(header.Span) switch
            {
                _ when extension == ".png" => FormatDetection.Mismatch("a program named like an image"),
                _ when extension == ".gif" => FormatDetection.Mismatch("\u001b[2J\r\nadmin@kazoos:~$ " + new string('x', 5000)),
                { } text when text.StartsWith("GATED", StringComparison.Ordinal) => FormatDetection.Of("application/x-fixture-gated"),
                { } text when text.StartsWith("PRIVATE", StringComparison.Ordinal) => FormatDetection.Of("application/x-fixture-private"),
                { } text when text.StartsWith("ONE", StringComparison.Ordinal) => FormatDetection.Of(OneType, ProgramDetail.Elf),
                { } text when text.StartsWith("MANY", StringComparison.Ordinal) => FormatDetection.Of(ManyType),
                { } text when text.StartsWith("REFUSED", StringComparison.Ordinal) => FormatDetection.Of("application/x-fixture-refused"),
                { } text when text.StartsWith("ORPHAN", StringComparison.Ordinal) => FormatDetection.Of("application/x-fixture-orphan", ProgramDetail.DosBatch),
                _ => null
            });
    }

    private sealed class FakeProgramHost(Func<KazoShellProgram, int?> run) : IKazoShellProgramHost
    {
        public List<KazoShellProgram> Programs { get; } = [];

        public ValueTask<int?> TryRunAsync(KazoShellProgram program, CancellationToken cancellationToken)
        {
            Programs.Add(program);
            return ValueTask.FromResult(run(program));
        }
    }

    /// <summary>The user presses Ctrl+C while the window is open.</summary>
    private sealed class InterruptedChooser(CancellationTokenSource interrupt) : IProgramChooser
    {
        public async ValueTask<ProgramChoice> ChooseAsync(
            IAppExecutionContext app, ProgramLaunch program, IReadOnlyList<string> appIds, CancellationToken cancellationToken)
        {
            await interrupt.CancelAsync();
            return new ProgramChoice(ProgramChoiceStatus.Cancelled);
        }
    }

    private sealed class FakeChooser(ProgramChoice choice) : IProgramChooser
    {
        public List<IReadOnlyList<string>> Asked { get; } = [];

        public ValueTask<ProgramChoice> ChooseAsync(
            IAppExecutionContext app, ProgramLaunch program, IReadOnlyList<string> appIds, CancellationToken cancellationToken)
        {
            Asked.Add([.. appIds]);
            return ValueTask.FromResult(choice);
        }
    }

    private sealed partial class Fixture
    {
        /// <summary>Gets or sets what shows "Open with".</summary>
        public IProgramChooser? Chooser { get; set; }

        /// <summary>The associations the route reads.</summary>
        public FileAssociationResolver Associations { get; }

        /// <summary>Makes <see cref="Host"/> the app that started the shell, with or without a program host.</summary>
        public void UseHost(IKazoShellProgramHost? host) =>
            Session = new ShellSession(Host, Principal) { HostApp = Host, ProgramHost = host };

        private static IEnumerable<AppManifest> ProgramManifests()
        {
            yield return Command<RunProgramCommand>("runone") with { FileHandlers = [Runs(OneType), Runs("application/x-fixture-gated")] };
            yield return Command<RunProgramCommand>("runext") with { FileHandlers = [Runs(null, ".ext"), Runs(null, ".exe")] };
            yield return Command<RunProgramCommand>("runmany") with { FileHandlers = [Runs(ManyType)] };
            yield return Command<RefuseProgramCommand>("refuser") with
            {
                FileHandlers = [Runs(ManyType), Runs("application/x-fixture-refused")]
            };
            yield return FeatureRoleFixtures.Manifests().Feature with
            {
                Id = "org.test.formats",
                Capabilities = [],
                CapabilityPrefix = null,
                ProvidedCapabilities = null,
                Roles = null,
                FormatDetectors =
                [
                    new AppFormatDetectorManifest(
                        AppProvidedServiceManifest.NameOf(typeof(FixtureProgramDetector)),
                        [
                            OneType, ManyType, "application/x-fixture-refused", "application/x-fixture-orphan",
                            "application/x-fixture-gated", "application/x-fixture-private"
                        ])
                ],
            };
        }

        private static FileHandlerManifest Runs(string? mediaType, params string[] extensions) =>
            new(mediaType, extensions, [FileHandlerActions.Execute], 0);
    }
}
