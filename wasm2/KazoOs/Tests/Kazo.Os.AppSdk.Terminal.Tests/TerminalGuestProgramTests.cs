using Kazo.Os.AppSdk;
using Kazo.Os.AppSdk.Terminal;
using Xunit;

namespace Kazo.Os.AppSdk.Terminal.Tests;

/// <summary>ADR 0252 and its adjustments (ADR 0290): what the terminal gives a guest program.</summary>
public sealed class TerminalGuestProgramTests
{
    private const string Esc = "\u001b";

    // ---- §3: F1 to F12, Insert, modifiers ---------------------------------------------------

    [Theory]
    [InlineData(Esc + "OP", TerminalKey.F1)]
    [InlineData(Esc + "OQ", TerminalKey.F2)]
    [InlineData(Esc + "OR", TerminalKey.F3)]
    [InlineData(Esc + "OS", TerminalKey.F4)]
    [InlineData(Esc + "[11~", TerminalKey.F1)]
    [InlineData(Esc + "[15~", TerminalKey.F5)]
    [InlineData(Esc + "[17~", TerminalKey.F6)]
    [InlineData(Esc + "[18~", TerminalKey.F7)]
    [InlineData(Esc + "[19~", TerminalKey.F8)]
    [InlineData(Esc + "[20~", TerminalKey.F9)]
    [InlineData(Esc + "[21~", TerminalKey.F10)]
    [InlineData(Esc + "[23~", TerminalKey.F11)]
    [InlineData(Esc + "[24~", TerminalKey.F12)]
    [InlineData(Esc + "[2~", TerminalKey.Insert)]
    public void Decoder_reads_every_function_key_and_insert(string sequence, TerminalKey expected)
    {
        TerminalKeyEvent key = Assert.Single(TerminalInputDecoder.Decode(sequence));

        Assert.Equal(expected, key.Key);
        Assert.False(key.Shift || key.Control || key.Alt);
    }

    [Fact]
    public void Decoder_reads_the_modifiers_of_a_function_key()
    {
        TerminalKeyEvent shiftF5 = Assert.Single(TerminalInputDecoder.Decode(Esc + "[15;2~"));
        TerminalKeyEvent controlF1 = Assert.Single(TerminalInputDecoder.Decode(Esc + "[1;5P"));

        Assert.Equal(TerminalKey.F5, shiftF5.Key);
        Assert.True(shiftF5.Shift);
        Assert.Equal(TerminalKey.F1, controlF1.Key);
        Assert.True(controlF1.Control);
    }

    [Fact]
    public void Encoder_and_decoder_agree_on_every_named_key()
    {
        TerminalKey[] keys =
        [
            TerminalKey.Enter, TerminalKey.Backspace, TerminalKey.Escape, TerminalKey.Insert, TerminalKey.Delete,
            TerminalKey.ArrowUp, TerminalKey.ArrowDown, TerminalKey.ArrowLeft, TerminalKey.ArrowRight,
            TerminalKey.Home, TerminalKey.End, TerminalKey.PageUp, TerminalKey.PageDown,
            TerminalKey.F1, TerminalKey.F2, TerminalKey.F3, TerminalKey.F4, TerminalKey.F5, TerminalKey.F6,
            TerminalKey.F7, TerminalKey.F8, TerminalKey.F9, TerminalKey.F10, TerminalKey.F11, TerminalKey.F12,
        ];

        foreach (TerminalKey key in keys)
        {
            string bytes = TerminalKeyEncoder.Encode(new TerminalKeyEvent(key));
            Assert.Equal(key, Assert.Single(TerminalInputDecoder.Decode(bytes)).Key);
        }
    }

