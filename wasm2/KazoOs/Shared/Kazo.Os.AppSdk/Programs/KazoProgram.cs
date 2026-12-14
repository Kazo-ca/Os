namespace Kazo.Os.AppSdk.Programs;

/// <summary>The program an app was launched to run (ADR 0251 §1), because its path was typed in a shell.</summary>
/// <param name="Path">The absolute path of the program file.</param>
/// <param name="MediaType">Its MIME type, or <see langword="null"/> when only its extension matched.</param>
/// <param name="Detail">What kind of program it is, as a format detector answered.</param>
/// <param name="Arguments">The arguments typed after the path.</param>
public sealed record ProgramLaunch(string Path, string? MediaType, ProgramDetail Detail, IReadOnlyList<string> Arguments);

/// <summary>
/// The program this app must run, when the shell launched it for one (ADR 0251, ADR 0289 §4). Only
/// an app whose manifest declares the <c>execute</c> action receives one.
/// </summary>
/// <example>
/// <code>
/// if (KazoProgram.Current is { } program &amp;&amp; !CanRun(program))
/// {
///     await KazoProgram.RefuseAsync("This program needs a newer processor.");
///     return 126;
/// }
/// </code>
/// </example>
public static class KazoProgram
{
    /// <summary>Gets the program to run, or <see langword="null"/> for an ordinary launch.</summary>
    /// <exception cref="KazoExecutionContextMissingException">No app context is active.</exception>
    public static ProgramLaunch? Current => KazoExecutionContext.Current.Program.Launch;

    /// <summary>
    /// Refuses the program: the shell tries the next app that can run it, and shows the reason when
    /// none is left. A command then ends (its exit code is ignored). A window app refuses while it
    /// initializes, and the OS closes its window.
    /// </summary>
    /// <param name="reason">The reason, shown to the user and written to the system log.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="InvalidOperationException">
    /// This app was not launched for a program, it has already written to the shell, or it was
    /// launched more than 30 seconds ago.
    /// </exception>
    /// <exception cref="KazoExecutionContextMissingException">No app context is active.</exception>
    public static Task RefuseAsync(string reason, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return KazoExecutionContext.Current.Program.RefuseAsync(reason, cancellationToken).AsTask();
    }
}

/// <summary>The program of one app instance, behind <see cref="KazoProgram"/>. Built by the OS.</summary>
public interface IAppProgramGateway
{
    /// <summary>Gets the program to run, or <see langword="null"/> for an ordinary launch.</summary>
    ProgramLaunch? Launch { get; }

    /// <summary>Refuses the program (<see cref="KazoProgram.RefuseAsync"/>).</summary>
    /// <param name="reason">The reason, shown to the user.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="InvalidOperationException">There is no program, or it is too late to refuse it.</exception>
    ValueTask RefuseAsync(string reason, CancellationToken cancellationToken = default);
}

/// <summary>The gateway of an app that was not launched to run a program.</summary>
internal sealed class NoAppProgramGateway : IAppProgramGateway
{
    /// <summary>The shared instance.</summary>
    public static NoAppProgramGateway Instance { get; } = new();

    /// <inheritdoc />
    public ProgramLaunch? Launch => null;

    /// <inheritdoc />
    public ValueTask RefuseAsync(string reason, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("This app was not launched to run a program (KazoProgram.Current is null).");
}
