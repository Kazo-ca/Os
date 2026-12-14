using Kazo.Os.AppSdk;

namespace Kazo.Os.AppSdk.Terminal;

/// <summary>
/// Turns a <see cref="TerminalKeyEvent"/> back into the bytes an xterm sends for it: the reverse of
/// <see cref="TerminalInputDecoder"/>. A key of Kazo's virtual keyboard reaches a program on a stream
/// (ADR 0290, answer 330 A) as the same bytes the physical keyboard would send.
/// </summary>
internal static class TerminalKeyEncoder
{
    private const string Escape = "\u001b";

    /// <summary>Encodes one key; an empty string when it has no bytes (<see cref="TerminalKey.Resize"/>, <see cref="TerminalKey.Break"/>).</summary>
    public static string Encode(TerminalKeyEvent key)
    {
        ArgumentNullException.ThrowIfNull(key);
        string bytes = key.Key switch
        {
            TerminalKey.Character => EncodeCharacter(key),
            TerminalKey.Enter => "\r",
            TerminalKey.Backspace => "\u007f",
            TerminalKey.Tab => key.Shift ? Escape + "[Z" : "\t",
            TerminalKey.Escape => Escape,
            TerminalKey.ArrowUp => Escape + "[A",
            TerminalKey.ArrowDown => Escape + "[B",
            TerminalKey.ArrowRight => Escape + "[C",
            TerminalKey.ArrowLeft => Escape + "[D",
            TerminalKey.Home => Escape + "[H",
            TerminalKey.End => Escape + "[F",
            TerminalKey.Insert => Escape + "[2~",
            TerminalKey.Delete => Escape + "[3~",
            TerminalKey.PageUp => Escape + "[5~",
            TerminalKey.PageDown => Escape + "[6~",
            TerminalKey.F1 => Escape + "OP",
            TerminalKey.F2 => Escape + "OQ",
            TerminalKey.F3 => Escape + "OR",
            TerminalKey.F4 => Escape + "OS",
            TerminalKey.F5 => Escape + "[15~",
            TerminalKey.F6 => Escape + "[17~",
            TerminalKey.F7 => Escape + "[18~",
            TerminalKey.F8 => Escape + "[19~",
            TerminalKey.F9 => Escape + "[20~",
            TerminalKey.F10 => Escape + "[21~",
            TerminalKey.F11 => Escape + "[23~",
            TerminalKey.F12 => Escape + "[24~",
            _ => string.Empty,
        };

        // Alt is the Meta prefix, as xterm sends it by default.
        return key.Alt && key.Key != TerminalKey.Character && bytes.Length > 0 ? Escape + bytes : bytes;
    }

    private static string EncodeCharacter(TerminalKeyEvent key)
    {
        string text = key.Text ?? string.Empty;
        if (key.Control && text.Length == 1 && char.IsAsciiLetter(text[0]))
        {
            // Ctrl+A is 1, … Ctrl+Z is 26 (Ctrl+C: 3, the interrupt character of the pty).
            text = ((char)(char.ToLowerInvariant(text[0]) - 'a' + 1)).ToString();
        }

        return key.Alt ? Escape + text : text;
    }
}
