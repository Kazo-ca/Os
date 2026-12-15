> [Version française](../../../../fr/wasm/dev/adr/0295-apps-that-restart-to-change-screen.md)

# ADR 0295: apps that restart to change screen or window

## Status

Accepted on 2026-12-10: Benoit answered Q4 = B with his details (warning icon in the menu, OS
Ok/Cancel message box, recorded context, state slot, same rule for multi-monitor), Q7 = B (the
OS relaunches the app) and Q8 = B (new manifest key). Series `host-desktop/base`, work item 6
of the [plan](../plans/host-desktop-plan.md).

- **Completes:** [ADR 0263](0263-windows-that-stay-on-their-screen.md) (windows that stay on
  their screen), without changing it, and [ADR 0294](0294-app-windows-on-the-host-desktop.md)
  (app windows on the computer's desktop).
- **Builds on:** [ADR 0178](0178-extended-screens-in-display-surfaces.md) (portal),
  [ADR 0179](0179-per-screen-taskbars-and-other-screen-menus.md) ("Other screen" menu) and
  [ADR 0183](0183-drag-a-window-between-screens.md) (dragging between screens).

## Context

- The browser always reloads an `<iframe>` moved into another document. An app that runs in an
  iframe (the Craft apps: Kazo Word, Spreadsheets, Pdf, Fig, Photo, Deck, Vector) then loses
  its open document and everything that is not saved.
- ADR 0263 therefore forbade these apps to change screen (`window.canChangeScreen: false`): the
  "Other screen" entry is greyed out.
- With ADR 0294, the same limit would keep these apps from going out to the computer's desktop.
  Benoit wants them to be able to, and to change screen through the menu too, while warning the
  user about what is lost.
- In a real system, an app that cannot follow a change (of graphical session, of display
  adapter) is closed and relaunched with its arguments; session managers let it save a state
  before and hand it back after.

## Decision

### 1. A new declaration (Q8 = B)

- `WindowOptions.ScreenChange` (`window.screenChange` in `manifest.json`), of type
  `WindowScreenChange`: `Move` (the default, not written: the portal moves the window) or
  `Restart` (`"restart"`: the app must restart to change screen or browser window).
- `window.canChangeScreen: false` keeps the meaning of ADR 0263: the window never changes
  screen, and it does not go out to the computer's desktop either (greyed entries with the same
  text). It wins over `screenChange`.
- An older OS version refuses a manifest that contains an unknown key: an app that declares
  `screenChange` requires the OS version that brings it (`sdkCompatibility.minimumVersion`).
  The seven Craft apps therefore stay blocked until their next release, where they replace
  `canChangeScreen: false` with `screenChange: "restart"`.
- The declaration can also change at run time through `IAppWindowGateway.SetOptionsAsync`, like
  the other options of ADR 0234.

### 2. When the rule applies

For a `Restart` window, every change of document is a restart:

| Path | Behaviour |
| --- | --- |
| Menu "Other screen ▸ Screen N", "New screen" | Allowed, with the warning (§3). |
| "Show on the computer's desktop", "Always on top", "Bring back into Kazo OS" | Allowed, with the warning. |
| Screen and computer-desktop shortcuts | Allowed, with the warning. |
| The same requests through the SDK (`ShowOnHostDesktopAsync`, `ReturnToDesktopAsync`) | Allowed, with the warning; `Cancelled` if the user refuses. |
| Dragging the window to another screen | Refused, as in ADR 0263: no outline on the other screen, and the notification says to use the menu. |
| Launch from the Start menu of a secondary screen | The window opens directly on that screen: nothing is moved. |
| Screen closed, monitor unplugged, browser window closed | Forced restart on screen 1, with no possible warning (§5). |

A `Move` window does not change at all.

### 3. Warning (Q4 = B)

- In the menus, every entry that restarts the app carries a warning icon.
- A click opens an OS message box, modal to the window, with the warning icon and the **OK**
  and **Cancel** buttons (Cancel by default):
  "<App> must restart to change place. Everything that is not saved will be lost."
- **Cancel** does nothing. **OK** starts the restart (§4). The click on OK is the gesture the
  browser requires to open a window: the destination window is opened during that click, before
  the app is closed. If the browser refuses it, the app stays open and the "window blocked"
  notification is published.

