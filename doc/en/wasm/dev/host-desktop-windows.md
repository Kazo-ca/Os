> [Version française](../../../fr/wasm/dev/host-desktop-windows.md)

# App windows on the computer's desktop

Work item `host-desktop/2-desktop-window` of the
[plan "app windows on the computer's desktop"](plans/host-desktop-plan.md), implementing
[ADR 0294](adr/0294-app-windows-on-the-host-desktop.md) §3, §4, §5 and §8, completed by work item
`host-desktop/4-always-on-top` (§1: always on top). It builds on the host
screens of the window manager ([`window-runtime-displays.md`](window-runtime-displays.md) §8), on
display surfaces ([`detached-display-windows.md`](detached-display-windows.md)) and on the window
portal ([`window-portal.md`](window-portal.md)).

## 1. Purpose

A main window of a Kazo OS app can leave in its own browser window and live on the computer's
desktop, next to other programs. It is the same app instance: its state (typed text, open
document) follows it, nothing is recreated. In the browser window, the app window fills the whole
space and loses the Kazo OS frame: the frame is the computer's.

Work item 2 ships the service and a button of the test panel (`--test-demo`). The menu entries,
the shortcut and the taskbar button come from work item `host-desktop/3-menus` (§7). Work item 4 adds the
"Always on top" mode and its own test button.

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

### Always on top (ADR 0294 §1)

`ShowAsync(window, HostDesktopMode.AlwaysOnTop)` shows the window in a **Document
Picture-in-Picture** window of the browser: a small window that stays in front of every other
window of the computer, without an address bar.

| | `HostDesktopMode.Window` | `HostDesktopMode.AlwaysOnTop` |
|---|---|---|
| Browser window | `window.open` (`openHost`) | `documentPictureInPicture.requestWindow` (`openPip`) |
| Host screen | `DisplayKind.HostWindow` | `DisplayKind.PictureInPicture` |
| Size at opening | remembered place, else the content area | the content area; the browser may shrink it |
| Place | remembered in `[host-windows]` | chosen by the browser, not remembered |
| Favicon | the app's icon | none (the browser shows none) |
| How many | one per app window | **one per tab** |

- **Detection**: `HostWindowLayer` calls `DetectSupportAsync` after `Start`;
  `IsAlwaysOnTopSupported` then says whether the browser has the API (`supportsPictureInPicture`
  of `displaySurfaces.js`: Chrome and Edge on a computer, Firefox 151 and later; not Safari, not
  phones). Without it, `CanShow(window, AlwaysOnTop)` is `false` and `ShowAsync` answers
  `Unavailable`; the menu entry of work item 3 is absent.
- **One at a time** (§8): the browser closes the tab's previous Picture-in-Picture window when it
  opens the next one. The service marks the window that was there (`AlwaysOnTop`) as ending before
  it asks, so that window's "closed" event is not handled twice; once the new one is open, the
  first window comes back into Kazo OS (screen it left, at its place). When the new window is
  refused, the first one stays.
- **Switching mode**: a window already outside can go to the other mode (`CanShow(window, mode)`
  is `true` for the mode it is not in). The new browser window opens, the app window moves to the
  new host screen, then the old host screen and its browser window are taken away. The screen it
  first came from (`Origin`) is kept for its return.
