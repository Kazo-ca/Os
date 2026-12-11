> [Version française](../../../../fr/wasm/dev/adr/0289-shell-route-adjustments.md)

# ADR 0289: shell route, adjustments made while implementing ADR 0251

## Status

Accepted on 2026-11-30.

- **Work item:** `feature/25-shell-route-code` (series `feature/base`).
- **Adjusts:** [ADR 0251](0251-shell-route-to-execute-capable-apps.md) §1
  (refusal at launch), §2 (steps 2, 3, 5 and 6) and its consequences. The rest
  of ADR 0251 applies as written.
- **Completes:** [ADR 0288](0288-disable-a-feature-without-uninstalling-it.md)
  (`/etc/kazoos/features.config` gains a section).
- **Decisions:** questions 312 to 318, asked before the code. The maintainer's
  answer, in their words: "317. b", then "Pour le reste je suis d'accord avec
  tes recommendations" (for the rest, I agree with your recommendations). So
  312 A, 313 A, 314 A, 315 A, 316 A, **317 B** and 318 A. For 317, the
  recommendation was A (the order of the IDs).

## Context

Comparing ADR 0251 with the code left seven open points:

- `ProgramHost` is in the consequences of both ADR 0251 and ADR 0252.
- ADR 0251 lets an app refuse "before its first window", through
  `AppLaunchResult.Refused`. That type is internal to the OS, and the code of a
  windowed app only runs once its window is open
  (`AppLifecycleOrchestrator.StartWindow`).
- A default association accepts only `open` or `edit`, and only a windowed app.
  `xdg-mime default` writes `open` only.
- Nothing says what to do when "Open with" is cancelled or cannot be shown.
- A `.bat` is "never" read as a script, but without a candidate the route goes
  back to step 7, which reads a script.
- The catalog sorts apps by ID and does not keep the installation order.
- The route comes before scripts are read: an app that declares `execute` for
  `.sh` would receive every shell script.

Besides, an entry point of a feature could not declare `FileHandlers`, while
Os-x86's `x86` command is one.

## Decision

### 1. Declarations

- `FeatureDefinition.FormatDetectors` is a list of
  `FormatDetector(Type, MediaTypes)`. In the manifest, `formatDetectors` holds
  `{ "detector": "Full.Type, Assembly", "mediaTypes": [...] }`, like the
  `provider` of a drive provider (ADR 0282). Only a feature declares any
  (`manifest.feature.only`).
- The generator checks the class (`KOSAPP0037`): concrete, in the feature's
  assembly, implementing `IFormatDetector`, with a public parameterless
  constructor.
- `FeatureEntryPoint.FileHandlers` is added, so an entry point can declare
  `execute`.
- The `execute` action joins the `FileHandlers` of a windowed app. A command
  may declare `FileHandlers` whose only action is `execute`.
- **Shell scripts (318 A).** The validator refuses `execute` on `.sh`, `.bash`
  and `.hsh`, and on the MIME types of shell scripts (`application/x-sh`,
  `application/x-shellscript`, `text/x-sh`, `text/x-shellscript`).

### 2. Detection

- The OS creates one instance of each detector per page, on its first use. It
  calls it **outside any app context**: the SDK façades find no context there.
  The detector receives only the first 64 bytes at most and the extension.
- A detector that fails, takes more than 2 seconds or returns a type that is
  not in its `MediaTypes` is ignored, with a line in `syslog`. The next one is
  asked.
- **Order (317 B).** Detectors are asked in the installation order of their
  feature. The OS records the date of the first installation, in UTC, in the
  `[installed]` section of `/etc/kazoos/features.config`
  (`ca.kazo.x86=2026-11-30T14:05:00Z`). Edge cases follow what the code already
  does:

| Case | Rule |
|---|---|
| Feature built into the host | No date. It comes first: the catalog already places system apps before the others for components. |
| Feature installed before this version | No date, and an update adds none. It comes after the built-in features and before the dated ones. |
| Update, rollback | The date does not change, like the "disabled" state (ADR 0288 §7). |
| Package removal | The date is forgotten with the `[disabled]` line. A new installation gives a new one. |
| Uninstall through `apps.config` (ADR 0048) or disable (ADR 0288) | The package stays, so the date does too. The feature is not asked while it does not run. |
| The date cannot be written | The installation fails before its commit point (ADR 0214 §3.3). |
| Unreadable date | Like a feature without a date, with a warning in `syslog`. |
| Same date, or several features without a date | The order of the IDs. |

### 3. The route of `./path`

The order of the steps of ADR 0251 §2 does not change. This is added to it:

- **Before step 2, scripts (318 A).** A file that starts with `#!`, or whose
  extension is `.sh`, `.bash` or `.hsh`, goes straight to step 7. It is offered
  neither to the host, nor to the detectors, nor to an app. The rule follows
  symbolic links and accepts a byte order mark (BOM) before `#!`.
- **Unreadable file.** If the user cannot read the first bytes, the route goes
  to step 7, which gives the same error as today.