### 4. Restart (Q7 = B)

1. The OS notifies the app (`RestartRequested`) and gives it 3 seconds to leave its state (§6).
   An app that does not answer is restarted anyway.
2. The OS records the app's **context**: its identifier and entry point, its launch arguments,
   its last opened file and the last state it left.
   - The last opened file is the one the app announced (`SetCurrentDocumentAsync`), otherwise
     the last file the OS handed to it: a file passed at launch ("Open with"), or chosen in an
     OS Open or Save dialog.
3. The OS closes the instance, without its "save?" question: the user already accepted.
4. The OS relaunches the app at the new place, with the size of its old window:
   - with its launch arguments;
   - if the last opened file is not already in those arguments, with that file in place of the
     original file, like an "Open with". An app that does nothing special thus reopens its last
     file;
   - with a `WindowRestartContext` the new instance can read (§6).
5. If the relaunch fails, the OS shows the usual launch error; the app is closed.

### 5. Forced restart

When the screen or the browser window goes away without going through the OS, the app is
relaunched on screen 1 with its context and the **last state it left**; the OS cannot wait for
it. To limit losses:

- a `Restart` app leaves its state whenever it changes, not only on request;
- the desktop window of a `Restart` app asks for the browser's confirmation when it closes
  (`beforeunload`), where the browser allows it. "Always on top" does not allow it.

### 6. SDK API

On `IAppWindowGateway` (and `WindowAppBase`), with default implementations:

| Member | Role |
| --- | --- |
| `SetRestartStateAsync(state)` | Leaves or replaces the window's state (opaque bytes). Empty or `null` clears it. At any time. |
| `SetCurrentDocumentAsync(path)` | Announces the current file; `null`: none. |
| `RestartRequested` | Asynchronous callback before an accepted restart, with its reason; the app leaves its state there. |
| `RestartContext` | `null` for an ordinary launch; otherwise `WindowRestartContext(Reason, Arguments, LastOpenedFile, State)`. |

- `WindowRestartReason`: `ScreenChange`, `HostDesktop`, `ReturnToDesktop`, `ScreenClosed`.
- The state is kept in memory only, never written to disk, limited to 16 MiB (a bigger state is
  refused and the old one stays). It is cleared when the app closes normally and at the end of
  the session. It is only handed to the relaunched instance of the same app.
- No capability: the app only leaves and reads its own state.
- The API goes into `PublicAPI.Unshipped.txt` with that of ADR 0294.

## Consequences

- An iframe app released with `screenChange: "restart"` changes screen and goes out to the
  computer's desktop; with no other work, it reopens its last file. With the API, it can give
  back an unsaved document.
- The Craft module ([ADR 0259](0259-shared-craft-app-host-module.md)) can leave the state for
  all Craft apps; that is work for its repository and the apps' repositories, tracked by `TODO`
  issues, after the OS release.
- The text of the refused-drag notification changes for `Restart` windows.
- The docs of ADR 0263 (`other-screen-menus.md`, SDK guide, Craft port guide) are updated by
  work item 6.

## Verification

- Unit tests: reading and writing `window.screenChange`, priority of `canChangeScreen`, menu
  entries (icon, greyed), message box (OK, Cancel), recorded context (arguments, announced file,
  file handed by the OS), relaunch with the last file, state (leave, replace, limit, clear),
  forced restart, default gateway.
- UI.E2E: an iframe test app changes screen through the menu, the warning shows, Cancel changes
  nothing, OK relaunches the app on screen 2 with its file and state; screen 2 closed, the app
  returns to screen 1 with the last state it left.
- SDK compatibility: `PublicAPI.Unshipped.txt`, compatibility fixture.

## Tasks

- [x] ADR.
- [x] `WindowOptions.ScreenChange`, manifest, `WindowFrame`, `WindowRuntime`.
- [x] Menus, message box, drag notification.
- [x] Context, relaunch, forced restart.
- [x] SDK API, docs, tests (work item 6, [`restarting-apps.md`](../restarting-apps.md)).
- [ ] `TODO` issues in the Craft apps' and the Craft module's repositories.
