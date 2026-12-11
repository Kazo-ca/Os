namespace Kazo.Os.AppSdk;

/// <summary>Identifies renderer-independent keys delivered to a full-screen terminal command.</summary>
public enum TerminalKey
{
    /// <summary>A printable character; the text is in <see cref="TerminalKeyEvent.Text"/>.</summary>
    Character,
    /// <summary>The Enter (Return) key.</summary>
    Enter,
    /// <summary>Backspace: deletes the character before the cursor.</summary>
    Backspace,
    /// <summary>Delete: deletes the character under the cursor.</summary>
    Delete,
    /// <summary>The left arrow key.</summary>
    ArrowLeft,
    /// <summary>The right arrow key.</summary>
    ArrowRight,
    /// <summary>The up arrow key.</summary>
    ArrowUp,
    /// <summary>The down arrow key.</summary>
    ArrowDown,
    /// <summary>The Home key.</summary>
    Home,
    /// <summary>The End key.</summary>
    End,
    /// <summary>The Page Up key.</summary>
    PageUp,
    /// <summary>The Page Down key.</summary>
    PageDown,
    /// <summary>Not a key: the terminal viewport changed size and the command should redraw, like <c>SIGWINCH</c>.</summary>
    Resize,
    /// <summary>The Escape key.</summary>
    Escape,
    /// <summary>F1 (ADR 0252 §3). Kazo keeps some F-keys for itself; a program gets them by the Escape chord.</summary>
    F1,
    /// <summary>F2.</summary>
    F2,
    /// <summary>F3.</summary>
    F3,
    /// <summary>F4.</summary>
    F4,
    /// <summary>F5.</summary>
    F5,
    /// <summary>F6.</summary>
    F6,
    /// <summary>F7.</summary>
    F7,
    /// <summary>F8.</summary>
    F8,
    /// <summary>F9.</summary>
    F9,
    /// <summary>F10.</summary>
    F10,
    /// <summary>F11.</summary>
    F11,
    /// <summary>F12.</summary>
    F12,
    /// <summary>The Insert key.</summary>
    Insert,
    /// <summary>
    /// The Tab key, with text <c>"\t"</c>. Delivered only to a session whose
    /// <see cref="IFullScreenTerminalSession.Options"/> were set (ADR 0290, answer 336 A); the others
    /// still get <see cref="Character"/> with <c>"\t"</c>, the form that is deprecated.
    /// </summary>
    Tab,
    /// <summary>
    /// Pause/Break. Ctrl+Pause stops the running command (code 130, ADR 0252 §4); the terminal
    /// keeps it and never delivers it to a program.
    /// </summary>
    Break
}

/// <summary>Describes one keyboard event without depending on a browser renderer.</summary>
public sealed record TerminalKeyEvent(
    TerminalKey Key,
    string? Text = null,
    bool Control = false,
    bool Alt = false,
    bool Shift = false);

/// <summary>Describes the current character-cell viewport.</summary>
public readonly record struct TerminalViewport(int Columns, int Rows)
{
    /// <summary>Creates a validated terminal viewport.</summary>
    public static TerminalViewport Create(int columns, int rows)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1);
        return new TerminalViewport(columns, rows);
    }
}

/// <summary>Describes a cursor location within a rendered frame.</summary>
public readonly record struct TerminalCursor(int Column, int Row, bool Visible = true);

