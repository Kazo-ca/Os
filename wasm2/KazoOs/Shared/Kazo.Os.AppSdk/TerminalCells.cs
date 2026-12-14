using System.Text;

namespace Kazo.Os.AppSdk;

/// <summary>
/// The 16 colours of a terminal cell (ADR 0252 §2, answer 1 A): the ANSI colours, which are also the
/// 16 attributes of the PC text mode. 256 colours and true colour come with Os-x86 V2.
/// </summary>
public enum TerminalColor
{
    /// <summary>Black (ANSI 0).</summary>
    Black = 0,
    /// <summary>Red (ANSI 1).</summary>
    Red = 1,
    /// <summary>Green (ANSI 2).</summary>
    Green = 2,
    /// <summary>Yellow, the PC's brown (ANSI 3).</summary>
    Yellow = 3,
    /// <summary>Blue (ANSI 4).</summary>
    Blue = 4,
    /// <summary>Magenta (ANSI 5).</summary>
    Magenta = 5,
    /// <summary>Cyan (ANSI 6).</summary>
    Cyan = 6,
    /// <summary>White, the PC's light grey (ANSI 7): the usual text colour.</summary>
    White = 7,
    /// <summary>Bright black, the PC's dark grey (ANSI 8).</summary>
    BrightBlack = 8,
    /// <summary>Bright red (ANSI 9).</summary>
    BrightRed = 9,
    /// <summary>Bright green (ANSI 10).</summary>
    BrightGreen = 10,
    /// <summary>Bright yellow (ANSI 11).</summary>
    BrightYellow = 11,
    /// <summary>Bright blue (ANSI 12).</summary>
    BrightBlue = 12,
    /// <summary>Bright magenta (ANSI 13).</summary>
    BrightMagenta = 13,
    /// <summary>Bright cyan (ANSI 14).</summary>
    BrightCyan = 14,
    /// <summary>Bright white (ANSI 15).</summary>
    BrightWhite = 15,
}

/// <summary>The styles of a terminal cell (ADR 0252 §2).</summary>
[Flags]
public enum TerminalCellStyle
{
    /// <summary>No style.</summary>
    None = 0,
    /// <summary>Bold.</summary>
    Bold = 1,
    /// <summary>Underlined.</summary>
    Underline = 2,
    /// <summary>Foreground and background swapped.</summary>
    Inverse = 4,
    /// <summary>Blinking; the terminal may show it steady.</summary>
    Blink = 8,
}

/// <summary>One character cell of a frame made of cells (<see cref="TerminalScreenFrame.FromCells"/>).</summary>
/// <param name="Glyph">The character shown; a control character is shown as a space.</param>
/// <param name="Foreground">The colour of the character.</param>
/// <param name="Background">The colour behind it.</param>
/// <param name="Style">Its styles.</param>
public readonly record struct TerminalCell(
    char Glyph,
    TerminalColor Foreground = TerminalColor.White,
    TerminalColor Background = TerminalColor.Black,
    TerminalCellStyle Style = TerminalCellStyle.None)
{
    /// <summary>Gets an empty cell: a space, white on black.</summary>
    public static TerminalCell Blank { get; } = new(' ');
}

/// <summary>
/// How a full-screen session works (ADR 0252 §5, ADR 0290). Set through
/// <see cref="IFullScreenTerminalSession.Options"/> before entering the screen. Setting them, even to
/// their defaults, also asks for <see cref="TerminalKey.Tab"/> instead of <c>"\t"</c> (answer 336 A).
/// </summary>
public sealed record TerminalSessionOptions
{
    /// <summary>Gets the options of a session that never set any.</summary>
    public static TerminalSessionOptions Default { get; } = new();

    /// <summary>
    /// Gets whether Escape followed within 500 ms by a letter gives Alt+letter, and by <c>1</c> to
    /// <c>9</c>, <c>0</c>, <c>-</c> or <c>=</c> gives F1 to F12 (ADR 0252 §3): the keys Kazo keeps
    /// for itself reach the program this way. Escape then Escape gives one Escape.
    /// </summary>
    public bool EscapeChord { get; init; }

    /// <summary>
    /// Gets the smallest viewport the command needs (80×25 for a PC screen), or <see langword="null"/>.
    /// The terminal says so while its window is smaller; the command decides what to do.
    /// </summary>
    public TerminalViewport? MinimumViewport { get; init; }

    /// <summary>
    /// Gets whether the session is a stream (ADR 0290, answer 330 A): the command writes text with
    /// <see cref="IFullScreenTerminalSession.WriteAsync"/> and its control sequences are interpreted by
    /// the terminal, and it reads the keyboard with <see cref="IFullScreenTerminalSession.ReadInputAsync"/>,
    /// Ctrl+C included, as a program on a pseudo-terminal. No alternate screen is forced: the program
    /// asks for it itself. Frames and <see cref="IFullScreenTerminalSession.ReadKeyAsync"/> are not
    /// available.
    /// </summary>
    public bool Stream { get; init; }
}

/// <summary>Writes cells as text with SGR sequences, the form a renderer that reads text understands.</summary>
internal static class TerminalCellText
{
    /// <summary>Writes one row of <paramref name="cells"/>; the row ends with an attribute reset when it has any.</summary>
    public static string ToSgrRow(TerminalCell[,] cells, int row)
    {
        StringBuilder text = new(cells.GetLength(1) + 16);
        TerminalCell? current = null;
        for (int column = 0; column < cells.GetLength(1); column++)
        {
            TerminalCell cell = cells[row, column];
            if (current is not { } previous || !SameAttributes(previous, cell))
            {
                AppendAttributes(text, cell);
                current = cell;
            }

            text.Append(char.IsControl(cell.Glyph) || char.IsSurrogate(cell.Glyph) ? ' ' : cell.Glyph);
        }

        return text.Append("\u001b[0m").ToString();
    }

    /// <summary>Appends the SGR sequence that sets every attribute of <paramref name="cell"/> from a reset.</summary>
    public static void AppendAttributes(StringBuilder text, TerminalCell cell)
    {
        text.Append("\u001b[0");
        if ((cell.Style & TerminalCellStyle.Bold) != 0)
        {
            text.Append(";1");
        }

        if ((cell.Style & TerminalCellStyle.Underline) != 0)
        {
            text.Append(";4");
        }

        if ((cell.Style & TerminalCellStyle.Blink) != 0)
        {
            text.Append(";5");
        }

        if ((cell.Style & TerminalCellStyle.Inverse) != 0)
        {
            text.Append(";7");
        }

        text.Append(';').Append(ColorCode(cell.Foreground, foreground: true))
            .Append(';').Append(ColorCode(cell.Background, foreground: false))
            .Append('m');
    }

    private static bool SameAttributes(TerminalCell left, TerminalCell right) =>
        left.Foreground == right.Foreground && left.Background == right.Background && left.Style == right.Style;

    /// <summary>30-37/90-97 for the foreground, 40-47/100-107 for the background.</summary>
    private static int ColorCode(TerminalColor color, bool foreground)
    {
        int index = Math.Clamp((int)color, 0, 15);
        int bright = index >= 8 ? 60 : 0;
        return (foreground ? 30 : 40) + bright + (index & 7);
    }
}
