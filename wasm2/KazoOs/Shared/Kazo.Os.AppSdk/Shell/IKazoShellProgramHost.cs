namespace Kazo.Os.AppSdk.Shell;

/// <summary>
/// Lets the app that starts a shell run the programs typed in it itself (ADR 0251 §2, ADR 0289 §3),
/// before the OS looks for another app: a terminal shows a console program in its own tab. Set it in
/// <see cref="KazoShellOptions.ProgramHost"/>.
/// </summary>
/// <remarks>
/// The shell asks it first for every file run by its path, except shell scripts (a file that starts
/// with <c>#!</c>, <c>.sh</c>, <c>.bash</c> or <c>.hsh</c>). It is called in the context of the app
/// that started the shell. It is not available to an app that runs in a worker.
/// </remarks>
public interface IKazoShellProgramHost
{
    /// <summary>Runs the program, or leaves it to the OS.</summary>
    /// <param name="program">The program typed in the shell.</param>
    /// <param name="cancellationToken">Cancelled by Ctrl+C.</param>
    /// <returns>The exit code of the program, or <see langword="null"/> when the OS must look for another app.</returns>
    ValueTask<int?> TryRunAsync(KazoShellProgram program, CancellationToken cancellationToken);
}

/// <summary>A program typed in a shell, offered to its <see cref="IKazoShellProgramHost"/>.</summary>
public sealed record KazoShellProgram
{
    /// <summary>Gets the absolute path of the file.</summary>
    public required string Path { get; init; }

    /// <summary>Gets the first bytes of the file, 64 at most.</summary>
    public required ReadOnlyMemory<byte> Header { get; init; }

    /// <summary>Gets the arguments typed after the path.</summary>
    public required IReadOnlyList<string> Arguments { get; init; }

    /// <summary>Gets what the program reads.</summary>
    public required TextReader StandardInput { get; init; }

    /// <summary>Gets where the program writes. The shell closes it.</summary>
    public required TextWriter StandardOutput { get; init; }

    /// <summary>Gets where the program writes its errors. The shell closes it.</summary>
    public required TextWriter StandardError { get; init; }

    /// <summary>
    /// Gets the alternate screen the program may use, or <see langword="null"/> when there is none (a
    /// redirected output, a script).
    /// </summary>
    public IFullScreenTerminalSession? FullScreen { get; init; }
}