/// <summary>
/// Contains one immutable screen frame produced by a terminal command: rows of text (colours as SGR
/// sequences in the row), or a grid of cells with their own attributes (<see cref="FromCells"/>,
/// ADR 0252 §2).
/// </summary>
public sealed record TerminalScreenFrame(
    IReadOnlyList<string> Lines,
    TerminalCursor Cursor,
    string? AccessibleLabel = null)
{
    /// <summary>The cells of a frame made of cells; never handed out, so the frame stays immutable.</summary>
    private TerminalCell[,]? CellGrid { get; init; }

    /// <summary>Gets whether the frame was made of cells (<see cref="FromCells"/>): it has a fixed size.</summary>
    public bool HasCells => CellGrid is not null;

    /// <summary>Gets the number of cell rows, or 0 for a frame of text rows.</summary>
    public int CellRows => CellGrid?.GetLength(0) ?? 0;

    /// <summary>Gets the number of cell columns, or 0 for a frame of text rows.</summary>
    public int CellColumns => CellGrid?.GetLength(1) ?? 0;

    /// <summary>Gets one cell of a frame made of cells.</summary>
    /// <param name="row">The row, from 0.</param>
    /// <param name="column">The column, from 0.</param>
    /// <exception cref="InvalidOperationException">The frame is made of text rows.</exception>
    /// <exception cref="IndexOutOfRangeException">The cell is outside the frame.</exception>
    public TerminalCell GetCell(int row, int column) =>
        CellGrid is null
            ? throw new InvalidOperationException("This frame is made of text rows, not cells.")
            : CellGrid[row, column];

    /// <summary>
    /// Creates a frame from a grid of cells (ADR 0252 §2): a fixed-size screen such as the 80×25 text
    /// mode of a PC. The grid is copied. <see cref="Lines"/> holds the same rows as text with SGR
    /// colours, for a renderer that only reads text.
    /// </summary>
    /// <remarks>
    /// A copy made with <c>with</c> keeps the cells: change a frame made of cells by calling
    /// <see cref="FromCells"/> again, not by replacing its <see cref="Lines"/>.
    /// </remarks>
    /// <param name="cells">The cells, indexed <c>[row, column]</c>; at least one of each.</param>
    /// <param name="cursor">The cursor, in the grid's coordinates.</param>
    /// <param name="accessibleLabel">A label for screen readers.</param>
    public static TerminalScreenFrame FromCells(TerminalCell[,] cells, TerminalCursor cursor, string? accessibleLabel = null)
    {
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentOutOfRangeException.ThrowIfLessThan(cells.GetLength(0), 1, nameof(cells));
        ArgumentOutOfRangeException.ThrowIfLessThan(cells.GetLength(1), 1, nameof(cells));
        TerminalCell[,] copy = (TerminalCell[,])cells.Clone();
        string[] lines = new string[copy.GetLength(0)];
        for (int row = 0; row < lines.Length; row++)
        {
            lines[row] = TerminalCellText.ToSgrRow(copy, row);
        }

        return new TerminalScreenFrame(lines, cursor, accessibleLabel) { CellGrid = copy };
    }
}

/// <summary>
/// Optional alternate-screen boundary supplied by a terminal renderer. Commands remain
/// compatible with ordinary streams when this service is absent.
/// </summary>
public interface IFullScreenTerminalSession
{
    /// <summary>Gets the latest renderer viewport.</summary>
    TerminalViewport Viewport { get; }

    /// <summary>
    /// Gets or sets how the session works (ADR 0252 §5): the Escape chord, the minimum size, the
    /// stream mode. Set them before <see cref="EnterAlternateScreenAsync"/>; a session that never sets
    /// them works as before.
    /// </summary>
    /// <exception cref="InvalidOperationException">Set while a command owns the screen.</exception>
    /// <exception cref="NotSupportedException">Set on a renderer older than ADR 0252.</exception>
    TerminalSessionOptions Options
    {
        get => TerminalSessionOptions.Default;
        set => throw new NotSupportedException("This terminal does not support session options.");
    }

    /// <summary>
    /// Raised when <see cref="Viewport"/> changes. In the default mode a <see cref="TerminalKey.Resize"/>
    /// key also arrives; in the stream mode this event is the only signal.
    /// </summary>
    event EventHandler? ViewportChanged
    {
        add { }
        remove { }
    }

    /// <summary>
    /// Writes text to the terminal as it is, control sequences included, as a program writes to a
    /// pseudo-terminal (<see cref="TerminalSessionOptions.Stream"/> only, ADR 0290).
    /// </summary>
    /// <exception cref="InvalidOperationException">Not in the stream mode, or no command owns the screen.</exception>
    ValueTask WriteAsync(string text, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This terminal does not support the stream mode.");

    /// <summary>
    /// Waits for what the keyboard sends, as the bytes a terminal sends to a pseudo-terminal (xterm
    /// sequences; Ctrl+C is the byte 3), <see cref="TerminalSessionOptions.Stream"/> only.
    /// </summary>
    /// <exception cref="InvalidOperationException">Not in the stream mode, or no command owns the screen.</exception>
    ValueTask<string> ReadInputAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This terminal does not support the stream mode.");

    /// <summary>Enters the alternate screen and transfers key ownership to the command.</summary>
    ValueTask EnterAlternateScreenAsync(CancellationToken cancellationToken = default);

    /// <summary>Atomically replaces the visible character-cell frame.</summary>
    ValueTask RenderAsync(TerminalScreenFrame frame, CancellationToken cancellationToken = default);

    /// <summary>Waits for the next key or resize event.</summary>
    ValueTask<TerminalKeyEvent> ReadKeyAsync(CancellationToken cancellationToken = default);

    /// <summary>Restores the ordinary scrollback screen and input ownership.</summary>
    ValueTask LeaveAlternateScreenAsync(CancellationToken cancellationToken = default);
}
