> [Version française](../../../fr/wasm/memory/README.md)

# Kazo OS project memory

Project status and working conventions as of **2026-10-31**. This folder serves as a
resumption point: a new contributor (human or agent) finds here what is
done, how we work and what must not be redone. It is updated
at the end of each series or when a convention changes.

## Where the project stands

- **Active code**: `wasm2/KazoOs/` (simulated OS in Blazor WebAssembly, .NET 10,
  solution `Kazo.Os.sln`). `src/` is the old version, kept as a
  reference.
- **Series `host-desktop/base`** (ADR 0294, 0295, plan [`host-desktop-plan.md`](../dev/plans/host-desktop-plan.md)):
  work items 0 to 7 done on 2026-12-10; PR #661 to `main` ready for review, Benoit decides the
  merge and the version number (new SDK API in `PublicAPI.Unshipped.txt`, so a minor version). An
  app window goes out to the computer's desktop (a browser window, or a Document Picture-in-Picture
  window "always on top"); a `window.screenChange: "restart"` app restarts to change screen. Left to
  Benoit: the real trial in Chrome, Edge and Firefox 151+ (icon in the Windows taskbar, several
  monitors, popup blocker). Follow-ups: UI.E2E test of a restarting iframe app (#668), Craft module
  deposits the state (#662), each Craft app declares `screenChange: "restart"` once the OS is
  published (`TODO` issues in their repositories).
- **Version 3.8.0** (branch `fix/terminal-osx86-interface-publish`, 2026-12-15, Benoit's choice):
  the `host-desktop` series (ADR 0294, 0295, API shipped) and the fix of issue #678. Published on
  Linux with the `wasm-tools` workload, the 3.7.0 OS had no `OsX86.Interface` in `_framework`: the
  Terminal did not open on os.kazo.ca nor in `kazoos-wasm-3.7.0.zip`. The Ecosystem keeps the
  dependency search on (`_ResolveReferenceDependencies`) and its publish fails when a
  `KazoOsRequiredPublishedAssembly` is missing. Found by `build/publish-trimmed.sh` run in Ubuntu
  WSL; on Windows, without the workload, everything passed ([`pitfalls.md`](../dev/pitfalls.md)).
  After the release: PR `main` → `beta` to `3.9.0-preview.1`.
- **Version 3.7.0** (work item `feature/29-main-sync-and-release-3-7-0`, then the PR `feature/base`
  → `main`, 2026-12-08), lot 1 of the `feature/base` series into `main` (answers 360 to 366): the
  Settings Features section and disabling a feature (ADR 0249, 0285, 0288), the shell route
  (ADR 0251, 0289), a guest program in the Terminal (ADR 0252, 0290), the marked sender (ADR 0253,
  0291), per-user events (ADR 0254) and relay flow identities (ADR 0255, 0292). The Terminal
  package carries `OsX86.Interface.dll` `0.1.0-alpha.e4b774d` from `local-feed/` (333 B, 365 A)
  until Os-x86 publishes its package. After the release, a PR `main` → `beta` moves `beta` to
  `3.8.0-preview.1` (364 B). The 132 local unit test failures on Windows are tracked by a `TODO`
  issue (362 B).
- **Version 3.6.1** (branch `fix/642-feature-dependencies`, 2026-11-30), a fix (Os#642, decision
  321 A): an app with a required dependency launches, and so does a child of a feature that has
  one, and the generator accepts the permission of a feature the app depends on. A dependency
  that is really absent is still refused. No SDK API change. Fix ported to `feature/base`.
- **Version 3.6.0** (branch `release/3.6.0`, 2026-11-24), a minor version chosen by Benoit with no
  SDK API change: the shared app test harness also installs and opens an app on a phone (`SHELLS`
  export, Os#638, ADR 0281 §5). The stable 3.6.0 lets the SDK bot move the apps' submodule (IRC,
  Webamp, Word, Chess), whose tests then run on the trimmed OS.
- **Version 3.5.2** (branch `fix/625-feature-service-autostart`, 2026-11-18), a fix: automatic
  services start at the login before their code is loaded, those of features included (Os#625);
  a feature child controls its feature's services; `kazowebd` becomes a manual service (ADR 0286,
  decision 295 C). The rest of 295 is in `TODO` issues: Services tab of System Monitor (#626), an
  ordinary app's own service (#627), startup apps (#628). No SDK API change. Fix ported to
  `feature/base`.
- **Version 3.5.1** (branch `fix/621-feature-child-discovery`, 2026-11-17), a fix: the entry
  points of a feature start again; the lazy loading registry discovered a child without its
  feature (`catalog.feature.parent.missing`, Os#621). Also carries the connect dialog that names a
  provider's server (ADR 0284 §2). No SDK API change. Os-x86 then pins itself on 3.5.1
  (decision 291 B).
- **Version 3.5.0** (`drive-providers/base` series, work item 9, 2026-11-17): third-party drive
  providers (ADR 0282, ADR 0284). The cloud drive types move to the `Kazo.Os.Platform.CloudDrives`
  package and `CloudOAuthProvider.Identity` becomes nullable; new packages
  `Kazo.Os.Platform.CloudDrives` and `Kazo.Os.AppSdk.Testing`. Released by merging
  `drive-providers/base` into `main` (PR #615).
- **Version 3.4.3**: Kazo OS and the SDK move to **3.4.3** (branch
  `release/3.4.3`, 2026-11-17): it publishes the API surface of the trimmed OS
  in `Kazo.Os.App.Build` and the `KazoOsPack` API check (ADR 0277, series
  `todo-wins/base`, merged after 3.4.2 was released), so the Store's CI can
  check submitted apps (Os-AppMarketPlace#58); with it the `todo-wins/base`
  and `known-failures/base` series. A patch by Benoit's choice (2026-11-17),
  although `PublicAPI.Unshipped.txt` is not empty (ADR 0278): apps are not
  republished; the unshipped API is folded at the next minor version.
- **Version 3.4.2** (branch `release/3.4.2`, 2026-11-17, published), a fix: the publish keeps `System.Linq`,
  `System.Text.RegularExpressions` and `System.Threading.Channels` whole
  (ADR 0280, Os#595), so Kazo AI installs from the Store; Kazo AI must then be
  rebuilt on 3.4.2 to declare 3.4.2 as its minimum version. No SDK API change.
- **Version 3.4.1** (branch `release/3.4.1`, 2026-11-15, published), a fix: "Open" on a multiple selection in
  the File Explorer keeps the chosen order after a refresh (Os#569). It
  unblocks Webamp's update, whose order test failed with 3.4.0. No SDK change.
- **Version 3.4.0** stable (2026-11-15, published), after the prereleases 3.4.0-preview.1 to 4
  published from `beta`. Content: beta channel and app updates (ADR 0271),
  feature apps, libraries and services (ADR 0260 to 0262), cloud drives
  (ADR 0267, 0269, 0270), the Store in Quick access (ADR 0268), lighter
  storage (ADR 0272 to 0275) and the welcome wizard (ADR 0276). Public API
  folded into `PublicAPI.Shipped.txt`, `changes/3.4.0.json`; 9 apps got their SDK update and are in the Store.
- **Version 3.3.4** (2026-11-13, published). Benoit chose a patch number although the public API grows
  (like 3.3.3). Content: a Craft app's exports reach its window (ADR 0264,
  series `craft-exports/base`, for Kazo Pdf), the direct link survives the
  restart for an update (ADR 0265, series `app-link-reload/base`) and the new
  Kazo OS Store, home, app page, install progress and phone (ADR 0266, series
  `store-ux/base`, `InstallAsync` overload with `IProgress`). 65 API lines
  folded into `PublicAPI.Shipped.txt`, 9 entries in `changes/3.3.4.json`;
  published when the PR lands in `main`. Next: Kazo Pdf in the Store, Kazo
  Photo (open and save files, then the Store).
- **Series `cloud-drives/base`** (ADR 0267, 0269, 0270): done on 2026-11-15
  and sent to `main` with Benoit's go-ahead, for a beta trial. Dropbox,
  OneDrive and S3 as network drives; overview and real trials in
  `dev/cloud-drives.md`. Benoit tried OneDrive and Dropbox on
  `https://localhost:5000`; left: Dropbox whole storage, OneDrive work and the
  PWA on iOS. He allowed the services' marks (icon fonts already shipped) in
  "Network drives".
- **Beta channel** (series `release-channels/base`, ADR 0271, plan
  [`release-channels-plan.md`](../dev/plans/release-channels-plan.md)):
  work item 1 done (`release-channels/1-prerelease-from-beta`). `release.yml`
  also publishes from the permanent `beta` branch (nuget.org prerelease, tag,
  "pre-release" GitHub Release) and `build/tools/check-release-channel.sh`
  refuses a suffix on `main` and its absence on `beta`. Nothing is active
  before the series reaches `main` (`workflow_run` reads the workflow of
  `main`); the `beta` branch does not exist yet: creating it and the first
  prerelease are the trial of work item 8. Work item 2 done
  (`release-channels/2-beta-site`, [`beta-site.md`](../dev/beta-site.md)):
  `deploy-beta-site.yml` deploys `beta` to Cloudflare Pages
  (`os-beta.kazo.ca`, project `kazo-os-beta`, secrets `CLOUDFLARE_API_TOKEN`
  and `CLOUDFLARE_ACCOUNT_ID` to be created by Benoit), `os.kazo.ca/beta`
  redirects, "Beta" badge and links between channels read from the version.
- **Version 3.3.3** (2026-11-13, published). Benoit chose a patch number although the public API grows
  (like 2.2.1); 3.4.0 is kept for the prerelease SDK (TODO #456). Content:
  direct link `?autolaunch=<appId>` (ADR 0258, series `app-link/base`, PR
  #490), shared Craft apps module `Kazo.Os.AppSdk.Craft` (ADR 0259, series
  `craft-host/base`, PR #491), windows that stay on their screen (ADR 0263,
  PR #484) and Store apps offered for a file (ADR 0257, PR #488). 450 API
  lines folded into `PublicAPI.Shipped.txt`, 11 entries in
  `changes/3.3.3.json`. Next: Kazo
  Word 0.1.1 (`canChangeScreen`), Kazo Spreadsheets' Store work item, "Try
  it" links in the readmes.
- **Version 3.3.2** (2026-11-13, published), a patch: a file may be 128 MiB instead of 16 MiB, written and
  read in 16 MiB batches (ADR 0245, PR #455), so Kazo Word installs in the
  published OS. 1 API line of Infrastructure.Browser folded, 1 entry in
  `changes/3.3.2.json`.
- **Version 3.3.1** (2026-11-13, published), a patch: the published service worker serves an installed app's
  page loaded in an iframe (ADR 0243, PR #451) and windows keep their place in
  the page, so an iframe no longer reloads when its window comes to the front
  (ADR 0244, PR #452). 3 API lines of Windowing.Core folded (`WindowDocumentOrder`),
  2 entries in `changes/3.3.1.json`.
- **Version 3.3.0** (2026-11-11, published): build number and version status at sign-in (ADR 0236), start on
  the latest version and replace an older worker (ADR 0237, 0239, 0241), an
  app failure stays in its window (ADR 0238), detailed error page (ADR 0240),
  "Allow for the machine" withdraws the user's own refusal (PR #428), whole
  CoreLib and exact API check for installed apps (ADR 0242). 115 API lines
  folded (SDK additions in App Abstractions and AppSdk.Blazor, hence the minor
  version), 7 entries in `changes/3.3.0.json`.
- **Version 3.2.1** (2026-11-08, published), a patch: the rename migration of 3.0.0 writes the new hash of the
  rewritten configuration files, and a one-time repair at boot
  (`RenamedContentRepair`, [`rename-migration.md`](../dev/rename-migration.md))
  gives back the files 3.0.0 to 3.2.0 left on deleted content (`ProviderFailure`,
  IRC approval blocked; PR #422), and the Store reads again the official catalog
  whose address the migration had rewritten as `KazoOs-AppMarketPlace`
  (`RenamedAppRepositories`, PR #424). 17 API lines of Infrastructure.Browser
  folded, no SDK change, 2 entries in `changes/3.2.1.json`.
- **Version 3.2.0** (2026-11-07, published): the real-network grant issued by
  the server with its ports (ADR 0233), 68 API lines of Platform Core and Server
  Contracts folded, 1 entry in `changes/3.2.0.json`. It unblocked work item IRC-3
  of the IRC app.
- **Previous version**: Kazo OS and the SDK move to **3.1.0** (`build/Versions.props`),
  prepared on 2026-11-07 by the `os-3-1/7-release-3-1-0` work item of the
  `os-3-1/base` series; it is published (`v3.1.0` tag, GitHub Release,
  nuget.org) when `os-3-1/base` lands in `main`. It folds 366 API lines into
  `Shipped` (WinForms window styles, child windows, real network for chat apps,
  ADRs 0231 to 0235) and gathers 15 entries into `changes/3.1.0.json`. 3.0.0 (2026-11-05, published,
  rename to Kazo OS) had not gathered its 15 entries: they are filed afterwards
  in `changes/3.0.0.json`. 2.2.2 (2026-11-01) compiles the official catalog's public key into the OS
  (`AppPackageDefaults.OfficialCatalogSigningKey`, PR #349): every Kazo OS Store
  package must carry the catalog's signature. 2.2.1 (2026-11-01, published) has a
  patch number chosen by Benoit although the API grows: it folds 190 API lines
  into `Shipped` (mouse Back/Forward buttons, file menus per screen…) and
  gathers 11 entries into `changes/2.2.1.json`. It brings what third-party apps
  wait for to reach the Kazo OS Store: ADRs 0219 (authors' signing), 0221 (every
  static resource in the package, scoped CSS) and 0222 (satellites of installed
  apps). The catalog must ask for the package's `manifest.json` (issue
  Kazo-ca/Os-AppMarketPlace#6). 2.2.0 (2026-10-31) folded the 3020 API
  lines added since 2.1.0 (Kazo OS Store, `kazoos-solution` template, themes…). SDK 2.0.0 removed
  `Kazo.Os.AppSdk.FileView` and refuses 1.x apps
  ([ADR 0161](../dev/adr/0161-sdk-2-0-implementation-adjustments.md)).
  2.1.0 (2026-10-26) is the first version released automatically (tag,
  GitHub Release, nuget.org; ADR 0173); it folded every addition since 2.0
  into `Shipped`.
- **Series completed and merged into `main`**:

| Series | Content | Summary |
| --- | --- | --- |
| Rebuild, phases 1 to 4 | `Kazo*` file API, manifest as a C# class, settings and logs as files, `/proc` and `/dev`, POSIX shell, trash, dangerous capabilities, base apps on the public SDK | [`ecosystem-rebuild-plan.md`](../dev/plans/ecosystem-rebuild-plan.md) |
| Phase 5 | CPU and memory measurement, "Not responding", clean stop, processes in Web Workers | [`execution-isolation-plan.md`](../dev/plans/execution-isolation-plan.md) |
| Web phase | ASP.Kazo (MVC, `.razor`/`.cshtml` views), Blazor sites, static sites, browser HTML rendering, detached windows | [`asp-kazo-plan.md`](../dev/plans/asp-kazo-plan.md) |
| V3 (`v3/1` to `v3/16`) | End of the wasm v3 migration, SDK 1.0 frozen, trimmed publishing | [`wasm-v3-final-status.md`](../dev/plans/wasm-v3-final-status.md) |
| V3.1 | Window geometry and title, SDK 1.1 | [`v3-1-series-plan.md`](../dev/plans/v3-1-series-plan.md) |
| EXEC (`exec/*`) | Process limits, OOM killer, remote gateways, "not responding" box, `KazoBackground`, OS served by `Kazo.Os.Server`, cross-origin isolation, SDK 1.2 | [`execution-followups-plan.md`](../dev/plans/execution-followups-plan.md) |
| DESK (`desk/0` to `desk/6`) | OS-provided file control, central context menu, app menu entries, desktop, SDK 2.0 | [`desktop-and-context-menu-plan.md`](../dev/plans/desktop-and-context-menu-plan.md) |
| Multi-monitor (`multi-monitor/0` to `multi-monitor/9`) | Extended desktop: one screen per display surface, `DisplayId` and work area per screen, windows moved through a portal, screen service (Chrome/Edge, fallback elsewhere), one taskbar per screen, "Other screen" menus and identification veil, Settings ▸ Screens, drag between screens; no change to the app SDK | [`multi-monitor-plan.md`](../dev/plans/multi-monitor-plan.md) |
| File Explorer (`explorer/1` to `explorer/9`) | Resizable sidebar, empty state inside the list, drag out to the computer, shortcuts, tracked network drives, errors in a `MessageBox`; the `.zip` opened as a folder is done in `todo/base` (`todo/10-zip-as-folder`, issue #241) | [ADR 0185](../dev/adr/0185-file-explorer-improvements.md), [`file-explorer.md`](../dev/file-explorer.md) |
| Guest (`guest/*`) | Guest start when no account exists, elevation by a plain confirmation, "Create my account" (migrate or delete the guest), sign-in credits | [ADR 0187](../dev/adr/0187-guest-start-and-sign-in-credits.md), [`guest-account.md`](../dev/guest-account.md) |

- **Since DESK** (on `main`, October 2026): restart offered when the
  build changes under the page (ADR 0162), local preview of window
  moves (ADR 0163), app icons and window icon menu
  (ADR 0164), mobile home and drawer (ADR 0165, 0166), combined PWA + legacy
  GitHub Pages publishing (ADR 0167), updated NuGet packages.
- **Passkeys and accounts** (October 2026, PR to `main`): sign-in with a
  WebAuthn passkey and format 2 keyring with slots (ADR 0168,
  [`passkeys.md`](../dev/passkeys.md)), adding and removing accounts by an
  administrator (ADR 0169). SDK additions in `PublicAPI.Unshipped.txt`
  (next minor).
- **Mobile explorer** (October 2026, PR #212 to `main`): mobile entry point of
  apps honored, mobile file explorer, full-screen dialogs on mobile, one tap
  opens (`KazoFileView.OpenOnTap`) (ADR 0171).
- **Since multi-monitor** (on `main`, October 28 to 30, 2026): a folder of
  the computer mounted as a network drive (ADR 0181), `kazopkg install` from
  GitHub (ADR 0182), features overview `features.md` (ADR 0192), local time
  and time zone (ADR 0193, work item 2 of issue #242), taskbar context menus
  (ADR 0194, work item 4 of #242). The Kazo OS Store ADRs (0188 to 0190) are
  accepted, nothing is coded (`TODO` issues #246 to #257). The installable
  local server (ADR 0191, issue #267) is coded in the `todo/base` series (work
  item `todo/14-installable-server`,
  [`installable-server.md`](../dev/installable-server.md)); the Windows and
  macOS scripts and the Docker image still need a real run.
- **Power button in the Start menu** (ADR 0195, PR #291, merged on
  2026-10-30): "Switch user" stays greyed out, Benoit's choice on
  2026-10-30 (ADR 0201, issue #290; unmerged prototype on the branch
  `switch-user/simultaneous-sessions-prototype`).
- **Cursor themes** (ADR 0205, series `todo/base`, work item
  `todo/9-cursor-themes`, issue #257): `cursor.theme` folders of PNGs in
  `/etc/kazoos/cursors/` and `~/.config/kazoos/cursors/`, `cursors.config`,
  built-in System (default), Kazo OS Neon and Gothic Crimson themes, applied
  to the whole surface by `cursorTheme.js`, apps included. Merged into
  `todo/base` (PR #301); on 2026-10-31 Benoit confirmed System as the default
  theme and the reach everywhere.
- **`todo/base` series** (2026-10-30, every `TODO` issue in parallel, one
  final PR to `main`, branches `todo/<n>-<topic>`, ADR 0197 to 0211
  reserved): Kazo OS Store work item 1 done, `kazoos-solution`
  template and catalog publishing workflow (ADR 0207,
  [`app-repository.md`](../framework/app-repository.md), issue #246). The
  `Os-AppTemplate` repository will only be regenerated with a submodule
  on the release that contains this template, 2.2.0 (draft PR in that repository).
  Image wallpapers done too ([ADR 0202](../dev/adr/0202-desktop-wallpaper-images.md),
  issue #254, [`wallpapers.md`](../dev/wallpapers.md)).
  ADR 0206 is taken by issue #247 (installed apps' `wwwroot/` served by the
  service worker, [ADR 0206](../dev/adr/0206-serve-installed-app-assets.md)).
- **Icon packs** (ADR 0203, `TODO` issue #255, series `todo/base`): PNG packs
  for apps and files under `/usr/share/icons` and `~/.local/share/icons`, chosen
  in Settings ▸ Appearance (`icons` settings document, key `iconPackId`); the
  built-in Néon pack is seeded. See [`icon-packs.md`](../dev/icon-packs.md).
- **Kazo OS Store 3, trusted sources** (ADR 0208, `TODO` issue #248, series
  `todo/base`): install for oneself in `~/.local/share/kazoos/apps`, block
  list `/etc/kazoos/app-policy.config`, two-step approval
  (`AppInstallApprovalOverlay`), `kazopkg --user/--system`, `sources add/remove`,
  `policy`, Settings ▸ Sources and block list. The catalog loads everyone's
  personal apps at startup and hides them per session (question asked to
  Benoit). See [`app-installation.md`](../dev/app-installation.md).
- **Kazo OS Store 5, the app** (ADR 0212, `TODO` issue #249, series `todo/base`,
  branch `todo/5-hackstore-app`): system app `org.kazoos.store`
  (`Kazo.Os.Apps.Store`), `catalog:<name>/<appId>@<version>` source,
  `kazopkg install <appId>`, `AppUpdateMonitor` and notification, default pin
  (`defaultPinsApplied` of `start-menu.json`). Benoit's answers (2026-10-31):
  Q1 A restart without administrator, Q2 A `catalog:official/<appId>` source,
  Q3 C notification only (no badge), Q4 B an appId listed by several catalogs
  refused (`apps.package.ambiguous`); Q3 and Q4 in ADR 0215 (branch
  `todo/5b-hackstore-no-badge`). See
  [`app-installation.md`](../dev/app-installation.md#the-kazo-os-store-and-the-catalogs).
- **Kazo OS Store v2, theme packs** (ADR 0213, `TODO` issue #253, series
  `todo/base`, branch `todo/18-theme-packs`): `.kazotheme` format
  (`ThemePack.Read`), `kind: "theme-pack"` in `catalog.json`, pack unpacked as
  is in `theme-packs/<id>/` and read in place by themes, wallpapers, icons,
  sounds and cursors, Store Themes tab. Four questions asked to Benoit (files
  read in place, catalog CI, nothing applied after the install, no badge),
  answered A for all four (2026-10-31). Catalog CI: `TODO` issue AppMarketPlace #4.
- **Kazo OS Store, next steps** (ADR 0214, `TODO` issue #251, series
  `todo/base`, branch `todo/19-hackstore-later`): adding without a restart
  (live catalog `AppCatalog.Changed`), ECDSA P-256 signatures
  (`[signing-keys]`, `KazoOsAppSigningKeys`), `.transaction` journal,
  `kazopkg rollback`/`repair`, `AppDataGuard`. Five questions asked to Benoit,
  answer A to each. Benoit created the official catalog key on 2026-11-01
  (`keygen`, the catalog's `KAZO_STORE_SIGNING_KEY` secret); its public key is in
  `AppPackageDefaults.OfficialCatalogSigningKey`; tool for authors: `TODO`
  issue #321.
- **Notification bubbles** (ADR 0197, work item 1 of #242, series
  `todo/base`): notification bubbles and "Update ready" as a persistent
  notification with "Restart". See
  [`notification-toasts.md`](../dev/notification-toasts.md).
- **Window animations** (ADR 0198, work item 3 of #242, branch
  `todo/12-window-animations` into `todo/base`): open, close, minimize into the
  taskbar of its screen, restore, maximize, snap; `--kos-window-anim-*`
  variables ([`window-animations.md`](../dev/window-animations.md)).
- **System sounds** (ADR 0204, issue #256, `todo/base` series, branch
  `todo/8-os-sounds`): freedesktop.org sound themes in `/usr/share/sounds`
  (built-in `kazoos` and `soft` themes written by `FileSystemSeeder`) and
  `~/.local/share/sounds`, `sound.config`, Settings ▸ Sound. No SDK API to play a
  sound (question Q2 to Benoit). See [`system-sounds.md`](../dev/system-sounds.md).
- **Taskbar previews** (ADR 0199, work item 5 of issue #242, `todo/` series,
  branch `todo/13-taskbar-previews` into `todo/base`): reduced live copy of a
  window when hovering its button, and peek. Number 0199 taken from the
  0197 to 0205 reservation of the `todo/` series.
- **Real sites in the browser** (ADR 0210, `todo/base` series, issue #266): the
  Browser is a system app with `network.real.access`; with a connected server it
  opens real sites through the proxy, cookies included. The public proxy and the
  Wayback Machine are left.
- **Unread notifications dot next to the clock** (ADR 0196, PR #294, merged on
  `main` 2026-10-31): replaces the what's new Start menu dot; brought into
  `todo/base` by the merge of `main`.
- **ADR**: 0001 to 0171 and 0173 to 0196 exist on `main` (a few numbers skipped;
  0141 and 0172 were not used). Recent landmarks: 0173 automatic release, 0174
  new-version announcement, 0175 "New folder" in dialogs, 0176 app repository
  template, 0177 title bar of maximized windows, 0178 to 0180, 0183 and 0184
  multi-monitor, 0181 network drive, 0182 `kazopkg`, 0185 File Explorer, 0186
  what's new ([`change-list.md`](../dev/change-list.md)), 0187 guest and credits,
  0188 to 0190 Kazo OS Store ([`kazoos-store.md`](../dev/plans/kazoos-store.md)),
  0191 installable local server, 0192 `features.md` and exception to ADR 0135,
  0193 local time, 0194 taskbar menus, 0195 Start menu Power button, 0196 unread notifications dot;
  `todo/base` series: 0197 notification bubbles, 0201 "Switch user" stays greyed out, 0203 icon packs, 0207
  `kazoos-solution` template, 0208 Kazo OS Store trusted sources, 0212 Kazo OS Store app, 0213 theme packs, 0214 Kazo OS Store without a restart, signing and transactions, 0215 Kazo OS Store answers (no badge, ambiguous appId refused) (the other numbers up to 0211 are reserved by
  its work items; 0216 to 0219 by lot 3: 0216 "Do not disturb" mode, 0217 mobile home wallpaper, 0218 "Set as wallpaper" in the menu of images, 0219 app authors' signing tool); 0220 mouse Back and Forward buttons, series `mouse-back/base`; 0221 every static resource of an app in its package and an installed app's scoped CSS (branch `app-assets/static-web-assets`); 0222 translations of installed apps, satellite assemblies (#337, branch `app-assets/satellite-assemblies`); 0223 restart onto the new version (`version-cache/base` series); 0224 retry the boot after a server error (branch `boot/retry-server-errors`); 0225 serve installed apps' files to every page (branch `installed-apps/serve-uncontrolled-page`); 0226 forgot password, reset from the sign-in screen (branch `login/forgot-password-factory-reset`); 0227 the factory reset erases the whole browser storage (branch `login/factory-reset-erase-everything`); 0228 HackerOS becomes Kazo OS (series `rename/base`); 0229 "Kazo OS" with a space, `Os-App-*` repositories, redirect to os.kazo.ca; 0230 rename migration based on the previous version; 0231 the user's network drives count as their personal files (#381, ADR in `docs/network-drive-app-access`, code in `network-drives/app-access`, for the Webamp app); 0232 illustrated app icons (`icons/base` series); 0233 the server issues the real-network grant with its ports (`real-network/base` series, work item 4; the ADR first planned for this number was folded into ADR 0219); 0234 window styles inspired by WinForms (series `os-3-1/base`, version 3.1.0); 0235 the real network for chat apps (WebSocket in the SDK, TLS by the relay, requested ports; #395, ADR in `docs/real-network-for-chat-apps`, code in the `real-network/base` series, for the IRC app); 0236 build number and version status on the sign-in screen (branch `login-version/build-number-and-status`); 0237 activate the worker of a newer page, 0238 an app's failure stays in its window, 0239 start on the latest version (branch `apps/failure-in-window-and-newer-worker`); 0240 detailed error page with secrets masked (branch `error-page/more-details`); 0241 replace an older worker at boot (PR #429, branch `service-worker/replace-older-worker-at-boot`); 0242 the .NET API an installed app finds in the published OS, whole CoreLib and exact signature check (branch `apps/framework-api-for-installed-apps`); 0243 an installed app's page loaded in an iframe is served by the published service worker (branch `fix/installed-app-iframe-page`, for Kazo Word); 0244 keep the window order stable in the page, an iframe no longer reloads when its window comes to the front (branch `windows/stable-dom-order`); 0245 a file may be 128 MiB, write and read in batches of 16 MiB (branch `files/raise-max-file-size`, for Kazo Word, version 3.3.2); 0246 to 0256 and 0260 to 0262 are taken by the series in progress (`feature/base` and others); 0257 Store app offered for a file, 0258 direct app launch link, 0259 shared Craft apps module and 0263 windows that stay on their screen are in `main` (version 3.3.3); 0264 Craft apps exports, 0265 the direct link survives the restart and 0266 new home and new app page of the Kazo OS Store are in `main` (version 3.3.4); 0267 cloud drives (`cloud-drives/base` series); 0268 the Store in the Start menu's Quick access (`store-quick-access/base` series); 0269 cloud accounts (`cloud-drives/base` series). 0270 cloud accounts in the SDK (series `cloud-drives/base`); 0271 beta channel and automatic app updates (accepted on 2026-11-14 by Benoit; series `release-channels/base`, plan [`release-channels-plan.md`](../dev/plans/release-channels-plan.md)); 0272 to 0275 storage (`storage/base` series); 0276 welcome assistant (`first-run-theme/base` series); 0277 check the trimmed OS's APIs before publishing an app (#346, `todo-wins/base` series); 0278 a network app knows whether the Kazo server's relay works (#418, `todo-wins/base` series); 0279 series `known-failures/base`; 0280 whole Linq, Regex and Channels for installed apps (branch `apps/keep-regex-linq-channels-whole`); 0281 apps' end-to-end tests on the published trimmed OS (series `trimmed-e2e/base`); 0282 third-party drive providers and shipped connectors that can be switched off at publish (accepted on 2026-11-17, series `drive-providers/base`, plan [`drive-providers-plan.md`](../dev/plans/drive-providers-plan.md), no code before Benoit's go-ahead); 0283 adjustments of ADR 0247, `IsInRole` and roles `<Feature>:<role>` (`feature/base` series, work item 20, PR #604, in `main`); 0284 hosts of a drive provider allowed by `drives.provide` and a typed server address (accepted on 2026-11-17, work item `drive-providers/7-developer-kit`); 0285 adjustments of ADR 0249, the "Features" section of Settings (`feature/base` series, work item 21); 0286 automatic services started before their code is loaded and a manual `kazowebd` (fix #625, version 3.5.2); 0287 drop files from the File Explorer into an app (#380, `todo-wins/base` series, not in `main` yet); 0288 disable a feature without uninstalling it (`feature/base` series, work item 23, answers 283 B and 306 to 311 A, first numbered 0287); 0289 shell route, adjustments of ADR 0251 (`feature/base` series, work item 25, answers 312 to 318, including 317 B); 0290 the Terminal shows a guest program, adjustments of ADR 0252 (`feature/base` series, work item 26, answers 330 to 339, including 337: no "Stop" button); 0291 marked sender, adjustments of ADR 0253 (`feature/base` series, work item 27, answers 340 to 345, all A); 0292 flow identities of a Feature at the relay, adjustments of ADR 0255 (`feature/base` series, work item 28, answers 350 to 359, all A). **Next free number:
  0296.** 0293 file-type icons provided by apps (series `file-type-icons/base`, in `main` since 2026-12-10, published with 3.7.0); 0294 app windows on the computer's desktop and 0295 apps that restart to change screen or window (`window.screenChange: "restart"`), series `host-desktop/base`, plan [`host-desktop-plan.md`](../dev/plans/host-desktop-plan.md). Before taking one, check `dev/adr/` on
  `main`, the open PRs and every remote branch (a `*/base` series may already
  have merged one: 0287).

## Working conventions

The rules for working with Benoit (language, questions, `TODO` issues, branch
names, merging into `main`, ADR numbers, change entries) are in section **IV**
of [`AGENTS.md`](../../../../AGENTS.md), which Claude Code reads through
[`CLAUDE.md`](../../../../CLAUDE.md). In short:

- **Language**: answer Benoit in French.
- **To do**: "add it to the to-do list" = a GitHub issue with the `TODO`
  label and a "Dépendances" section; "what is left to do?" = the open
  `TODO` issues first, then the docs.
- **No game in this repository** ([ADR 0135](../dev/adr/0135-no-game-in-this-repository.md)):
  neither code, nor mention in the docs, plans, ADRs or memory.
- **Branches**: descriptive names (`taskbar/4-context-menus`), never
  `claude/project-thread-…`. One integration branch `<series>/base` per series, one branch
  `<series>/<n>-<topic>` per work item, PR to the integration branch. The ADRs
  of a phase are written before its code.
- **`main`**: only Benoit merges into `main` and decides when an integration
  branch goes there.
- **Questions**: they can be noted in an ADR, but they are always asked to
  Benoit directly, with choices, context and implications.
- **Documentation**: written in French in `doc/fr/`, translated to English in `doc/en/` (same folders and file names, in English); every change updates both languages. Root readmes: `readme.md` in English, `readme-fr.md` in French, each linking to the other on its first line. `dev/` for OS
  development, `framework/` for building apps and sites,
  `memory/` for this folder. Each change updates the docs it touches and
  the index [`../README.md`](../README.md); replaced docs go to
  `dev/old/`. An ADR is never modified: a new ADR replaces it.
- **Merge bar**: local build and tests green (E2E suites one at a time),
  `build/publish-trimmed.sh` and SDK compatibility
  (`Tests/fixtures/sdk-compat`) when they are concerned. GitHub Actions
  run again since 2026-10-24 and check every PR to `main`
  and `*/base` (failing tests rerun once; Playwright every night on `main`
  when `main` changed, a failure opens an issue): [`../dev/ci-workflows.md`](../dev/ci-workflows.md).
- **SDK**: the public API is tracked by `PublicAPI.Shipped.txt` /
  `PublicAPI.Unshipped.txt`; an addition goes through `Unshipped` until the
  next release (`build/tools/ship-public-api.sh`).
- **Publishing**: change `KazoOsVersion` in `build/Versions.props` and
  merge into `main`; the `Release Kazo OS` workflow creates the tag, the
  GitHub Release and pushes to nuget.org ([`releases.md`](../dev/releases.md),
  ADR 0173).

## Decisions and context outside the code

| Note | Content |
| --- | --- |
| [`decisions-not-built.md`](decisions-not-built.md) | Decisions Benoit took in discussion that are not coded nor written anywhere else yet: windows and taskbar (remaining work items of #242), real sites in the browser (#266: public proxy and Wayback left), ported third-party apps, server-hosted apps, ideas taken from daedalOS, editors, storage in the browser (#537, #538, `storage/base` series). |
| Rename (2026-11-04) | HackerOS becomes Kazo OS ([ADR 0228](../dev/adr/0228-rename-to-kazoos.md), [ADR 0229](../dev/adr/0229-kazo-os-display-name-and-new-address.md), [ADR 0230](../dev/adr/0230-rename-migration-by-previous-version.md)): series `rename/base` in progress, work items 2 to 8 listed in the ADR. Benoit renames the repository to `Kazo-ca/Os` himself. App repositories renamed `Os-App-*`, `Os-AppTemplate`, `Os-AppMarketPlace`. The site moves to `os.kazo.ca`; `hackos.kazo.ca` is redirected by a Cloudflare Worker (PR #362), with no data recovery. Work items 3 and 4 shipped together (SDK 3.0.0, `Kazo.Os.*` packages, `Kazo*` types): the `HackIcon` record becomes `KazoSurfaceIcon`, since the `HackerIcon` component takes the name `KazoIcon`. Benoit (2026-11-04): the store is called "Kazo OS Store" (work item 5). The readme's NuGet badges point to `Kazo.Os.AppSdk` and `Kazo.Os.Templates`. Work item 5 done (branch `rename/5-system-names`): commands `kazopkg` and `kazobackup` (the old names stay aliases that warn), extensions `.kazoapp` and `.kazotheme` (the old ones are still read), paths `/etc/kazoos`, `~/.config/kazoos`, `/etc/kazoweb`..., ASP.Kazo, "Kazo OS Store", Kazo Paint, configuration section `KazoOs` and prefix `KAZOOS_` (the old ones are still read, `KazoOsConfigurationNames`), server `kazoos-server`, templates `kazoos-*`. Scope widened on 2026-11-04 (Benoit: "On modifie aussi ce qui est inscrit sur le disque. Plus aucune mention de HackOs."): stored names renamed too, `org.kazoos.*`, `pub.kazoos`, `kazoos.*` capabilities, `kazoos*`/`kazoweb.*` databases and storage keys, theme and sound ids, `--kazoos-*`, `data-kazo-menu*`, `blazor.kazo.js`, `kazoos-packages` branch, `external/KazoOs`, `IKazo*`; data stored under the old names is migrated by work item 6. Work item 6 done (branch `rename/6-storage-migration`, [`rename-migration.md`](../dev/rename-migration.md)): at boot, before the OS opens its database, the `hackeros*`/`hackweb.*` databases are copied under their new names then deleted, old storage keys renamed, old caches deleted, system paths, configuration files and stored ids rewritten (documents never); the version that wrote the data is now kept in `localStorage` (`kazoos.osVersion`), backups carry `osVersion`, a pre-3.0.0 backup is migrated at restore, the server renames `hackeros.db` to `kazoos.db`. The IndexedDB fixtures stay `hackeros`. Work item 7 done (branch `rename/7-new-address`): the Pages `CNAME` (`assemble-pages.ps1`) is `os.kazo.ca`, the `ProjectInformation` "original version" notice shows on `os.kazo.ca`, readmes and docs point to `https://os.kazo.ca/`; `hackos.kazo.ca` stays only where the text is about the old address and its redirect. Kept: simulated `.hack` sites, `hacker-grid`, `hackos.kazo.ca`, the `hackeros-server-account` salt, secrets `HACKEROS_APP_SIGNING_KEY` and `HACK_STORE_*`. Work item 9 (branch `rename/9-kos-short-names`, Benoit 2026-11-04): the short "HOS" prefixes become "KOS" by a script: `.kosbak` (`.hosbak` still offered at restore), diagnostic codes `KOSAPP*`, `KOSSDK*`, `KOSWEB*`, `KOSBG*`, `KOSCHG*`, CSS variables `--kos-*` (a `.theme` file with `--hos-*` is still read; stored themes and settings rewritten by `RenamedNames`), `data-kos-*`, `kos-*` classes; accepted ADRs, published change lists and the SDK compatibility fixtures keep `HOS`. Full list: [`sdk-packages.md`](../framework/sdk-packages.md#system-names-work-item-5), [short names](../framework/sdk-packages.md#short-names-work-item-9). |
| Beta channel and app updates (2026-11-14) | [ADR 0271](../dev/adr/0271-beta-channel-and-automatic-app-updates.md), series `release-channels/base`. Work item 5 (branch `release-channels/5-template-workflows`): reusable workflows `kazoos-ci`, `kazoos-publish-to-store`, `kazoos-publish-packages`, `kazoos-tag-release`, `kazoos-sdk-update` in the `kazoos-solution` template, written only with `--templateRepository true` (output = `Os-AppTemplate`); apps call them `@v1`. Contracts for the other work items: GitHub App organisation secrets `KAZO_AUTOMATION_APP_ID` and `KAZO_AUTOMATION_APP_KEY` (work item 6); `repository_dispatch` of type `kazoos-sdk-released`, payload `version` and `channel` (work item 6); a version with a suffix = PR to the catalog's `beta` branch, submission branch `submit/<appId>_<version>` in the catalog when the app is there (work item 4); automation commits prefixed `Kazo OS SDK`, branch `kazoos-sdk/<version>` kept as a marker. The `v1` tag of `Os-AppTemplate` is created by Benoit (cloud threads do not push tags). Work item 6 (branch `release-channels/6-notify-app-repositories`): job `notify-apps` of `release.yml` waits for the packages on nuget.org, then `build/tools/notify-app-repositories.sh` sends the dispatch to `build/app-repositories.txt`; no App secrets = warning only. Benoit creates the App (steps in `dev/releases.md`). |
| Orphan content (2026-11-15) | Os#537 fixed following [ADR 0273](../dev/adr/0273-short-orphan-content-retention.md) (Benoit: 1 day, 5 minutes when storage is low): the `IndexedDbFileSystemMaintenance` pass runs when the desktop shows, every hour, after a deletion in the trash and when storage becomes low; age = time of chunk 0. Work item 4 of the `storage/base` series waits for this fix. Details: [`browser-infrastructure.md`](../dev/browser-infrastructure.md). |
| `storage/base` series (2026-11-15) | Work items 1 (binary content, database v5, conversion at the first boot), 3 (partial read, `ChunkedContentReadStream`), 4 (single copy of app files, `servedFiles` store, database v6) and 6 (streamed write, `IStagedFileContent`) merged; Benoit asked on 2026-11-15 for `storage/base` to go to `main` for the beta trial. Work items 5 (file address) and 7 (docs and version) remain. `KazoFile.WriteAllBytesAsync` no longer copies the array it receives. |
| `drive-providers/base` series (2026-11-17) | [ADR 0282](../dev/adr/0282-third-party-drive-providers.md), [ADR 0284](../dev/adr/0284-drive-provider-hosts-and-typed-server-address.md), plan [`drive-providers-plan.md`](../dev/plans/drive-providers-plan.md). Work item 7 (branch `drive-providers/7-developer-kit`): public conformance suite, `kazoos-drive-provider` template, guide [`drive-providers.md`](../framework/drive-providers.md), WebDAV sample and a partial test on the trimmed OS (the Feature installs, `mount` knows the type). Benoit (2026-11-17, "1a 2a"): the SDK compatibility fixture of a provider and the full journey on the trimmed OS (connect by the form, write, read back against a test WebDAV server) go to work item 9, after the SDK moves to 3.5.0. Work item 9 (branch `drive-providers/9-final`): SDK 3.5.0, fixture `Contoso.Sdk35DriveProvider` (a provider compiled against 3.5.0, current conformance suite), full WebDAV journey on the trimmed OS against a server answered by Playwright. Work item 8 (Os-AppMarketPlace) stays outside this PR. |
| `trimmed-e2e/base` series (2026-11-17) | [ADR 0281](../dev/adr/0281-app-end-to-end-tests-on-the-trimmed-os.md). Work item 1: the ADR (#597). Work item 2: shared harness `wasm2/KazoOs/build/app-e2e/` (`kazoos-app-e2e.mjs` starts the published trimmed OS `kazoos-wasm-<version>.zip`, installs the app with `kazopkg`; `smoke.mjs` short test) (#599). PR `trimmed-e2e/base` → `main` opened 2026-11-18 at Benoit's request; he approves it. Left after a release that carries the harness: work item 4, the `host.mjs` of IRC, Webamp, Word and Chess use the harness when `KAZOOS_E2E_*` is set, and Benoit moves the `v1` tag of Os-AppTemplate. |
| `feature/base` series, work item 26 (2026-12-01) | [ADR 0252](../dev/adr/0252-terminal-shows-a-guest-program.md), [ADR 0290](../dev/adr/0290-terminal-guest-program-adjustments.md). The Terminal references `Os-x86.Interface`, not on nuget.org yet: the package built from an Os-x86 commit is committed in `wasm2/KazoOs/local-feed/` (333 B, command in its `README.md`). The Terminal embeds `OsX86.Interface.dll` in its own package instead of depending on it (a prerelease dependency fails the pack, NU5104): a Kazo release therefore does not wait for nuget.org. When Os-x86 publishes the package, the local feed is removed. The Terminal's manifest declares the optional dependency `ca.kazo.x86` and the permissions `x86.programs.launch` and `x86.vm.use`. BoxedWine still has to move to `KazoVtConsole` (322 A) and `KazoConsole.Terminal` (325 A), in its own repository. |
| `feature/base` series, work item 27 (2026-12-02) | [ADR 0253](../dev/adr/0253-marked-sender-on-launch-and-open.md), [ADR 0291](../dev/adr/0291-marked-sender-adjustments.md). The sender is read from `IAppExecutionContext.Sender` (340 A), not only from the intent. The surface apps (`org.kazoos.desktop`, `org.kazoos.file-explorer`) are listed in `AppIntentDispatcher.SurfaceAppIds`: adding one changes what the log says about it, never its permissions. A launch with no `Sender` becomes `System:org.kazoos.system` in `AppLifecycleOrchestrator.MarkSender`: every new launch path of the OS must set its `Sender`. |
| `feature/base` series, work item 28 (2026-12-07) | [ADR 0255](../dev/adr/0255-relay-identities-and-decisions-of-a-feature.md), [ADR 0292](../dev/adr/0292-relay-feature-identities-adjustments.md). The OS keeps no identity decision (351 A): the Feature sends its rules again on `4004`, and `RealNetworkGrantReconciler` does not touch them. Decisions live in `SyncRecords` under the `proxy-identities` domain, which `SyncService` does not know and `ProxyGrantAuthority` does not read: never add it to the synchronized domains, a `Deny` would become a grant there. The server does not know an app is a Feature: `AppNetworkGateway.IsFeature` (set by `AppExecutionContextFactory` from the manifest's kind) checks it. |
| `feature/base` series, work item 29 (2026-12-08) | Sync of `main` (3.6.1) and version 3.7.0 (answers 360 to 366): public API folded (1042 entries), `changes/3.7.0.json`, the 10 Features rows moved to "Available features" of [`features.md`](../features.md) with their version (3.5.0 or 3.7.0). The series ends with the PR `feature/base` → `main`, which Benoit merges; the release is automatic. |
| [`known-test-failures.md`](known-test-failures.md) | Known pre-existing test failures (to name in a PR, not to hide) and recent environment tips. |

## Environment and pitfalls

Build workarounds (NuGet, Linux container, Playwright) and known flaky
tests are gathered in [`../dev/pitfalls.md`](../dev/pitfalls.md)
and [`../dev/building-and-testing.md`](../dev/building-and-testing.md).

## Historical notes

Notes written during the first phases; the paths and numbers they
cite date from when they were written.

| Note | Content |
| --- | --- |
| [`blazor-window-manager-bugs.md`](blazor-window-manager-bugs.md) | Lessons from the old Blazor window manager (base call forgotten in `OnAfterRenderAsync`, state of the v3 solution in August 2026). |
| [`manifest-serializer-notes.md`](manifest-serializer-notes.md) | Strict `AppManifest` serializer and canonical fixture. |
| [`p2-idb-008-filesystem-repository.md`](p2-idb-008-filesystem-repository.md) | Analysis of the IndexedDB file repository transactions (phase 2). |
