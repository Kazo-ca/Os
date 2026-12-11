using System.Text;

namespace Kazo.Os.AppSdk.Terminal;

internal static partial class TerminalAnsi
{
    /// <summary>Black behind the frame, whatever the terminal's theme (ADR 0252 §2).</summary>
    private const string BlackBackground = Csi + "0;40m";

    /// <summary>The visible rows of a frame made of cells, as last written.</summary>
    /// <param name="Columns">The viewport width they were drawn for.</param>
    /// <param name="Rows">One entry per viewport row.</param>
    internal sealed record CellFrameRows(int Columns, string[] Rows);

    /// <summary>
    /// Draws a frame made of cells (<see cref="TerminalScreenFrame.FromCells"/>) on the alternate
    /// screen, rewriting only the rows that changed since <paramref name="previous"/> (ADR 0252 §2).
    /// A frame smaller than the viewport is centred on black; a larger one is cut and keeps its top
    /// left corner (ADR 0290, answer 338 A).
    /// </summary>
    /// <param name="frame">A frame made of cells.</param>
    /// <param name="columns">The viewport width.</param>
    /// <param name="rows">The viewport height.</param>
    /// <param name="previous">What the last frame left on screen, or <see langword="null"/> to draw everything.</param>
    /// <param name="drawn">What this frame leaves on screen, for the next call.</param>
    /// <returns>The bytes to write.</returns>
    public static string RenderCellFrame(
        TerminalScreenFrame frame, int columns, int rows, CellFrameRows? previous, out CellFrameRows drawn)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (!frame.HasCells)
        {
            throw new ArgumentException("The frame is made of text rows.", nameof(frame));
        }

        columns = Math.Max(1, columns);
        rows = Math.Max(1, rows);
        int left = Math.Max(0, (columns - frame.CellColumns) / 2);
        int top = Math.Max(0, (rows - frame.CellRows) / 2);
        int visibleColumns = Math.Min(frame.CellColumns, columns);
        int visibleRows = Math.Min(frame.CellRows, rows);
        bool redrawAll = previous is null || previous.Columns != columns || previous.Rows.Length != rows;

        string[] lines = new string[rows];
        StringBuilder output = new();
        output.Append(Csi).Append("?25l");
        for (int row = 0; row < rows; row++)
        {
            int source = row - top;
            lines[row] = source >= 0 && source < visibleRows
                ? FitToColumns(frame.Lines[source], visibleColumns).Line
                : string.Empty;
            if (!redrawAll && lines[row] == previous!.Rows[row])
            {
                continue;
            }

            // Erase the whole row on black first: the frame's margins stay black.
            output.Append(Csi).Append(row + 1).Append(";1H").Append(BlackBackground).Append(Csi).Append("2K");
            if (lines[row].Length > 0)
            {
                output.Append(Csi).Append(row + 1).Append(';').Append(left + 1).Append('H').Append(lines[row]);
            }

            output.Append(Reset);
        }

        TerminalCursor cursor = frame.Cursor;
        int cursorRow = Math.Clamp(top + cursor.Row, 0, rows - 1);
        int cursorColumn = Math.Clamp(left + cursor.Column, 0, columns - 1);
        output.Append(Csi).Append(cursorRow + 1).Append(';').Append(cursorColumn + 1).Append('H');
        if (cursor.Visible)
        {
            output.Append(Csi).Append("?25h");
        }

        drawn = new CellFrameRows(columns, lines);
        return output.ToString();
    }
}
