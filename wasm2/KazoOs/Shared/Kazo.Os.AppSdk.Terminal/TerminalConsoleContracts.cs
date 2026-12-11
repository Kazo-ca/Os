namespace Kazo.Os.AppSdk.Terminal;

/// <summary>
/// A kind of tab, other than a shell, that the "+" button of <see cref="TerminalTabs"/> offers
/// (ADR 0252 §1, ADR 0290, answer 335 A): a console the host app opens itself, such as a shell in
/// an x86 virtual machine.
/// </summary>
/// <param name="Id">The host app's identifier of the choice.</param>
/// <param name="Title">The name shown in the menu and on the tab.</param>
/// <param name="Description">A second line in the menu, or <see langword="null"/>.</param>
public sealed record TerminalTabChoice(string Id, string Title, string? Description = null);

/// <summary>
/// Gives <see cref="TerminalTabs"/> the consoles its host app can open besides a shell (ADR 0290,
/// answer 335 A). The calls run in the host app's context.
/// </summary>
public interface ITerminalTabProvider
{
    /// <summary>Lists the choices shown under "Shell" when the "+" menu opens; empty when there is none now.</summary>
    /// <param name="cancellationToken">Cancelled when the menu closes.</param>
    ValueTask<IReadOnlyList<TerminalTabChoice>> GetChoicesAsync(CancellationToken cancellationToken);

    /// <summary>Opens the console of <paramref name="choice"/>, sized to <paramref name="viewport"/>.</summary>
    /// <param name="choice">One of the choices <see cref="GetChoicesAsync"/> gave.</param>
    /// <param name="viewport">The size of the tab's screen.</param>
    /// <param name="cancellationToken">Cancelled when the tab closes before the console opens.</param>
    /// <returns>The console; the tab disposes it when it closes.</returns>
    ValueTask<ITerminalConsoleStream> OpenAsync(TerminalTabChoice choice, TerminalViewport viewport, CancellationToken cancellationToken);
}

/// <summary>
/// A console that speaks as a pseudo-terminal does (ADR 0290, answer 330 A): text with control
/// sequences one way, the keyboard's bytes the other, a size, and an end. Disposing it ends what
/// runs in it.
/// </summary>
public interface ITerminalConsoleStream : IAsyncDisposable
{
    /// <summary>Gets what the console writes, as it arrives, until it ends.</summary>
    /// <param name="cancellationToken">Stops reading.</param>
    IAsyncEnumerable<string> ReadOutputAsync(CancellationToken cancellationToken);

    /// <summary>Sends what the keyboard sent (Ctrl+C is the byte 3).</summary>
    /// <param name="data">The bytes, as text.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    ValueTask WriteInputAsync(string data, CancellationToken cancellationToken);

    /// <summary>Tells the console the new size of its screen.</summary>
    /// <param name="viewport">The new size.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    ValueTask ResizeAsync(TerminalViewport viewport, CancellationToken cancellationToken);

    /// <summary>Gets a task that completes with the exit code when the console ends.</summary>
    Task<int> Completion { get; }
}
