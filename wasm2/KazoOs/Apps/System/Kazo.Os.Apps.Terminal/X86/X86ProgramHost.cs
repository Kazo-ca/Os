using Kazo.Os.AppSdk;
using Kazo.Os.AppSdk.Features;
using Kazo.Os.AppSdk.IO;
using Kazo.Os.AppSdk.Shell;
using Kazo.Os.AppSdk.Terminal;
using OsX86.Interface;

namespace Kazo.Os.Apps.Terminal.X86;

/// <summary>
/// The Terminal runs some programs typed in it itself, through Os-x86 (ADR 0252 §1, ADR 0290,
/// answer 334 A): a program that <see cref="Ix86.RunProgramAsync"/> accepts (a Windows console
/// program today) runs in the tab, on a stream of the tab's screen. Everything else goes back to
/// the shell's route (ADR 0251): a windowed program to BoxedWine, a contradiction to the detector
/// of Os-x86, an unknown file to the shell.
/// </summary>
/// <remarks>
/// <para>
/// Without Os-x86 (absent, disabled, or not allowed), every program goes back to the route: the
/// Terminal works as before. Os-x86 is resolved at each program, never kept (ADR 0262).
/// </para>
/// <para>
/// The program stops with Ctrl+C (sent to it, decision 216 A), with Ctrl+Pause, or when the tab or
/// the window closes (ADR 0290, 337): the console closes and Os-x86 ends the program.
/// </para>
/// </remarks>
public sealed class X86ProgramHost : IKazoShellProgramHost
{
    /// <summary>Os-x86 needs 4 KiB to tell a console program from a windowed one.</summary>
    internal const int DetectionBytes = 4096;

    /// <summary>How long the last output of an ended program may take to arrive.</summary>
    private static readonly TimeSpan LastOutputDelay = TimeSpan.FromSeconds(1);

    private readonly Func<CancellationToken, ValueTask<Ix86?>> _resolve;
    private readonly IProgramFiles _files;

    /// <summary>Creates the host the Terminal gives its shells: Os-x86 through the Feature registry.</summary>
    public X86ProgramHost()
        : this(static cancellationToken => KazoFeatures.GetServiceAsync<Ix86>(cancellationToken), new KazoProgramFiles())
    {
    }

    /// <summary>Creates a host with its own way to reach Os-x86 and the files (tests).</summary>
    internal X86ProgramHost(Func<CancellationToken, ValueTask<Ix86?>> resolve, IProgramFiles files)
    {
        _resolve = resolve ?? throw new ArgumentNullException(nameof(resolve));
        _files = files ?? throw new ArgumentNullException(nameof(files));
    }

    /// <inheritdoc />
    public async ValueTask<int?> TryRunAsync(KazoShellProgram program, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(program);
        // A redirected output or a script: no screen to show the console on, the route decides.
        if (program.FullScreen is not { } screen)
        {
            return null;
        }

        if (await _resolve(cancellationToken).ConfigureAwait(false) is not { } x86)
        {
            return null;
        }

        string fileName = KazoPath.GetFileName(program.Path) ?? program.Path;
        byte[] head = await _files.ReadHeadAsync(program.Path, DetectionBytes, cancellationToken).ConfigureAwait(false);
        ProgramDetection detection = await x86.DetectProgramAsync(head, fileName, cancellationToken).ConfigureAwait(false);
        if (!RunsInTerminal(detection))
        {
            return null;
        }

        long length = await _files.GetLengthAsync(program.Path, cancellationToken).ConfigureAwait(false);
        if (length > ProgramRunOptions.MaxContentBytes)
        {
            return null;
        }

        try
        {
            // Before anything starts: a screen that cannot take a stream leaves the program to the route.
            screen.Options = new TerminalSessionOptions { Stream = true, EscapeChord = true };
        }
        catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException or ObjectDisposedException)
        {
            return null;
        }

