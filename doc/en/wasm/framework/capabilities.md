> [Version française](../../../fr/wasm/framework/capabilities.md)

# Capabilities: catalog, classification and grant

## Goal

A capability is an exact right that an app declares in its definition
(`AppDefinition.Capabilities`) and that the OS grants it, or not, at login.
This document describes the `AppCapabilities` catalog, its classification into normal
and dangerous capabilities (ADR 0049, section 1) and the seeder's grant rule
(ADR 0049, section 2).

The administrator approval window, `security.config`,
`app-permissions.config` and `auth.log` (ADR 0049, sections 3 to 8) are described
in [`dangerous-capability-approval.md`](../dev/dangerous-capability-approval.md). At
login, a dangerous capability of a non-system app is **never**
granted: only the launch gateway grants it, after an "allow" decision by an
administrator.

## Catalog and classification

`Shared/Kazo.Os.App.Abstractions/AppCapabilities.cs` contains, for each
capability, a `CapabilityDescription`: identifier, displayed title, `CapabilityRisk`
classification and, for a dangerous capability, the risk sentence shown to the
administrator. The catalog (`AppCapabilities.All`) is exactly the set of
keys of this table: a capability cannot be added without choosing its
classification.

| Capability | Classification |
|---|---|
| `filesystem.private.*`, `filesystem.user-selected.*`, `filesystem.user-home.*` | normal |
| `filesystem.system.read`, `filesystem.system.write` | **dangerous** (Diagnostics reads isolation through `KazoCrossOriginIsolation`, without a capability, and no longer declares it, ADR 0146) |
| `apps.launch` | normal |
| `apps.manage` | **dangerous** (required by `KazoAppManagement`, ADR 0056 §3, and `KazoComponentProviders`, ADR 0156; declared by Settings) |
| `dialogs.file-open`, `dialogs.file-save`, `dialogs.folder-select` | normal |
| `file-associations.read` | normal |
| `file-associations.write` | **dangerous** |
| `process.list` | normal |
| `process.manage`, `services.manage`, `windows.manage` | **dangerous** |
| `notifications.post`, `clipboard.read`, `clipboard.write` | normal |
| `events.write` | normal (ADR 0254: write to the event journal of the user the app runs for and read back its own lines through `KazoEvents`, see [`app-log-files.md`](app-log-files.md#user-events-adr-0254)) |
| `network.simulated.read`, `network.simulated.write` | normal |
| `network.real.access` | **dangerous** (also checked by the optional server before relaying, ADR 0102 §4 and 0108 §1; also required by `KazoClientWebSocket`, without the server, ADR 0235 §1, [`sdk-network.md`](sdk-network.md#websocket-to-a-real-server-adr-0235-1)). The app declares in `RealNetworkPorts` the real ports it needs outside `AllowedPorts` (`tcp/6697`); the approval shows them and the relay opens them unless `BlockedPorts` (ADR 0235 §3, [network relay](../dev/server-network-relay.md)). A **Feature** holding it can also file its connections under flow identities and decide for each one (`FlowIdentity`, `KazoRelayIdentities`, `KazoRelayAudit`, ADR 0255 and 0292, [`sdk-network.md`](sdk-network.md#flow-identities-of-a-feature-adr-0255)); any other app gets `UnauthorizedAccessException` |
| `network.direct.access` | **dangerous** (ADR 0282 §4). Direct web requests through the browser's `fetch`, without the Kazo server, only to the hosts the app declares in `DirectNetworkHosts` (`api.example.com`, `*.example.org`, always over `https`); the OS refuses any other host, the approval shows the list, and a host added by an update asks for approval again ([approval](../dev/dangerous-capability-approval.md)) |
| `network.listen` | normal (listen on a port that is not a URL of its manifest, [`listening-ports-and-dns.md`](listening-ports-and-dns.md)) |
| `network.listen.privileged` | **dangerous** (listen on a port below 1024, like `CAP_NET_BIND_SERVICE`) |
| `shell.control` | normal (ADR 0051: acts only on the shell of the user who typed the command, see [`shell-commands.md`](../dev/shell-commands.md)) |
| `screens.manage` | normal (ADR 0184: list, open, restore, close and identify screens through `KazoScreens`, as Settings ▸ Screens does; each call comes from a user click) |
| `shell.context-menu` | normal (ADR 0151 §6: add entries to file menus; without it, the generator produces `KOSAPP0027` and the OS ignores the entries, see [`context-menu.md`](context-menu.md#app-entries-in-the-file-menus-work-item-4)) |
| `cloud-accounts.manage` | **dangerous** (`KazoCloudAccounts` and mounting a cloud drive through `KazoDriveInfo.MountNetworkDriveAsync`, ADR 0270; declared by File Explorer, Settings and `mount`) |
| `drives.provide` | **dangerous** (ADR 0282: provide a type of network drive through `FeatureDefinition.DriveProviders`; a feature only can declare it, `manifest.feature.only` and `KOSAPP0033` otherwise; is enough to reach the hosts of the declarations and the server typed in a `serverAddress` field, ADR 0284; see [`drive-providers.md`](drive-providers.md)) |
| `permissions.manage` | **dangerous** (`KazoPermissionAdministration`, ADR 0056 §9; declared by Settings) |
| `server.connection.manage` | **dangerous** (`KazoServerConnection`, ADR 0056 §10; declared by Settings) |
| `system.power` | **dangerous** (`KazoSystem`: restart, reset, ADR 0056 §11; declared by Settings) |
| `system.storage.inspect` | **dangerous** (`KazoStorageDiagnostics`, ADR 0056 §11; declared by Diagnostics, the only non-system app in the base to request an approval at first launch) |
| `system.backup` | **dangerous** (`KazoSystemBackup`: back up and restore the whole machine, ADR 0099 §1; declared by Settings, and by `kazobackup` which requires `sudo`, see [`system-backup.md`](../dev/system-backup.md)) |
| `shell.host` | **dangerous** (ADR 0056 §7: host a shell whose commands act with their own rights, see [`shell-host.md`](shell-host.md)) |
| `users.manage` | **dangerous** (ADR 0120: reset or remove another account's password through `KazoUserAccounts`, with an administrator; declared by Settings and `passwd`; see [`sensitive-settings.md`](../dev/sensitive-settings.md)). Risk sentence: "Reset or remove the password of another account, and therefore open its session." Changing one's own password requires none. |
| `keyring.read-all` | **dangerous** (ADR 0100 §2: read the keyring entries of all apps, for a password manager; see [`sensitive-settings.md`](../dev/sensitive-settings.md)). Risk sentence: "Read the passwords, tokens and keys that all your applications have saved." |

The risk sentences are those of the table in ADR 0049.

**Removed from the catalog:** `settings.read`, `settings.write`,
`settings.system.read`, `settings.system.write` (ADR 0044: settings are
files, protected by `filesystem.*`) and `diagnostics.read`,
`diagnostics.clear` (ADR 0045: logs are files). An app definition
that cites them no longer compiles, and a `manifest.json` that names them is
rejected by the validator (`manifest.capability.unknown`). `SettingsScopePolicy`,
which was only used by tests and read `settings.system.*`, is removed.

### Capability asked for by path

`FileSystemService.ResolveCapability` (Platform Core) picks the capability a
file operation asks for, before the permission bits:

| Path | Read | Write |
|---|---|---|
| `~/.config/<appId>/` (its settings, ADR 0044) | `filesystem.private.read` | `filesystem.private.write` |
| `/etc/<appId>/` | `filesystem.private.read` | `filesystem.system.write` (and administrator authority) |
| `/home/<user>/` of the acting user | `filesystem.user-home.read` | `filesystem.user-home.write` |
| a network drive (`hostfs`, ADR 0181, or cloud, [ADR 0267](../dev/adr/0267-cloud-drives-as-network-drives.md)) mounted by the acting user ([ADR 0231](../dev/adr/0231-network-drives-count-as-personal-files.md)) | `filesystem.user-home.read` | `filesystem.user-home.write` |
| everything else: `/mnt` itself, another user's drive, `/etc`, `/var`… | `filesystem.system.read` | `filesystem.system.write` |

An app with only `filesystem.private.*` creates its folder with
`KazoDirectory.CreateDirectoryAsync("~/.config/<appId>")` although it may not look at
`~/.config`: like `mkdir -p`, the SDK starts creating at the first parent it may not look at,
and the filesystem still checks each creation (issue #407).

On their own network drive, an app that holds only `filesystem.system.*`
(`mount`, `umount`, `df`…) keeps the access it had: ADR 0231 widens, it takes
nothing away. The permission bits and the owner then apply as everywhere (the
drive stays `0700`). The result is the same for an app in a Web Worker, whose
every file operation goes through this service. At installation,
`filesystem.user-home.read` shows as "Read your files, including your network
drives" and `.write` as "Write your files, including your network drives"
(`Strings.resx`, `Strings.fr.resx`).

## API

```csharp
CapabilityRisk risk = AppCapabilities.GetRisk(AppCapabilities.ProcessManage); // Dangerous
bool dangerous = AppCapabilities.IsDangerous("network.real.access");          // true
CapabilityDescription d = AppCapabilities.Describe(AppCapabilities.FileSystemSystemWrite);
// d.Title          : "Modifier les fichiers du système"
// d.RiskDescription: "Modifier des fichiers du système, dont /etc et les paramètres de toutes les apps."
```

- `GetRisk` and `Describe` throw `ArgumentException` for an identifier outside
  the catalog.
- `IsDangerous` returns `false` for any identifier outside the catalog, in
  particular topic permissions (`topic-publish:` / `topic-subscribe:`,
  ADR 0040), which a manifest can also list and which are not classified.

## Grant at login

`LocalSessionService` calls, for each manifest of the catalog,
`CleanProfileCapabilityGrantSeeder.SeedDeclaredCapabilities(repository, manifest, userId, isSystemApp)`
with `isSystemApp = AppCatalog.IsSystemApp(manifest.Id)` (ADR 0048).

It runs the same pass again when the catalog changes during the session
(`AppCatalog.Changed`, ADR 0214 §1): an app installed or updated by `kazopkg`
or the Kazo OS Store gets its normal capabilities for the signed-in user at
once, without waiting for the next login (issue #386). Dangerous capabilities
still wait for approval.

| App | Declared normal capability | Declared dangerous capability |
|---|---|---|
| System | granted, source `BuildProfile` | granted, source `SystemPolicy` |
| Non-system | granted, source `BuildProfile` | **not granted**; the launch gateway grants it (source `AdministratorApproval`) if an "allow" decision exists |

An undeclared capability is never granted. `AppLifecycleOrchestrator`
computes an instance's capabilities from the grant repository: a non-system
app that uses a dangerous capability therefore receives
`KazoUnauthorizedAccessException`, as for any missing capability.

In the Ecosystem host, no non-system app declares a dangerous
capability: the base experience does not change.

**Features (ADR 0260 §3).** A feature (`AppKind.Feature`) declares the
**set** of its capabilities; each child entry point declares a **subset**,
the only one its process receives (the set is never granted to a process).
The installation approval screen shows the set once, and the administrator's
consent is the machine approval: the OS writes the `allow` lines of
`/etc/kazoos/app-permissions.config` for the feature and its children at
installation, and no window asks at the first launch of an entry point. A
user's own refusal stays possible. See
[`app-installation.md`](../dev/app-installation.md#features-adr-0260).

## Permissions declared by a Feature (ADR 0246)

[ADR 0246](../dev/adr/0246-provider-declared-permissions.md) makes the catalog
of capabilities a **service**, `ICapabilityCatalog`: the built-in catalog
(`AppCapabilities`), the topic permissions of ADR 0040 and the permissions that
**the installed, enabled features** declare (`InstalledCapabilityCatalog`,
which follows the running app catalog).

- **Declaring** (the feature): a prefix of its own (`CapabilityPrefix`, one
  lowercase segment no built-in capability uses, `x86`) and its permissions
  (`ProvidedCapabilities`), each `<prefix>.<name>` with a title, a level
  (`Normal` or `Dangerous`), the risk statement of a dangerous one and what it
  covers (`Covers`):

```csharp
public override string? CapabilityPrefix => "x86";

public override IReadOnlyList<ProvidedCapability> ProvidedCapabilities =>
[
    new("x86.programs.launch", CapabilityRisk.Normal, "Launch programs"),
    new("x86.vm.use", CapabilityRisk.Normal, "Use virtual machines"),
    new("x86.vm.destroy", CapabilityRisk.Dangerous, "Delete virtual machines") { RiskStatement = "…" },
    new("x86.vm", CapabilityRisk.Dangerous, "Manage virtual machines") { RiskStatement = "…", Covers = ["x86.vm.use", "x86.vm.destroy"] },
];
```

  The manifest writes them in `capabilityPrefix` and `providedCapabilities`.
  The validator refuses a reserved prefix (`manifest.capability.prefix-reserved`),
  a permission outside the prefix, a dangerous one without a risk statement,
  covering a more dangerous permission or one of another feature. The
  installer refuses a prefix another feature already took
  (`apps.package.capability-prefix-taken`) and an identifier already declared
  (`apps.package.capability-already-provided`).
- **Asking** (the client app): it lists them in `Capabilities`, with a
  **dependency** on the feature (ADR 0262 §3), otherwise
  `manifest.capability.unknown`. When the feature that holds the prefix is
  installed, the dependency must name it.
- **Granting, never silently**: at sign-in, the seeder grants only what the
  catalog knows. A normal permission of a feature is granted if and only if
  the feature is installed and enabled; a dangerous one follows ADR 0049 word
  for word (a machine `allow` line after an administrator's approval, refusal
  per user, `block` policy). An **unknown** identifier is never granted: it is
  written once to `/var/log/syslog` (`capability.unknown-skipped`). The
  **topic permissions** of ADR 0040 are **dangerous**: they need an approval,
  as ADR 0040 required (fix of issue #432).
- **Covering**: granting `x86.vm` grants `x86.vm.use` and `x86.vm.destroy`
  (`AppCapabilityChecker` and `CapabilityCatalogExtensions.IsGranted`).
- **Removing** the feature removes its permissions from the catalog: a check
  refuses them, whatever line or grant remains; they apply again once the
  feature is reinstalled.
- **Checking** (the feature's service): each operation calls
  `context.Caller.Require("x86.vm.use")`, which throws
  `UnauthorizedAccessException` when the calling app does not hold it
  ([`feature-services.md`](feature-services.md)).
- **Showing**: the approval window of an installation, Settings ▸ Permissions
  and the report of `kazopkg install` show a feature's permission with its
  title, its risk statement and the feature that declares it.

## `policy.config` policy

The `capabilityGrantsLocked` key, never evaluated, is removed from the schema of
`/etc/kazoos/policy.config`. Only `allowRuntimePackageInstall` remains.
An old `capabilityGrantsLocked=…` line in the file is now an
unknown key.

## Tests

- `AppCapabilitiesTests` (`Kazo.Os.App.Abstractions.Tests`): exact classification
  of each capability according to the ADR, catalog equal to the classified table, each
  capability described (risk sentence only for dangerous ones),
  `settings.*` and `diagnostics.*` absent, topic permissions never
  dangerous.
- `CleanProfileCapabilityGrantSeederTests` (`Kazo.Os.Platform.Core.Tests`):
  source `BuildProfile` for a normal capability, `SystemPolicy` for a
  dangerous capability of a system app, no dangerous grant for a
  non-system app.
- `BuildKnownLazyAppsTests.No_non_system_app_of_the_host_declares_a_dangerous_capability`
  (`Kazo.Os.Ecosystem.Tests`).
- `PolicySettingsDocumentsTests`: `capabilityGrantsLocked` absent from the schema.
- `NetworkDriveAppAccessTests` (`Kazo.Os.Platform.Core.Tests`, ADR 0231):
  `filesystem.user-home.*` for one's own network drive, `filesystem.system.*`
  for another user's drive and for `/mnt`, an app with only
  `filesystem.system.read` keeps its access, a disconnected drive answers as
  before.
- `NetworkDriveWorkerTests` (`Kazo.Os.Platform.WorkerHost.Tests`): a command
  with only `filesystem.user-home.read` reads its drive through
  `KazoFile.ReadAllBytesAsync`, in a Web Worker and on the main thread, and
  does not read another user's.

## Tasks

- [x] `rebuild/2-capability-classification`: `CapabilityRisk`, `GetRisk`,
  `IsDangerous`, `Describe`, `apps.manage`, removal of `settings.*` and
  `diagnostics.*` (catalog, app definitions, generated manifests, tests,
  `SettingsScopePolicy`), seeder according to system status, removal of
  `capabilityGrantsLocked`.
- [x] `rebuild/2-dangerous-approval` (see
  [`dangerous-capability-approval.md`](../dev/dangerous-capability-approval.md)): `security.config`,
  `app-permissions.config`, `IDangerousCapabilityGate` at launch, special
  window, terminal text mode, `auth.log`, Permissions view of Settings.
- [x] `v3/7-storage-backup`: dangerous capability `system.backup` (ADR 0099).
