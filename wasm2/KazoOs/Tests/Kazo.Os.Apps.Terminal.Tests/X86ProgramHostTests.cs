using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
using Kazo.Os.Apps.Terminal.X86;
using Kazo.Os.AppSdk;
using Kazo.Os.AppSdk.Shell;
using Kazo.Os.AppSdk.Terminal;
using OsX86.Interface;
using Xunit;

namespace Kazo.Os.Apps.Terminal.Tests;

/// <summary>ADR 0252 §1 and ADR 0290 (334 A, 335 A): the Terminal runs programs and opens sessions through Ix86.</summary>
public sealed class X86ProgramHostTests
{
    private const string Path = "/home/user/hello.exe";

    private static readonly ProgramDetection ConsoleProgram = new(
        ProgramKind.Windows, ProgramMimeTypes.PortableExecutable, ProgramDetectionSource.Header, "PE32 console i386")
    {
        Subsystem = ProgramSubsystem.Console,
    };

    // ---- 334 A: what the Terminal leaves to the route ------------------------------------------

    [Fact]
    public async Task Without_os_x86_every_program_goes_back_to_the_route()
    {
        FakeFiles files = new();
        X86ProgramHost host = new(static _ => ValueTask.FromResult<Ix86?>(null), files);
        await using TerminalFullScreenSession screen = StreamScreen(out _);

        int? exitCode = await host.TryRunAsync(Program(screen), CancellationToken.None);

        Assert.Null(exitCode);
        Assert.Equal(0, files.Reads);
    }

    [Fact]
    public async Task Without_a_screen_the_program_goes_back_to_the_route()
    {
        FakeX86 x86 = new(ConsoleProgram);
        X86ProgramHost host = new(_ => ValueTask.FromResult<Ix86?>(x86), new FakeFiles());

        Assert.Null(await host.TryRunAsync(Program(screen: null), CancellationToken.None));
        Assert.Equal(0, x86.Detections);
    }

    [Theory]
    [MemberData(nameof(ProgramsForTheRoute))]
    public async Task Programs_the_terminal_does_not_run_go_back_to_the_route(ProgramDetection detection)
    {
        FakeX86 x86 = new(detection);
        X86ProgramHost host = new(_ => ValueTask.FromResult<Ix86?>(x86), new FakeFiles());
        await using TerminalFullScreenSession screen = StreamScreen(out _);

        Assert.Null(await host.TryRunAsync(Program(screen), CancellationToken.None));
        Assert.Equal(0, x86.Runs);
        Assert.False(screen.IsActive);
    }

    public static TheoryData<ProgramDetection> ProgramsForTheRoute() =>
    [
        ConsoleProgram with { Subsystem = ProgramSubsystem.Windowed },
        new(ProgramKind.Unknown, ProgramMimeTypes.Unknown, ProgramDetectionSource.None, "unknown"),
        new(ProgramKind.Windows, ProgramMimeTypes.PortableExecutable, ProgramDetectionSource.Conflict, "PE named .png"),
        ConsoleProgram with { IsLibrary = true },
        new(ProgramKind.WindowsInstaller, ProgramMimeTypes.WindowsInstaller, ProgramDetectionSource.Extension, "MSI"),
    ];

    [Fact]
    public async Task A_program_os_x86_does_not_run_yet_goes_back_to_the_route_before_anything_ran()
    {
        FakeX86 x86 = new(new ProgramDetection(ProgramKind.Dos, ProgramMimeTypes.DosExecutable, ProgramDetectionSource.Header, "MZ"))
        {
            RunError = new X86Exception(X86ErrorCodes.ProgramNotSupported, "DOS programs are not supported yet."),
        };
        X86ProgramHost host = new(_ => ValueTask.FromResult<Ix86?>(x86), new FakeFiles());
        await using TerminalFullScreenSession screen = StreamScreen(out _);

        Assert.Null(await host.TryRunAsync(Program(screen), CancellationToken.None));
        Assert.Equal(1, x86.Runs);
        Assert.False(screen.IsActive);
    }

    [Fact]
    public async Task A_screen_without_the_stream_mode_leaves_the_program_to_the_route_before_it_starts()
    {
        FakeX86 x86 = new(ConsoleProgram);
        X86ProgramHost host = new(_ => ValueTask.FromResult<Ix86?>(x86), new FakeFiles());
        // A renderer that only draws frames (no stream writer).
        await using TerminalFullScreenSession framesOnly = new(static (_, _) => Task.CompletedTask);

        Assert.Null(await host.TryRunAsync(Program(framesOnly), CancellationToken.None));
        Assert.Equal(0, x86.Runs);
    }

