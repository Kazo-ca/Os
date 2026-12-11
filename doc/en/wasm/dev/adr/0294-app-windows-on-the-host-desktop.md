> [Version française](../../../../fr/wasm/dev/adr/0294-app-windows-on-the-host-desktop.md)

# ADR 0294: app windows on the computer's desktop (browser window and picture-in-picture)

## Status

Accepted on 2026-12-10: Benoit answered Q1 = C (both modes), Q2 = A, Q3 = A, Q5 = B (SDK API
in this series), Q6 = A and Q9 = A (no capability). His answer to Q4 (iframe apps allowed, with
a warning) is the subject of [ADR 0295](0295-apps-that-restart-to-change-screen.md). Series `host-desktop/base`, plan
[`host-desktop-plan.md`](../plans/host-desktop-plan.md).

- **Builds on:** [ADR 0078](0078-detached-display-windows.md) and
  [ADR 0081](0081-detached-display-windows-adjustments.md) (display surfaces),
  [ADR 0178](0178-extended-screens-in-display-surfaces.md) (window manager screens, portal),
  [ADR 0179](0179-per-screen-taskbars-and-other-screen-menus.md) ("Other screen" menus) and
  [ADR 0180](0180-screen-service-placement-and-memory.md) (remembered places).
- **Completes:** [ADR 0184](0184-screens-administration-sdk.md) (screens in the SDK) and
  [ADR 0234](0234-window-styles-inspired-by-winforms.md) (window options).

## Context

- Benoit (2026-12-09) wants to show a Kazo OS application on the computer's desktop, outside
  the OS tab: in a new browser window, or in picture-in-picture, with the application's icon if
  possible, reusing the multi-monitor work.
- OpenUU (remote desktop, MIT licence) does both in its web client: one `window.open` window
  in `popup` mode per app, and one Document Picture-in-Picture window at a time. Its window
  carries the app's title and a favicon redrawn with the app's icon.
- Kazo OS already has the mechanism. A display surface is a same-origin browser window where
  the main instance draws (ADR 0078, ADR 0081). The portal moves a window's element into
  another document without recreating the app (ADR 0178 §3). Only the Browser's page and the
  secondary screens use them.
- Document Picture-in-Picture opens an always-on-top window with no address bar, one per tab.
  Desktop Chrome and Edge have it, Firefox since version 151; Safari and phones do not. The
  site does not choose its place.
- An iframe moved into another document reloads (ADR 0263).
  [ADR 0295](0295-apps-that-restart-to-change-screen.md) handles that case.

## Decision

### 1. Two places outside the desktop

An app window can be in three places: in a Kazo OS screen (as today), in a **desktop window**
(a browser window of its own), or **always on top** (Document Picture-in-Picture). Together the
two new places are called "the computer's desktop".

| | Desktop window | Always on top |
| --- | --- | --- |
| Opening | `window.open`, `popup` mode | `documentPictureInPicture.requestWindow` |
| Browsers | All, on a computer | Those that have the API; the menu entry is absent elsewhere |
| Number | One per app window, no limit set by the OS | Only one: opening another brings the first back into Kazo OS |
| App icon | Yes (§4) | No |
| Place and size remembered | Yes (§5) | No |

None of this exists on a phone (`MobileShell`) or in a host without JavaScript.

### 2. A screen with a single window

The window manager models each place outside the desktop as a **host screen**: a
`WindowRuntime` screen that carries a kind (`DisplayKind`: `Screen`, `HostWindow`,
`PictureInPicture`) and a single main window.

- Moving the window to a host screen, bringing it back, and bringing it back when the screen
  goes away use the existing commands (`AddDisplayCommand`, `MoveWindowToDisplayCommand`,
  `RemoveDisplayCommand`). Closing the browser window removes the host screen, so the window
  returns to screen 1 without being recreated (Q6 = A).
- A host screen is not one of the user's screens. It has no number 2 to 9, no desktop, no
  taskbar, no Start menu. It appears neither in "Other screen", nor in Settings ▸ Screens, nor
  in the identification veil, nor in `KazoScreens`, and it is not restored in the next session.
- Its work area is the inner size of its browser window. The app window fills it; its place and
  size in Kazo OS are kept for its return.
- The window's modal family (message boxes, dialogs) opens in the same host screen, with its
  usual frame. Another window of the same app opens on screen 1.

### 3. What the window shows (Q2 = A)

- The app's content only. The Kazo OS title bar, borders and handles are hidden; the browser's
  title bar replaces them.
- The document title follows the app window's title.
- Maximize, minimize, snap and keyboard resize do nothing on this window: the browser and the
  computer's system handle them.
- The window's button stays in the Kazo OS taskbar, with an "outside the desktop" mark.
  Clicking it brings the desktop window to the front (no effect for "always on top", which the
  browser keeps in front). Its menu closes the app or brings it back.
- The surface copies the desktop's styles like the existing surfaces, so the theme, cursors
  and the isolated CSS of installed apps follow.

