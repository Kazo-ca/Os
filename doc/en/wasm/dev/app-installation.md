> [Version française](../../../fr/wasm/dev/app-installation.md)

# Uninstalling and reinstalling apps

Phase 2 of the [rebuild plan](plans/ecosystem-rebuild-plan.md) (section 6.3, decisions
D10 and D11), work item `rebuild/2-app-uninstall` of [ADR 0048](adr/0048-system-apps-and-uninstall.md).
System apps (D9) are described in [`app-model.md`](../framework/app-model.md#system-apps-adr-0048-1).

## Goal

Uninstalling an app removes it from the OS without erasing anything: it disappears from the
launcher, from search, from "Open With" and from the terminal, can no longer be launched
by any route, and its open windows close. Its settings
(`~/.config/<appId>/`, `/etc/<appId>/`), its logs and the user's
files stay in place: a reinstall finds everything again.

The state lives in two text files, as under Linux: `cat` shows what is
removed, `nano` has the same effect as the Settings app. It replaces the IndexedDB
`IsEnabled` flag of ADR 0032.

## `apps.config` files

| Scope | File | Owner and mode | Who writes |
| --- | --- | --- | --- |
| Machine | `/etc/kazoos/apps.config` | `system:system 0644` | an administrator, through `sudo` or the OS authentication agent (ADR 0055 §5) |
| User | `~/.config/kazoos/apps.config` | the user, `0644` | the user themselves |

```text
# /etc/kazoos/apps.config
[uninstalled]
org.kazoos.kazo-paint=true
org.kazoos.calculator=true
```

Reading rules (`AppsConfigDocument.Read`):

- `.config` grammar of ADR 0011, read line by line without a schema; only the
  keys of `[uninstalled]` count and the last occurrence of a key wins;
- `true`: uninstalled; `false` or absence: installed; any other value: line
  ignored with a warning in `/var/log/syslog`;
- identifier unknown to this build: ignored **without** a warning, line
  kept (the same file can serve several builds);
- identifier of a system app, or of an app on which a system app depends: ignored with
  a warning. Editing the file therefore does not bypass the protection;
- file missing or unreadable: nothing uninstalled.

Writes (`ConfigDocumentEditor`) touch only the line concerned:
comments, order and unknown identifiers are preserved. Reinstalling removes
the line.

### Effective state

An app is uninstalled for the session if it is listed in the machine file
**or** in the user's file, or if it depends (non-optional dependency,
transitively) on an app thus uninstalled.

| `AppInstallationState` | Meaning |
| --- | --- |
| `Installed` | neither listed nor dependent on a listed app |
| `UninstalledForUser` | uninstalled through the user's file |
| `UninstalledForMachine` | uninstalled through the machine file: only an administrator reinstalls it |
| `System` | system app, never uninstallable |

## Architecture

| Type | Project | Role |
| --- | --- | --- |
| `IAppInstallationService`, `AppInstallationService` | `Platform/Kazo.Os.Platform.Core/Apps` | reads, watches and writes the two files; keeps `AppEnablementRegistry` equal to the effective state |
| `AppsConfigDocument` | same | paths, tolerant reading, line-by-line writing, dependency closures |
| `AppEnablementToFilesMigration` | same | creates a commented `/etc/kazoos/apps.config` and copies into it once the old `IsEnabled = false` entries |
| `AppEnablementRegistry` | `Platform/Kazo.Os.Platform.Core/Lifecycle` | single launch checkpoint, now fed by the service; `Changed` event |
| `InstalledAppsPanel` | `Apps/System/Kazo.Os.Apps.Settings` | "Installed Apps" tab of the Settings app |

Single flow, whatever the origin of the change (Settings app, `nano`,
`/home` synchronization, login, logout):

1. `ReloadAsync` rereads the two files (system context for `/etc`, user
   context for their file);
2. the effective state is computed (union, then dependents);
3. newly uninstalled apps are stopped and disabled, dependents
   first, through `AppLifecycleOrchestrator.DisableAsync` (instances stopped,
   `AppDisabledEvent` published); reinstalled apps are re-enabled,
   dependencies first, through `EnableAsync`;
4. `Changed` is raised.

At startup, `EcosystemBootCoordinator` runs the migration then
`AppInstallationService.StartAsync`, which applies the machine file and sets up
the watches (`SettingsFilesWatcher`) before any login. Login
and logout (`SessionActivatedEvent`, `SessionLoggedOutEvent`) reread
the user layer and move its watch.

### Filtering

All routes consult `IAppEnablementRegistry`:

| Route | Effect of an uninstalled app |
| --- | --- |
| `AppLifecycleOrchestrator.LaunchAsync` | `AppLaunchStatus.Disabled` |
| `AppIntentDispatcher` (intents, `launch`) | refusal; `launch` answers "is not installed" |
| `FileAssociationResolver` | neither default nor candidate; the preferences of `/etc/kazoos/file-associations.json` and `~/.config/kazoos/file-associations.json` are **not** rewritten (a stale entry is skipped, ADR 0121) |
| Launcher and search (`LauncherAppProjection`) | absent; the open menu updates on `Changed` |
| Explorer, "Open With..." | absent from the list |
| File control and dialogs (`KazoComponentHost`) | skipped; if it was the chosen provider, the explorer takes over (`component.fallback`); an uninstall for the machine removes its line from `/etc/kazoos/components.config` (ADR 0156 §4, ADR 0158 §6) |
| Terminal (`ShellCommandResolver`, `ShellInterpreter`) | `command not found`, absent from `help` and from completion |

## Usage

```csharp
public interface IAppInstallationService
{
    event EventHandler? Changed;
    AppInstallationState GetState(string appId);
    IReadOnlyList<string> GetUninstallClosure(string appId);
    ValueTask<AppInstallationResult> UninstallAsync(string appId, AppInstallationScope scope,
        IAppFileSystemGateway? writer = null, CancellationToken cancellationToken = default);
    ValueTask<AppInstallationResult> ReinstallAsync(string appId, AppInstallationScope scope,
        IAppFileSystemGateway? writer = null, CancellationToken cancellationToken = default);
}
```

- `GetUninstallClosure(appId)`: the apps that depend on it (dependents first)
  then the app itself; the confirmation dialog lists them.