    [Fact]
    public async Task Resizes_reach_the_console_one_at_a_time_and_the_last_one_wins()
    {
        FakeX86 x86 = new(ConsoleProgram);
        X86ProgramHost host = new(_ => ValueTask.FromResult<Ix86?>(x86), new FakeFiles());
        await using TerminalFullScreenSession screen = StreamScreen(out _);

        Task<int?> run = host.TryRunAsync(Program(screen), CancellationToken.None).AsTask();
        FakeConsole console = await x86.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        console.HoldResizes = true;
        screen.UpdateViewport(100, 30);
        screen.UpdateViewport(110, 35);
        screen.UpdateViewport(120, 40);
        await console.ResizeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        console.ReleaseResizes();
        await console.WaitForSizeAsync((120, 40)).WaitAsync(TimeSpan.FromSeconds(5));
        console.Exit(0);

        Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, console.MaxConcurrentResizes);
        Assert.Equal((120, 40), console.Sizes[^1]);
        Assert.True(console.Sizes.Count <= 2, string.Join(", ", console.Sizes));
    }

    [Fact]
    public async Task A_program_larger_than_os_x86_accepts_goes_back_to_the_route()
    {
        FakeX86 x86 = new(ConsoleProgram);
        X86ProgramHost host = new(_ => ValueTask.FromResult<Ix86?>(x86), new FakeFiles { Length = ProgramRunOptions.MaxContentBytes + 1L });
        await using TerminalFullScreenSession screen = StreamScreen(out _);

        Assert.Null(await host.TryRunAsync(Program(screen), CancellationToken.None));
        Assert.Equal(0, x86.Runs);
    }

    // ---- 330 A: a console program in the tab --------------------------------------------------

    [Fact]
    public async Task A_console_program_runs_in_the_tab_on_a_stream_and_returns_its_code()
    {
        FakeX86 x86 = new(ConsoleProgram);
        FakeFiles files = new();
        X86ProgramHost host = new(_ => ValueTask.FromResult<Ix86?>(x86), files);
        await using TerminalFullScreenSession screen = StreamScreen(out List<string> written);
        screen.UpdateViewport(100, 30);

        Task<int?> run = host.TryRunAsync(Program(screen, "--verbose"), CancellationToken.None).AsTask();
        FakeConsole console = await x86.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await console.Output.Writer.WriteAsync(Encoding.UTF8.GetBytes("Hello\r\n"));
        Assert.True(screen.IsStreaming);
        Assert.True(screen.Options.EscapeChord);
        screen.TryPostInput("\u0003");
        screen.TryPostInput("y\r");
        await console.Input.Reader.WaitToReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        await console.Interrupted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        console.Output.Writer.Complete();
        console.Exit(7);

        Assert.Equal(7, await run.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("hello.exe", x86.LastOptions!.FileName);
        Assert.Equal(["--verbose"], x86.LastOptions.Arguments);
        Assert.Equal((100, 30), (x86.LastOptions.Columns, x86.LastOptions.Rows));
        Assert.Equal(files.Content, x86.LastOptions.Content.ToArray());
        Assert.Equal(X86ProgramHost.DetectionBytes, x86.LastHeaderLength);
        Assert.Equal("hello.exe", x86.LastFileName);
        Assert.Equal("Hello\r\n", string.Concat(written));
        Assert.Equal("y\r", Encoding.UTF8.GetString((await console.Input.Reader.ReadAsync()).Span));
        Assert.False(screen.IsActive);
        Assert.True(console.Disposed);
    }

    [Fact]
    public async Task Ctrl_pause_or_closing_the_tab_ends_the_program()
    {
        FakeX86 x86 = new(ConsoleProgram);
        X86ProgramHost host = new(_ => ValueTask.FromResult<Ix86?>(x86), new FakeFiles());
        await using TerminalFullScreenSession screen = StreamScreen(out _);
        using CancellationTokenSource stop = new();

        Task<int?> run = host.TryRunAsync(Program(screen), stop.Token).AsTask();
        FakeConsole console = await x86.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(console.Disposed);
        Assert.False(screen.IsActive);
    }

    [Fact]
    public async Task A_resized_tab_resizes_the_console()
    {
        FakeX86 x86 = new(ConsoleProgram);
        X86ProgramHost host = new(_ => ValueTask.FromResult<Ix86?>(x86), new FakeFiles());
        await using TerminalFullScreenSession screen = StreamScreen(out _);

        Task<int?> run = host.TryRunAsync(Program(screen), CancellationToken.None).AsTask();
        FakeConsole console = await x86.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        screen.UpdateViewport(120, 40);
        (int Columns, int Rows) size = await console.Resized.Task.WaitAsync(TimeSpan.FromSeconds(5));
        console.Exit(0);

        Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal((120, 40), size);
    }

    // ---- 335 A: Os-x86 sessions in tabs ------------------------------------------------------

    [Fact]
    public async Task The_menu_lists_the_users_vms_with_the_name_of_the_feature()
    {
        Guid linux = Guid.NewGuid();
        Guid dos = Guid.NewGuid();
        FakeX86 x86 = new(ConsoleProgram)
        {
            Vms =
            [
                new VmSummary(linux, "debian", VmKind.Linux, VmState.Stopped, "debian-12", "1.0.0", 256),
                new VmSummary(dos, "atelier", VmKind.Dos, VmState.Running, "freedos", "1.4.0", 32),
            ],
        };
        X86TabProvider provider = new(_ => ValueTask.FromResult<Ix86?>(x86));

        IReadOnlyList<TerminalTabChoice> choices = await provider.GetChoicesAsync(CancellationToken.None);

        Assert.Equal(["atelier", "debian"], choices.Select(static choice => choice.Title));
        Assert.Equal("Os-x86 · DOS", choices[0].Description);
        Assert.Equal(dos.ToString("D"), choices[0].Id);
        Assert.Empty(await new X86TabProvider(static _ => ValueTask.FromResult<Ix86?>(null)).GetChoicesAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_session_tab_opens_a_console_of_the_vm_and_closing_it_closes_the_console()
    {
        Guid vm = Guid.NewGuid();
        FakeX86 x86 = new(ConsoleProgram);
        X86TabProvider provider = new(_ => ValueTask.FromResult<Ix86?>(x86));

        ITerminalConsoleStream stream = await provider.OpenAsync(
            new TerminalTabChoice(vm.ToString("D"), "debian"), TerminalViewport.Create(2000, 50), CancellationToken.None);
        await stream.WriteInputAsync("ls\r", CancellationToken.None);
        await stream.DisposeAsync();

        Assert.Equal(vm, x86.LastConsoleVm);
        Assert.Equal((1000, 50), (x86.LastConsoleOptions!.Columns, x86.LastConsoleOptions.Rows));
        FakeConsole console = await x86.Started.Task;
        Assert.Equal("ls\r", Encoding.UTF8.GetString((await console.Input.Reader.ReadAsync()).Span));
        Assert.True(console.Disposed);
        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await provider.OpenAsync(new TerminalTabChoice("not-a-vm", "x"), TerminalViewport.Create(80, 24), CancellationToken.None));
    }

    [Fact]
    public async Task The_console_stream_keeps_a_character_cut_between_two_chunks()
    {
        FakeConsole console = new();
        X86ConsoleStream stream = new(console);
        byte[] bytes = Encoding.UTF8.GetBytes("é✓");
        await console.Output.Writer.WriteAsync(bytes[..1]);
        await console.Output.Writer.WriteAsync(bytes[1..4]);
        await console.Output.Writer.WriteAsync(bytes[4..]);
        console.Output.Writer.Complete();

        List<string> chunks = [];
        await foreach (string text in stream.ReadOutputAsync(CancellationToken.None))
        {
            chunks.Add(text);
        }

        Assert.Equal("é✓", string.Concat(chunks));
    }

    private static KazoShellProgram Program(IFullScreenTerminalSession? screen, params string[] arguments) => new()
    {
        Path = Path,
        Header = new byte[] { 0x4D, 0x5A },
        Arguments = arguments,
        StandardInput = TextReader.Null,
        StandardOutput = TextWriter.Null,
        StandardError = TextWriter.Null,
        FullScreen = screen,
    };

    private static TerminalFullScreenSession StreamScreen(out List<string> written)
    {
        List<string> output = [];
        written = output;
        return new TerminalFullScreenSession(
            static (_, _) => Task.CompletedTask,
            text =>
            {
                lock (output)
                {
                    output.Add(text);
                }

                return Task.CompletedTask;
            });
    }

    private sealed class FakeFiles : IProgramFiles
    {
        public byte[] Content { get; } = [0x4D, 0x5A, 0x90, 0x00, 0x03];

        public long? Length { get; init; }

        public int Reads { get; private set; }

        public Task<byte[]> ReadHeadAsync(string path, int count, CancellationToken cancellationToken)
        {
            Reads++;
            byte[] head = new byte[count];
            Content.CopyTo(head, 0);
            return Task.FromResult(head);
        }

        public Task<long> GetLengthAsync(string path, CancellationToken cancellationToken) =>
            Task.FromResult(Length ?? Content.Length);

        public Task<byte[]> ReadAllAsync(string path, CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult(Content);
        }
    }

    private sealed class FakeX86(ProgramDetection detection) : Ix86
    {
        public TaskCompletionSource<FakeConsole> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public X86Exception? RunError { get; init; }

        public IReadOnlyList<VmSummary> Vms { get; init; } = [];

        public int Detections { get; private set; }

        public int Runs { get; private set; }

        public int LastHeaderLength { get; private set; }

        public string? LastFileName { get; private set; }

        public ProgramRunOptions? LastOptions { get; private set; }

        public Guid LastConsoleVm { get; private set; }

        public VmConsoleOptions? LastConsoleOptions { get; private set; }

        public string Version => "0.1.0";

        public event EventHandler<VmStateChangedEventArgs>? VmStateChanged
        {
            add { }
            remove { }
        }

        public ValueTask<IReadOnlyList<VmSummary>> GetVmsAsync(CancellationToken cancellationToken) => ValueTask.FromResult(Vms);

        public ValueTask StartVmAsync(Guid vmId, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask StopVmAsync(Guid vmId, bool force, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask<IVmConsole> OpenConsoleAsync(Guid vmId, VmConsoleOptions options, CancellationToken cancellationToken)
        {
            LastConsoleVm = vmId;
            LastConsoleOptions = options;
            FakeConsole console = new();
            Started.TrySetResult(console);
            return ValueTask.FromResult<IVmConsole>(console);
        }

        public ValueTask<ProgramDetection> DetectProgramAsync(ReadOnlyMemory<byte> header, string? fileName, CancellationToken cancellationToken)
        {
            Detections++;
            LastHeaderLength = header.Length;
            LastFileName = fileName;
            return ValueTask.FromResult(detection);
        }

        public ValueTask<IVmConsole> RunProgramAsync(ProgramRunOptions options, CancellationToken cancellationToken)
        {
            Runs++;
            LastOptions = options;
            if (RunError is { } error)
            {
                throw error;
            }

            FakeConsole console = new();
            Started.TrySetResult(console);
            return ValueTask.FromResult<IVmConsole>(console);
        }
    }

    private sealed class FakeConsole : IVmConsole
    {
        private readonly TaskCompletionSource<int> _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Channel<ReadOnlyMemory<byte>> Output { get; } = Channel.CreateUnbounded<ReadOnlyMemory<byte>>();

        public Channel<ReadOnlyMemory<byte>> Input { get; } = Channel.CreateUnbounded<ReadOnlyMemory<byte>>();

        public TaskCompletionSource Interrupted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<(int Columns, int Rows)> Resized { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Disposed { get; private set; }

        public Guid VmId { get; } = Guid.NewGuid();

        public bool IsSerial => false;

        public Task<int> Exited => _exited.Task;

        public void Exit(int code) => _exited.TrySetResult(code);

        public async IAsyncEnumerable<ReadOnlyMemory<byte>> ReadOutputAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await foreach (ReadOnlyMemory<byte> chunk in Output.Reader.ReadAllAsync(cancellationToken))
            {
                yield return chunk;
            }
        }

        public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
        {
            Input.Writer.TryWrite(data.ToArray());
            return ValueTask.CompletedTask;
        }

        public ValueTask SendInterruptAsync(CancellationToken cancellationToken)
        {
            Interrupted.TrySetResult();
            return ValueTask.CompletedTask;
        }

        public bool HoldResizes { get; set; }

        public TaskCompletionSource ResizeStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<(int Columns, int Rows)> Sizes { get; } = [];

        public int MaxConcurrentResizes { get; private set; }

        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _concurrentResizes;

        public void ReleaseResizes() => _release.TrySetResult();

        public async Task WaitForSizeAsync((int Columns, int Rows) size)
        {
            while (true)
            {
                lock (Sizes)
                {
                    if (Sizes.Count > 0 && Sizes[^1] == size)
                    {
                        return;
                    }
                }

                await Task.Delay(10);
            }
        }

        public async ValueTask ResizeAsync(int columns, int rows, CancellationToken cancellationToken)
        {
            int running = Interlocked.Increment(ref _concurrentResizes);
            MaxConcurrentResizes = Math.Max(MaxConcurrentResizes, running);
            ResizeStarted.TrySetResult();
            if (HoldResizes)
            {
                await _release.Task;
            }

            lock (Sizes)
            {
                Sizes.Add((columns, rows));
            }

            Interlocked.Decrement(ref _concurrentResizes);
            Resized.TrySetResult((columns, rows));
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            _exited.TrySetException(new X86Exception(X86ErrorCodes.ConsoleClosed, "closed"));
            return ValueTask.CompletedTask;
        }
    }
}
