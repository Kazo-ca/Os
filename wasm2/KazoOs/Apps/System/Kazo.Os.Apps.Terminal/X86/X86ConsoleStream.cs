using System.Runtime.CompilerServices;
using System.Text;
using Kazo.Os.AppSdk;
using Kazo.Os.AppSdk.Terminal;
using OsX86.Interface;

namespace Kazo.Os.Apps.Terminal.X86;

/// <summary>
/// A console of Os-x86 (<see cref="IVmConsole"/>, decision 213 A: a pseudo-terminal of the guest) as
/// the Terminal shows it: UTF-8 text one way, the keyboard's bytes the other (ADR 0290, answer 330 A).
/// </summary>
internal sealed class X86ConsoleStream(IVmConsole console) : ITerminalConsoleStream
{
    /// <summary>What an xterm sends for Ctrl+C.</summary>
    private const string Interrupt = "\u0003";

    /// <summary>The largest size Os-x86 accepts for a console (<see cref="VmConsoleOptions"/>).</summary>
    internal const int MaximumCells = 1000;

    /// <inheritdoc />
    public Task<int> Completion => console.Exited;

    /// <inheritdoc />
    public async IAsyncEnumerable<string> ReadOutputAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // A character cut between two chunks is kept until its last byte arrives.
        Decoder decoder = Encoding.UTF8.GetDecoder();
        await foreach (ReadOnlyMemory<byte> chunk in console.ReadOutputAsync(cancellationToken).ConfigureAwait(false))
        {
            if (chunk.IsEmpty)
            {
                continue;
            }

            char[] characters = new char[decoder.GetCharCount(chunk.Span, flush: false)];
            int count = decoder.GetChars(chunk.Span, characters, flush: false);
            if (count > 0)
            {
                yield return new string(characters, 0, count);
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>Ctrl+C alone goes through <see cref="IVmConsole.SendInterruptAsync"/> (decision 216 A).</remarks>
    public ValueTask WriteInputAsync(string data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length == 0)
        {
            return ValueTask.CompletedTask;
        }

        return data == Interrupt
            ? console.SendInterruptAsync(cancellationToken)
            : console.WriteAsync(Encoding.UTF8.GetBytes(data), cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask ResizeAsync(TerminalViewport viewport, CancellationToken cancellationToken) =>
        console.ResizeAsync(ClampCells(viewport.Columns), ClampCells(viewport.Rows), cancellationToken);

    /// <inheritdoc />
    /// <remarks>Os-x86 ends what the console runs when it closes (decision 208 A).</remarks>
    public ValueTask DisposeAsync() => console.DisposeAsync();

    /// <summary>Keeps a size in the range Os-x86 accepts, 1 to 1000 cells.</summary>
    internal static int ClampCells(int cells) => Math.Clamp(cells, 1, MaximumCells);
}