        byte[] content = await _files.ReadAllAsync(program.Path, cancellationToken).ConfigureAwait(false);
        IVmConsole console;
        try
        {
            console = await x86.RunProgramAsync(
                new ProgramRunOptions
                {
                    FileName = fileName,
                    Content = content,
                    Arguments = program.Arguments,
                    Columns = X86ConsoleStream.ClampCells(screen.Viewport.Columns),
                    Rows = X86ConsoleStream.ClampCells(screen.Viewport.Rows),
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (X86Exception exception) when (exception.Code == X86ErrorCodes.ProgramNotSupported)
        {
            // Not yet a console program of Os-x86 (DOS, Linux, 64 bits): the route goes on, to the
            // x86 command or BoxedWine. Nothing ran yet.
            return null;
        }

        await using X86ConsoleStream stream = new(console);
        return await RunOnScreenAsync(stream, screen, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Whether the Terminal tries the program itself: a program Os-x86 knows, neither a library, nor a
    /// windowed program, nor an installer, nor a file whose extension contradicts its header.
    /// </summary>
    internal static bool RunsInTerminal(ProgramDetection detection) =>
        detection.Source != ProgramDetectionSource.Conflict
        && detection.Kind is not (ProgramKind.Unknown or ProgramKind.WindowsInstaller)
        && !detection.IsLibrary
        && detection.Subsystem is not (ProgramSubsystem.Windowed or ProgramSubsystem.Other);

    /// <summary>
    /// Shows a console on the tab's screen, whose options already ask for a stream (ADR 0290,
    /// answer 330 A), until its program ends; returns the program's exit code.
    /// </summary>
    internal static async Task<int> RunOnScreenAsync(
        ITerminalConsoleStream stream, IFullScreenTerminalSession screen, CancellationToken cancellationToken)
    {
        await screen.EnterAlternateScreenAsync(cancellationToken).ConfigureAwait(false);
        using CancellationTokenSource pumps = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        LatestResize resizes = new(stream, screen, pumps.Token);
        void OnResized(object? sender, EventArgs args) => resizes.Request();
        screen.ViewportChanged += OnResized;
        try
        {
            Task output = PumpOutputAsync(stream, screen, pumps.Token);
            _ = PumpInputAsync(stream, screen, pumps.Token);
            int exitCode = await stream.Completion.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                // The console's last bytes may still be on their way.
                await output.WaitAsync(LastOutputDelay, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Shown as far as it arrived.
            }

            return exitCode;
        }
        finally
        {
            screen.ViewportChanged -= OnResized;
            await pumps.CancelAsync().ConfigureAwait(false);
            await screen.LeaveAlternateScreenAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    private static async Task PumpOutputAsync(ITerminalConsoleStream stream, IFullScreenTerminalSession screen, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (string text in stream.ReadOutputAsync(cancellationToken).ConfigureAwait(false))
            {
                await screen.WriteAsync(text, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The program ended, the screen was left, or the VM stopped under the console: nothing
            // more to show. The program's end (and its error) comes through Completion.
        }
    }

    private static async Task PumpInputAsync(ITerminalConsoleStream stream, IFullScreenTerminalSession screen, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                string data = await screen.ReadInputAsync(cancellationToken).ConfigureAwait(false);
                await stream.WriteInputAsync(data, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The program ended, the screen was left or the console closed: keys typed after that
            // are lost with the program, as on a pseudo-terminal that was hung up.
        }
    }

    /// <summary>
    /// Tells the console the screen's size, one call at a time and always the latest size: while a
    /// window is dragged, sizes must not reach the guest out of order.
    /// </summary>
    private sealed class LatestResize(ITerminalConsoleStream stream, IFullScreenTerminalSession screen, CancellationToken cancellationToken)
    {
        private const int Idle = 0;
        private const int Running = 1;
        private const int RunningAndAsked = 2;
        private int _state;

        /// <summary>Asks for the current size to be sent; starts the loop when none runs.</summary>
        public void Request()
        {
            if (Interlocked.Exchange(ref _state, RunningAndAsked) == Idle)
            {
                _ = RunAsync();
            }
        }

        private async Task RunAsync()
        {
            do
            {
                Volatile.Write(ref _state, Running);
                try
                {
                    await stream.ResizeAsync(screen.Viewport, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    // The console closed meanwhile: no size to give any more.
                    Volatile.Write(ref _state, Idle);
                    return;
                }
            }
            while (Interlocked.CompareExchange(ref _state, Idle, Running) != Running);
        }
    }
}

/// <summary>The files a program host reads (an interface for tests).</summary>
internal interface IProgramFiles
{
    /// <summary>Reads the first <paramref name="count"/> bytes at most.</summary>
    Task<byte[]> ReadHeadAsync(string path, int count, CancellationToken cancellationToken);

    /// <summary>Gets the size of the file.</summary>
    Task<long> GetLengthAsync(string path, CancellationToken cancellationToken);

    /// <summary>Reads the whole file.</summary>
    Task<byte[]> ReadAllAsync(string path, CancellationToken cancellationToken);
}

/// <summary>The files of the user, read as the Terminal (ambient app context).</summary>
internal sealed class KazoProgramFiles : IProgramFiles
{
    /// <inheritdoc />
    public async Task<byte[]> ReadHeadAsync(string path, int count, CancellationToken cancellationToken)
    {
        await using KazoFileStream file = await KazoFile.OpenReadAsync(path, cancellationToken).ConfigureAwait(false);
        byte[] buffer = new byte[count];
        int read = 0;
        while (read < count)
        {
            int got = await file.ReadAsync(buffer.AsMemory(read), cancellationToken).ConfigureAwait(false);
            if (got == 0)
            {
                break;
            }

            read += got;
        }

        return buffer[..read];
    }

    /// <inheritdoc />
    public async Task<long> GetLengthAsync(string path, CancellationToken cancellationToken) =>
        (await KazoFileInfo.GetAsync(path, cancellationToken).ConfigureAwait(false)).Length;

    /// <inheritdoc />
    public Task<byte[]> ReadAllAsync(string path, CancellationToken cancellationToken) =>
        KazoFile.ReadAllBytesAsync(path, cancellationToken);
}
