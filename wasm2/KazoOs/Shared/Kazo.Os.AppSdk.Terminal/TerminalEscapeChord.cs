using Kazo.Os.AppSdk;

namespace Kazo.Os.AppSdk.Terminal;

/// <summary>
/// The Escape chord of ADR 0252 §3: Escape, then within <see cref="Delay"/> a letter gives
/// Alt+letter, and <c>1</c> to <c>9</c>, <c>0</c>, <c>-</c>, <c>=</c> give F1 to F12. Escape then
/// Escape gives one Escape; Escape then nothing gives one Escape. Kazo keeps Alt+Tab, Alt+F4, Alt+Q
/// and some F-keys for itself (<c>WindowKeyBindings</c>): a program gets them this way.
/// </summary>
/// <remarks>
/// The terminal owns the timer: it calls <see cref="Begin"/> on a lone Escape, <see cref="Resolve"/>
/// with the next key, or <see cref="Expire"/> when <see cref="Delay"/> passed. Two forms are kept:
/// decoded keys for frames, and the bytes an xterm sends for the stream mode (ADR 0290).
/// </remarks>
internal sealed class TerminalEscapeChord
{
    /// <summary>How long the terminal waits for the second key (ADR 0252 §3).</summary>
    public static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(500);

    private const string Escape = "\u001b";

    /// <summary>The keys that give F1 to F12, in order.</summary>
    private const string FunctionKeyDigits = "1234567890-=";

    /// <summary>What an xterm sends for F1 to F12, in order.</summary>
    private static readonly string[] FunctionKeySequences =
    [
        Escape + "OP", Escape + "OQ", Escape + "OR", Escape + "OS",
        Escape + "[15~", Escape + "[17~", Escape + "[18~", Escape + "[19~",
        Escape + "[20~", Escape + "[21~", Escape + "[23~", Escape + "[24~",
    ];

    private static readonly TerminalKey[] FunctionKeys =
    [
        TerminalKey.F1, TerminalKey.F2, TerminalKey.F3, TerminalKey.F4,
        TerminalKey.F5, TerminalKey.F6, TerminalKey.F7, TerminalKey.F8,
        TerminalKey.F9, TerminalKey.F10, TerminalKey.F11, TerminalKey.F12,
    ];

    /// <summary>Gets whether an Escape waits for its second key.</summary>
    public bool IsPending { get; private set; }

    /// <summary>Starts waiting after a lone Escape.</summary>
    public void Begin() => IsPending = true;

    /// <summary>Stops waiting: nothing is sent (the session ended).</summary>
    public void Cancel() => IsPending = false;

    /// <summary>The wait ended with no second key: one Escape.</summary>
    public TerminalKeyEvent Expire()
    {
        IsPending = false;
        return new TerminalKeyEvent(TerminalKey.Escape);
    }

    /// <summary>The wait ended with no second key, in the stream form: one Escape byte.</summary>
    public string ExpireInput()
    {
        IsPending = false;
        return Escape;
    }

    /// <summary>Gets whether <paramref name="key"/> is a lone Escape that starts a chord.</summary>
    public static bool IsChordStart(TerminalKeyEvent key) =>
        key is { Key: TerminalKey.Escape, Control: false, Alt: false, Shift: false };

    /// <summary>Gets whether <paramref name="data"/>, what an xterm sent, is a lone Escape.</summary>
    public static bool IsChordStart(string data) => data == Escape;

    /// <summary>Resolves the chord with the next decoded key; the keys to deliver, in order.</summary>
    public IReadOnlyList<TerminalKeyEvent> Resolve(TerminalKeyEvent next)
    {
        ArgumentNullException.ThrowIfNull(next);
        IsPending = false;
        if (next is { Key: TerminalKey.Escape, Control: false, Alt: false })
        {
            return [next];
        }

        if (next is { Key: TerminalKey.Character, Control: false, Alt: false, Text: { Length: 1 } text })
        {
            int function = FunctionKeyDigits.IndexOf(text[0], StringComparison.Ordinal);
            if (function >= 0)
            {
                return [new TerminalKeyEvent(FunctionKeys[function])];
            }

            if (char.IsAsciiLetter(text[0]))
            {
                return [next with { Alt = true }];
            }
        }

        // Anything else: the Escape was only an Escape.
        return [new TerminalKeyEvent(TerminalKey.Escape), next];
    }

    /// <summary>
    /// Resolves the chord with the next bytes an xterm sent; the bytes to deliver, in order, each
    /// as one write (a control key after Escape stays a write of its own, so Ctrl+C is still seen
    /// alone and sent as an interrupt).
    /// </summary>
    public IReadOnlyList<string> ResolveInput(string next)
    {
        ArgumentNullException.ThrowIfNull(next);
        IsPending = false;
        if (next == Escape)
        {
            return [Escape];
        }

        if (next.Length == 1)
        {
            int function = FunctionKeyDigits.IndexOf(next[0], StringComparison.Ordinal);
            if (function >= 0)
            {
                return [FunctionKeySequences[function]];
            }
        }

        if (next.Length > 0 && next[0] < ' ')
        {
            // Escape, then Ctrl+C, Enter or another key sequence: two keys, not Alt+key.
            return [Escape, next];
        }

        // A letter after Escape is Alt+letter on a terminal already (the Meta prefix).
        return [Escape + next];
    }
}