- **Return**: like the browser window. Closing the Picture-in-Picture window (its close button, or
  the browser's "back to tab" button) brings the app back; `ReturnAsync` closes it.
- **Apps that restart** (ADR 0295): the destination of the restart opens the Picture-in-Picture
  window during the OK click, on a `PictureInPicture` host screen.
- `requestWindow` is called before anything is awaited in the module (the user's gesture must still
  be there). A refusal (`NotAllowedError`) is `Blocked`, with the "window blocked" notification.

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

- `HostDesktopWindowService`: `Start`, `IsStarted`, `Windows`, `Find`, `CanShow` (with or without a
  mode), `ShowAsync` (with or without a mode), `ReturnAsync`, `Changed`, `DisposeAsync`;
  `DetectSupportAsync`, `IsAlwaysOnTopSupported`, `AlwaysOnTop` (work item 4).
- `HostDesktopMode` (`Window`, `AlwaysOnTop`).
- `HostDesktopWindow`: `WindowId`, `AppId`, `DisplayId`, `Origin`, `Surface`, `Geometry`, `Mode`.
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
  blocker, return, `beforeunload` confirmation; always on top: Picture-in-Picture host screen
  without icon or remembered place, browser without the API, module answering `unavailable`, one at
  a time (with the browser closing the first itself), blocked second window, switching between the
  two modes, app that restarts.
- `Kazo.Os.Platform.Core.Tests/Shell/ScreensSettingsTests.cs`: round trip of `[host-windows]` in a
  real file, refused app ids.
- `Kazo.Os.Platform.Blazor.Tests/WindowAnimationTests.cs`: the main window of a host screen has no
  frame.
- `Kazo.Os.UI.E2E.Tests/HostDesktopWindowTests.cs` (Chromium, `--test-demo`): the Text Editor goes
  out with its typed text, without frame, under its title and with a favicon, at the size of its
  content area; typing goes on outside; closing the browser window brings it back with its frame
  and text. The test panel button `#btn-test-host-desktop` takes the active window out. A second
  test sends it always on top (`#btn-test-always-on-top`): headless Chromium has Document
  Picture-in-Picture on `127.0.0.1` (a secure context), so the test checks the window alone without
  frame and without favicon, typing in it, and the return when it closes.
- `Kazo.Os.Platform.Blazor.Tests/Display/HostDesktopMenuTests.cs` (work item 3): entry present for
  a main window only, out then back through the entry and the shortcut, entry greyed out with the
  reason (ADR 0263), warning icon (ADR 0295), blocker, place of the entry in both title bar menus,
  placement entries disabled outside, taskbar button marked and browser window brought forward.
- `HostDesktopMenuTests.AlwaysOnTop.cs` (work item 4): "Always on top" only with the API, its place
  between the desktop entry and "Other screen", out always on top then to a window of its own
  through the menu, the shortcut both ways, nothing without the API, greyed entry and refusal for
  `canChangeScreen: false`, warning icon for an app that restarts.
- `Kazo.Os.Taskbar.Blazor.Tests/TaskbarWindowInteractionTests.cs`: a click on the button of a
  window that is out only activates it.
- `HostDesktopWindowTests.The_window_menus_the_taskbar_and_the_shortcut_send_the_window_out_and_back`
  (Chromium, without `--test-demo`): entry and shortcut shown in the window menu, out through the
  Maximize menu, button marked, back through the button's menu, then out and back with
  `Ctrl+Alt+Shift+Up`.
- `HostDesktopEndToEndTests` (work item 7, Chromium, no `--test-demo`): the whole journey with a
  person's gestures. Out with `Ctrl+Alt+Shift+Up`, browser window made 640 × 480, back; the next
  time it opens at 640 × 480 (`[host-windows]`); "Always on top" from the taskbar button's menu
  replaces the browser window; Kazo Paint sent always on top with `Ctrl+Alt+Shift+Down` brings the
  Text Editor back with its text (one at a time); "Close" in the taskbar menu closes the app and
  its Picture-in-Picture window.
- `TrimmedPublishTests.Trimmed_publish_shows_an_app_on_the_computers_desktop_and_always_on_top`
  (work item 7, `build/publish-trimmed.sh`): on the trimmed publish, out from the Maximize
  button's menu, favicon, text and keyboard outside, "Always on top" from the taskbar button's
  menu, back on close, no console error
  ([`trimmed-publish.md`](trimmed-publish.md)).
- SDK compatibility fixture (`Kazo.Os.SdkCompatibility.Tests`): apps compiled against the
  published SDKs still load; the series only adds members (default interface members on
  `IAppWindowGateway`), with no new fixture until the version is published.

A real trial in Chrome and Edge (several monitors, pop-up blocker) is left to Benoit, and so is a
trial of always on top in a desktop Chrome or Edge (the place and size chosen by the browser, the
"back to tab" button) and in Firefox 151 or later.

## 6. Tasks

- [x] Opening during the gesture, host screen added, portal to the surface.
- [x] Window frame hidden (`WindowHost.IsHosted`).
- [x] Title and favicon followed.
- [x] Content-area size at opening, place followed and remembered in `[host-windows]`.
- [x] Closing both ways.
- [x] Apps that restart: going out and return through `WindowRestartCoordinator`, `beforeunload` confirmation.
- [x] Unit tests and Chromium UI.E2E.
- [x] SDK API (work item 5).
- [x] Always on top: Document Picture-in-Picture, detection, one at a time, switching mode, return (work item 4).
- [x] Menu entries, shortcut, taskbar (work item 3, §7).

## 7. Menus, shortcut and taskbar (work item 3)

Work item `host-desktop/3-menus`, ADR 0294 §6 and the mark of §3.

### Entry of the three menus

The window menu (icon, `Alt+Space`), the Maximize right-click menu and the taskbar button's menu
get an entry just before "Other screen ▸", in the same group (`WindowMenuDefinitions.AddWindowEntries`):

| Where the window is | Entry (`data-menu-item`) |
| --- | --- |
| In a screen of Kazo OS | "Show on the computer's desktop" (`window.toggle-host-desktop`) |
| On the computer's desktop | "Bring back into Kazo OS" (`window.return-to-desktop`) |

- Only a main window with a taskbar button has the entry: not modal windows, dialogs or windows
  without a button. No entry either when `HostDesktopWindowService` is not started (phone, host
  without JavaScript).
- `canChangeScreen: false` (ADR 0263): the entry is greyed out and a greyed line under it gives the
  text of ADR 0263 (`window.host-desktop-unavailable`). A disabled entry opens no submenu, hence the
  line. The shortcut is refused with the ADR 0263 notification.
- `screenChange: "restart"` (ADR 0295): the entry carries the warning icon; choosing it opens the
  message box before the restart.
- Outside, the taskbar button's menu disables Maximize, Minimize, Move, Resize and Snap: the
  browser and the computer's system place the window. "Other screen ▸ Screen N" also brings the
  window back, to the chosen screen.
- Work item 4 adds, right after it, "Always on top" (`window.toggle-always-on-top`) when the
  browser has Document Picture-in-Picture (`HostDesktopWindowService.IsAlwaysOnTopSupported`),
  in Kazo OS or from a window of its own. A window that is always on top gets instead "Show on the
  computer's desktop" (`window.leave-always-on-top`), which moves it to a window of its own, and
  the first entry reads "Bring back into Kazo OS". Same rules: greyed out for
  `canChangeScreen: false` (the reason line above already says why), warning icon for an app that
  restarts. Without the API there is no such entry.

### Shortcut

Two actions set in `keybindings.config` (ADR 0095), `WindowKeyboardAction.ToggleHostDesktop` and `WindowKeyboardAction.ToggleAlwaysOnTop`:

| Key | `[linux]` | `[fallback]` |
| --- | --- | --- |
| `toggle-host-desktop` | `Super+Shift+Up` | `Ctrl+Alt+Shift+Up` |
| `toggle-always-on-top` | `Super+Shift+Down` | `Ctrl+Alt+Shift+Down` |

`toggle-host-desktop` takes the active window out, or brings it back when it is already out.
`toggle-always-on-top` (`WindowKeyboardAction.ToggleAlwaysOnTop`, work item 4) keeps it always on
top, or brings it back when it already is; without the API it does nothing. The key press is a
gesture: the browser accepts to open the window while it is handled. Craft apps reserve these keys
(`ReservedKeys.OsChords`) so the OS also gets them from their iframe.

Browser limit (seen in work item 7): `toggle-always-on-top` pressed **in a browser window of the
computer's desktop** cannot open the Picture-in-Picture window. The browser wants the gesture in
the tab that opens it (`requestWindow` needs an activation of the Kazo OS tab), and the
Picture-in-Picture window would close with the browser window that opened it. The request is
refused (`Blocked`) and the window stays where it is; "Always on top" in the taskbar button's menu,
in the tab, switches it. `toggle-host-desktop` pressed outside works: bringing a window back opens
nothing.

### Taskbar button

- `TaskbarWindowItem.IsOnHostDesktop` (true for a window of a host screen): class
  `is-on-host-desktop` (dashed border), `external-link` mark right of the title, accessible name
  completed with "on the computer's desktop".
- Click: the window is never minimized; `TaskbarCommandDispatcherAdapter.Activate` focuses it and
  brings its browser window forward (`IDisplaySurface.FocusAsync`). The browser may decline;
  nothing else changes then.

### API (`PublicAPI.Unshipped.txt`)

- `WindowKeyboardCommands.HostDesktop` (set by `DesktopShell`), `GetHostDesktopMenuItem`,
  `ToggleHostDesktopAsync`, and `WindowHostDesktopMenuItem` (`BringsBack`, `Label`, `Shortcut`,
  `IsEnabled`, `RestartsApp`, `MustStayOnScreen`).
- `WindowKeyboardAction.ToggleHostDesktop`.
- `TaskbarWindowItem.IsOnHostDesktop`.
- Work item 4: `WindowKeyboardCommands.GetAlwaysOnTopMenuItem`, `SwitchAlwaysOnTopAsync` (the menu
  entry), `ToggleAlwaysOnTopAsync` (the shortcut), `WindowAlwaysOnTopMenuItem` (`LeavesAlwaysOnTop`,
  `Label`, `Shortcut`, `IsEnabled`, `RestartsApp`, `MustStayOnScreen`), and
  `WindowKeyboardAction.ToggleAlwaysOnTop`.
