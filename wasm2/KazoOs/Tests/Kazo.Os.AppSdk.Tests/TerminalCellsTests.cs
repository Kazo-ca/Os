using Kazo.Os.AppSdk;
using Xunit;

namespace Kazo.Os.AppSdk.Tests;

/// <summary>ADR 0252 §2 and §5, ADR 0290: frames made of cells and the session options.</summary>
public sealed class TerminalCellsTests
{
    private const string Esc = "\u001b";

    [Fact]
    public void FromCells_copies_the_grid_and_writes_its_rows_as_sgr_text()
    {
        TerminalCell[,] cells =
        {
            { new('A', TerminalColor.BrightWhite, TerminalColor.Blue), new('B', TerminalColor.BrightWhite, TerminalColor.Blue) },
            { new('c', Style: TerminalCellStyle.Bold | TerminalCellStyle.Inverse), TerminalCell.Blank },
        };

        TerminalScreenFrame frame = TerminalScreenFrame.FromCells(cells, new TerminalCursor(1, 1), "DOS");
        cells[0, 0] = new TerminalCell('Z');

        Assert.True(frame.HasCells);
        Assert.Equal(2, frame.CellRows);
        Assert.Equal(2, frame.CellColumns);
        Assert.Equal('A', frame.GetCell(0, 0).Glyph);
        Assert.Equal(Esc + "[0;97;44mAB" + Esc + "[0m", frame.Lines[0]);
        Assert.Equal(Esc + "[0;1;7;37;40mc" + Esc + "[0;37;40m " + Esc + "[0m", frame.Lines[1]);
        Assert.Equal("DOS", frame.AccessibleLabel);
    }

    [Fact]
    public void FromCells_shows_a_control_character_as_a_space()
    {
        TerminalCell[,] cells = { { new('\u0007'), new('x') } };

        TerminalScreenFrame frame = TerminalScreenFrame.FromCells(cells, new TerminalCursor(0, 0));

        Assert.Equal(Esc + "[0;37;40m x" + Esc + "[0m", frame.Lines[0]);
    }

    [Fact]
    public void A_frame_of_text_rows_has_no_cells()
    {
        TerminalScreenFrame frame = new(["htop"], new TerminalCursor(0, 0));

        Assert.False(frame.HasCells);
        Assert.Equal(0, frame.CellRows);
        Assert.Throws<InvalidOperationException>(() => frame.GetCell(0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            TerminalScreenFrame.FromCells(new TerminalCell[0, 3], new TerminalCursor(0, 0)));
    }

    [Fact]
    public async Task A_session_older_than_adr_0252_keeps_working_and_refuses_the_new_members()
    {
        IFullScreenTerminalSession session = new OlderSession();

        Assert.Same(TerminalSessionOptions.Default, session.Options);
        Assert.False(session.Options.Stream || session.Options.EscapeChord);
        Assert.Null(session.Options.MinimumViewport);
        Assert.Throws<NotSupportedException>(() => session.Options = new TerminalSessionOptions { Stream = true });
        await Assert.ThrowsAsync<NotSupportedException>(async () => await session.WriteAsync("x"));
        await Assert.ThrowsAsync<NotSupportedException>(async () => await session.ReadInputAsync());
        session.ViewportChanged += static (_, _) => { };
    }

    [Fact]
    public void A_detached_app_has_no_terminal()
    {
        IAppConsoleGateway console = DetachedAppConsoleGateway.Instance;

        Assert.Null(console.Terminal);
        Assert.Null(KazoConsole.Terminal);
    }

    [Fact]
    public void The_new_keys_follow_the_existing_ones()
    {
        Assert.Equal(14, (int)TerminalKey.F1);
        Assert.Equal(25, (int)TerminalKey.F12);
        Assert.Equal(26, (int)TerminalKey.Insert);
        Assert.Equal(27, (int)TerminalKey.Tab);
        Assert.Equal(28, (int)TerminalKey.Break);
    }

    /// <summary>A renderer written before ADR 0252: only the members it had then.</summary>
    private sealed class OlderSession : IFullScreenTerminalSession
    {
        public TerminalViewport Viewport => TerminalViewport.Create(80, 24);

        public ValueTask EnterAlternateScreenAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask RenderAsync(TerminalScreenFrame frame, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask<TerminalKeyEvent> ReadKeyAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new TerminalKeyEvent(TerminalKey.Enter));

        public ValueTask LeaveAlternateScreenAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}
