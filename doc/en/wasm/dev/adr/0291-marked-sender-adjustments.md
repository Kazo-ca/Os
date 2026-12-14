> [Version française](../../../../fr/wasm/dev/adr/0291-marked-sender-adjustments.md)

# ADR 0291: marked sender, adjustments made while implementing ADR 0253

## Status

Accepted on 2026-12-02.

- **Work item:** `feature/27-marked-sender` (`feature/base` series).
- **Adjusts:** [ADR 0253](0253-marked-sender-on-launch-and-open.md) §1 (where the app
  reads its sender, how the OS tells `Desktop` from `App`, the `AppId` of the parts of
  the OS that are not apps) and §2 (what `/var/log/syslog` receives, what the user's
  journal receives). The rest of ADR 0253 applies as written.
- **Decisions:** questions 340 to 345, asked before the code. The maintainer's answer:
  "Ok, toutes A" (all A).

## Context

Comparing ADR 0253 with the code of `feature/base` (7c270b9c) left six points open:

- The ADR has the app read its sender from `IAppExecutionContext.Intent?.Sender`. But a
  plain launch has no intent: `Intent` is `null`, as documented
  (`WindowAppBase.LaunchIntent` relies on it). The ADR also says that an app launched
  without an intent has `Sender.Kind = Desktop`.
- The file explorer and the desktop are apps. They open a file or a `.desktop`
  shortcut through the SDK, like any app. The dispatcher only knows `CallerAppId`.
- The Start menu, the taskbar and the mobile home screen are not apps. The code
  already used `org.kazoos.shell` as the sender of the host's intents.
- Every command typed in the terminal (`ls`, a pipeline stage) is a launch too.
  Writing "every launch" to `syslog` would fill the log.
- An app can run a command line through `ExecuteCommandIntent`, in a non-interactive
  shell (ADR 0050).
- The user's journal (ADR 0254) kept the sender's id, without its kind.

## Decision

### 1. Where the app reads its sender (340 A)

- `IAppExecutionContext.Sender` (`KazoIntentSender?`, a default interface member) is
  set by the OS at **every** launch, even without an intent.
  `TerminalExecutionContext.Sender` repeats it for a command.
- `AppIntentDelivery.Sender` carries the sender of every delivered intent: at launch
  (`Intent`) or to an instance already open (`IntentReceived`, second activation
  included).
- `Intent` stays `null` for a plain launch.
- `AppIntentDelivery.SenderAppId` stays, and returns `Sender.AppId` once the OS has
  marked the sender (ADR 0253 §3).
- `KazoIntentSender(AppId, UserId, Kind)` and `KazoIntentSenderKind` (`App`, `Shell`,
  `Desktop`, `Notification`, `System`) live in `Kazo.Os.App.Abstractions`. `KindName`
  gives the name written in the logs, and `ToString()` gives `kind:appId`.

### 2. `Desktop` or `App` (341 A)

`AppIntentDispatcher.SurfaceAppIds` lists the OS's surface apps: `org.kazoos.desktop`
and `org.kazoos.file-explorer`. A request from them is `Desktop`, with their id. Any
other request through the SDK is `App`. Nothing comes from the caller: a `--from=` or
`--sender=` argument has no effect.

### 3. The parts of the OS that are not apps (342 A)

- `Desktop:org.kazoos.shell` (`KazoIntentSender.ShellAppId`): the Start menu, the
  taskbar, the mobile home screen, the start of the desktop and the file menu
  (`FileContextMenuLauncher`).
- `System:org.kazoos.system` (`KazoIntentSender.SystemAppId`): automatic start,
  services, a web app woken by a request, the `?autolaunch=` link. It is also what the
  orchestrator puts on any request that arrives without a sender.
- `Notification` carries the app that posted the notification
  (`Notification.SourceAppId`, decision 246 A).
- `Shell` carries the app that holds the shell: the app that started it through
  `KazoShell`, otherwise the host app (the Terminal).

### 4. What `syslog` receives (343 A)

The orchestrator writes `apps: launched <app> by <kind>:<appId> user=<id>` at every
launch, or `apps: activated …` when an instance already open receives the request. It
skips a command (a `Terminal` app) launched by a shell with no program: windows,
services and `./x.exe` (ADR 0251) are written, `ls` is not.

### 5. `ExecuteCommandIntent` (344 A)

The commands of the line carry `Shell` with the id of the app that asked: the one
whose context holds the shell, or, for a detached shell, `request.CallerAppId`. Like a
command typed in the terminal, they do not go to `syslog`.

### 6. The user's journal (345 A)

An event written by an app carries `sender` (the id) and `sender-kind` (`app`,
`shell`, `desktop`, `notification`, `system`). Both keys are reserved to the OS.
`KazoUserEventEntry.SenderKind` reads it back.

### 7. What does not change (ADR 0253 §2-3)

The `Sender` enters no permission decision. `apps.launch` stays the only permission
checked; a surface app without `apps.launch` is refused like any other.

## Rejected options

- **340 B:** an intent on every launch. `Intent` would never have been `null` again,
  and an app that tests it would have believed an intent called it.
- **341 B:** every SDK call is `App`. A double-click in the file explorer would have
  been `App:org.kazoos.file-explorer`. **341 C:** a "user gesture" parameter supplied
  by the caller, hence forgeable.
- **342 B:** `Desktop:org.kazoos.desktop` for everything from the host, and `System`
  with the id of the launched app.
- **343 B:** every launch, commands included. **343 C:** windows and services only.
- **344 B:** `App` with the id of the app that asked.
- **345 B:** the id only.

## Consequences

- SDK (`PublicAPI.Unshipped.txt`): `KazoIntentSender`, `KazoIntentSenderKind`,
  `AppIntentDelivery.Sender`, `IAppExecutionContext.Sender`,
  `TerminalExecutionContext.Sender`, `KazoUserEventProperties.SenderKind`,
  `KazoUserEventEntry.SenderKind`. They are additions, with a default member for the
  interface: an app compiled before this change runs without being rebuilt.
- Platform: `AppLaunchRequest.Sender`, `AppIntentDispatcher.SenderOf` and
  `SurfaceAppIds`, `AppLifecycleOrchestrator` (mark and log), `ShellSession` (sender
  of its commands), the Blazor host (`ShellLaunchSender`), the worker codec (`sd`).

## Task list

- [x] SDK: `KazoIntentSender`, `KazoIntentSenderKind`, `AppIntentDelivery.Sender`
  (`SenderAppId` as an alias), `IAppExecutionContext.Sender`,
  `TerminalExecutionContext.Sender`, `sender-kind` in the user's journal
- [x] Dispatcher: `SenderOf`, `SurfaceAppIds`, a sender on every launch and every
  intent, starting a service
- [x] Orchestrator: `MarkSender`, the context's and the intent's `Sender`, second
  activation, the `apps:` line of `syslog`
- [x] Shell: `Shell` and the host app on its launches, the detached shell of
  `ExecuteCommandIntent`
- [x] Blazor host: Start menu, mobile, desktop, notifications; file menu
- [x] Workers: the sender in the start message and in the intent
- [x] Unit tests
- [x] Documentation in French and English, change entry
