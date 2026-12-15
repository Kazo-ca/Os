> [Version française](../../../../fr/wasm/dev/plans/host-desktop-plan.md)

# Plan: app windows on the computer's desktop

Series `host-desktop/base`, started on 2026-12-10 at Benoit's request (2026-12-09). Decisions:
[ADR 0294](../adr/0294-app-windows-on-the-host-desktop.md) (desktop window, always on top, SDK
API) and [ADR 0295](../adr/0295-apps-that-restart-to-change-screen.md) (apps that restart to
change screen or window). The series reuses the display surfaces and the
portal of the [multi-monitor plan](multi-monitor-plan.md).

## 1. Goal

An app window leaves the Kazo OS tab and shows on the computer's desktop: in a browser window
of its own (the app's title and icon), or always on top of the other windows (Document
Picture-in-Picture). The app keeps running in the main instance; it returns into Kazo OS when
its window is closed.

## 2. Benoit's decisions

| Question | Answer |
| --- | --- |
| Q1 Mode | C: both, the window first. |
| Q2 Content | A: the app's content only, under the browser's title bar. |
| Q3 Command | A: the window icon's menu and the right-click menu of Maximize, next to "Other screen ▸". |
| Q4 Iframe apps | B: allowed, with a warning icon in the menu and an Ok/Cancel message box ("everything that is not saved will be lost"). The OS records the app's context (command, arguments, last opened file) and the SDK gives a slot where the app leaves a state for the new window. The same rule applies to multi-monitor: the "Other screen" menu becomes available, dragging between screens stays refused. |
| Q5 SDK API | B: in this series. |
| Q6 Closing | A: the app returns to the Kazo OS desktop. |
| Q7 How an iframe app moves | B: the OS closes the app and relaunches it at the new place, with its command, its arguments, its last opened file and the state it left. The app can leave its state at any time. |
| Q8 Declaration | B: new key `window.screenChange: "restart"`. `canChangeScreen: false` keeps blocking everything; each iframe app is released again and requires the new OS. |
| Q9 Capability of the API | A: none. |

## 3. Work items

Each work item has its branch `host-desktop/<n>-<topic>` created from `host-desktop/base`, its
PR to `host-desktop/base`, its tests, its docs in both languages and its change entry
(ADR 0186).

| No. | Branch | Content | Depends on |
| --- | --- | --- | --- |
| 0 | `host-desktop/0-adr` | ADR 0294 and 0295, this plan, indexes, memory. | |
| 1 | `host-desktop/1-host-screens` | `DisplayKind` and host screens in `Kazo.Os.Windowing.Abstractions` and `WindowRuntime`: one main window, modal family, return to screen 1, kept place, exclusions (menus, `KazoScreens`, restoration, veil). | 0 |
| 2 | `host-desktop/2-desktop-window` | Desktop window service on `DisplaySurfaceService` and `displaySurfaces.js`: opening, portal to the surface, hidden frame, title, favicon, followed size, closing, `[host-windows]` section. | 1 |
| 3 | `host-desktop/3-menus` | Entries of the three menus, keyboard actions, taskbar button (mark, click, menu), French and English texts. | 2 |
| 4 | `host-desktop/4-always-on-top` | Document Picture-in-Picture target: detection, opening, only one at a time, return. | 2 |
| 5 | `host-desktop/5-sdk` | `IAppWindowGateway`, `WindowAppBase`, `PublicAPI.Unshipped.txt`, SDK reference and guide. | 2 |
| 6 | `host-desktop/6-restarting-apps` | ADR 0295: warning (menu icon, message box), recorded context, SDK state slot, "Other screen" menu for these apps. | 1 |
| 7 | `host-desktop/7-final` | End-to-end UI.E2E, `publish-trimmed.sh`, SDK fixture, `features.md`, memory, PR `host-desktop/base` → `main`. | 3 to 6 |

Work items 3, 4 and 5 run in parallel after 2. Work item 6 can start after 1.

Outside this repository, after the OS release: each Craft app replaces `canChangeScreen: false`
with `screenChange: "restart"` and requires the new OS, and the Craft module leaves the apps'
state (`TODO` issues in their repositories).

## 4. Merge rules

- Merge bar: green local build and tests, E2E suites one at a time; the known failures listed in
  the memory are named in the PR.
- Work-item PRs go into `host-desktop/base` once green. Only Benoit decides when
  `host-desktop/base` goes to `main`.
- Every PR asks for werddomain's review.

## 5. Known limits

- Kazo OS tab hidden: the OS and its desktop windows slow down.
- Icon: where the favicon shows depends on the browser and the system; to be tried on a real
  computer (Windows, Chrome and Edge) during work item 2.
- Always on top: not in Safari; a single window; place chosen by the browser.
- Nothing on a phone.

## 6. Task list

- [x] Study, questions 1 to 6, Benoit's answers.
- [x] ADR 0294 and plan.
- [x] Answers to questions 7 to 9, ADR 0295.
- [x] Work item 1: host screens in `WindowRuntime`.
- [x] Work item 2: desktop window ([`host-desktop-windows.md`](../host-desktop-windows.md)).
- [x] Work item 6: apps that restart to change screen ([`restarting-apps.md`](../restarting-apps.md)).
- [x] Work item 5: SDK API ([`window-model.md`](../../framework/window-model.md) §8).
- [x] Work item 3: menus, shortcut, taskbar ([`host-desktop-windows.md`](../host-desktop-windows.md) §7).
- [x] Work item 4: always on top ([`host-desktop-windows.md`](../host-desktop-windows.md) §2 and §7).
- [x] Work item 7: end-to-end UI.E2E test (`HostDesktopEndToEndTests`), trimmed publish test (`build/publish-trimmed.sh`, 17 tests), SDK compatibility fixture, `features.md`, memory ([`host-desktop-windows.md`](../host-desktop-windows.md) §5).
