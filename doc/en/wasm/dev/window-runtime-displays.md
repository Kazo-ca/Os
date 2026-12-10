> [Version française](../../../fr/wasm/dev/window-runtime-displays.md)

# Screens in the window manager

Work item `multi-monitor/1-window-runtime-displays` of the
[multi-monitor plan](plans/multi-monitor-plan.md), implementing
[ADR 0178 §2](adr/0178-extended-screens-in-display-surfaces.md). This work item
changes nothing on screen: without a secondary screen, the OS behaves as before.
The next work items (window portal, screen service) build on it.

## 1. Screen identity

`DisplayId` (`Kazo.Os.Windowing.Abstractions`) is the number the user sees:

| Member | Role |
| --- | --- |
| `DisplayId.Primary` | Screen 1, the main tab. It is also the default value (`default(DisplayId)`). |
| `DisplayId.FromNumber(n)` | Screen `n` (1 or more). |
| `Number`, `IsPrimary` | Displayed number, whether it is screen 1. |

`WindowRuntimeState.DisplayId` tells which screen shows the window (screen 1 by
default). `Bounds` and `RestoreBounds` are in that screen's coordinates.

## 2. One work area per screen

`WindowRuntime` keeps one work area per registered screen:

| Member | Role |
| --- | --- |
| `WorkArea` | Work area of screen 1, as before. |
| `Displays` | Registered screens, screen 1 first, then by number. |
| `GetWorkArea(DisplayId)` | Work area of a screen; `KeyNotFoundException` if it does not exist. |
| `NextDisplayId` | The smallest free number, for the next screen (ADR 0178 §5). |

Moving, resizing, maximizing and constraining a window happen in the work area of
**its** screen. There is still one focus and one Z order for the whole OS.
`WindowKeyboardCommands` (snapping, window menu) also reads the work area of the
window's screen, and `SnapWindowCommand` (ADR 0177) constrains the half in that area.

## 3. Commands and events

| Command | Effect | Events |
| --- | --- | --- |
| `ChangeViewportCommand(area)` | New work area for screen 1 (existing code unchanged). | `WindowViewportChangedEvent` (`DisplayId` = screen 1) |
| `ChangeViewportCommand(area, screen)` | New work area for a screen; only its windows are constrained. | `WindowViewportChangedEvent` (`DisplayId` = screen) |
| `AddDisplayCommand(screen, area)` | Registers an empty screen. Already registered: `InvalidOperationException`. | `DisplayAddedEvent` |
| `MoveWindowToDisplayCommand(window, screen)` | Moves the window to the screen, with its modal family. Same screen: no event. Unknown screen: `KeyNotFoundException`. | one `WindowDisplayChangedEvent` per moved window |
| `RemoveDisplayCommand(screen)` | Brings its windows back to screen 1, then removes the screen. Screen 1: `InvalidOperationException`; unknown screen: no event. | `WindowDisplayChangedEvent` per window, then `DisplayRemovedEvent` |

`WindowDisplayChangedEvent` gives the screen left, the new screen, the new bounds
and the restore geometry. `WindowAppEventDispatcher` uses it to call
`OnWindowResized` when the client area size changes.

## 4. Changing screen keeps the state

| Window state | On the target screen |
| --- | --- |
| Maximized | Stays maximized and fills the target work area. Its restore geometry keeps its relative position. |
| Snapped (`IsSnapped`, or exact left or right half of its work area) | Stays snapped on the same side, on the half of the target work area; its geometry from before the snap keeps its relative position. |
| Normal | Keeps its size and its position relative to the top-left corner, in proportion to the work area sizes, then it is kept inside the target work area (the declared minimum wins, ADR 0095 §2). |
| Minimized | Changes screen and stays minimized. If it was minimized from maximized, it fills the target work area. |

Focus and Z order do not change.

ADR 0177 (title bar of maximized and snapped windows) keeps the geometry from
before the snap in `RestoreBounds`. Merged in by work item 9, it follows the window
like its restore geometry: restoring the window on the target screen gives back
that geometry mapped to that screen.

## 5. Modal windows

- A modal window (`OwnerModal`) opens on its owner's screen, whatever screen was
  requested.
- Moving a window moves its whole modal family: its owner (following modal links
  up) and every modal window below it. Events follow the Z order, back to front.

## 6. Removed screen

When a screen goes away (surface closed, lost, monitor unplugged), the screen
service (work item 3) sends `RemoveDisplayCommand`. Each window of the screen comes
back to screen 1 with the rules of §4, like the content of a surface returning
under its anchor. A removed screen frees its number.

## 7. Public API and tests

- The new types and members are in `PublicAPI.Unshipped.txt` of
  `Kazo.Os.Windowing.Abstractions` and `Kazo.Os.Windowing.Core`. Existing
  signatures do not change (`ChangeViewportCommand` and
  `WindowViewportChangedEvent` keep their constructor and get a second one).