- `PlanUninstallAsync(appId)` (ADR 0097 §5): the closure and the active
  processes it will stop (`AppProcessInfo`: PID, app, name, user), without
  changing anything. Settings lists them in the confirmation ("These processes
  will be stopped"). The result of `UninstallAsync` gives
  `StoppedProcesses`, with `Forced` for those killed after their delay; each is
  written to `/var/log/syslog`. In the SDK: `KazoAppManagement.PlanUninstallAsync`
  and `UninstallWithReportAsync` (`KazoUninstallPlan`, `KazoUninstallReport`).
- `UninstallAsync` writes the entire closure in the scope's file.
  Refusals: `apps.app.system:<id>`, `apps.closure.system-app:<system id>`,
  `apps.app.not-found:<id>`, `apps.session.required`.
- `ReinstallAsync` removes the app and its mandatory dependencies listed in the
  same scope. Refusal in user scope if the app (or a dependency) is
  uninstalled for the machine: `apps.uninstalled-by-administrator:<id>`.
- `writer`: gateway whose rights decide on a **machine** write,
  normally the calling app's `AppContext.FileSystem`. A refusal throws
  `KazoUnauthorizedAccessException`, which triggers the administrator approval
  prompt of ADR 0042; the app retries once approval is given.
  Without `writer`, the session user writes with their own rights. The user
  scope is always written as the session user.
- Each change is logged in `/var/log/syslog`, for example
  `apps: org.kazoos.calculator uninstalled (scope=machine, by=alice)`.

Since phase 4 (`rebuild/4-sdk-user-and-apps`), apps no longer use this
service directly: they go through the SDK's `KazoAppManagement`, behind the
dangerous capability `apps.manage` (ADR 0056 §3, [`app-sdk.md`](../framework/app-sdk.md)).
For the machine scope, the gateway first asks the OS authentication
agent to confirm an administrator
([`admin-authentication-agent.md`](admin-authentication-agent.md)), then the OS
writes `/etc/kazoos/apps.config` itself as `system`: the `writer` parameter
receives this system gateway, and the prompt of ADR 0042 is no longer
used for this file. The list of installed apps is read
by `KazoApps` without a capability.

### Settings app, "Installed Apps" tab

- one line per windowed app (name, publisher, version), then the terminal
  commands in a collapsed section; services remain managed by the Services tab
  of the System Monitor;
- "System" badge without a button for a system app;
- **Uninstall** for an installed app, with confirmation: list of the
  dependents taken along, "Only for me" / "For all users" choice for an
  administrator (a standard user has only their own scope); "For all
  users" opens the authentication agent window, where the administrator
  retypes their password;
- for a site (`Web` app) taken along by the uninstall, the confirmation
  announces that its browser database `kazoweb.<id>` will be deleted; it is deleted
  after the uninstall by `UninstallAsync`, the only data that an
  uninstall erases (ADR 0088 §4, [`asp-kazo-site-data.md`](../framework/asp-kazo-site-data.md));
- **Reinstall** for an app uninstalled in a scope that the user
  can modify; otherwise the notice "Uninstalled by the administrator";
- the old enable/disable switch is gone;
- since phase 4, the panel uses only the SDK: `AppContext.AppManagement`
  for the list and the changes, `AppContext.Catalog.Changed` to
  refresh, `KazoUser.Describe(AppContext)` to know whether the user is
  an administrator.

## Implementation decisions

- **A single state.** "Disabled" and "uninstalled" are now one. The
  IndexedDB store keeps the manifest snapshot, but the OS no longer reads or
  writes `IsEnabled`; its schema version does not change.
- **`DisableAsync` and `EnableAsync` become internal** to
  `Kazo.Os.Platform.Core` (visible to tests through `InternalsVisibleTo`): only
  the installation service calls them. The orchestrator no longer receives
  `IOsSettingsService` or `IPersistentAppCatalogRepository`.
- **Dependents uninstalled implicitly.** A hand-written line for
  a library also uninstalls its dependents, even if they are not
  listed: an app whose mandatory dependency is missing cannot run.
  The Settings app writes the entire closure, so that reinstalling
  is explicit.
- **Machine file created at startup** by the migration (system context),
  so that it belongs to `system` and later writes modify
  only its content.
- **Synchronization.** The "AppCatalog" domain of ADR 0033
  (`AppCatalogSyncService`, `AppCatalogSyncPayload`) is removed. The user
  file is under `/home` and travels with the "FileSystem" domain;
  `/etc` is not synchronized. The `SyncDomain.AppCatalog` enumeration remains
  on the server side for already stored data.
- **Deviation from the ADR's signature:** `UninstallAsync` and `ReinstallAsync`
  take an additional `writer` parameter. The ADR's "caller's context" is thus
  passed explicitly, as for `IOsSettingsService`
  (ADR 0044), rather than through the ambient `Kazo*` context, which does not exist in
  a Blazor event handler.
- **`GetState` of an unknown identifier** throws `ArgumentException`: the ADR
  does not provide an "unknown" state.
- **English interface**, like the rest of the Settings app.

## Contract tests

`Tests/Kazo.Os.Platform.Core.Tests/Apps/AppInstallationServiceTests.cs`
(ADR 0048 section 7):

- user uninstall: file written, launch refused, instance
  stopped, data kept, log line;
- reinstall: line removed, launch possible again;
- system app and closure containing a system app refused;
- `apps.config` lines of a system app or with an invalid value ignored with a
  warning, unknown identifier silently ignored;
- machine scope without rights: `KazoUnauthorizedAccessException`; approved
  write: file written, effect for all users;
- effective state machine OR user, user layer removed at
  logout, user reinstall refused for a machine
  uninstall;
- dependency closure at uninstall and at reinstall;
- modification of `apps.config` through the file API taken into account without
  a restart;
- editing that preserves comments and unknown identifiers;
- migration: `IsEnabled = false` becomes a `[uninstalled]` line, only once,
  never for a system app, file owned by `system`.

Elsewhere: `ShellCommandResolverTests.Uninstalled_commands_are_neither_resolved_nor_listed`,
`EcosystemBootCoordinatorTests.BootAsync_moves_persisted_disabled_entries_into_the_machine_apps_config`,
and the existing tests of the launcher, the association resolver and the
intent dispatcher, which already rely on the registry.

## Apps installed from a GitHub repository

ADR [0182](adr/0182-install-apps-from-github.md) adds a third origin of apps,
next to system apps and built-in apps: a `.kazoapp` package published by the
app's GitHub repository on its `kazoos-packages` branch, read through
`raw.githubusercontent.com`.

```text
kazopkg install Kazo-ca/Os-App-Webamp            # for yourself if the source is trusted
kazopkg install Kazo-ca/Os-App-Webamp@1.0.0 --system   # for everyone, admin approval
kazopkg update                                         # every installed app
kazopkg list | info <repo> | remove <appId> [--user|--system]
kazopkg rollback <appId> [--user|--system]             # goes back to the kept version (ADR 0214)
kazopkg repair [--system]                              # finishes or undoes an interrupted install
kazopkg disable <featureId> [--yes] | enable <featureId>   # a disabled feature stays installed (ADR 0287)
kazopkg sources [add <source> [--trusted] | remove <source>]
kazopkg policy [block|unblock app|category|capability <value>]
```

ADR [0189](adr/0189-app-sources-trust-and-per-user-install.md) (built as
described by ADR [0208](adr/0208-hack-store-sources-trust-build.md)) adds
trusted sources, the install for oneself, the block list and the two-step
approval:

- **Sources**: `/etc/kazoos/app-sources.config` (created at startup, mode
  0644) has four sections. `[hosts]` gives the download host; `[catalogs]` the
  catalogs (`official=https://…/catalog.json`); `[trusted]` the sources
  (`catalog:<name>`, `github.com/<owner>` or `github.com/<owner>/<repo>`) set
  to `true` (trusted) or `false` (added but untrusted); `[updates]` the
  `interval-hours` (1 to 720, 6 by default). The defaults are fixed when the
  host is compiled (official catalog, `catalog:official` and
  `github.com/Kazo-ca` trusted) by the MSBuild properties
  `KazoOsAppCatalogs`, `KazoOsTrustedAppSources` and
  `KazoOsAppUpdateIntervalHours`. An administrator adds a source without
  redeploying, with `kazopkg sources add`, Settings ▸ Apps ▸ Sources and block
  list, or `sudo nano`. The startup creates the file only when it is missing
  and never rewrites it: a file with **no `[catalogs]` section at all** (one
  written by a development build before the section existed) gets the host's
  catalogs when it is read, with their trust unless `[trusted]` sets it. An
  empty `[catalogs]` section is the administrator's choice and is kept.
- **Trust levels**: *verified* for the official catalog, *trusted* for a
  built-in source or one set to `true`, *untrusted* otherwise.
- **Block list**: `/etc/kazoos/app-policy.config` (created at startup) has
  `[blocked-apps]`, `[blocked-categories]` and `[blocked-capabilities]`, with
  defaults fixed at compile time (`KazoOsBlockedApps`,
  `KazoOsBlockedAppCategories`, `KazoOsBlockedAppCapabilities`). A blocked
  app cannot be installed for oneself: only for everyone, after approval.
- **Install for oneself**: without `--system`, an app from a trusted source,
  not blocked and not already installed for the system, is installed in
  `~/.local/share/kazoos/apps/<appId>/<version>/` with a line in
  `[installed]` of `~/.config/kazoos/installed-apps.config`, without an
  administrator. One copy at a time: an install for everyone removes the
  personal copies, and a personal copy of an app already installed for the
  system is refused.
- **Two-step approval**: an install for everyone, an untrusted source (even for
  oneself) and an uninstall for everyone ask, every time and even under
  `sudo`, for a fresh administrator sign-in, then the window that shows the
  app, its version, its size, its source, its trust level and its capabilities
  (`AppInstallApprovalOverlay`). The same window serves the Store and
  `kazopkg`. `--allow-untrusted` no longer exists. Editing the sources or the
  block list asks for one administrator authentication.
- **Catalog**: it is built when the page starts, with the personal apps of
  every user; each session only sees its own (`InstalledPackageCatalog`). If
  two users have different versions of the same app, the newest one is loaded
  for both.
- **Checks before the administrator prompt**: SHA-256 of the package
  (`index.json`) and of each file, identifier, `sdkCompatibility`, APIs present
  in the OS, app on the main thread. `KazoOsPack` already runs the API check at
  build time, against the surface published with the OS
  ([ADR 0277](adr/0277-trimmed-api-check-before-publishing.md)); this one stays.
- **Writing for everyone**: `/usr/lib/kazoos/apps/<appId>/<version>/` and a line
  `<appId>=github:owner/repo@version` in `[installed]` of
  `/etc/kazoos/apps.config`. The previous version's folder is kept for
  `kazopkg rollback` (only one, [ADR 0214](adr/0214-hack-store-hot-add-signing-transactions.md));
  `kazopkg update` keeps each copy where it is.
- **No restart** ([ADR 0214](adr/0214-hack-store-hot-add-signing-transactions.md)):
  the app appears at once. Only the update, removal or rollback of an app already
  loaded in the page waits for a restart of Kazo OS; `kazopkg list` shows
  `(restart pending)` until then.
- **Dangerous capabilities**: asked at first launch, as for any non-system app;
  except for a feature (ADR 0260), whose installation consent is the machine
  approval (section [Features](#features-adr-0260)).
- **Publishing**: `dotnet build -c Release -t:KazoOsPack` in the app project
  writes the package and `index.json` to `bin/kazoos-packages` (property
  `KazoOsPackageOutput`), to push to the `kazoos-packages` branch; the
  `publish-packages.yml` workflow of the `kazoos-solution` template does it on
  a `v*` tag, unsigned ([ADR 0219](adr/0219-app-authors-signing-tool.md)). The
  package holds every static resource of the project, declared or not: the
  `wwwroot/`, the collocated JavaScript (`.razor.js`) and the scoped CSS bundle
  (`<assembly>.bundle.scp.css`); those the app does not declare are added, with
  their SHA-256, to the **package's** manifest only
  ([ADR 0221](adr/0221-pack-all-static-web-assets-of-an-app.md)). It also
  holds the satellite assemblies of the app's assemblies,
  `lib/<culture>/<assembly>.resources.dll` (not the SDK's)
  ([ADR 0222](adr/0222-installed-app-satellite-assemblies.md)), and the
  app's own libraries with their satellites
  ([ADR 0261](adr/0261-app-libraries-and-shared-versions.md),
  [section below](#app-libraries-and-shared-versions-adr-0261)).
- **`wwwroot/` resources** ([ADR 0206](adr/0206-serve-installed-app-assets.md)):
  at the app's first launch in the session (its icons,
  `presentation.iconAssetPaths`, as soon as the OS starts and after its
  install or update, so the launcher, the Start menu and the desktop show them
  before that launch, issue #420), the OS writes for each declared
  resource a `servedFiles` row pointing at the content of the file in the
  app's folder, without reading or copying it: the file's `contentHash` must
  be the manifest's SHA-256, otherwise the address is not served and the app
  is marked damaged ([ADR 0274](adr/0274-single-copy-of-app-files.md)); the
  service worker serves it at
  `_content/<assembly>/<path>`, the same address as an app compiled into the
  OS (tags, `import()`, CSS, Web Workers and their `importScripts`, and an
  HTML page loaded in an iframe, [ADR 0243](adr/0243-serve-installed-app-pages.md)). On
  `localhost`, the OS registers `service-worker.js?mode=installed-apps`, which
  serves only those files. A page loaded with Ctrl+F5 is not controlled: the OS
  asks the active worker to claim it, which it does when the page runs its
  release; when the page runs a newer release (a deployment since), the OS
  activates the worker of that release, and the tabs of the older one restart
  onto it ([ADR 0237](adr/0237-activate-the-worker-of-a-newer-page.md));
  otherwise (offline, install too long) the files are not served (line in
  `/var/log/syslog`) and the OS asks again at the next launch. Cleaning the rows, shared by every tab,
  also keeps the files of apps another tab installed on disk
  ([ADR 0225](adr/0225-serve-installed-app-files-to-every-page.md)).
- **Scoped CSS** ([ADR 0221](adr/0221-pack-all-static-web-assets-of-an-app.md)):
  once `<assembly>.bundle.scp.css` is served, the OS adds a
  `<link rel="stylesheet">` to it to the page, once per session, as the host's
  `styles.css` sheet does for a compiled app.
- **Translations** ([ADR 0222](adr/0222-installed-app-satellite-assemblies.md)):
  before loading one of the app's assemblies, the OS reads its satellite
  `lib/<culture>/<assembly>.resources.dll` for each Kazo OS language
  (`InstalledAppSatellites`) and loads it: `IStringLocalizer` and
  `ResourceManager` find its translated texts, whatever the process's `LANG`.
  `AppPackage` refuses a satellite that translates no declared assembly.
- **Limits**: see the section of the same name in ADR 0182 (main thread
  only); the `wwwroot` resources limit is lifted by ADR 0206, the one on the
  app's dependencies (projects and third-party NuGet packages) by ADR 0261.

Tests: `AppPackageGatewayTests`, `AppSourcesAndPolicyTests`,
`InstalledAppsImageTests`, `AppPackageWriterTests`, `AppPackageTests`
(Platform.Core), `AppInstallApprovalOverlayTests` (Platform.Blazor),
`KazopkgCommandTests` (Commands.Wave5), the `kazopkg` scenario of
`CommandParityTests`, `InstalledAppAssetPublisherTests` (Ecosystem),
`InstalledAppSatellitesTests` (Ecosystem), `PackagedWebAssetsTests` and
`PackagedSatellitesTests` (Tools.ManifestGenerator) and
`TrimmedPublishTests.InstalledApps.cs` (test package
`Tests/fixtures/installed-app` installed by `kazopkg` in the trimmed publish,
run by `build/publish-trimmed.sh`).

## Features (ADR 0260)

ADR [0260](adr/0260-feature-app-type.md) adds the `Feature` app kind: an
optional feature of the OS (WSL-like), one identity, one package, one
permissions screen, installed for the whole machine by an administrator. Its
SDK model (`FeatureDefinition`, `FeatureEntryPoint`, child manifests) is in
[`app-model.md`](../framework/app-model.md#features-featuredefinition-adr-0260).

- **Disable without uninstalling** ([ADR 0287](adr/0287-disable-a-feature-without-uninstalling-it.md)): an administrator
  lists the feature in `/etc/kazoos/features.config` (`[disabled]`), through
  Settings ▸ Features or `sudo kazopkg disable`. It stays installed; it, its
  children and the apps that depend on it no longer run (`Disabled` state).
  The uninstall through `apps.config` wins when both apply.
- **Package**: `manifest.json` is the feature's manifest (kind `feature`,
  without `entryPoint`); each child has its own file
  `entrypoints/<suffix>.json`, an ordinary manifest of its kind with
  `parent: "<feature>"`, and `kazoos-package.json` lists them under
  `manifests` (a package without that list is read by the `entrypoints/`
  prefix). `AppPackage.Read` validates each child as a manifest of its kind,
  then the set (`AppManifestValidator.ValidateFeature`: version, publisher,
  permissions within the set, `apps.package.bad-manifest` otherwise). An
  ordinary package with an `entrypoints/` file is refused
  (`apps.package.unexpected-file`), and so is a child manifest at the root (a
  child is never installed alone). `AppPackageWriter.Write` and `pack` write
  the children found in `entrypoints/` next to the project's `manifest.json`.
- **System-wide only**: `kazopkg install --user` refuses a feature
  (`apps.package.feature-system-only`, "A feature is installed for the whole
  machine, by an administrator"). A catalog's `catalog.json` carries
  `kind: "feature"` on its entry: the Store lists it with the apps, says on
  its page that it is installed for the whole machine and offers "Install for
  everyone" only; the refusal on click remains the safety net (a catalog
  without `kind`, a package that turns out to be a feature when read).
  Without an option it goes to everyone (`/usr/lib/kazoos/apps/<id>/<version>/`, the children
  under `entrypoints/`), with the two-step approval. The approval window says
  it is a feature, names its entry points and shows the **set** of
  permissions, once.
- **Consent = machine approval**: once the package is written, the OS writes
  into `/etc/kazoos/app-permissions.config` an `allow` line for every
  dangerous capability of the feature and of each child (and the declared
  real-network ports, ADR 0233 §4). No approval window appears at the first
  launch of an entry point; a user's own refusal (ADR 0049 §9) stays
  possible in Settings ▸ Permissions. Removing the feature erases those
  lines. `kazopkg install` says so ("approved for the whole machine…") instead
  of the first-launch note.
- **Catalog**: at boot and on every addition, `InstalledAppsImage` reads the
  children listed by the feature's `kazoos-package.json`; a feature with a
  missing or invalid child is left out with a warning. `HostAppCatalog` adds
  the feature and its children together; an error on a child leaves the whole
  feature out. In `AppCatalog`, a child is attached to its feature
  (`FeatureChildren`, `GetFeatureOf`, `GetFeatureChildren`): the feature
  activates before its children, the children of a refused feature (SDK) are
  refused with it, and a child whose feature is missing or is not one, or
  that asks for a permission outside the set, fails the catalog
  (`catalog.feature.parent.missing`, `catalog.feature.parent.kind`,
  `catalog.feature.capability-outside-set`).
- **Commands**: in `AssignCommands`, the commands of a feature's children
  come before those of ordinary apps (after system apps): `x86` cannot be
  masked by an app installed later; of two features with the same name, the
  first activated wins, the other gets `catalog.command.duplicate`.
- **Enabling and disabling as a block**: `AppsConfigDocument.ExpandDependents`
  and `ExpandDependencies` treat `parent` as a required dependency; disabling
  the feature (Settings, `apps.config`) disables its children, enabling it
  again enables them. An `[uninstalled]` line naming a child is ignored with
  a warning, and `UninstallAsync` or `ReinstallAsync` on a child fails
  (`apps.app.feature-child:<id>:<feature>`); a child's state is its feature's.
- **Execution**: each child is an app in its own right (process, command,
  window, service), with its subset of permissions only; the feature itself
  has no entry point and `AppEntryPointDiscovery` skips it. A package whose
  child does not run on the main thread is refused like any installed app
  (`apps.package.worker-unsupported`).
- **Settings ▸ Applications** lists the features in a group of their own,
  each with its entry points (name, kind, id) without an action of their own;
  uninstalling or reinstalling is done on the feature. An app's page
  (`KazoAppInfo.ParentId`) names its feature. The "Features" section of
  Settings (ADR 0249, adjusted by ADRs 0285 and 0287) lists the installed
  features, disables or enables them, and shows the pages they add ([`feature-settings-pages.md`](../framework/feature-settings-pages.md)).
- **Provided services** ([ADR 0262](adr/0262-feature-service-registry-and-async-resolution.md),
  [`feature-services.md`](../framework/feature-services.md)): the feature's
  manifest lists `providedServices`; their code is a declared assembly of the
  package. `AppPackage.Read` refuses a contract that is not in a shared
  library of the package (`apps.package.service-contract-not-shared`), and
  the installer a feature that provides a contract another feature of the
  catalog already provides (`apps.package.service-already-provided`).
- **Provided drive types** ([ADR 0282](adr/0282-third-party-drive-providers.md) §1,
  [`drive-providers.md`](../framework/drive-providers.md)): the installer refuses
  a feature that declares a drive type another feature of the catalog already
  provides (`apps.package.drive-type-already-provided`); an update of the same
  feature is not compared with itself.
  `AppCatalog` no longer removes an app for an **optional** dependency out of
  range: `KazoFeatures` answers it `VersionMismatch`.

Tests: `FeatureDefinitionTests` (App.Abstractions), `AppDefinitionInspectorTests`
and `ManifestWriterTests` (Tools.ManifestGenerator), `AppCatalogTests`,
`AppPackageTests`, `AppPackageWriterTests`, `InstalledAppsImageTests`,
`AppInstallationServiceTests` and `AppPackageGatewayTests` (Platform.Core).

## App libraries and shared versions (ADR 0261)

ADR [0261](adr/0261-app-libraries-and-shared-versions.md) (issue #419) puts in
the package the assemblies the app needs that the OS does not bring, and loads
one copy per page of a **shared** library. ADR
[0256](adr/0256-app-libraries-implementation-adjustments.md) adjusts its
implementation. For authors:
[`app-repository.md`](../framework/app-repository.md#libraries-of-the-app).

- **An ordinary library goes with the app, nothing more** (ADR 0256 §1): a
  library its author did not mark as shared is managed neither by Kazo OS nor
  by the Store. The OS checks the file like any file of the package and loads
  it before the app; there is no catalog entry, no dependency resolution, no
  version comparison between apps, no restart offer, no refusal based on its
  version. The rules below about the single copy, the choice of the copy, the
  major version and "Restart to finish" hold for a **shared** library only.
- **In the package**: `KazoOsPack` puts in `lib/` the outputs of the
  `ProjectReference` items, the assemblies of the NuGet packages and the
  referenced DLLs the build copies next to the app, with their satellites
  (`lib/<culture>/<library>.resources.dll`). What the OS brings stays out, by
  assembly name (property `KazoOsProvidedAssemblyPattern`: `Kazo.Os.*`,
  `System*`, `Microsoft.*`, `MudBlazor*`, `netstandard`, `mscorlib`,
  `WindowsBase`). `kazoos-package.json` gains the `libraries` list:

  ```json
  "libraries": [
    { "name": "Kazo.Irc.Protocol", "version": "1.0.0.0", "sha256": "…", "shared": false }
  ]
  ```

  `name` is the simple name of the assembly (file `lib/<name>.dll`), `version`
  its assembly version. A package without the list (made before the ADR) has
  no library.
- **Checked when read**: `AppPackage.Read` reads each listed library again in
  its assembly (`AppPackageLibrary.Describe`): file present
  (`apps.package.missing-assembly`), same SHA-256
  (`apps.package.hash-mismatch`), same name, same version and same `shared`
  mark as the assembly says, and not an assembly the manifest declares
  (`apps.package.bad-description`). `AppPackage.Assemblies` holds them:
  `AppPackageApiCheck` checks them against the runtime like the app's assembly
  (ADR 0242).
- **The `shared` mark**: the author of the library sets it, with
  `<KazoOsSharedLibrary>true</KazoOsSharedLibrary>` in the library's project.
  The property writes
  `[assembly: AssemblyMetadata("Kazo.Os.SharedLibrary", "true")]` into the
  assembly: the mark follows the library whatever way it is referenced
  (project, DLL, NuGet package), the app declares nothing, and a package
  cannot mark as shared a library that is not.
- **Refused at installation**: `apps.package.library-reserved` protects the
  OS: a package does not replace an assembly of the OS, of the .NET runtime or
  of a built-in app with a library of the same name (only the name counts,
  never the version; a library already loaded from another package is not an
  assembly of the OS); `apps.package.library-major-mismatch` when a shared library has another
  major version than the copy of an installed feature (the message gives both
  versions and the feature). Without a feature, two apps with two different
  major versions are both installed. Both refusals come before any
  administrator is asked; the Store shows them as an incompatible version.
- **Loading**: `InstalledAppsImage` reads `libraries` from the
  `kazoos-package.json` of each installed app (`InstalledApp.Libraries`).
  Before loading an assembly of the app, `InstalledAppLibraries` loads its
  libraries, satellites included. A library that is not shared comes from the
  app's folder. For a shared library, `InstalledLibraries.Choose` takes the
  copy of an installed feature of the same major version, otherwise the newest
  copy of that major version among the installed apps; the choice is written
  to `/var/log/syslog`
  (`libraries: Os-x86.Interface 1.2.0 loaded for ca.kazo.boxedwine (feature ca.kazo.x86)`).
- **Copy already loaded**: .NET does not unload an assembly. When the copy in
  the page lacks what the app expects (another major version, or older than
  the app's) and a restart would load another one, the app stays served by the
  loaded copy, a line says so in `/var/log/syslog`, and the app is shown as
  "Restart to finish" (`KazoInstalledPackage.Loaded` is `false`,
  `RestartRequired` in the install report) in the Store and `kazopkg list`.
  The same holds for a feature installed with a newer copy than the one
  already loaded.
- **One load context** (ADR 0256 §3 to §5): every installed app shares the
  default load context. Two libraries that are **not shared** with the same
  simple name in two apps: the first one loaded serves both, the second is
  noted in the log, nothing else. Two **major**
  versions of a shared library are installed together, but only one is in the
  page at a time: the app of the other major version asks for a restart. The
  provider of a shared library is the installed feature that carries it **and
  declares that it provides one of its interfaces** (`providedServices`,
  ADR 0262); the provisional rule of ADR 0256 §5 (any feature that carries it)
  is removed: a feature that carries the library without providing any of its
  contracts is a client like an app.

Tests: `AppPackageLibraryTests`, `InstalledLibrariesTests`,
`InstalledAppsImageTests` and `AppPackageGatewayTests` (Platform.Core),
`InstalledAppLibrariesTests` (Ecosystem), `PackagedLibrariesTests` and
`MsBuildIntegrationTests` (Tools.ManifestGenerator, fixture
`ManifestGenerator.Fixtures.WithLibrary`), and the two-assembly package of
`Tests/fixtures/installed-app` installed in the trimmed OS
(`TrimmedPublishTests.InstalledApps.cs`).

## The Kazo OS Store and the catalogs

ADR [0212](adr/0212-hack-store-app-build.md) builds the **Kazo OS Store** app
(`org.kazoos.store`, ADR [0188](adr/0188-hack-store-and-app-catalog.md)): a
system app that cannot be uninstalled, in the Start menu's Quick access panel
(ADR [0268](adr/0268-store-in-start-menu-quick-access.md); it was pinned by default before).

```text
kazopkg install org.example.notes          # looked up in the catalogs
kazopkg install org.example.notes@1.0.0    # a published version
kazopkg install catalog:official/org.example.notes
kazopkg info org.example.notes
```

- **Catalogs**: each `[catalogs]` entry names a `catalog.json`
  (`schemaVersion` 1, `packages` branch of the catalog repository). The file's
  paths (package, icon, screenshots, descriptions) are relative to
  `catalog.json`. The OS keeps it 5 minutes; an invalid app or version is
  skipped with a warning in `/var/log/syslog`. Each entry carries a `kind`:
  `app` when absent, `feature` (ADR 0260 §4: listed with the apps, installed
  for the whole machine only) or `theme-pack` (ADR 0213); a value this OS does
  not know is read as `app` with a warning, so a newer catalog hides nothing
  (the package says what it is at installation).
  `fileHandlers` (`{ mediaType?, extensions, actions }`, copied from the
  manifest, ADR [0257](adr/0257-offer-a-store-app-for-an-unsupported-file.md)):
  when no installed app opens a file, the OS proposes the apps that declare it,
  read from the catalogs already downloaded
  ([`user-file-associations.md`](user-file-associations.md#no-installed-app-the-store-apps-adr-0257)).
  At most 64 entries per version and 64 extensions or actions per entry.
- **Source written**: `<appId>=catalog:<name>/<appId>@<version>` in
  `[installed]`. The trust is that of `catalog:<name>`; the official catalog
  is *verified*. The SHA-256 and the size come from the catalog; the other
  checks are those of a GitHub app.
- **App ID alone**: looked up in every catalog. When one lists it, it is
  installed from that one; when several list it, the install is refused
  (`apps.package.ambiguous`) and the message gives every possible
  `catalog:<name>/<appId>` to type again
  ([ADR 0215](adr/0215-hack-store-answers-notification-and-ambiguous-app-id.md) §2).
- **The app**: home page (below), search (name, short description, tags, ID,
  ignoring case and accents), app page (icon, screenshots, Markdown
  description drawn without HTML, version, size, license, category, date,
  repository, capabilities, trust), Install for me or for everyone, Open,
  Update, Uninstall, **Installed** tab with "Update all". When an app waits for
  a restart, the banner offers **Restart to finish** (no administrator).
  Launch arguments: `--page=installed`, `--page=themes`, `--app=<appId>` and,
  with `--app`, `--open-after-install=<path>`: once the app is installed, the
  Store opens that file (ADR [0257](adr/0257-offer-a-store-app-for-an-unsupported-file.md) §5,
  the File Explorer's "View in the Store" button). A Store already open
  receives these arguments too.
- **Progress** (ADR [0266](adr/0266-store-ux-refresh.md) §7): during an
  install or an update, the app's page and card show the step the OS reports
  to `KazoAppPackages.InstallAsync(source, scope, progress)`: preparing,
  downloading (percent and sizes; the catalog's size when the host announces
  none), verifying, waiting for an administrator, installing. Only that app's
  buttons are disabled. The actions that change the installed apps run one at
  a time, like a package manager holding its lock: the next one shows
  "Waiting for the other install…". Opening an app does not wait.
- **Navigation and keyboard** (series `store-ux`, work item 1): every view
  (home, category, results, Installed, Themes, app page) opens at the top;
  coming back from an app's page, the list returns to where it was left
  (`StoreScrollMemory` and `wwwroot/store-scroll.js`: moving the scroll bar is
  the only thing C# cannot do). The search box also filters the Installed tab
  (including an app no catalog lists any more, by its name and ID); Enter
  opens the first result. The tabs follow the WAI-ARIA pattern (← → Home End,
  `tabpanel`), keyboard focus is visible on every control, and under 640 px
  the header takes two lines (targets raised to 44 px by work item 6, below). The description
  does not repeat a first heading equal to the app's name, and a line that
  follows a list item stays in that item.
- **The page's screenshots** (`store-ux` series, work item 2): each screenshot
  is a button (`StoreScreenshots.razor`). A click, Enter or Space opens it in a
  viewer that covers the Store window (not the screen): previous and next with
  the buttons, ← and →, Home and End, or a finger swipe; Escape, the Close
  button, a click beside the image or the OS's Back (the mouse's Back button,
  Alt+←, the phone's Back) close it, and the focus returns to the thumbnail of
  the screenshot last shown. The catalog does not give the screenshots' sizes:
  the thumbnail has a fixed height (240 px, 320 px in a wide window, 200 px on a
  phone) and a 16:10 width until the image arrives, so the page does not jump.
  On a phone the portrait screenshots come first (work item 6, below); the
  viewer follows the thumbnails' order.
- **An app's page** (`store-ux` series, work item 3,
  [ADR 0266](adr/0266-store-ux-refresh.md) §4 and §6): the page is a component
  of its own, `StoreAppPage.razor`, which reads the app and runs the actions of
  `StoreWindow`. A bar stays at the top while the page scrolls: Back, then the
  icon, the name and the main button (Install for me, Update or Open) once
  the header has gone under the bar; the header keeps both install buttons.
  Capabilities are written in plain language (the Store's
  `Capability.<id>.Title` and `.Risk` texts, in French and English), grouped
  (sensitive access first, then files, apps and desktop, network, system and
  accounts, other); « See the technical identifiers » shows them, and a
  capability with no known text keeps its identifier (`StoreAppFacts`). The
  page lists the file types the app opens (the catalog's `fileHandlers`,
  ADR 0257 §1, exposed by `KazoCatalogAppVersion.FileHandlers`), replaces the
  raw repository address by a « Source code on GitHub » link (http and https
  only), and, for an app of the official catalog, a button copies the « Try
  it » link (`<OS address>?autolaunch=<appId>`, ADR 0258) to the OS clipboard
  (the Store's `clipboard.write` capability), which passes it to the
  machine's. The facts panel follows the scroll without growing taller than
  the window; under 640 px it goes under the description. Long texts (short
  and long description, capabilities) use the system's sans-serif font
  (`system-ui`), with no download; titles, buttons and labels keep the theme's
  font. `StoreAppPage.razor.js` only does what C# cannot see: whether the
  header is still visible (`IntersectionObserver`), the height of the
  scrolling area, and the page's address.
- **Home page** (`store-ux` series, work item 5,
  [ADR 0266](adr/0266-store-ux-refresh.md) §2, §3 and §5): a « Featured »
  banner shows one app (icon, name, short description, first screenshot,
  version, size, license, its button and « See the app's page »). The Store
  picks it by itself: the most recently published app (`publishedAt` of the
  version it installs) that is not installed, else the most recently
  published one (`StoreCatalog.Featured`). Below, one grid lists every app,
  newest first (an app without a date last, by name), with chips that filter
  it by category (« All · 6 », then each category with its number of apps; an
  app whose category no catalog names is under « Other »). The OS's Back
  removes the filter; the « See all » page is gone. Each card opens the app's
  page on a click anywhere outside its buttons, and carries one button:
  « Install » (for me), « Open » or « Update » with its state. For an
  administrator (`KazoUserInfo.IsAdministrator`), « Install » has a menu
  button beside it that offers « Install for everyone » (WAI-ARIA menu
  button: the open menu takes the focus, Escape closes it and gives it back,
  a click beside it closes it); the OS still asks for an administrator
  itself (ADR 0189 §4). The app's page keeps its two install buttons. A card
  shows its trust badge only when the app is not verified; the page always
  does. The window opens at 1100 × 720 (clamped to the screen). While the
  catalogs load, the page draws empty cards (a word is read to screen
  readers). The **Themes** tab is hidden while no catalog offers a pack and
  no pack is installed; `--page=themes` then opens the home page.
- **Messages** (`store-ux` series, work item 3, ADR 0266 §6): the result of an
  action shows at the bottom of the window and closes by itself after 6
  seconds; an error stays until it is closed (`StoreWindow.Messages.cs`).
- **Phone** (`store-ux` series, work item 6,
  [ADR 0266](adr/0266-store-ux-refresh.md) §8): when the Store is 640 px wide
  or less (a phone, or a narrow window), a container query changes the layout
  without changing the markup.
  - The header takes two lines: the brand and Refresh, then the search box.
  - The tabs move to a bar at the bottom of the window (60 px), an icon above
    each label, the number of updates on the icon's corner. They are the same
    buttons of the same `tablist`: the keyboard order and keys do not change.
    The scrolling area stops above the bar, and messages float above it.
  - Every touch target is at least 44 × 44 px (search, Refresh, tabs, chips,
    « Install » buttons and menu, a card's name, the page's links, the
    viewer's buttons). A link inside a description's text is exempt, as WCAG
    2.5.8 allows.
  - Portrait screenshots come before landscape ones, each group in the
    catalog's order (`StoreScreenshotOrder`). The catalog does not change:
    `StoreScreenshots.razor.js` reads each screenshot's size in the browser and
    tells the component whether the Store is narrower than 640 px; a
    screenshot whose size is not known counts as landscape. A portrait
    screenshot is shown tall (340 px). Without JavaScript the catalog's order
    stays.
- **Updates**: `AppUpdateMonitor` checks at sign-in then every
  `[updates] interval-hours` hours and posts a notification that opens the
  Installed tab. Each check also downloads every catalog of `[catalogs]`, for
  the proposals of ADR 0257. No badge on the Store's icon
  ([ADR 0215](adr/0215-hack-store-answers-notification-and-ambiguous-app-id.md) §1).
- **Default pin**: `start-menu.json` records `defaultPinsApplied` per profile;
  a default pin is added once, to a new profile as to an existing one, and does
  not come back after an unpin. Since ADR
  [0268](adr/0268-store-in-start-menu-quick-access.md) the list is empty: the
  Store is a Quick access link, and a profile that received it by default loses
  that pin once (`RetiredDefaultPinnedAppIds`); a pin added back stays.

Tests: `AppCatalogDocumentTests`, the catalog and progress tests of
`AppPackageGatewayTests`, `HttpAppPackageDownloaderTests`,
`StartMenuPreferencesServiceTests` (Platform.Core), `Kazo.Os.Apps.Store.Tests`
(`StoreCatalog`, `StoreMarkdown`, `StoreNavigationTests`, `StoreOperations`,
`StoreScreenshotsTests`, `StoreScreenshotOrderTests`, `StoreAppFactsTests`, manifest) and
`Kazo.Os.UI.E2E.Tests` (`StoreNavigationTests`, `StoreInstallProgressTests`,
`StoreScreenshotViewerTests`, `StoreAppPageTests`, `StoreHomeTests`,
`StoreMobileTests`, which measures every control on a 390 × 844 phone).

## Beta channel and offered version (ADR 0271)

Work item 3 of the `release-channels/base` series
([ADR 0271](adr/0271-beta-channel-and-automatic-app-updates.md) §5 and §6,
[plan](plans/release-channels-plan.md)).

- **The channel follows the OS.** An OS whose version has a suffix
  (`3.5.0-preview.1`, `KazoOsSdk.SemanticVersion.PreRelease`) reads the beta
  channel of the official catalog,
  `https://raw.githubusercontent.com/Kazo-ca/Os-AppMarketPlace/packages/catalog-beta.json`
  (`AppPackageDefaults.OfficialBetaCatalogAddress`); a stable OS reads
  `catalog.json`. `AppPackageDefaults.OfficialCatalogAddressFor(version)` gives
  the address, and `AppPackageDefaults.Standard` uses it: that is what a new
  `/etc/kazoos/app-sources.config` receives. No setting.
- **`/etc/kazoos` migration.** The OS never rewrites an existing file. When it
  is read, a `[catalogs]` line naming the official catalog of either channel is
  read as the official catalog of the OS's channel
  (`AppSourcesConfigDocument.Read`): a file written by a stable OS gives
  `catalog-beta.json` to a prerelease, and the other way round. Any other
  address (a mirror, a company catalog, or `official=` changed by an
  administrator) is kept as written, and a host built with its own catalogs
  (`KazoOsAppCatalogs`) moves nothing.
- **Offered version.** The Store (`KazoCatalogApp.LatestVersion`, the version
  installed by default), `kazopkg info` and `kazopkg install <app>` without a
  version, the update check (`AppUpdateMonitor`, `kazopkg update`), the « Try »
  links (ADR 0258) and the proposals for a file (ADR 0257) pick the **newest
  version whose `sdkCompatibility` accepts the OS's SDK** (`AppVersionChoice`),
  no longer the last one published: an app rebuilt on a newer SDK does not
  block an older OS, which keeps the previous version. A version with no known
  range (a GitHub repository's `index.json` gives none) counts as compatible;
  the install checks the manifest again. When no version fits, the newest one
  is still shown and the install refuses it with
  `apps.package.sdk-incompatible`, which says which SDK it needs.
- **App prereleases.** Offered when the OS is itself a prerelease, or when the
  installed version is one (as before); otherwise only stable versions are,
  except for an app that has published nothing but prereleases. `1.0.1`
  replaces `1.0.1-beta.2` (SemVer order).

### `catalog-beta.json` format

Set by this work item for work item 4 (`Os-AppMarketPlace`), which writes it:

- Same folder as `catalog.json` (root of the `packages` branch), **same
  format** (`schemaVersion` 1, same fields, same reading rules, 8 MiB at most):
  the OS reads it with `AppCatalogDocument.Parse`, no special case.
- **Content**: all of `catalog.json` (categories, apps, stable versions), plus
  the apps' beta versions, added to the app's `versions`. An app that only has
  a beta version yet is listed too, with its listing fields.
- **Beta version**: SemVer with a `<next patch>-beta.<n>` suffix
  (`1.0.1-beta.1`), package at
  `packages/<appId>/<version>/<appId>-<version>.kazoapp` and assets under
  `assets/<appId>/<version>/` like a stable version, signed with the same key
  (`KAZO_STORE_SIGNING_KEY`), `sdkCompatibility.minimumVersion` = the SDK
  prerelease it was compiled on (`3.5.0-preview.1`).
- **Order**: versions newest first in SemVer order
  (`1.0.1` > `1.0.1-beta.2` > `1.0.1-beta.1` > `1.0.0`).
- **`latestVersion`**: the newest **stable** version, as in `catalog.json`; the
  newest beta only for an app with no stable version. The OS only uses it when
  no version is compatible.
- The listing fields (`name`, `shortDescriptions`…) come from the version
  `latestVersion` names, so that an app's listing does not change with a beta.
- A beta version does not count in the 3 versions kept; it is removed when the
  stable version it precedes is published (ADR 0271 §5).

Tests: `ReleaseChannelTests` and `AppPackageGatewayTests.ReleaseChannels`
(Platform.Core); the Store and « Try » link E2E tests serve both addresses of
the official catalog.

## Adding without a restart, signing and transactions

ADR [0214](adr/0214-hack-store-hot-add-signing-transactions.md) (issue #251)
completes the Kazo OS Store.

- **Live catalog**: after each install, update, removal or rollback, the gateway
  calls `IInstalledAppsActivator` (`InstalledAppsActivator` in
  `Kazo.Os.Ecosystem.Host`). It reads the installed apps again, replaces the
  content of the page's one `AppCatalog` (`InstalledAppsBoot.Live`,
  `AppCatalog.ReplaceContents`, `AppCatalog.Changed` event) and adds the
  assemblies to the lazy-loading registry. An app with an assembly already
  loaded keeps its version until the restart
  (`KazoPackageInstallReport.RestartRequired`).
- **Signing**: optional `signature` field of each version (`index.json`,
  `catalog.json`), ECDSA P-256 / SHA-256 in IEEE P1363, base64. Public keys are
  in `[signing-keys]` of `/etc/kazoos/app-sources.config`
  (`catalog:official=MFkw…`, several keys separated by commas) and in the host's
  `KazoOsAppSigningKeys` MSBuild property, always required. A source with a key
  refuses an unsigned package (`apps.package.unsigned`) or a badly signed one
  (`apps.package.bad-signature`). Verification goes through Web Crypto in the
  browser (`BrowserAppPackageSignatureVerifier`, `webAuthn.js` `verify`), through
  `ECDsa` elsewhere.
- **Official catalog key**: since 2026-11-01, the official catalog's public key
  is compiled into the OS (`AppPackageDefaults.OfficialCatalogSigningKey`,
  `catalog:official`). Every package of the official Kazo OS Store must carry the
  signature the catalog's `publish.yml` makes with the `KAZO_STORE_SIGNING_KEY`
  secret; an unsigned or forged package is refused. To change keys without a
  break: add the new one to `[signing-keys]` (or `KazoOsAppSigningKeys`),
  republish with it, then replace the constant.
- **Signing only in the marketplace**
  ([ADR 0219](adr/0219-app-authors-signing-tool.md),
  amended on 2026-11-07): only the
  `Kazo-ca/Os-AppMarketPlace` repository signs packages. `KazoOsPack` never
  signs (no more `KazoOsKeyGen`, generator `keygen`/`sign`, or
  `HACKEROS_APP_SIGNING_KEY`); a package of a `kazoos-packages` branch carries
  its SHA-256 only. `index.json` keeps the signatures of the versions already
  published. The keys of `[signing-keys]` are catalog keys (`catalog:<name>`);
  an old `github.com/<owner>` key would make the unsigned packages of that
  repository refused and must be removed.
- **Transactions**: `<root>/<appId>/.transaction` journal, files written to
  `<version>.partial/` then renamed, the `[installed]` line as commit point,
  clean-up afterwards. `kazopkg repair [--system]` finishes or undoes what an
  interruption left (`AppPackageInstaller.RecoverAsync`, `RepairAsync`).
  `update.minimumUpgradableVersion` refuses the in-place update of a version
  that is too old (`apps.package.reinstall-required`).
- **Rollback**: an update keeps the version it replaces; `kazopkg rollback
  <appId>` and the Store's "Back to <version>" button put it back, with the
  approvals of an install of the same scope.
- **Data**: when an installed app whose version changed is launched,
  `AppDataGuard` copies `~/.config/<appId>/` and `~/.local/share/<appId>/` to
  `~/.local/share/kazoos/app-backups/<appId>/<old version>/`, then gives the
  app `KAZOOS_PREVIOUS_VERSION` (update) or puts back the backup of the version
  it returns to (rollback). The last version launched is recorded in
  `~/.config/kazoos/app-data-versions.config`. At most two backups per app.

Tests: `AppPackageGatewayTests.Transactions.cs`, `AppDataGuardTests`,
`AppPackageSignatureTests`, `AppCatalogTests` (Platform.Core),
`InstalledAppsBootTests` (Ecosystem), `KazopkgCommandTests` (Commands.Wave5).

## Dependencies between packages (ADR 0248)

[ADR 0248](adr/0248-store-and-kazopkg-dependency-resolution.md) makes the
Store and `kazopkg` install the dependencies a manifest declares (the case
aimed at: an app that needs a Feature, ADR 0260).

- **Plan**: `AppPackageInstaller.BuildPlanAsync` prepares the requested
  package (`PrepareAsync`), then each **required** dependency that is absent
  or out of range, transitively, dependencies first (`AppPackageInstallPlan`:
  `Root`, `Dependencies`, `Reactivations`). An absent dependency is looked up
  in the configured catalogs (`FindInCatalogsAsync`); an installed one out of
  range is taken again from the repository it came from. The version chosen is
  the newest that satisfies every range (packages of the plan and installed
  apps that need it) and runs on this OS (`AppDependencyRange`, both bounds
  included). A dependency no catalog publishes stops everything with its id and
  range (`apps.package.dependency-unresolved`, answer 1 A); so do more than 16
  packages.
- **Scope**: a Feature always goes to the system; so does a dependency of a
  system-wide app; otherwise a personal install stays personal (answer 2 A:
  the app for oneself, its Feature for everyone).
- **Uninstalled dependency** (ADR 0048): installed and in range but listed in
  `[uninstalled]`, it is reactivated (`AppPackageReactivation`), not
  downloaded; in the machine file, that takes the administrator.
- **One consent**: `AppPackageInstallPlan.RequiresAdministrator` is true when a
  package of the plan needs it (system, untrusted source) or a reactivation
  touches the machine file. The gateway then authenticates the administrator
  **once** and shows the approval window (`AppInstallApprovalRequest.Dependencies`,
  `Reactivated`, `PlannedFeatures`): each package of the plan with its version,
  size, source, scope and dangerous permissions (for a Feature, its set,
  ADR 0260 §3). The window describes the permissions a Feature of the plan
  declares (ADR 0246) before it is installed (answer 268 A). A plan with no
  administrator (personal apps from a trusted source) shows no window, as
  before.
- **Transaction**: `CommitPlanAsync` writes the packages in order, each with
  its `.transaction` journal (ADR 0214 §3). When a write fails, the packages
  already written are undone in reverse order (a new one removed, an update
  rolled back to the version it kept); an administrator's refusal or a refused
  package stop everything before any write.
- **Removal**: `GetPackageDependentsAsync` lists the installed apps that
  declare the package as a **required** dependency (through a chain, system
  apps and entry points excepted). The removal disables them in the
  `apps.config` of its scope (`[uninstalled]`) and records why in
  `[disabled-by-dependency]` (`<app> = <package>`); their package and data
  stay (`KazoInstalledPackage.DisabledDependents`). Installing the package
  again reactivates exactly those apps
  (`KazoPackageInstallReport.ReactivatedDependents`); an app the user
  uninstalled by choice is left alone.
- **Update**: updating a package goes through the same plan. A version out of
  the range of an installed app that needs it is refused with the list of
  those apps and their ranges (`apps.package.dependency-conflict`), with no
  `--force`.
- **`kazopkg`**: `install` and `update` print the plan when the app pulls in
  dependencies, then ask `Continue? [y/N]`; `remove` names the apps that will
  be disabled and asks too. `--yes` answers yes. A refusal or a missing
  dependency prints "the installation of <app> is stopped: <reason>".
- **Store**: an app's page lists its dependencies (the "Needs" card) with
  "Installed", "To install (with this app)", "Optional" or the warning of an
  installed version out of range, and, for a Feature to install, the
  permissions approved with it (answer 268 A). Uninstalling a package other
  apps need names them and waits for a second click ("Uninstall anyway").
- **Optional dependency**: never in the plan. The app proposes it with
  `KazoApps.RequestInstallAsync(appId)` (`apps.launch`), which opens the Store
  on the package (`--app=<appId>`) or, without a Store, returns the message
  "Install <app> with: kazopkg install <app>" (`KazoInstallRequestResult`).
- **SDK**: `KazoAppPackages.PlanInstallAsync`, `GetDependentsAsync`,
  `KazoPackageInstallPlan`, `KazoPlannedPackage`, `KazoPackageDependent`,
  `KazoPackageDependency`, `KazoCatalogAppVersion.Dependencies`.

Tests: `AppPackageGatewayTests.Dependencies.cs`,
`AppPackageDependenciesTests` (Platform.Core), `KazoAppsRequestInstallTests`
(AppSdk), `StoreDependenciesTests` (Store), `KazopkgCommandTests`
(Commands.Wave5).

## Tasks

- [x] `IAppInstallationService`, `AppInstallationService`, `AppsConfigDocument`.
- [x] Tolerant reading, warnings in `/var/log/syslog`, unknown identifiers kept.
- [x] Watching of the two files, reload at login and logout.
- [x] Dependency closure (uninstall, reinstall), refusal of system apps.
- [x] Stopping of instances, `AppEnablementRegistry.Changed`.
- [x] Filtering: launcher, search, "Open With...", associations, intents, `launch`, terminal.
- [x] `AppEnablementToFilesMigration` migration and removal of the `IsEnabled` hydration at startup.
- [x] Removal of `AppCatalogSyncService` and its contract.
- [x] "Installed Apps" tab redone (`InstalledAppsPanel`).
- [x] Contract tests and documentation.
- [x] Kazo OS Store: catalogs, `kazopkg install <appId>`, updates by notification, default pin (ADR 0212, ADR 0215).
- [x] Adding without a restart, signing, transactional install, `kazopkg rollback` and `repair`, data backup (ADR 0214).
- [x] Dependencies: plan, one consent, transaction over the plan, removal that disables the dependents, update out of range refused, `--yes`, Store page, `KazoApps.RequestInstallAsync` (ADR 0248).
- [x] Install progress in the Store: `IProgress<KazoPackageInstallProgress>`, steps, queue, only the app's own buttons (ADR 0266 §7).
- [x] Store home page: featured app, grid newest first with category chips, card button with the administrator's menu, empty cards while loading, 1100 × 720 window, Themes tab hidden without a pack (ADR 0266 §2, §3, §5).
