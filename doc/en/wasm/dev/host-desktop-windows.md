> [Version française](../../../fr/wasm/dev/host-desktop-windows.md)

# App windows on the computer's desktop

Work item `host-desktop/2-desktop-window` of the
[plan "app windows on the computer's desktop"](plans/host-desktop-plan.md), implementing
[ADR 0294](adr/0294-app-windows-on-the-host-desktop.md) §3, §4, §5 and §8. It builds on the host
screens of the window manager ([`window-runtime-displays.md`](window-runtime-displays.md) §8), on
display surfaces ([`detached-display-windows.md`](detached-display-windows.md)) and on the window
portal ([`window-portal.md`](window-portal.md)).

## 1. Purpose

A main window of a Kazo OS app can leave in its own browser window and live on the computer's
desktop, next to other programs. It is the same app instance: its state (typed text, open
document) follows it, nothing is recreated. In the browser window, the app window fills the whole
space and loses the Kazo OS frame: the frame is the computer's.

The "On the computer's desktop" menu entries, shortcuts and the taskbar come in work item
`host-desktop/3-menus`. This work item ships the service and a button of the test panel
(`--test-demo`).

## 2. Architecture

| Piece | Role |
|---|---|
| `HostDesktopWindowService` (`Platform/Kazo.Os.Platform.Blazor/Display/`) | Takes a window out, brings it back, follows both sides. One instance per session scope, registered in `EcosystemServiceCollectionExtensions`. |
| `HostWindowLayer.razor` | Rendered in `DesktopShell`, after `ScreenLayer`: one `DisplaySurfaceContent` per window outside, holding a `DesktopArea` of the host screen. Starts the service on its first render (the phone shell never starts it). |
| `DisplaySurfaceService.OpenHostSurfaceAsync` | Opens the browser window (`openHost` of `displaySurfaces.js`), at the remembered size or at the size of the window's content area. |
| `displaySurfaces.js` | `openHost` (opening, icon, place tracking), `setIcon` (favicon), polling of `screenX`/`screenY`/`innerWidth`/`innerHeight` every second to `OnSurfaceGeometry`. |
| `WindowHost.IsHosted` | Hides the Kazo OS frame (title bar, borders, handles) and stretches the window over the whole surface. `DesktopArea` sets it on the main window of a host screen; a modal window opened there keeps its frame. |
| `ScreensSettings.HostWindowsDocument` | Reads and writes the `[host-windows]` section of `screens.config`. |

### Going out (`ShowAsync`)

1. Refused (`Refused`) when the window is not a Kazo OS main window: modal (`OwnerModal` or has an
   owner), no taskbar button, `canChangeScreen: false` (ADR 0263), not on a user screen, or already
   outside. `Unavailable` when the service is not started.
   For an app that restarts (ADR 0295), `Cancelled` when the user declines the warning.
2. The remembered place of the app is read (`host-windows.<app id>`).
3. The browser window is opened **during the user's gesture**. When the pop-up blocker refuses,
   `Blocked` and a notification; the window stays where it was.
4. `AddDisplayCommand(WindowRuntime.NextHostDisplayId, …, DisplayKind.HostWindow)`, then
   `MoveWindowToDisplayCommand` and `FocusWindowCommand`. The portal moves the window's element
   into the host screen's layer, rendered in the surface.

### Following

- `WindowTitleChangedEvent`: the browser window's title follows (including the "*" mark).
- `WindowIconChangedEvent`: the favicon follows the window's icon (`setIcon`, falling back to the
  Kazo OS favicon, also when the image does not load).
- The browser window's place is read every second; on every change (at least 200 × 150), it is
  written to `[host-windows]`.

### Closing both ways (§8)

- The user closes the browser window: the app window comes back to the screen it left when it
  still exists, otherwise to screen 1, at its former place; the host screen is removed.
- The app closes its window (`WindowClosedEvent`), the window changes screen, or the host screen is
  removed: the browser window closes.
- The Kazo OS tab closes: the browser closes the windows it opened.
- `ReturnAsync` brings the window back and closes the browser window.

### Apps that restart (ADR 0295)

An app with `screenChange: "restart"` (`WindowRuntime.RestartsToChangeScreen`) does not go
through the portal: its iframe would reload empty. See [`restarting-apps.md`](restarting-apps.md).