    [Fact]
    public void Encoder_sends_control_letters_as_their_control_bytes()
    {
        Assert.Equal("\u0003", TerminalKeyEncoder.Encode(new TerminalKeyEvent(TerminalKey.Character, "c", Control: true)));
        Assert.Equal(Esc + "x", TerminalKeyEncoder.Encode(new TerminalKeyEvent(TerminalKey.Character, "x", Alt: true)));
        Assert.Equal("\t", TerminalKeyEncoder.Encode(new TerminalKeyEvent(TerminalKey.Tab, "\t")));
        Assert.Equal(string.Empty, TerminalKeyEncoder.Encode(new TerminalKeyEvent(TerminalKey.Break, Control: true)));
    }

    // ---- §3: the Escape chord ---------------------------------------------------------------

    [Fact]
    public void Chord_escape_then_a_letter_gives_alt_letter()
    {
        TerminalEscapeChord chord = new();
        chord.Begin();

        TerminalKeyEvent key = Assert.Single(chord.Resolve(new TerminalKeyEvent(TerminalKey.Character, "e")));

        Assert.Equal(new TerminalKeyEvent(TerminalKey.Character, "e", Alt: true), key);
        Assert.False(chord.IsPending);
    }

    [Theory]
    [InlineData("1", TerminalKey.F1)]
    [InlineData("3", TerminalKey.F3)]
    [InlineData("9", TerminalKey.F9)]
    [InlineData("0", TerminalKey.F10)]
    [InlineData("-", TerminalKey.F11)]
    [InlineData("=", TerminalKey.F12)]
    public void Chord_escape_then_a_digit_gives_a_function_key(string digit, TerminalKey expected)
    {
        TerminalEscapeChord chord = new();
        chord.Begin();

        Assert.Equal(expected, Assert.Single(chord.Resolve(new TerminalKeyEvent(TerminalKey.Character, digit))).Key);
    }

    [Fact]
    public void Chord_escape_twice_gives_one_escape_and_a_timeout_gives_one_escape()
    {
        TerminalEscapeChord chord = new();
        chord.Begin();
        Assert.Equal(TerminalKey.Escape, Assert.Single(chord.Resolve(new TerminalKeyEvent(TerminalKey.Escape))).Key);

        chord.Begin();
        Assert.True(chord.IsPending);
        Assert.Equal(TerminalKey.Escape, chord.Expire().Key);
        Assert.False(chord.IsPending);
        Assert.Equal(TimeSpan.FromMilliseconds(500), TerminalEscapeChord.Delay);
    }

    [Fact]
    public void Chord_escape_then_another_key_keeps_both()
    {
        TerminalEscapeChord chord = new();
        chord.Begin();

        IReadOnlyList<TerminalKeyEvent> keys = chord.Resolve(new TerminalKeyEvent(TerminalKey.Enter));

        Assert.Equal([TerminalKey.Escape, TerminalKey.Enter], keys.Select(static key => key.Key));
    }

    [Theory]
    [InlineData("3", Esc + "OR")]
    [InlineData("5", Esc + "[15~")]
    [InlineData("=", Esc + "[24~")]
    [InlineData("e", Esc + "e")]
    [InlineData(Esc, Esc)]
    public void Chord_in_a_stream_gives_the_bytes_of_the_key(string next, string expected)
    {
        TerminalEscapeChord chord = new();
        chord.Begin();

        Assert.Equal([expected], chord.ResolveInput(next));
        Assert.True(TerminalEscapeChord.IsChordStart(Esc));
        Assert.Equal(Esc, new TerminalEscapeChord().ExpireInput());
    }

    [Theory]
    [InlineData("\u0003")]
    [InlineData("\r")]
    [InlineData(Esc + "[A")]
    public void Chord_in_a_stream_keeps_a_control_key_after_escape_on_its_own(string next)
    {
        TerminalEscapeChord chord = new();
        chord.Begin();

        // Escape then Ctrl+C: two writes, so Ctrl+C still arrives alone (an interrupt).
        Assert.Equal([Esc, next], chord.ResolveInput(next));
    }

    // ---- 336 A: Tab ----------------------------------------------------------------------------