- Tests: `Tests/Kazo.Os.Windowing.Core.Tests/WindowRuntimeDisplayTests.cs`
  (numbers, work areas per screen, changing screen in every state, modals,
  removed screen).

## 8. Host screens (ADR 0294)

Work item `host-desktop/1-host-screens` of the [host-desktop plan](plans/host-desktop-plan.md),
implementation of [ADR 0294 §2](adr/0294-app-windows-on-the-host-desktop.md). An app window
shown on the computer's desktop (a browser window or picture-in-picture) is in a **host
screen**: a screen of `WindowRuntime` that is not a screen of the user. This work item has no
UI and no JavaScript: the desktop windows service (work item 2) adds and removes host screens.

### Kind and number

| Member | Role |
| --- | --- |
| `DisplayKind` | `Screen` (screen of the user), `HostWindow` (browser window), `PictureInPicture` (always on top). |
| `AddDisplayCommand(screen, area, kind)` | Registers a screen of the given kind. The two-argument constructor gives `Screen`, as before. |
| `DisplayAddedEvent.Kind` | The kind of the added screen. |
| `DisplayId.FirstHostNumber` (100), `DisplayId.IsHost` | A host screen takes a number from 100, a screen of the user a smaller number; any other mix throws `ArgumentException`. The numbers 2 to 9 the user sees therefore never move. |
| `WindowRuntime.NextHostDisplayId` | The smallest free number from 100. |
| `WindowRuntime.GetDisplayKind(screen)` | The kind of a registered screen; `KeyNotFoundException` otherwise. |
| `WindowRuntime.GetHostedWindow(screen)` | The main window of a host screen, or `null`. |

### Two screen lists

| List | Content | Readers |
| --- | --- | --- |
| `Displays` | Every screen, host screens included. | The window manager, gestures received from a screen (`DesktopShell`). |
| `UserDisplays` | The screens of the user only. | « Other screen » and its shortcuts (`WindowKeyboardCommands`), opening windows (`WindowLaunchCoordinator`), `ScreenService`. |

`NextDisplayId` never gives a host screen number. Host screens are not in
`ScreenService.Screens`, so neither in Settings ▸ Screens, the veil, the restore, nor in
`KazoScreens` (`ScreenControl`). An app whose window is on a host screen sees itself on screen
1 through `KazoScreens`, and its full-screen request does nothing. The taskbar of screen 1
always lists a window of a host screen, even with the "only its windows" setting
(`TaskbarScreenFilter`).

### One main window

| Case | Effect |
| --- | --- |
| `MoveWindowToDisplayCommand` to an empty host screen | The main window of the owner-modal family (following the modal links up) fills it, in the normal state: `WindowDisplayChangedEvent`, then `WindowVisualStateChangedEvent` if it was maximized or minimized. Its modal windows follow with the rules of §4. |
| To a host screen that shows another window | `InvalidOperationException`, nothing moves. |
| Window with `CanChangeScreen = false` (ADR 0263) | No event, as towards a screen of the user. |
| Window that restarts to change screen (`RestartsToChangeScreen`, ADR 0295) | No event: the shell relaunches the app ([`restarting-apps.md`](restarting-apps.md)). |
| `CreateWindowCommand` of a main window on an empty host screen | It opens on screen 1, then enters the host screen at once: its return brings it back to screen 1 (app relaunched on the computer's desktop, ADR 0295). |
| New modal window of the hosted window | It opens on the host screen, with its frame. |
| New non-modal window asked on a host screen | It opens on screen 1. |
| `ChangeViewportCommand` of a host screen | The hosted window takes the whole new area, even beyond its maximum size; its modal windows are constrained. |
| Maximize, minimize, restore, snap, move, resize the hosted window | No effect, no event: the browser and the computer handle them. Its modal windows keep these actions. |
| The hosted window closes | The host screen stays, empty; the desktop windows service removes it. |

### Return

The hosted window keeps the place, size, restore geometry and state it had on the screen it
left, with that screen's area. It gets them back when it returns, through
`MoveWindowToDisplayCommand` to a screen of the user or `RemoveDisplayCommand` of the host
screen (back to screen 1). If the target is not the screen it left, or that screen is gone, the
place is converted in proportion with the rules of §4. A maximized window comes back maximized;
a minimized window comes back normal. Going from one host screen to another keeps the original
place.

Tests: `Tests/Kazo.Os.Windowing.Core.Tests/WindowRuntimeHostDisplayTests.cs`, and host screens
in `OtherScreenMenuTests` and `ScreenTaskbarTests` (`Kazo.Os.Platform.Blazor.Tests`).