- **Step 2, the shell's host (312 A).** `KazoShellOptions.ProgramHost` and
  `IKazoShellProgramHost.TryRunAsync(KazoShellProgram, CancellationToken)` ship
  here. `KazoShellProgram` gives the path, the first bytes, the arguments, the
  streams and the full-screen session. It is a record, not the parameter list
  of ADR 0252 §1, so ADR 0252 can add members to it. The call runs in the
  context of the host app. `null` means "not mine". The Terminal will provide
  it in the work item of ADR 0252.
- **Step 4, candidates.** When a type is known, a candidate declares `execute`
  for **that type**: the extension no longer counts. So a DOS program named
  `.exe` does not go to the app for Windows `.exe` files. An app that requires
  a role the user does not hold is not a candidate (ADR 0247 §2). If no other
  is left, the shell answers "role required", code 126.
- **Step 5, "Open with" (315 A).** The window shows every candidate, commands
  included. Ticking "Always use this app" saves the choice for `execute`, on
  the type when it is known, on the extension otherwise.
  - Cancelled: nothing is launched, code 126.
  - Cannot be shown (script, service, no window): code 126. The standard error
    lists the candidates and gives the command `xdg-mime default <app> <type>`.
- **Step 6, no candidate (316 A).** If a detector recognized the format, the
  file is never read as a script: "cannot execute binary file", code 126. The
  message of 242 A waits for the Store catalog to list formats. Without a
  detector, step 7 applies as today.
- **Single instance (241 A).** A program launched by its path always starts a
  new instance, even for a single-instance app. That instance does not count as
  the app's single instance: an ordinary launch never brings it to the front.
  An app that does not accept this refuses the program (§4). No field is added
  to the manifest.

### 4. The received program and the refusal (313 A)

- In the launched app, `KazoProgram.Current` gives the `ProgramLaunch`
  (`Path`, `MediaType`, `Detail`, `Arguments`), or `null` for an ordinary
  launch.
- `KazoProgram.RefuseAsync(reason)` refuses the program. It is accepted until
  the app's first output on the shell's streams, and for 30 seconds at most
  after its launch. After that, it throws an `InvalidOperationException`.
  - A command refuses, then ends. Its exit code is ignored.
  - A windowed app refuses while it initializes, and the OS closes its window.
    So that window may appear for a moment.
- After a refusal, the shell writes a line to `syslog`, removes the candidate
  and resumes at step 5. When none is left, it shows the last reason and
  returns 126. Any text from an app or a detector is shown without control
  characters, on one line of 300 characters at most.
- Inside the OS, `AppLaunchRequest` carries the program, and the `Refused`
  status joins the results of a launch. None of this is in the SDK.
  `KazoProgram` also works in an app launched in a worker.

### 5. Associations (314 A)

- `KazoApps.SetDefaultHandlerAsync` accepts the `execute` action. For that
  action only, the chosen app may be a command.
- `xdg-mime default <app> <type>` sets `open` and `execute`, for those of these
  actions that the app declares for that type. `xdg-mime query default` still
  answers for `open`.
- Settings ▸ Associations shows `execute` separately, with commands among the
  choices.
- `KazoApps.GetFileTypeAsync(path)` gives the type of a file: the detectors
  first, then the `FileHandlers`. `xdg-mime query filetype` uses it, to answer
  like the shell.

## Dependencies

- **[ADR 0252](0252-terminal-shows-a-guest-program.md):** the Terminal as a
  program host, and the members added to the full-screen session.
- **[ADR 0253](0253-marked-sender-on-launch-and-open.md):** the marked sender.
  The route ships without it.
- **Store catalog (Os-x86 lot 2):** the message and the suggestion of 242 A.

## Rejected options

- **312 B, C:** ship `ProgramHost` with ADR 0252, or keep it internal. Step 2
  and its tests are part of ADR 0251.
- **313 B:** hide the window until the initialization ends. The window manager
  would have to change for a rare case. **313 C:** no refusal for windowed
  apps.
- **314 B, C:** an `--action` option specific to Kazo, or `xdg-mime` unchanged.
- **315 B, C:** code 130 after a cancellation, or the first candidate chosen
  automatically.
- **316 B, C:** read the file as a script anyway, or show the message of 242 A
  now.
- **317 A (recommended):** the order of the IDs, the same on every machine. The
  maintainer chose the installation order. **317 C:** ask every detector and
  refuse when they disagree.
- **318 B, C:** protect only the files that start with `#!`, or protect
  nothing.

## Task list

- [x] Declarations: definition, manifest, schema, serialization, validator,
  generator (`KOSAPP0037`), package
- [x] SDK: `IFormatDetector`, `FormatDetection`, `ProgramLaunch`,
  `KazoProgram`, `IKazoShellProgramHost`, `KazoApps.GetFileTypeAsync`
- [x] Installation date in `features.config` and order of the detectors
- [x] Detection outside any app context, with a time limit
- [x] Associations for `execute`, `xdg-mime` and Settings
- [x] Launch: received program, refusal, separate instance, worker
- [x] Shell route, "Open with" and log
- [x] French and English documentation, change entry
