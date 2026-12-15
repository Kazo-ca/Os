> [Version française](../../../fr/wasm/dev/pitfalls.md)

# Pitfalls encountered and their solutions

This document summarizes, in broad strokes, the problems that cost time
during the rebuild of Kazo OS (phases 1 to 5, web phase, series v3, v3.1,
`exec` and `desk`) and how they were resolved. For each pitfall:
the **symptom** as it is seen, the **cause**, the **solution** (or
workaround) and the detailed source.

The technical detail of some older pitfalls is in
[`old/common-pitfalls.md`](old/common-pitfalls.md) (in English); the exact
build and test commands are in
[`building-and-testing.md`](building-and-testing.md).

## 1. Build and NuGet

| Symptom | Cause | Solution |
| --- | --- | --- |
| `NU1902` on `Microsoft.Build.Tasks.Git` treated as an error | NuGet security advisory on a build-only dependency | `export NuGetAudit=false` **as an environment variable** (not only `-p:`): the `UI.E2E` and `Templates.E2E` suites themselves rerun `dotnet run`/`dotnet pack`, which redo a restore. Without the variable, they all fail with "harness did not become ready". |
| Razor compilation errors in `Apps.Browser` (`ResponseBodyViewer.razor`, `switch`/`case`) although the code is correct | The .NET 10 SDK built by Ubuntu (`/usr/bin/dotnet`, 10.0.113) has a Razor compiler different from the Microsoft SDK | Install the Microsoft SDK (10.0.402 or newer) in `~/.dotnet` and put it first: `export PATH=$HOME/.dotnet:$PATH DOTNET_ROOT=$HOME/.dotnet` ([`building-and-testing.md`](building-and-testing.md)). |
| `NU1301` on the `local-nupkg` source | The local feed folder does not exist on a fresh checkout | `mkdir -p wasm2/KazoOs/artifacts/local-nupkg`. The `nuget.config` of the sample used `\` read literally on Linux; it now uses `/`. |
| `IOException … being used by another process` in `obj/…/compressed/` of Ecosystem | `test/test` and `Kazo.Os.Server` built at the same time share Ecosystem | Build the solution once, then run the hosts with `--no-build`. |
| `MsBuildIntegrationTests` of the manifest generator blocked forever | The `dotnet build` launched by the test leaves reused MSBuild nodes that hold the redirected output | Run the tests with `MSBUILDDISABLENODEREUSE=1`. |
| A test breaks after merging two parallel branches although each was green | Some tests count things (apps, manifests, commands: `BuildKnownLazyAppsTests`, `EcosystemBootCoordinatorTests`, `CommandParityTests`) and the documents quote those numbers | After each merge, rerun the complete suite and update the numbers in the tests **and** in the docs (`app-model.md`, `linux-commands.md`…). |
| A test refuses an "incompatible" app after an SDK version change | A test manifest hard-coded the SDK version (`"1.0.0"`) | Test manifests use `KazoOsSdk.Version`; refusal tests pin explicit versions. |
| The SDK compatibility package changes for no reason | It was rebuilt | The packages `Tests/fixtures/sdk-compat/packages/*.nupkg` (1.0.0, 1.1.0, 2.0.0) are committed and **never** rebuilt; they prove that apps compiled against a published version still load ([`../framework/sdk-packages.md`](../framework/sdk-packages.md)). |
| On Windows, a new file in a folder named `Packages` (for example `Platform/Kazo.Os.Platform.Core/Apps/Packages/`) does not show in `git status` and is missing from the commit | The `**/packages/*` rule of `.gitignore` (NuGet's folder) is compared without case on Windows | `git check-ignore -v <file>` shows it; add the file with `git add -f`. The files of those folders that are already tracked are not affected. |
| `NETSDK1098` when publishing `Kazo.Os.Server` for a RID with `-p:PublishSingleFile=true` | A property passed with `-p:` on the command line also applies to the referenced WebAssembly project (Ecosystem), which cannot be published as a single file | Put `PublishSingleFile` (conditioned on the RID) in the server's `.csproj`, never as `-p:`; `build/publish-server.sh` only passes `-r` and `--self-contained` ([`installable-server.md`](installable-server.md)). |

## 2. Trimmed publication and WebAssembly

| Symptom | Cause | Solution |
| --- | --- | --- |
| A non-trimmed publication (`-p:PublishTrimmed=false`) contains trimmed assemblies and crashes at runtime | The WebCIL conversion of the .NET SDK is incremental by file dates: it reuses the outputs of the previous trimmed publication | Delete `OS/Kazo.Os.Ecosystem/obj/Release/net10.0/{linked,webcil,tmp-webcil}` before publishing; `build/publish-trimmed.sh` does it ([ADR 0113](adr/0113-trimming-implementation-adjustments.md), [`trimmed-publish.md`](trimmed-publish.md)). |
| The `IL2110`/`IL2111` warnings appear only in the shipped app, never in tests | Test projects do not run the trimming analyzer | Verify with `build/publish-trimmed.sh` (local merge gate, fails on any `IL…` alert). Do not put `DynamicallyAccessedMembers` on component parameters captured by Razor closures: use `UnconditionalSuppressMessage` on the method, or pass the `Type` in a carrier object. |
| Trimming removes types used through reflection | Incomplete ILLink roots | The Kazo OS assemblies and the apps stay whole; only the framework assemblies are trimmed, with roots generated from the manifests (`Kazo.Os.TrimmerRoots.xml`, [ADR 0106](adr/0106-trimmed-release-publish.md)). |
| Rendering a Blazor window in a Web Worker costs too much memory | Each window worker loads its own .NET runtime: 66.5 MiB measured for 40 MiB allowed | Trial stopped, prototype kept off by default ([ADR 0133](adr/0133-window-rendering-in-worker-verdict.md), [`remote-window-rendering.md`](remote-window-rendering.md)). Heavy computations go through `KazoBackground.RunAsync`. |
| The published server answers `404` at `/` and `/index.html` while `dotnet run` works | `OverrideHtmlAssetPlaceholders` leaves `index.html` out of the published static assets manifest: no endpoint serves the page | The `UseOsPageFile` middleware (`OsPageRewrite.cs`) serves `wwwroot/index.html` without cache when no endpoint matches ([`server-hosting.md`](server-hosting.md)). |
| An app installed from the Store stops with `MissingMethodException` (for example `Int32.Parse(ReadOnlySpan<char>, IFormatProvider)`) while it works in Debug | The published OS framework is trimmed: an overload the OS does not use is removed, and the install check only compared the parameter count | `System.Private.CoreLib` stays whole and the check compares signatures ([ADR 0242](adr/0242-framework-api-for-installed-apps.md)). On the app side, test the package in the published OS (IRC's `tests/installed`); a missing member of another framework assembly is refused at install time. |
| A Feature that provides a drive type installs, `mount -t <type>` knows its form, but the first drive fails: "the assembly … could not be loaded" (`ProviderUnavailable`) | `AppPackage.GetDeclaredAssemblies` did not count the assemblies of `driveProviders`: the packer did not put the provider in `lib/` and the OS did not declare it to its lazy loader. Unit tests load the type directly and did not see it | Fixed in `drive-providers` work item 9; the full journey on the trimmed OS (`build/publish-trimmed.sh`, test WebDAV server) guards it ([`trimmed-publish.md`](trimmed-publish.md)). |
| A provider Feature's drive connects, then every operation fails: "The app does not hold 'drives.provide'" | The provider runs in the Feature's service process (`kazoos-svc`), and permissions are granted per user: the administrator's approval gave `kazoos-svc` nothing | The host aligns `kazoos-svc`'s permissions with the machine's decisions before each connection (`GrantFeatureServiceCapabilitiesAsync`, `DangerousCapabilityGate.EnsureDecidedAsync` without a prompt). |
| The Terminal of the published OS (Pages, `kazoos-wasm-<version>.zip`) does not open: "Could not load file or assembly 'OsX86.Interface'", while the local E2E tests pass on Windows | With the `wasm-tools` workload (Linux, CI, release), publishing runs a nested publish (`WasmNestedPublishApp`) that is not a build: MSBuild sets `_FindDependencies=false`, and `ResolveAssemblyReferences` stops looking for the files a referenced project keeps next to its assembly. A DLL referenced directly (the Terminal's `<Reference HintPath>`) then leaves the published `_framework`. Without the workload (Windows here), it is there | The Ecosystem sets `_ResolveReferenceDependencies=true`, and its publish fails when a `KazoOsRequiredPublishedAssembly` is missing (issue #678, 3.8.0). Check a publish on Linux with the workload (`build/publish-trimmed.sh`), not only on Windows. |
| A Feature drive just connected opens in Explorer on "Could not enumerate '/mnt/…': ProviderUnavailable" | The drive was mounted disconnected, as at login, and Explorer opened it before `OpenAsync` | `FeatureDriveSource.CreateAsync` waits for `OpenAsync` (bounded by 20 s) before mounting; only the remount at login still never waits. |

## 3. Browser, cache and stale page

| Symptom | Cause | Solution |
| --- | --- | --- |
| An app no longer opens after a rebuild: `download '…/Kazo.Os.Apps.<Nom>.<empreinte>.wasm' failed … TypeError: Failed to fetch` (SRI integrity error) | The tab keeps the `dotnet.js` of the previous build, which requests files whose hash has changed; the build is correct | Ctrl+F5 (or F12 ▸ Application ▸ Clear site data) and restart the dev server after a rebuild. Since [ADR 0162](adr/0162-restart-after-a-host-build-change.md), the OS detects the new build and offers to restart. |
| Blank page from `test/test` or `Kazo.Os.Server` launched with `--no-build` ("Static Web Assets are not enabled") | Without a launch profile, the host starts in `Production` and does not serve the assets of referenced projects | `ASPNETCORE_ENVIRONMENT=Development`. |
| The static assets of a referenced app are not found under `_content/<Projet>/…` | A referenced Blazor WebAssembly app project publishes its assets without a prefix | See [`old/common-pitfalls.md`](old/common-pitfalls.md) §1. |
| An installed app shows a page of its `wwwroot/` in an iframe and the iframe shows a second Kazo OS (only once published) | The published service worker answered every navigation outside the release with `index.html`, before the installed apps' cache; the development worker served the page | The installed apps' cache comes before the fallback, navigation included ([ADR 0243](adr/0243-serve-installed-app-pages.md)). Test an app with an iframe on the published OS (`build/publish-trimmed.sh`), not only in development. |
| A damaged PWA cache blocks startup | Corrupted bytes in the service worker cache | Startup guard in `index.html`, `RESET_CACHE` message, single reload ([`pwa-cache-recovery.md`](pwa-cache-recovery.md)). |
| Ctrl+Shift+T and Ctrl+Shift+W do not reach the terminal or the OS | Chrome keeps these shortcuts for itself outside an installed PWA | Known problem: install the OS as a PWA, or use the replacement keys of `keybindings.config` ([`../framework/window-model.md`](../framework/window-model.md)). |
| The PWA tests fail with `SocketException : Address family not supported` | The suite bound to `[::1]` and the container has no IPv6 | Fallback to `127.0.0.2`, a loopback address accepted as a secure context. |

## 4. Tests and E2E

| Symptom | Cause | Solution |
| --- | --- | --- |
| `ChangeEntriesTests` fails with "No data found" in the version PR | `collect-changes.sh` empties `changes/unreleased/` (and git does not keep the empty folder); an xUnit 2 theory with no data fails | The `unreleased/` files are checked in a single `[Fact]` that accepts an empty or missing folder (2.2.0 PR). Do not base a theory on a folder that can be empty. |
| The 16 tests of `E2E.Tests` fail with "harness did not become ready" | The harness launches with `--no-build -c Release` | Build in Release first (`dotnet build Kazo.Os.sln -c Release` or `Tests/Kazo.Os.BrowserHarness.Tests -c Release`). |
| The whole `UI.E2E` suite fails on "App launcher" not visible within 15 s, with no error | Work added to the first login (writing files in `FileSystemSeeder.SeedAsync`) pushes the desktop past the 15 s `CreateLocalProfileAndReachDesktopAsync` waits (13.8 s before the built-in sounds, 16.8 s with them) | Do not write big or many files during the login: run that work in the background after `SessionActivatedEvent` (the sounds: `OsSoundService` calls `FileSystemSeeder.InstallSoundThemesAsync`, [`system-sounds.md`](system-sounds.md)). Time the login with the test host before and after the change. |
| Unstable E2E tests when several suites run | The Playwright suites compete for CPU and ports | Run `E2E`, `UI.E2E`, `Pwa.E2E` and `TrimmedPublish.E2E` **one at a time**. |
| Chromium not found for Playwright | Browsers not installed at the expected location | `ChromiumLauncher` falls back to `/opt/pw-browsers/chromium`. Never run `playwright install`. |
| The offline test of `publish-trimmed.sh` fails on "Failed to load resource: net::ERR_FAILED" although the desktop opens | The OS's probes (`version.json`, the served page, the Store catalog) call `fetch` with no network; the browser logs each failure as an error | Do not probe when `navigator.onLine` is `false`: `BrowserOfflineHandler` (C#) and `hostBuild.js` answer "unreachable" without a request (#493). To find the resource, read `message.location` of console messages or the CDP `Network.requestWillBeSent` initiator. |
| A test reads the terminal output before it is complete | The output of a command in a worker arrives in several writes | Wait for the next prompt (`OutputFinished`) before reading. |
| `Window_runtime_*` time out; the console says "setPointerCapture … No active pointer with the given id" | `PointerEvent`s built in script have no active pointer behind them: `setPointerCapture` throws and the window chrome drops the gesture | Use the browser's real input (CDP `Input.dispatchMouseEvent` with `pointerType: pen`, `Input.dispatchTouchEvent`) and aim at a point of the handle that is really hit (`elementFromPoint`) once the opening animation is over: a corner handle is partly under the Close button (#493). |
| The Mobile choice test fails intermittently | Writing the setting in `~/.config/kazoos` is not instantaneous (2 s before [ADR 0090](adr/0090-filesystem-path-lookup-in-one-request.md), 235 ms after) | Wait for the switch before reloading. |
| Wrong ARIA states or red axe test | An ARIA attribute bound directly to a `bool` in Razor disappears when it is `false` | Write `"true"`/`"false"` ([`old/common-pitfalls.md`](old/common-pitfalls.md) §8). |
| Red axe test on `label-content-name-mismatch` (launcher, clock, Start menu, Quick access, Calculator keys MC, AC, x²) | The `aria-label` replaces the visible text without containing it (WCAG 2.5.3 "Label in Name") | Start the accessible name with the visible text: "Applications, app launcher", "09:00:00, System clock…", "MC, Memory clear" (#493). Putting the action first and the visible text after also works ("Launch Terminal, Open a shell…", "Open Settings, Customize Kazo OS"). Beware: axe 4.14 counts `aria-hidden` text as visible, so the launcher's `H_` mark is drawn by CSS (`::before { content: attr(data-mark) }`), which axe ignores. Tests find these buttons by prefix (`NameRegex = ^Launch X(,|$)`), not by exact name. |
| An `apps.config` edit test sometimes fails under load | The service read the file then started watching it: a write made in between was lost | Start watching first, then read (`AppInstallationService`, #493): 4 failures in 40 runs under load before, 0 in 40 after. Same rule for any "read then watch". |
| The quota test (`LowStorageSpaceTests`) never sees the storage full | Chromium rounds `navigator.storage.estimate()` (4 GiB then 3 GiB) and does not show `Storage.overrideQuotaForOrigin`; it only enforces that quota when it is set before the origin first opens its storage (set later, DevTools shows it but nothing is refused, even after a reload); it measures the compressed size, so repetitive data always passes | The OS treats a refused write as a full disk (ADR 0279). The test sets the quota (8 MiB) before the first navigation, then fills it with random bytes (#493). |
| `HardwareNavigationTests` fails on "Locator expected to have value '/home/admin'" after `history.back()` | A history Back less than 500 ms after a keyboard or mouse Back counts as the same gesture (`DUPLICATE_WINDOW_MS`, for Firefox and Safari); on a fast machine the test's steps fit in that time | Wait 600 ms before the test's `history.back()` (#493). |

### Unstable tests: causes found and fixed (2026-10-25)

These tests failed intermittently on CI or under load; the cause is fixed
(in the code or in the test), and no test was skipped. In a four-core cloud
container, each one passed 8 to 20 times in a row under load (four CPU loops
in parallel), except `CpuAccountingOverheadTests`, which passes 10 times out
of 10 on an idle machine but can still fail on a saturated one: it is a time
measurement.

| Test | Cause | Fix |
| --- | --- | --- |
| `A_command_that_spins_at_once` (`WorkerHost.Tests`) | A core counted as "free" as soon as a heartbeat arrived one period after the placement; a heartbeat sent while the command's assembly was loading (which yields) was enough on a loaded machine, and the next command was placed behind the loop. | The heartbeat reports how long each process's code has held the thread (`rn`); the core is free only if every hosted process has run its own code for at least one period ([`worker-processes.md`](worker-processes.md)). |
| `Kill_minus_9_of_a_spinning_command…` (`WorkerHost.Tests`) | Three races: the neighbors of a terminated worker exited 137 before the OS recorded the `Killed` reason (no "Killed" from the shell); output received from an abandoned session was not written; the killed command handed control back to the shell before its received output was written. The test also sometimes killed `spin` before it had started. | Neighbors marked killed before their session ends; received output written before the end (bounded); the test waits for `TestCommands.Spinning`. |
| `StaticSitesTests` (under load) | `kazowebd` opened a port and accepted requests before knowing the site of that binding: 503. The test waited for the first open port, not for all bindings (`intranet.hack` then went to an app of the fixture). | Accepting starts once the site table is up to date; the test waits for all bindings. |
| `zip`/`unzip` parity (`CommandParityTests`) | `ZipArchive.CreateEntry` stamps the entry with the machine's real clock: the two runs differed when they fell on either side of a 2 s boundary. | `zip` stamps each entry with the file's modification date, like Info-ZIP. |
| `CpuAccountingOverheadTests` (`ResourceAccounting.Tests`) | One pass of the same scenario varied by a factor of three: tiered compilation recompiled code in the background between passes, and the 300 `Task.Yield` waited for a thread-pool thread. The measured overhead ranged from -9 % to +15 %. | Tiered compilation turned off in this test project, full collection before each pass, single-threaded event loop (like the browser's main thread), order of the two modes alternated, five tries. Measured overhead: about 2 %. |
| `A_child_with_a_parent_exit_grace_period…` (`Core.Tests`) | The test checked that the grandchild was killed at the moment the child disappeared; the code kills it right after, in the same task (ADR 0147). | The test waits for both. |

**Known unstable** tests, not reproduced in 25 runs under load on
2026-10-25: one `AppInstallationService` test (about once in twelve before),
the web worker of `LocalNetworkTests`. Browser side (nightly workflow): the
detached window harness of the UI, `FileExplorerDownload` and
`BrowserHomePage` of `UI.E2E` under the load of the complete suite, and two
`Pwa.E2E` tests that wait for the file explorer. Rerun the suite alone before
concluding, and record the cause of any new case here. On GitHub Actions, a
failing test is rerun once and reported as unstable if it passes
([`ci-workflows.md`](ci-workflows.md#flaky-tests-and-retry)): that
signal is the starting point to find its cause.

**Remember when writing a test**: wait for the event that proves the wanted
state (the command runs, all bindings are open, both processes have ended),
never for a sign that comes before it (the process is placed, the first port
is open); never compare output that contains the machine's real time; to
measure time, turn off tiered compilation and compare passes made under the
same conditions.

## 5. Blazor, windows and SDK

| Symptom | Cause | Solution |
| --- | --- | --- |
| "Restart to update" lands on an older version, while Ctrl+F5 shows the latest | The previous version's service worker stays active as long as a Kazo OS tab or window (another tab, an extra screen, a detached window) belongs to it; the page opened with Ctrl+F5 is controlled by no worker, so the restart reloaded it under the old one. A page still running the old version (without the fix) always reloads the old one | `hostUpdate.js` looks up the site's registration even when the page is not controlled and activates the waiting worker (`SKIP_WAITING`) before the reload ([ADR 0223](adr/0223-restart-onto-the-new-version.md)). Once only after a deployment that brings the fix: Ctrl+F5, then "Restart". |
| An installed app takes the whole OS down: `_content/<app>/….razor.js` 404, "Failed to fetch dynamically imported module", then the host's fatal error | The page had no controller (Ctrl+F5, new tab) and the active worker came from an older deployment: it refused the page (ADR 0225), nobody served the app's files, and the exception went up to the only `ErrorBoundary`, the host's | The OS activates the worker of the page's release ([ADR 0237](adr/0237-activate-the-worker-of-a-newer-page.md)), an app's failure stays in its window ([ADR 0238](adr/0238-an-app-failure-stays-in-its-window.md)), and the OS and its apps start on the latest version ([ADR 0239](adr/0239-start-on-the-latest-version.md)). |
| F5 always goes back to an old version (the first seen in this browser), Ctrl+F5 shows the latest, then F5 goes back to the old one | The new version's worker stays waiting while a tab of the site is open; F5 does not release the tab, and a Ctrl+F5 page is not served by the worker, so it does not replace it | At boot, a page with no controller activates its version's worker (`adoptAtBoot`, [ADR 0241](adr/0241-replace-an-older-worker-at-boot.md)); a page of a version that has ADR 0239 restarts onto the latest version by itself. |
| At boot, `503` then "Failed to find a valid digest in the 'integrity' attribute" on a `_framework/` file, right after a deployment | GitHub Pages sends `503` responses for a while after a deployment; the response body does not match the hash and the browser refuses it. The file itself is fine (same name, same hash from one deployment to the next). A page with no service worker (Ctrl+F5) always goes to the network | The boot guard of `index.html` reloads by itself after 5, 15 then 30 s ([ADR 0224](adr/0224-retry-the-boot-after-a-server-error.md)). To check: compare the hash in `dotnet.<hash>.js` with the SHA-256 of the served file. |
| Moving or resizing a window does nothing, without error | A subclass overrode `OnAfterRenderAsync` without calling the base: the JavaScript module for moving was never loaded | `WindowAppBase` seals the Blazor lifecycle methods and exposes `OnApp*` hooks ([`../memory/blazor-window-manager-bugs.md`](../memory/blazor-window-manager-bugs.md)). |
| Timers, shutdown delays and the taskbar clock never fire | Nothing advanced the simulated clock in production | `SimulationClockDriver` advances `ManualSimulationClock`. |
| A static SDK facade (`KazoUser`…) does not find its context | `BuildRenderTree` and plain `ComponentBase` components run outside the ambient scope | Use `KazoUser.Describe(AppContext)` or `AppContext.Catalog` in these places ([`../framework/kazo-file-api.md`](../framework/kazo-file-api.md)). |
| The build refuses an app with `KOSAPP0030`/`KOSAPP0031` | The app references an internal project or injects a service outside the SDK (for example `IServiceProvider`) | Apps use only the public SDK, verified at build time ([`../framework/app-sdk.md`](../framework/app-sdk.md)). Inject the SDK interface directly. |
| A property added to `AppManifest` disappears from `manifest.json` | The allowlist of the strict serializer was not up to date | Update `AppManifestJsonSerializer` at the same time ([`old/common-pitfalls.md`](old/common-pitfalls.md) §2). |
| Inconsistent site page tests (`AmbientFrameSourceTests`) | Each `.razor` page must declare its `@inherits KazoComponentBase` (not in `_Imports.razor`) | Add `@inherits` explicitly in each page. |
| `@await Component.InvokeAsync<T>(…)` does not compile in Razor | The generic `<` is read as markup | Write `@(await Component.InvokeAsync<T>(…))`. |
| ASP.Kazo `View("texte")` looks for a view named "texte" | Same overload resolution as ASP.NET Core | Pass a model class or `View(viewName: null, model: x)` ([`../framework/asp-kazo-razor-views.md`](../framework/asp-kazo-razor-views.md)). |
| `curl -d` to an ASP.Kazo form answers 400 | Anti-forgery: each `curl` has its own cookie jar | Expected behavior. |
| xterm.js terminals erase the last cell or have a forced black background | `ESC[K` after a full line erases the last cell; `xterm.css` paints `.xterm-viewport` black | Handled in the C# line discipline and overridden in isolated CSS ([`terminal-emulator.md`](terminal-emulator.md)). |
| An element moved into a secondary screen no longer gets `ResizeObserver` callbacks or keys (`window.addEventListener`) | An observer only follows its own window's layout, and the surface registry only copies listeners put on `document` | Create the observer with `element.ownerDocument.defaultView.ResizeObserver`; listen on `document`, or on each surface's window with the registry's `watch(…)` ([`secondary-screen-desktop.md`](secondary-screen-desktop.md)). |

## 6. IndexedDB and files

| Symptom | Cause | Solution |
| --- | --- | --- |
| IndexedDB database broken after a version upgrade | Schema version number hard-coded | Always reference `KazoOsIndexedDbSchema.CurrentVersion`; version upgrades are tested with fixtures ([`old/common-pitfalls.md`](old/common-pitfalls.md) §3, [`building-and-testing.md`](building-and-testing.md)). |
| "Unknown IndexedDB transaction boundary" banner at startup | A transaction boundary used by a repository was not declared in the schema | Declared; a test now verifies that each `TransactionBoundary` is declared. If the banner comes back, it is a new bug. |
| Writing a setting took 845 ms and 604 transactions | Path resolution walked the storage segment by segment | A single `resolvePath` request (604 → 51 transactions, [`filesystem-path-lookup.md`](filesystem-path-lookup.md)). |
| A `KazoWebDb` record with `Id = 0` is stored under key 0 instead of being numbered | Normal IndexedDB behavior with `autoIncrement` | Put `[JsonIgnore(Condition = WhenWritingDefault)]` on `Id` ([`../framework/asp-kazo-site-data.md`](../framework/asp-kazo-site-data.md)). |
| The server's `GET /api/devices` fails on SQLite (`NotSupportedException` on `ORDER BY`) | SQLite cannot sort a `DateTimeOffset` column in the database | Sort in memory after the query (`AccountService.GetDevicesAsync`). |
| The desktop took 20 s to appear after "Create local profile" and the UI E2E tests timed out (15 s) | The login seeder copied the Néon icon pack (39 images) into the browser store before opening the session: about 10 s at the first login | Large shipped data is installed in the background after the login (`FileSystemSeeder.InstallIconPacksAsync`); keep `SeedAsync` to what the session needs at once. Measure with the browser before adding files to it. |
| After the upgrade to 3.0.0, `/etc/kazoos/*.config` cannot be read or written (`ProviderFailure`), settings silently at their defaults | The rename rewriter changed the file entries in place, then compared each record with itself to decide what to write: the new content hash was never written while the old chunks were deleted | Keep the records a step already changed and write them; check that the listed writes, applied to the stored database, give the rewritten one. Profiles already damaged are repaired once at boot (`RenamedContentRepair`, [`rename-migration.md`](rename-migration.md)). |
| After 3.2.1, the Store shows "The catalog 'official' could not be read" on a profile created before 3.0.0 | The rename migration rewrote `HackerOs-AppMarketPlace` as `KazoOs-AppMarketPlace` (404) in `/etc/kazoos/app-sources.config`; the repository is `Os-AppMarketPlace` | `RenamedAppRepositories` corrects Kazo-ca's old app repository names when the file is read ([`rename-migration.md`](rename-migration.md)); a name table that rewrites text cannot know a repository's new name, check external addresses |
| A test that runs `dotnet build` with redirected output hangs until the CI job times out (60 min) | The MSBuild worker nodes and the compiler server outlive the build and keep the pipes open, so reading the output to the end never finishes | Pass `-nodeReuse:false -p:UseSharedCompilation=false` and bound each wait (`MsBuildIntegrationTests`) |
| Saving or opening a 50 MB file takes 40 to 55 s in an app test, while the site does it in 4 s | The test host is started in Debug (`dotnet run -c Debug`, the default of `tests/e2e/host.mjs` in the app repositories): everything that computes in .NET (SHA-256, base64, JSON) is about 12 times slower there | Measure performance on the Release publish (`build/publish-trimmed.sh`) or a published OS, never on a Debug host ([`plans/large-file-save-profile.md`](plans/large-file-save-profile.md)). |
| The browser erases all of Kazo OS's data without warning (quota reached, Safari after 7 days without a visit, "clear site data") | Without `navigator.storage.persist()` the origin is "best effort" storage; neither Chrome nor Firefox raises an eviction event | The `kazoos.storage.marker` marker (`localStorage`) without the `kazoos` database is read as an eviction at boot, **before** the database is opened (opening it would create it again); a feature registers a marker of its OPFS. Protect the storage with Settings ▸ Storage or `KazoStorage.RequestPersistenceAsync` after a gesture ([ADR 0250](adr/0250-storage-persistence-and-eviction.md)). |

## 7. Cloud containers, GitHub and organization

| Symptom | Cause | Solution |
| --- | --- | --- |
| The GitHub Actions all failed (August to October 2026) | No runner available | During this period, a green local build and tests were authoritative. Since 2026-10-24, the workflows run again (`Verify Kazo OS WASM`, `Deploy to GitHub Pages`); the Playwright tests are in a separate workflow (`verify-browser-tests.yml`), run every night on `main` since issue #292. A green local build and tests are still required before merging. PRs then failed on unstable tests (`Kill_minus_9`, `ResourceAccounting`): the workflows rerun failing tests once ([`ci-workflows.md`](ci-workflows.md)). |
| GitHub Actions fails at "Setup .NET 10": `409 Unable to download https://dotnetorigin.blob.core.windows.net/...` | With a channel (`10.0.x`), the install script follows the `aka.ms` link, which pointed to a failing storage | Install an exact version: the `.github/actions/setup-dotnet-sdk` action reads `latest-sdk` and downloads from `builds.dotnet.microsoft.com` ([`ci-workflows.md`](ci-workflows.md#net-sdk-installation)). |
| `dotnet` missing in a cloud container | Nothing is preinstalled | `curl -sSL https://dot.net/v1/dotnet-install.sh \| bash -s -- --channel 10.0`. |
| A cloud thread cannot delete a GitHub branch (403) | Insufficient rights of cloud sessions | Benoit deletes merged branches himself with a prepared command. |
| The received branch name carries a suffix (`…-txf6mn`) | The harness assigns suffixed names | Work on the given branch; check that no orphan branch remains. |
| A thread stops without resuming | Account usage limit reached | The coordinator restarts stopped threads. |
| `pkill -f <motif>` kills the command itself (code 144) | The pattern also matches the command line of the shell | Run `pkill` alone, with a pattern that does not match itself. |
| Wrong base for a work item or unwanted merge into `main` | Several series in parallel | One integration branch `<série>/base` per series, one branch `<série>/<n>-<sujet>` per work item; only Benoit merges into `main` ([`../memory/README.md`](../memory/README.md)). |

## Tasks of this document

- [x] Gather the pitfalls from the plans, reviews, ADRs and project memory.
- [ ] Add here any new pitfall that cost time, in the same PR as its solution.