    [Fact]
    public async Task Tab_is_a_named_key_only_for_a_command_that_set_its_options()
    {
        await using TerminalFullScreenSession older = new(static (_, _) => Task.CompletedTask);
        await older.EnterAlternateScreenAsync();
        older.TryPostKey(new TerminalKeyEvent(TerminalKey.Character, "\t"));
        Assert.Equal(TerminalKey.Character, (await older.ReadKeyAsync()).Key);

        await using TerminalFullScreenSession newer = new(static (_, _) => Task.CompletedTask);
        newer.Options = TerminalSessionOptions.Default;
        await newer.EnterAlternateScreenAsync();
        newer.TryPostKey(new TerminalKeyEvent(TerminalKey.Character, "\t", Shift: true));
        TerminalKeyEvent tab = await newer.ReadKeyAsync();

        Assert.Equal(TerminalKey.Tab, tab.Key);
        Assert.Equal("\t", tab.Text);
        Assert.True(tab.Shift);
    }

    // ---- 330 A: the stream mode --------------------------------------------------------------

    [Fact]
    public async Task Stream_writes_text_as_it_is_and_reads_the_keyboard_bytes()
    {
        List<string> written = [];
        List<bool> states = [];
        await using TerminalFullScreenSession session = new(
            (_, active) =>
            {
                states.Add(active);
                return Task.CompletedTask;
            },
            text =>
            {
                written.Add(text);
                return Task.CompletedTask;
            });
        session.Options = new TerminalSessionOptions { Stream = true };

        await session.EnterAlternateScreenAsync();
        await session.WriteAsync(Esc + "[31mred" + Esc + "[0m\r\n");
        Assert.True(session.IsStreaming);
        Assert.True(session.TryPostInput("\u0003"));
        Assert.False(session.TryPostKey(new TerminalKeyEvent(TerminalKey.Enter)));
        string input = await session.ReadInputAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await session.RenderAsync(new TerminalScreenFrame(["x"], new TerminalCursor(0, 0))));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await session.ReadKeyAsync());
        await session.LeaveAlternateScreenAsync();

        Assert.Equal("\u0003", input);
        Assert.Equal([Esc + "[31mred" + Esc + "[0m\r\n"], written);
        Assert.Equal([true, false], states);
        Assert.False(session.TryPostInput("x"));
    }

    [Fact]
    public async Task Options_are_refused_while_a_command_owns_the_screen_and_a_stream_needs_a_renderer_for_it()
    {
        await using TerminalFullScreenSession framesOnly = new(static (_, _) => Task.CompletedTask);
        Assert.Throws<NotSupportedException>(() => framesOnly.Options = new TerminalSessionOptions { Stream = true });

        await framesOnly.EnterAlternateScreenAsync();
        Assert.Throws<InvalidOperationException>(() => framesOnly.Options = new TerminalSessionOptions { EscapeChord = true });
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await framesOnly.WriteAsync("x"));
    }

    [Fact]
    public async Task Viewport_changes_are_raised_in_both_modes()
    {
        await using TerminalFullScreenSession session = new(static (_, _) => Task.CompletedTask, static _ => Task.CompletedTask);
        session.Options = new TerminalSessionOptions { Stream = true };
        int raised = 0;
        session.ViewportChanged += (_, _) => raised++;
        await session.EnterAlternateScreenAsync();

        session.UpdateViewport(132, 43);
        session.UpdateViewport(132, 43);

        Assert.Equal(1, raised);
        Assert.Equal(TerminalViewport.Create(132, 43), session.Viewport);
    }

    // ---- §2: frames made of cells -------------------------------------------------------------

    [Fact]
    public void Cell_frame_is_centred_on_black_in_a_larger_viewport()
    {
        TerminalScreenFrame frame = TerminalScreenFrame.FromCells(Cells(2, 4, 'A'), new TerminalCursor(1, 1));

        string output = TerminalAnsi.RenderCellFrame(frame, 10, 6, previous: null, out TerminalAnsi.CellFrameRows drawn);

        // (10 - 4) / 2 = 3 columns, (6 - 2) / 2 = 2 rows of margin.
        Assert.Contains(Esc + "[3;4H", output);
        Assert.Contains(Esc + "[4;4H", output);
        Assert.Contains(Esc + "[0;40m", output);
        Assert.EndsWith(Esc + "[4;5H" + Esc + "[?25h", output);
        Assert.Equal(6, drawn.Rows.Length);
        Assert.Equal(string.Empty, drawn.Rows[0]);
    }

    [Fact]
    public void Cell_frame_larger_than_the_viewport_is_cut_and_keeps_its_top_left_corner()
    {
        TerminalCell[,] cells = Cells(25, 80, 'x');
        cells[0, 0] = new TerminalCell('#');
        TerminalScreenFrame frame = TerminalScreenFrame.FromCells(cells, new TerminalCursor(79, 24, Visible: false));

        string output = TerminalAnsi.RenderCellFrame(frame, 40, 10, previous: null, out TerminalAnsi.CellFrameRows drawn);

        Assert.Equal(10, drawn.Rows.Length);
        Assert.StartsWith("#", TerminalAnsi.StripControlSequences(drawn.Rows[0]));
        Assert.Equal(40, TerminalAnsi.StripControlSequences(drawn.Rows[0]).Length);
        Assert.DoesNotContain(Esc + "[?25h", output);
        Assert.EndsWith(Esc + "[10;40H", output);
    }

    [Fact]
    public void Cell_frame_rewrites_only_the_rows_that_changed()
    {
        TerminalCell[,] cells = Cells(3, 5, '.');
        TerminalScreenFrame first = TerminalScreenFrame.FromCells(cells, new TerminalCursor(0, 0));
        TerminalAnsi.RenderCellFrame(first, 5, 3, null, out TerminalAnsi.CellFrameRows drawn);
        cells[1, 2] = new TerminalCell('!', TerminalColor.BrightRed);
        TerminalScreenFrame second = TerminalScreenFrame.FromCells(cells, new TerminalCursor(0, 0));

        string output = TerminalAnsi.RenderCellFrame(second, 5, 3, drawn, out _);

        Assert.Contains(Esc + "[2;1H", output);
        Assert.DoesNotContain(Esc + "[1;1H" + Esc + "[0;40m", output);
        Assert.DoesNotContain(Esc + "[3;1H", output);
        Assert.Contains(Esc + "[0;91;40m!", output);
    }

    [Fact]
    public void Cell_frame_is_drawn_whole_again_after_a_resize()
    {
        TerminalScreenFrame frame = TerminalScreenFrame.FromCells(Cells(2, 2, 'z'), new TerminalCursor(0, 0));
        TerminalAnsi.RenderCellFrame(frame, 2, 2, null, out TerminalAnsi.CellFrameRows drawn);

        string output = TerminalAnsi.RenderCellFrame(frame, 4, 2, drawn, out _);

        Assert.Contains(Esc + "[1;1H", output);
        Assert.Contains(Esc + "[2;1H", output);
    }

    // ---- 335 A: console tabs --------------------------------------------------------------------

    [Fact]
    public void A_console_tab_takes_the_title_of_its_choice()
    {
        TerminalTabSet tabs = new();
        tabs.Open("/home/user");
        TerminalTabChoice choice = new("vm-1", "debian", "Os-x86 · Linux");

        TerminalTabState tab = tabs.Open(null, choice);

        Assert.Same(choice, tab.Choice);
        Assert.Equal("debian", tab.Title);
        Assert.Same(tab, tabs.Active);
        Assert.Null(tabs.Tabs[0].Choice);
    }

    private static TerminalCell[,] Cells(int rows, int columns, char glyph)
    {
        TerminalCell[,] cells = new TerminalCell[rows, columns];
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                cells[row, column] = new TerminalCell(glyph);
            }
        }

        return cells;
    }
}