- **Going out**: `WindowRestartCoordinator.RestartAsync(window, destination, WindowRestartReason.HostDesktop)`.
  After OK in the warning, the destination opens the browser window during that click and adds an
  empty host screen; the app restarts there (a main window created on an empty host screen enters
  it). Cancel, blocker or a browser window closed meanwhile: the empty screen is removed, the
  browser window closed, the app stays where it was.
- **Closed by the user**: the browser window asks the browser's confirmation (`beforeunload`,
  `DisplaySurfaceService.SetCloseGuardAsync`, ADR 0295 §5); the OS closing it never asks. Once
  closed, the host screen is removed and the coordinator restarts the app on screen 1 without
  warning (`ScreenClosed`).
- **Return** (`ReturnAsync`): `RestartAsync(…, WindowRestartReason.ReturnToDesktop)` to the origin
  screen when it still exists, screen 1 otherwise; the old window closing closes the browser
  window.

Steps are queued one at a time (`Enqueue`), so a closing that arrives during an opening does not
cross it.

## 3. `[host-windows]` section of `screens.config`

```ini
[host-windows]
org.kazoos.text-editor = 120,80,900,640
```

One line per app: left, top, width, height of the browser window on the computer's desktop. Since
the keys are app ids, the fixed `screens` schema cannot list them: the service reads and writes
through `ScreensSettings.HostWindowsDocument(ids)`, which adds one key per requested id to the
schema. Known consequence: the screen service, which reads `screens.config` with the fixed schema,
logs a warning `unknown key 'host-windows.<id>' ignored`; it has no effect.

## 4. Public API

- `HostDesktopWindowService`: `Start`, `IsStarted`, `Windows`, `Find`, `CanShow`, `ShowAsync`,
  `ReturnAsync`, `Changed`, `DisposeAsync`.
- `HostDesktopWindow`: `WindowId`, `AppId`, `DisplayId`, `Origin`, `Surface`, `Geometry`.
- `HostDesktopOpenStatus` (`Opened`, `Blocked`, `Unavailable`, `Refused`, `Cancelled`) and `HostDesktopOpenResult`.
- Apps reach it through the SDK (`IAppWindowGateway`, `WindowAppBase`, work item 5):
  [`window-model.md`](../framework/window-model.md) §8. The gateway turns `Refused` into `Unavailable`.
- `HostWindowLayer` (`HostContent` parameter).
- `DisplaySurfaceService.OnSurfaceGeometry` (`[JSInvokable]`).
- `WindowHost.IsHosted`.
- `ScreensSettings.HostWindowsGroup`, `HostWindowsDocument`, `HostWindowQualifiedKey`,
  `ReadHostWindowGeometry`.

## 5. Tests

- `Kazo.Os.Platform.Blazor.Tests/Display/HostDesktopWindowServiceTests.cs`: going out and host
  screen, refusals, blocker, remembered and written place, followed title and icon, closing on both
  sides, return to screen 1 when the origin screen is gone; app that restarts: going out, Cancel,
  blocker, return, `beforeunload` confirmation.
- `Kazo.Os.Platform.Core.Tests/Shell/ScreensSettingsTests.cs`: round trip of `[host-windows]` in a
  real file, refused app ids.
- `Kazo.Os.Platform.Blazor.Tests/WindowAnimationTests.cs`: the main window of a host screen has no
  frame.
- `Kazo.Os.UI.E2E.Tests/HostDesktopWindowTests.cs` (Chromium, `--test-demo`): the Text Editor goes
  out with its typed text, without frame, under its title and with a favicon, at the size of its
  content area; typing goes on outside; closing the browser window brings it back with its frame
  and text. The test panel button `#btn-test-host-desktop` takes the active window out.

A real trial in Chrome and Edge (several monitors, pop-up blocker) is left to Benoit.

## 6. Tasks

- [x] Opening during the gesture, host screen added, portal to the surface.
- [x] Window frame hidden (`WindowHost.IsHosted`).
- [x] Title and favicon followed.
- [x] Content-area size at opening, place followed and remembered in `[host-windows]`.
- [x] Closing both ways.
- [x] Apps that restart: going out and return through `WindowRestartCoordinator`, `beforeunload` confirmation.
- [x] Unit tests and Chromium UI.E2E.
- [x] SDK API (work item 5).
- [ ] Menu entries, shortcuts, taskbar (work item 3).
