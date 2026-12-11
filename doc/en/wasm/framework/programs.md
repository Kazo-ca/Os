> [Version française](../../../fr/wasm/framework/programs.md)

# Running a program by its path

`./setup.exe` or `./a.out`, typed in a shell, goes to the app that can run it.
This document describes what an app or a feature declares, and the APIs it uses
([ADR 0251](../dev/adr/0251-shell-route-to-execute-capable-apps.md),
[ADR 0289](../dev/adr/0289-shell-route-adjustments.md)).

Nothing changes for a double-click, "Open with" in the File Explorer,
`xdg-open` and `KazoApps.OpenFileAsync`: they use the `open` action.

## The route of `./file`

The shell follows these steps before it checks the execute bit and reads the
file as a script. The first one that takes the file decides.

1. **Shell script.** A file that starts with `#!`, or whose extension is `.sh`,
   `.bash` or `.hsh`, always stays with the shell.
2. **The app that started the shell**, if it gave a `ProgramHost`. A script run
   in that shell does not use this host. The Kazo Terminal gives one
   (`X86ProgramHost`, [ADR 0290](../dev/adr/0290-terminal-guest-program-adjustments.md) §5): it runs
   in the tab what Os-x86 accepts (a Windows console program today) and leaves
   everything else to the route.
3. **The format.** The features' detectors receive the first 64 bytes and the
   extension. If none answers, the type comes from the `FileHandlers` of the
   installed apps. If the extension contradicts the header, the file is refused
   (126).
4. **The apps and commands** that declare `execute` for that type or, if the
   type is unknown, for the extension.
5. **The choice**: the user's default app, then the machine's, otherwise the
   only candidate, otherwise the "Open with" window. The shell never asks in
   the terminal.
6. **The launch**, as a child of the shell and with its streams. The shell
   waits for the app to end. Ctrl+C stops it (130).

| Situation | Result |
|---|---|
| "Open with" is closed without a choice | nothing is launched, 126 |
| "Open with" cannot be shown (script, app without a window) | list of the candidates, `xdg-mime default` command, 126 |
| every candidate refuses the program | the last reason, 126 |
| a detector recognized the format, but no app runs it | "cannot execute binary file", 126; never read as a script |
| the only candidates require a role the user does not hold | "role required", 126 |
| nothing recognized the file | as before: execute bit, `#!`, script |

`syslog` keeps every decision: `exec route=host`, `exec route=execute` or
`exec route=refused`, with the reason.

## Declaring that an app runs a program

Add the `execute` action (`FileHandlerActions.Execute`) to your
`FileHandlers`:

```csharp
public override IReadOnlyList<FileHandler> FileHandlers =>
    [new("application/vnd.microsoft.portable-executable", [".exe"], ["open", "execute"])];
```

- A windowed app may combine actions.
- A command may declare `FileHandlers`, but only with the `execute` action.
- The entry point of a feature declares them in
  `FeatureEntryPoint.FileHandlers`.
- No app may declare `execute` for the scripts of the shell
  (`manifest.fileHandler.execute.script`).

Use a MIME type from freedesktop or IANA. ADR 0251 §3 sets those of Windows,
DOS and Linux programs.

## Receiving the program, or refusing it

The app receives the path of the program, then its arguments, like an
interpreter. `KazoProgram.Current` also gives its type; it is `null` for an
ordinary launch.

```csharp
if (KazoProgram.Current is { } program && !CanRun(program))
{
    await KazoProgram.RefuseAsync("This program needs a newer processor.");
    return 126;
}
```

- After a refusal, the shell tries the next candidate.
- An app may refuse until its first output on the shell's streams, and for 30
  seconds at most after its launch. After that, `RefuseAsync` throws an
  `InvalidOperationException`.
- A windowed app refuses while it initializes, and the OS closes its window.
  That window may appear for a moment.
- Each program has its own instance, even in a single-instance app. An ordinary
  launch never finds it.
- This also works in a worker.

## Recognizing a format

Only a feature declares detectors:

```csharp
public override IReadOnlyList<FormatDetector> FormatDetectors =>
    [new(typeof(ProgramDetector), ["application/x-dosexec", "application/x-executable"])];

public sealed class ProgramDetector : IFormatDetector
{
    public ValueTask<FormatDetection?> DetectAsync(
        ReadOnlyMemory<byte> header, string? extension, CancellationToken cancellationToken) =>
        ValueTask.FromResult(
            header.Span.StartsWith("\u007fELF"u8)
                ? FormatDetection.Of("application/x-executable", ProgramDetail.Elf)
                : null);
}
```

