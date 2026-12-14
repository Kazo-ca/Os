> [Version française](../../../fr/wasm/framework/terminal-api.md)

# Terminal API for apps and commands

This document describes what an app or a command sees of the terminal: the `TerminalPanel` component, the `IKazoTerminal` interface, reading a password without echo and full-screen mode. The internal workings (xterm.js, line discipline, rendering, shortcuts) are in [`dev/terminal-emulator.md`](../dev/terminal-emulator.md).

## `TerminalPanel` component

`TerminalPanel` implements `IKazoTerminal`: a host can launch
commands in it (displayed at the prompt, after the keys already typed), change
folder with a visible `cd` and read the displayed text without control
sequences (`TerminalAnsi.StripControlSequences`).

`TerminalPanel.PushVirtualKey` (virtual keyboard) follows the same path as the
physical keyboard; with `UseVirtualKeyboard`, xterm.js's hidden input area
receives `inputmode="none"`.

## A command's standard input

While a line is running, keys go to the command's standard input, like a tty in canonical mode: `read`, `cat` and interactive `sh` read the lines sent with Enter, Ctrl+D on an empty line signals end of input, Ctrl+C interrupts. What the command has not read comes back at the next prompt, within the limit of 4096 keys. The details of the line discipline are in [`dev/terminal-emulator.md`](../dev/terminal-emulator.md).

## Reading a password without echo

A command can turn echo off, like the `ECHO` flag of `termios` (ADR
0120 §4): `TerminalInputReader` implements `ITerminalInputMode`, and
`TerminalExecutionContext.ReadSecretLineAsync(prompt)` sets `EchoEnabled` to
`false` for the duration of one line, like `getpass(3)`. The line discipline
(`HandleInputKey`) then displays neither the characters nor their erasure
(Backspace, Ctrl+U); Enter still moves to the next line. `passwd` reads
passwords this way.

## Full-screen commands

A full-screen command uses the SDK's `IFullScreenTerminalSession` contract: `EnterAlternateScreenAsync` switches to the alternate screen, `RenderAsync` receives a `TerminalScreenFrame` (lines, cursor, accessible label) on each frame, and `ReadKeyAsync` waits for the next key or the next resize. A row can carry color or reverse video sequences (SGR); it ends with `ESC[0m`. Rendering on the terminal side is in [`dev/terminal-emulator.md`](../dev/terminal-emulator.md#full-screen-commands).

### Named keys, Escape chord and options (ADR 0252, ADR 0290)

- `TerminalKey` gains `F1` to `F12`, `Insert`, `Tab` and `Break`. A command that sets `Options` (even to their defaults) receives Tab as `TerminalKey.Tab`; the others still receive it as `Character` with the tab text, the deprecated form. `Break` (Ctrl+Pause) is never delivered: it stops the command (code 130).
- `IFullScreenTerminalSession.Options` (`TerminalSessionOptions`) is set **before** `EnterAlternateScreenAsync`:
  - `EscapeChord`: Escape then, within 500 ms, a letter gives Alt+letter, and `1` to `9`, `0`, `-`, `=` give F1 to F12. Escape then Escape gives one Escape, and so does Escape alone after 500 ms. The panel shows "Esc" at the top right while it waits. The keys Kazo keeps (Alt+Tab, Alt+F4, F7 to F11) reach the program this way.
  - `MinimumViewport`: the size the command needs (80×25). While the window is smaller, a warning line shows at the bottom of the panel. The command decides what to do.
  - `Stream`: the stream mode, below.
- `ViewportChanged` signals a resize, in both modes.

### Cell frames (ADR 0252 §2)

`TerminalScreenFrame.FromCells(cells, cursor, label)` takes a `TerminalCell[row, column]` grid (`Glyph`, `Foreground` and `Background` among the 16 `TerminalColor`s, `Style`: `Bold`, `Underline`, `Inverse`, `Blink`). The grid is copied; `Lines` holds the same rows as SGR text. The panel rewrites only the rows that change. A frame smaller than the window is centred on black; a larger one is cut and keeps its top left corner. Two frames received during the same render merge: the last one wins.

### Stream mode (ADR 0290, answer 330 A)

With `Options = new TerminalSessionOptions { Stream = true }`, the command talks as a program on a pseudo-terminal does:

- `WriteAsync(text)` writes the text as it is, with its control sequences. xterm.js interprets them, and no line ending is translated.
- `ReadInputAsync()` returns what the keyboard sends, as an xterm sends it, Ctrl+C included (byte 3).
- The panel opens no alternate screen: the program opens it itself. When it ends, the panel closes any the program left open, turns off mouse reporting, bracketed paste and application keys, resets the attributes and shows the cursor again.
- `RenderAsync` and `ReadKeyAsync` throw `InvalidOperationException` in this mode.

A renderer older than ADR 0252 (a third-party implementation of the interface) keeps the default options. It refuses the stream mode with `NotSupportedException`.

### Ctrl+C, Ctrl+Pause and copying

In full screen as in the stream mode, Ctrl+C goes to the program, even when text is selected. Ctrl+Shift+C and Ctrl+Insert copy. Ctrl+Pause stops the command (code 130), as Ctrl+C does at the prompt. Closing the tab or the window also stops what runs in it. There is no "Stop" button (ADR 0290, 337).

## Console of a window started in the Terminal (ADR 0290, answer 332 A)

`KazoConsole.Terminal` gives a window app the screen of the terminal that started it (`boxedwine setup.exe`), or `null`. The app sets its `Options` (usually `Stream`), enters the screen and leaves it before it closes. The terminal waits for the window as it does today. The screen is given only when the window writes to the terminal itself (neither a pipe nor a file), is not started in the background (`&`) and runs on the page's main thread.

## `KazoVtConsole` component (ADR 0290, answer 331 A)

An xterm.js screen without a shell, to show a program's console in the app's own window:

```razor
<KazoVtConsole @ref="_console" AppContext="AppContext"
               OnInput="data => _guest.WriteInputAsync(data, default).AsTask()"
               OnViewportChanged="size => _guest.ResizeAsync(size, default).AsTask()"
               OnBreak="StopAsync" />
```

`WriteAsync(text)` writes the program's output; `OnInput` receives the keyboard's bytes, Ctrl+C included. `EscapeChord` is true by default. `Viewport` gives the current size.

## Console tabs (ADR 0290, answer 335 A)

`TerminalTabs` accepts `TabProvider` (`ITerminalTabProvider`): the "+" button then opens a menu, "Shell" first, then the app's `TerminalTabChoice`s. A choice opens a tab that shows an `ITerminalConsoleStream` (output, input, size, `Completion`) in a `KazoVtConsole`. The tab closes when the console ends, and closing the tab closes the console. `TerminalTabs.ProgramHost` and `TerminalPanel.ProgramHost` give each tab's shell the app's program host ([`programs.md`](programs.md)). The Kazo Terminal uses them for Os-x86 ([ADR 0290](../dev/adr/0290-terminal-guest-program-adjustments.md)).

## IKazoTerminal

`IKazoTerminal` (file `Shared/Kazo.Os.AppSdk/Components/IKazoTerminal.cs`) has the members `RunCommandAsync(commandLine)`, `SetWorkingDirectoryAsync(path)`, `SendInputAsync(text)`, `ReadOutput(maxCharacters)` (65,536 characters by default), `ClearAsync()` and `FocusAsync()`.

Commands sent by a host (`IKazoTerminal.RunCommandAsync`) are
never continued.