### 4. Icon

The desktop window's document gets a favicon: the app window's resolved icon (the same as the
taskbar's), kept up to date when it changes. Where it shows depends on the browser and the
system (title bar, taskbar, window switcher). A browser that refuses the icon's format keeps
the Kazo OS favicon. "Always on top" has no icon: the browser shows none.

### 5. Place and size

- The desktop window opens at the size of the app window's content. Its place and size are
  read like those of screens (ADR 0180) and remembered per app in the `[host-windows]` section
  of `~/.config/kazoos/screens.config` (`<app id> = left,top,width,height`).
- "Always on top" asks for the content's size; the browser chooses the place and may reduce the
  size. Nothing is remembered.

### 6. Commands (Q3 = A)

The window icon's menu, the right-click menu of Maximize and the taskbar button's menu get,
next to "Other screen ▸":

| Entry | When |
| --- | --- |
| "Show on the computer's desktop" | The window is in a Kazo OS screen or always on top. |
| "Always on top" | The browser has the API; the window is not already there. |
| "Bring back into Kazo OS" | The window is outside the desktop (taskbar menu, shortcut). |

Two configurable keyboard actions are added (show on the computer's desktop or bring back;
always on top or bring back). The browser only opens a window during a gesture: a refused
window leaves the app where it is and publishes the surfaces' "window blocked" notification.

A modal window, a dialog and a window with no taskbar button do not have these entries: only a
main window goes out. A window that declares `canChangeScreen: false` (ADR 0263) has the entries
greyed out, with the text of ADR 0263. A window that declares `screenChange: "restart"` has
them with a warning icon (ADR 0295).

### 7. SDK API (Q5 = B)

`IAppWindowGateway` (Blazor SDK), for the calling app's window, with default implementations
for older gateways:

| Member | Role |
| --- | --- |
| `HostDesktopSupport` | What the host allows: `None`, `Window`, `AlwaysOnTop` (flags). |
| `HostDesktopPlacement` | Where the window is: `Desktop`, `HostWindow`, `AlwaysOnTop`. |
| `HostDesktopPlacementChanged` | Event on every change, including when the user closes the browser window. |
| `ShowOnHostDesktopAsync(mode)` | Takes the window out; returns `Opened`, `Blocked` (no gesture or window refused), `Unavailable` (host or browser without this mode), `Cancelled` (the user refused the warning of ADR 0295). |
| `ReturnToDesktopAsync()` | Brings the window back into Kazo OS. |

- **Capability (Q9 = A):** none. An app only takes out its own window, only shows
  what it already shows (ADR 0078, "no capability"), and the browser requires a user click.
- `WindowAppBase` exposes the same members to Blazor apps.
- The API goes into `PublicAPI.Unshipped.txt`: the next release is a minor version, decided by
  Benoit with the merge to `main`.

### 8. Closings

| Cause | Effect |
| --- | --- |
| The user closes the browser window | The app window returns to screen 1, at its previous place (Q6 = A). |
| The app or the taskbar closes the app window | The browser window closes too. |
| The Kazo OS tab is reloaded or closed | The desktop windows close with the session, like surfaces. |
| A second window goes "always on top" | The first returns into Kazo OS. |

## Consequences

- An ordinary Blazor app goes out and comes back without losing its state, as between two
  screens.
- If the Kazo OS tab is hidden, the OS slows down and the desktop window with it: the same
  limit as secondary screens (ADR 0178). The "main tab hidden" banner is not shown in these
  windows; the taskbar mark and the documentation say it.
- Iframe apps follow ADR 0295.
- The screen service (`ScreenService`), the surfaces and the portal get a second use; the work
  items update their docs.

## Verification

- Unit tests: screen kinds and host screens in `WindowRuntime` (going, returning, screen
  removed, modal family, exclusions from menus and `KazoScreens`), service (opening, blocked
  window, a single "always on top", remembered place), menus, SDK gateway and facade.
- UI.E2E (real Chromium): take an app out, check its kept state, title, favicon, clicks and
  typing; close the browser window and find the app again; remembered place.
- "Always on top": scripted JavaScript module in unit tests; real trial in Chrome by the work
  item, noted in its doc if the test browser lacks the API.
- SDK compatibility: `PublicAPI.Unshipped.txt`, compatibility fixture.

## Tasks

See the work items of the [plan](../plans/host-desktop-plan.md).

- [x] ADR and plan.
- [x] Host screens in the window manager.
- [x] Desktop window (surface, portal, title, icon, place): [`host-desktop-windows.md`](../host-desktop-windows.md).
- [x] Menus, shortcuts, taskbar: [`host-desktop-windows.md`](../host-desktop-windows.md) §7.
- [x] Always on top: [`host-desktop-windows.md`](../host-desktop-windows.md) §2 and §7.
- [x] SDK API: [`window-model.md`](../../framework/window-model.md) §8.
- [ ] Apps that restart (ADR 0295).
