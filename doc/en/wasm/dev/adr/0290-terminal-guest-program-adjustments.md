> [Version française](../../../../fr/wasm/dev/adr/0290-terminal-guest-program-adjustments.md)

# ADR 0290: the Terminal shows a guest program, adjustments made while implementing ADR 0252

## Status

Accepted on 2026-12-01.

- **Work item:** `feature/26-terminal-guest-program-code` (`feature/base` series).
- **Adjusts:** [ADR 0252](0252-terminal-shows-a-guest-program.md) §1 (what the
  Terminal runs itself, the `Os-x86.Interface` dependency, session tabs), §2 (a frame
  smaller or larger than the window), §3 (Tab), §4 (the "Stop" button), §5
  (`CellMode`) and its consequences. The rest of ADR 0252 applies as written.
- **Complements:** [ADR 0289](0289-shell-route-adjustments.md) §3 (the Terminal
  provides `ProgramHost`, decision 312 A) and the Os-x86 decisions 213 A (pty path
  with a VT emulator in the Terminal), 322 A and 325 A (BoxedWine's console).
- **Decisions:** questions 330 to 339, asked before the code. The maintainer's
  answer, in his words: « 337. pas de button arreter. Comme dans un terminal on peut
  faire ctrl+c ou fermer le terminal. » ("no stop button; as in a terminal, you can
  press Ctrl+C or close the terminal"), then « pour le reste je suis daccord avec tes
  recommendations » ("for the rest I agree with your recommendations"). So 330 A to
  336 A, **337: other**, 338 A and 339 A.

## Context

Comparing ADR 0252 with the code (Kazo `feature/base`, Os-x86 `j0/base` `e4b774d`)
left five points open:

- **The Wine console arrives as bytes, not cells.** Decision 213 A chose a
  pseudo-terminal (pty) in the guest, with a VT emulator in the Terminal.
  `Ix86.RunProgramAsync` and `Ix86.OpenConsoleAsync` therefore return an
  `IVmConsole`: bytes both ways, `SendInterruptAsync`, `ResizeAsync`, `Exited`. Only
  the VGA path for DOS (Os-x86 work item 11) produces cells. But
  `IFullScreenTerminalSession` could neither write bytes nor read the keyboard as
  bytes.
- **`Os-x86.Interface` is not on nuget.org**, so the Terminal could not reference it
  as a package.
- **`RunProgramAsync` only runs Windows console programs.** A DOS, Linux, windowed or
  64-bit program throws `ProgramNotSupported`. Yet ADR 0252 §1 runs a plain MZ and an
  ELF in the tab.
- **BoxedWine** must move from its line-mode console to the VT emulator of ADR 0252
  (322 A), and `boxedwine setup.exe` typed in the Terminal must show its console there
  (325 A). But a window started by its name only had the shell's streams, in line
  mode.
- ADR 0252 left open the two forms of Tab, where the "Stop" button and the "Esc"
  indicator go, whether a frame is cut or centred, and the user interface of session
  tabs.

## Decision

### 1. The stream mode of the full-screen session (330 A)

- `IFullScreenTerminalSession` gains `Options` (`TerminalSessionOptions`:
  `EscapeChord`, `MinimumViewport`, `Stream`), `WriteAsync(text)`, `ReadInputAsync()`
  and the `ViewportChanged` event. They are default interface members: a renderer
  written before ADR 0252 still compiles. It keeps the default options and refuses
  the stream mode (`NotSupportedException`).
- With `Stream = true`, the program writes its text as it is: xterm.js, already a VT
  emulator (ADR 0061), interprets its sequences. It reads the keyboard's bytes as an
  xterm sends them, Ctrl+C included (byte 3). The panel opens no alternate screen:
  the program opens it itself, as on a pty. Frames and `ReadKeyAsync` are not
  available in this mode.
- When the stream ends, the panel closes any alternate screen the program left open.
  It also turns off the modes the program may have left on (mouse reporting, bracketed
  paste, application keys), resets the attributes and shows the cursor again before
  giving the prompt back. What xterm.js answers to the program's last queries is never
  typed at the prompt.
- The cell form (`TerminalScreenFrame.FromCells`) stays for the VGA path of DOS.
  `CellMode` is not added to the options: the frame says itself whether it is made
  of cells (`HasCells`).

### 2. The reusable VT emulator (331 A)

`Kazo.Os.AppSdk.Terminal` gains the public `KazoVtConsole` component: the Terminal's
xterm.js screen, without a shell. The app writes text (`WriteAsync`) and receives the
keyboard's bytes (`OnInput`), the size (`OnViewportChanged`) and Ctrl+Pause
(`OnBreak`). The Escape chord is on by default. BoxedWine will use it for its console
(322 A), in its own repository.

### 3. The console of a window started in the Terminal (332 A)

`IAppConsoleGateway` gains `Terminal`, and `KazoConsole.Terminal` gives it to the
app. It is the full-screen session of the terminal that started the window, or
`null`. The shell passes it to a window started by its name or by the route of
ADR 0251, under the same conditions as to a command: only when the window writes to
the terminal itself (neither a pipe nor a file), never to a window started in the
background (`&`), which outlives the command line and its screen, and only on the
page's main thread (not in a worker). `boxedwine setup.exe` thus shows its program's console there
(325 A).

### 4. `Os-x86.Interface` through a local feed (333 B)

The contracts package is built from a named Os-x86 commit. It is versioned
`0.1.0-alpha.<short commit>` and committed in `wasm2/KazoOs/local-feed/`, which
`wasm2/KazoOs/nuget.config` adds to the sources. `local-feed/README.md` gives the
commit and the command to rebuild it. The Terminal does not depend on the package in
the NuGet sense: it references the `OsX86.Interface.dll` library and **embeds it in its
own package** (`lib/net10.0`), as ADR 0252 §1 plans for a shared library. A host that
takes the `Kazo.Os.Apps.Terminal` package therefore needs nothing else, and a published
Kazo release does not wait for nuget.org (a prerelease dependency would have failed the
pack, NU5104). The Feature's copy stays the one loaded when Os-x86 is installed
(ADR 0261 §2). When Os-x86 publishes the package on nuget.org, the Terminal takes the
file from there and the folder is removed.

### 5. What the Terminal runs itself (334 A)

- The Terminal reads the first 4 KiB of the file, the size Os-x86 needs to recognize
  a console program. It then asks `Ix86.DetectProgramAsync` for the detection. It
  tries any program itself unless it is a contradiction between the extension and
  the header, an unknown format, a library, a windowed program or an installer. It
  also needs a full-screen session: no redirected output, no script.
- `RunProgramAsync` decides: today it accepts a Windows console program.
  `ProgramNotSupported` arrives before anything starts, and the Terminal then returns
  `null`: the route of ADR 0251 goes on (the `x86` command or BoxedWine). The same
  applies to a file over 256 MiB.
- Everything the Terminal does not run goes back to the route: a windowed program
  goes to BoxedWine through `execute`, not through `OpenFileAsync` as ADR 0252 §1
  said. A contradiction is refused by the Os-x86 detector (126).
- An accepted program runs in the tab, in the stream mode of §1, with the Escape
  chord. Ctrl+C on its own goes through `IVmConsole.SendInterruptAsync` (216 A). A
  resize goes to `ResizeAsync`, and the exit code is the program's own (110).

### 6. "Os-x86 session" tabs (335 A)

- `TerminalTabs` accepts an `ITerminalTabProvider`. The "+" button then opens a menu:
  "Shell" first, then the consoles the app offers. Without a provider, "+" opens a
  shell as before. Ctrl+Shift+T always opens a shell.
- The Terminal offers one console per VM of the user (`Ix86.GetVmsAsync`), sorted by
  name. The title is the VM's name, and the detail names the Feature and the VM's
  kind ("Os-x86 · Linux"). The tab opens the console through `Ix86.OpenConsoleAsync`
  and shows it in a `KazoVtConsole`. It closes when the console ends.
- The `ITerminalTabProvider`, `TerminalTabChoice` and `ITerminalConsoleStream`
  contracts are in `Kazo.Os.AppSdk.Terminal`. Another app that embeds `TerminalTabs`
  can offer its own consoles.

### 7. Tab (336 A)

`TerminalKey.Tab`, with the text `"\t"`, is delivered only to a session that set its
`Options`, even to their defaults. The others still receive `Character "\t"`, the
deprecated form, removed in a later release (ADR 0019). One key press never produces
two events.

### 8. Stopping a program: no button (337, other)

**There is no "Stop" button.** As in a terminal, a program stops through Ctrl+C (sent
to the program, which ends itself), Ctrl+Pause (the Terminal cancels the command,
code 130), or by closing the tab or the window (the console closes and Os-x86 ends
the program). Closing while a program runs asks no confirmation, as closing a tab
with a running command does today. Keyboards without a Pause key, and phones, still
have Ctrl+C and closing the tab.

The chord's "Esc" indicator shows in the panel, at the top right. It also works in
the Code Editor's embedded terminal, which has no tabs.

### 9. Frame and window of different sizes (338 A)

- A cell frame smaller than the window is centred on black.
- A larger one is cut, and keeps its top left corner.
- While the window is smaller than `MinimumViewport`, a warning line shows at the
  bottom of the panel: "Enlarge the window: 80×25 needed". The command decides what
  to do.
- Text frames (`htop`, `nano`) do not change.
- A resize draws the whole frame again. After that, only the rows that change are
  rewritten. Two frames that arrive during the same render merge: the last one wins.

### 10. Verification (339 A)

The unit tests use a fake `Ix86`. A Playwright test checks the OS without Os-x86: the
route of ADR 0251, Ctrl+C with a selection, Ctrl+Pause. The real test with Os-x86
happens in the Os-x86 repository, after a published Kazo release.

## Dependencies

- **Os-x86:** publish `Os-x86.Interface` on nuget.org, to remove the local feed (§4).
  Its work items 10 and 11 (follow-up) wait for the Kazo release that contains this
  code.
- **BoxedWine:** move its console to `KazoVtConsole` (322 A) and to
  `KazoConsole.Terminal` (325 A), in the `Os-App-BoxedWine` repository.
- **[ADR 0253](0253-marked-sender-on-launch-and-open.md):** the marked sender.

## Rejected options

- **330 B:** a VT emulator in C# that turns the stream into frames. It would be a
  second emulator to maintain, and slower.
  **330 C:** the stream mode only for the Terminal; `x86 shell` would have stayed in
  line mode.
- **331 B, C:** an xterm.js of BoxedWine's own, or later.
- **332 B, C:** only `./setup.exe` in the Terminal, or later.
- **333 A:** waiting for nuget.org, which blocked this work item. **333 C:** an Os-x86
  submodule in Kazo, circular since Os-x86 holds Kazo as a submodule. **333 D:** a copy
  of the contracts' source code, which could drift from the original.
- **334 B:** the ADR as written (`OpenFileAsync` for a windowed program, contradiction
  refused by the Terminal). **334 C:** DOS and Linux in a VM through
  `OpenConsoleAsync`.
- **335 B, C:** no user interface, or a command-line option only.
- **336 B, C:** always `Key = Tab`, which breaks commands that test `Character`; two
  events per key press, which gives a double Tab.
- **337 A, B, C (including the recommended A):** a "Stop" button in the panel or in
  the tab strip. The maintainer does not want one.
- **338 B, C:** always at the top left, or a centred cut.
- **339 B, C:** a real local test before the PR, or a Playwright test with Os-x86 in
  Kazo.

## Task list

- [x] SDK: `TerminalKey.F1`…`F12`, `Insert`, `Tab`, `Break`; `TerminalCell`,
  `TerminalColor`, `TerminalCellStyle`, `TerminalScreenFrame.FromCells`;
  `TerminalSessionOptions`, `Options`, `WriteAsync`, `ReadInputAsync`,
  `ViewportChanged`; `KazoConsole.Terminal`
- [x] Decoder (F-keys, Insert, modifiers), encoder, Escape chord with its delay
- [x] Panel: stream mode, cell rendering by changed rows and placement, size warning,
  "Esc" indicator, Ctrl+C without copy, Ctrl+Insert, Ctrl+Pause
- [x] `KazoVtConsole`, console tabs (`ITerminalTabProvider`)
- [x] Shell and orchestrator: the terminal's screen for a window (332 A)
- [x] Terminal app: `X86ProgramHost`, `X86TabProvider`, optional dependency and Os-x86
  permissions, local feed
- [x] Unit and Playwright tests
- [x] French and English documentation, change entry