- `null` means "not mine": the next detector is asked.
  `FormatDetection.Mismatch(reason)` refuses a file whose extension contradicts
  its header.
- The class is concrete, in the feature's assembly, with a public parameterless
  constructor (`KOSAPP0037`). The OS creates one instance per page.
- The detector runs **outside any app context**: the SDK façades do not work
  there. Its answer depends only on what it receives. Two shells may call the
  same instance at once: keep no state.
- A detector that fails, takes more than 2 seconds or returns a type it does not
  declare is ignored, with a line in `syslog`. A loop without an `await` cannot
  be interrupted: the browser has a single thread.
- Detectors are asked in the installation order of their feature. Features built
  into the host come first, then those without a date. The OS keeps the date in
  the `[installed]` section of `/etc/kazoos/features.config`. An update keeps
  it, and removing the package forgets it. ADR 0289 §2 gives every case.

## Running programs yourself

An app that starts a shell (`shell.host`) can run the programs typed in it
itself, for example in a terminal tab:

```csharp
await using IKazoShell shell = await KazoShell.StartAsync(new KazoShellOptions { ProgramHost = this });

// IKazoShellProgramHost
public async ValueTask<int?> TryRunAsync(KazoShellProgram program, CancellationToken cancellationToken) =>
    IsConsoleProgram(program.Header.Span) ? await RunInThisTabAsync(program, cancellationToken) : null;
```

- `null` lets the OS look for another app. A number is the exit code.
- The call runs in the context of the app that started the shell.
- If the host throws, the shell shows the error and returns 1. No other app
  receives the program, since it may already have started.
- `KazoShellProgram.FullScreen` is `null` when the output is redirected.

## Choosing the default app

`execute` has its own default app, which may be a command:

- Settings ▸ File associations, the "Run in the terminal" row;
- "Always use this app" in the shell's "Open with" window;
- `xdg-mime default <app> <type>`, which sets `open` and `execute`, for those
  of these actions that the app declares;
- `KazoApps.SetDefaultHandlerAsync(type, app, "execute")`.

`KazoApps.GetFileTypeAsync(path)` gives the type of a file as the shell does,
with the app's rights. `xdg-mime query filetype` uses it. See
[`file-associations-api.md`](file-associations-api.md).

## Architecture

| Element | Project | Role |
|---|---|---|
| `FormatDetector`, `AppFormatDetectorManifest`, `FileHandlerActions`, `AppManifestValidator.Programs.cs` | `App.Abstractions` | Declarations, manifest (`formatDetectors`) and validation |
| `IFormatDetector`, `FormatDetection`, `ProgramLaunch`, `KazoProgram`, `IKazoShellProgramHost` | `AppSdk` | What apps and features use |
| `ProgramFormatService` | `Platform.Core/Programs` | Order of the detectors, call outside any context, time limit, declared type |
| `AppProgramGateway` | `Platform.Core/Programs` | Program of an instance and its refusal; watches the first output |
| `ShellProgramServices`, `IProgramChooser` | `Platform.Core/Programs` | What the shell uses; `OpenWithProgramChooser` (`Platform.Blazor`) shows "Open with" |
| `ShellInterpreter.Programs.cs` | `Platform.Core/Shell` | The route |
| `FileAssociationResolver.GetProgramHandlersAsync` | `Platform.Core/Intents` | Candidates and default app |
| `FeaturesConfigDocument` (`[installed]`) | `Platform.Core/Apps` | Installation date of a feature |

## Tests

- `ProgramManifestTests`, `FormatDetectorInspectorTests` and the schema
  fixtures cover the declarations.
- `ProgramFormatServiceTests` covers the order, the isolation and the failures
  of the detectors.
- `ShellInterpreterTests.Programs` covers the route, the scripts, the host and
  the refusals.
- `AppProgramGatewayTests` and `AppLifecycleOrchestratorTests` cover when an
  app may refuse, the separate instance and the refused window.
- `FeatureInstallDatesTests` and `AppPackageGatewayTests.FeatureDisable` cover
  the installation date.
- `XdgMimeCommandTests`, `FileAssociationsPanelTests`,
  `DialogCoordinatorTests` and `ProgramLaunchCodecTests` cover the rest.

The task list is in
[ADR 0289](../dev/adr/0289-shell-route-adjustments.md#task-list).
