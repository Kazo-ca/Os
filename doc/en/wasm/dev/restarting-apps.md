> [Version française](../../../fr/wasm/dev/restarting-apps.md)

# Apps that restart to change screen

Work item `host-desktop/6-restarting-apps` of the [host-desktop plan](plans/host-desktop-plan.md),
[ADR 0295](adr/0295-apps-that-restart-to-change-screen.md). Completes [ADR 0263](adr/0263-windows-that-stay-on-their-screen.md)
(windows that stay on their screen) and [ADR 0294](adr/0294-app-windows-on-the-host-desktop.md)
(windows on the computer's desktop).

## 1. Purpose

A window that changes screen moves into another browser document
([`window-portal.md`](window-portal.md)): an `<iframe>` inside it reloads and loses everything.
An iframe app (the Craft apps) therefore declared `canChangeScreen: false`. With
`screenChange: "restart"`, it can change screen: the OS **closes it and launches it again** at
its new place, after warning the user, like a session manager restarting a client that cannot
follow a change of display.

## 2. For the app

Manifest (`AppDefinition.Window`):

```csharp
public override WindowOptions? Window => new()
{
    ScreenChange = WindowScreenChange.Restart, // "screenChange": "restart"; "move" by default
};
```

- `screenChange` is written in the manifest only when it is `"restart"`: an existing manifest
  stays byte-identical.
- `canChangeScreen: false` still wins: the window stays on its screen and nothing restarts.
- No capability: the app deposits and reads back only its own state.

API (`WindowAppBase`, or `IAppWindowGateway`, with default implementations):

| Member | Role |
| --- | --- |
| `RestartContext` | `null` for an ordinary launch; otherwise `WindowRestartContext(Reason, Arguments, LastOpenedFile, State)`. |
| `SetRestartStateAsync(state)` | Deposits or replaces the state (opaque bytes, at most 16 MiB: `WindowRestartContext.MaxStateBytes`). Empty clears it. `false` when refused. |
| `SetCurrentDocumentAsync(path)` | Announces the current file (absolute path); `null`: none. |
| `OnRestartRequestedAsync(reason, ct)` | (`WindowAppBase`, virtual) called before an accepted restart; the app deposits its state there. The OS waits at most 3 seconds. |
| `RestartRequested` | (`IAppWindowGateway`) the same callback, for an app without `WindowAppBase`. |

`WindowRestartReason`: `ScreenChange` (Other screen), `HostDesktop` and `ReturnToDesktop`
(computer's desktop, work items 2 and 3), `ScreenClosed` (screen gone, §4).

A `Restart` app deposits its state **when it changes**, not only in `OnRestartRequestedAsync`:
when a screen goes away, the OS cannot wait for it.

## 3. What the user sees

| Action | `Move` window | `Restart` window |
| --- | --- | --- |
| "Other screen ▸ Screen N", "New screen" | Moves the window. | Entries marked with the warning icon (`triangle-alert`), OS message box. |
| Screen shortcuts (`Ctrl+Alt+Shift+Left/Right`) | Moves the window. | Same message box. |
| Dragging the window to another screen | Moves the window. | Refused; notification: "To send “App” to another screen, use “Other screen” in its window menu: the app restarts there." |

Message box: title = app name, warning icon, OK and Cancel,
"“App” must restart to change place. Anything not saved will be lost."
Cancel (or Escape) changes nothing. "New screen" opens the screen only after OK, during the click.

## 4. Restart

`WindowRestartCoordinator.RestartAsync(window, destination, reason)`:

1. Main window of the instance; one restart at a time per instance.
2. Warning (`IWindowRestartHost.ConfirmAsync`); Cancel stops everything.
3. Destination (the chosen screen, or `ScreenService.OpenScreenAsync()` during the click); a
   refusal by the browser leaves the app open.
4. The app's `RestartRequested`, at most 3 seconds (`RestartNoticeTimeout`); an exception is
   logged and the restart goes on with the last deposited state.
5. Context noted: the instance's arguments, last opened file, last state.
6. Close without the app's "Save?" question (`WindowCloseCoordinator`).
7. New launch (`DesktopShell.LaunchAsync`) on the target screen; as soon as the process exists,
   the context is handed to the new instance (`WindowRestartRegistry.HandOver`).
8. The new window takes the size of the old one, or the maximized state.

Last opened file: the one the app announced, otherwise the last file the OS gave it through its
Open and Save dialogs (`FileDialogCoordinator.FileGiven`); the most recent wins. It replaces the
first argument when that one is an absolute path (the launch file, ADR 0050), otherwise it is
put first; already present, nothing changes.

**Forced restart**: when a screen goes away without the OS (browser window closed, monitor
unplugged), the runtime brings its windows back to screen 1; the coordinator then relaunches on
screen 1, **without warning**, each `Restart` app that was there, with its last deposited state.

## 5. Architecture

| Piece | Role |
| --- | --- |
| `WindowOptions.ScreenChange`, `WindowScreenChange` (App.Abstractions) | Manifest key `window.screenChange` (schema v1). |
| `WindowFrame.RestartsToChangeScreen`, `MovesBetweenScreens` (Windowing.Abstractions) | Frame flag; `WindowLaunchCoordinator.ToFrame` reads it from the manifest. |
| `WindowRuntime.RestartsToChangeScreen(id)` | True when the whole modal family may change screen and one of its windows restarts. `MoveWindowToDisplayCommand` then refuses the move. A main window created on an empty host screen enters it at once (relaunch on the computer's desktop). |
| `WindowKeyboardCommands.MoveToScreenAsync`, `RestartOnScreen` | The menu and the shortcuts go through the restart routine; without a routine, refusal and notification. |
| `WindowRestartCoordinator`, `IWindowRestartHost` | The restart (§4); `DesktopShell` gives the host (`DesktopWindowRestartHost`). |
| `WindowRestartRegistry` | Per instance: state, announced or given file, callback, handed-over context. Forgets an instance when its last window closes. In memory only. |
| `AppWindowGatewayFactory` | Connects the app's API to the registry, by instance id. |

## 6. Limits

- The OS message box has no default button: Escape and closing mean Cancel, Enter follows the
  focus.
- Going to the computer's desktop (`HostDesktop`, `ReturnToDesktop`) and the `beforeunload`
  confirmation of its window are done by work item 2
  ([`host-desktop-windows.md`](host-desktop-windows.md)); their menu entries come with work
  item 3.
- The Craft apps keep `canChangeScreen: false` until their repository moves to
  `screenChange: "restart"` after the OS is published (`TODO` issues).

## 7. Tests

- `Tests/Kazo.Os.App.Abstractions.Tests/Serialization/AppManifestJsonSerializerTests.cs`:
  `screenChange` written only for `restart`, round trip.
- `Tests/Kazo.Os.Windowing.Core.Tests/WindowRuntimeRestartTests.cs`: move refused,
  `canChangeScreen` wins, modal of the family, creation on an empty host screen.
- `Tests/Kazo.Os.Platform.Blazor.Tests/RestartingAppsTests.cs`: frame flag, menus and
  shortcuts, refusal without a routine, "New screen" only after OK, Cancel, relaunch with
  arguments, file, state and size, maximized state, refused destination, 3-second delay, forced
  restart, last file in the arguments, registry (copy, limit, clearing, forgetting, handing
  over), gateway.

## 8. Tasks

- [x] `WindowOptions.ScreenChange`, manifest, `WindowFrame`, `WindowRuntime`.
- [x] Menus, message box, drag notification.
- [x] Context, relaunch, forced restart.
- [x] SDK API, docs, unit tests.
- [ ] UI.E2E with an iframe test app (#668).
- [x] Craft apps and Craft module: `TODO` issues (#662 and one issue per Craft app repository).
