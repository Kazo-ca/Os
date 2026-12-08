using Kazo.Os.App.Abstractions;
using Kazo.Os.App.Abstractions.Policy;
using Kazo.Os.AppSdk;
using Kazo.Os.Simulation.Abstractions;
using Kazo.Os.Simulation.Abstractions.Diagnostics;
using Kazo.Os.Simulation.Abstractions.Events;
using Kazo.Os.Simulation.Abstractions.FileSystem;
using Kazo.Os.Platform.Core.Administration;
using Kazo.Os.Platform.Core.Diagnostics;
using Kazo.Os.Platform.Core.Intents;
using Kazo.Os.Platform.Core.Network;
using Kazo.Os.Platform.Core.ServerConnection;
using Kazo.Os.Simulation.Abstractions.Network;
using Kazo.Os.Simulation.Abstractions.Gateways;
using Kazo.Os.Simulation.Abstractions.Metrics;
using Kazo.Os.Simulation.Abstractions.Notifications;
using Kazo.Os.Simulation.Abstractions.Processes;
using Kazo.Os.Simulation.Abstractions.Sessions;
using Kazo.Os.Simulation.Abstractions.Time;

namespace Kazo.Os.Platform.Core.Execution;

/// <summary>
/// The sole trusted constructor for <see cref="IAppExecutionContext"/> instances (`P1-EXEC-007`).
/// App constructors and components never construct or elevate their own context; only platform
/// code that already holds a validated manifest, authenticated principal, and hosting process
/// record may call this factory.
/// </summary>
public sealed class AppExecutionContextFactory
{
    private readonly ICapabilityGrantRepository _grantRepository;
    private readonly IFileSystemService _fileSystem;
    private readonly IEventBus _eventBus;
    private readonly ITopicMessageBus _topicBus;
    private readonly INotificationQueue _notifications;
    private readonly IDiagnosticSink _diagnostics;
    private readonly ISimulationClock _clock;
    private readonly IProcessManager _processManager;
    private readonly Func<AppIntentDispatcher>? _intentDispatcherProvider;
    private readonly LogFileWriter? _logWriter;
    private readonly IProcessEnvironmentTable? _environments;
    private readonly Func<string> _machineName;
    private readonly Func<Shell.ShellHostService>? _shellHostProvider;
    private readonly AppCatalogGatewayServices? _appCatalog;
    private readonly ISimulatedNetworkService? _network;
    private readonly IServerConnectionService? _serverConnection;
    private readonly IProxyClient? _proxy;

    /// <summary>
    /// Gets the device's relay policy cache (ADR 0278 §1), shared by the network gateway of every
    /// app; <see langword="null"/> without a server connection. The host invalidates it when the
    /// server connection or the real-network grants change.
    /// </summary>
    public Network.RelayPolicyCache? RelayPolicy { get; }

    /// <summary>
    /// Gets the servers users typed for the open drives of a provider (ADR 0284 §2), shared with the
    /// drive sources, or <see langword="null"/> when the host keeps none: each app's network gateway
    /// then allows no typed server.
    /// </summary>
    public Network.DriveServerHosts? DriveServerHosts { get; init; }
    private readonly SystemMetricsServices? _metrics;
    private readonly SystemAdministrationGatewayServices? _administration;
    private readonly Clipboard.SystemClipboard _clipboard;
    private readonly Network.Local.LocalNetworkServices? _localNetwork;
    private readonly WebData.IWebSiteDatabaseStore? _webDatabases;
    private readonly Keyring.UserKeyringService? _keyring;
    private readonly Appearance.AccessibilityPreferenceService? _accessibility;

    /// <summary>Initializes the factory with every platform singleton gateways delegate to.</summary>
    /// <param name="grantRepository">Capability grants; each context's capability checker reads the app's grants for its user from it.</param>
    /// <param name="fileSystem">The OS filesystem behind the filesystem and directory-watch gateways, authorized per context.</param>
    /// <param name="eventBus">The system event bus behind <see cref="IAppExecutionContext.Events"/>.</param>
    /// <param name="topicBus">Topic messaging, shared by the event gateway and filesystem change notifications.</param>
    /// <param name="notifications">The desktop notification queue behind <see cref="IAppExecutionContext.Notifications"/>.</param>
    /// <param name="diagnostics">The diagnostic sink app log entries are forwarded to.</param>
    /// <param name="clock">The simulation clock: timestamps of every gateway and <see cref="IAppExecutionContext.Clock"/>.</param>
    /// <param name="processManager">The process table; supplies each process's cancellation token and backs <see cref="IAppExecutionContext.Processes"/>.</param>
    /// <param name="intentDispatcherProvider">
    /// Lazily resolves the app-intent dispatcher for the <see cref="IAppExecutionContext.Intents"/>
    /// gateway. Resolved lazily (not injected eagerly) because <see cref="AppIntentDispatcher"/>
    /// depends on the app lifecycle orchestrator, which itself depends on this factory to create
    /// execution contexts for newly launched processes -- an eager dependency here would be
    /// circular. Pass <see langword="null"/> (e.g. in tests) to leave app-launch unsupported.
    /// </param>
    /// <param name="logWriter">
    /// Platform log writer the <see cref="IAppExecutionContext.Logging"/> gateway appends to
    /// (<c>/var/log/apps/&lt;appId&gt;.log</c>, ADR 0045); <see langword="null"/> keeps app logs in
    /// the in-memory buffer only.
    /// </param>
    /// <param name="environments">
    /// Per-process environment table behind <see cref="IAppExecutionContext.Environment"/> (ADR 0050);
    /// when omitted, the one of an <see cref="Processes.InMemoryProcessManager"/> is used, otherwise
    /// contexts get a detached read-only view.
    /// </param>
    /// <param name="machineName">Reads the machine name (<c>/etc/hostname</c>); defaults to <c>kazoos</c>.</param>
    /// <param name="appCatalog">
    /// Services behind the <see cref="IAppExecutionContext.Catalog"/> and
    /// <see cref="IAppExecutionContext.AppManagement"/> gateways (ADR 0056, sections 2 and 3);
    /// <see langword="null"/> leaves both unsupported.
    /// </param>
    /// <param name="network">
    /// Simulated network behind <see cref="IAppExecutionContext.Network"/> (ADR 0056, section 6);
    /// <see langword="null"/> leaves contexts without a network.
    /// </param>
    /// <param name="serverConnection">Optional server connection used by the real-network fallback.</param>
    /// <param name="proxy">Optional server proxy client used by the real-network fallback.</param>
    /// <param name="shellHostProvider">
    /// Lazily resolves the service behind <see cref="IAppExecutionContext.ShellHost"/> (ADR 0056,
    /// section 7). Lazy for the same reason as <paramref name="intentDispatcherProvider"/>: the
    /// interpreter depends on the orchestrator, which depends on this factory. Pass
    /// <see langword="null"/> to leave shell hosting unsupported.
    /// </param>
    /// <param name="metrics">
    /// Counters and drive information of ADR 0057: each app's network traffic is counted for
    /// <c>/proc/net/dev</c> and its <c>/proc/&lt;pid&gt;/io</c>, and
    /// <see cref="IAppExecutionContext.Drives"/> answers <c>KazoDriveInfo</c>. <see langword="null"/>
    /// counts nothing and leaves drives unsupported.
    /// </param>
    /// <param name="clipboard">
    /// The OS clipboard behind <see cref="IAppExecutionContext.Clipboard"/> (ADR 0056, section 12), shared
    /// by every context this factory creates; when omitted the factory keeps its own.
    /// </param>
    /// <param name="administration">
    /// Services behind the administration gateways (ADR 0056, sections 8 to 11):
    /// <see cref="IAppExecutionContext.SystemSettings"/>, <see cref="IAppExecutionContext.PermissionAdministration"/>,
    /// <see cref="IAppExecutionContext.ServerConnection"/>, <see cref="IAppExecutionContext.SystemPower"/>,
    /// <see cref="IAppExecutionContext.StorageDiagnostics"/> and <see cref="IAppExecutionContext.SystemBackup"/>
    /// (ADR 0099); <see langword="null"/> leaves them unsupported.
    /// </param>
    /// <param name="localNetwork">
    /// The local network stack (ADR 0074): listening ports, <c>kazodns</c> and web app activation, used by
    /// the network gateway to reach services on this machine; <see langword="null"/> leaves it out.
    /// </param>
    /// <param name="webDatabases">
    /// The browser databases of web sites behind <see cref="IAppExecutionContext.WebDatabase"/> and the
    /// storage diagnostics (ADR 0088); <see langword="null"/> leaves sites without a database.
    /// </param>
    /// <param name="keyring">
    /// The session user's keyring behind <see cref="IAppExecutionContext.Keyring"/> (ADR 0100 section 2);
    /// <see langword="null"/> leaves every app with a locked keyring.
    /// </param>
    /// <param name="accessibility">
    /// The session's accessibility preferences behind <see cref="IAppExecutionContext.Accessibility"/>
    /// (ADR 0105 section 3); <see langword="null"/> gives every app the defaults.
    /// </param>
    public AppExecutionContextFactory(
        ICapabilityGrantRepository grantRepository,
        IFileSystemService fileSystem,
        IEventBus eventBus,
        ITopicMessageBus topicBus,
        INotificationQueue notifications,
        IDiagnosticSink diagnostics,
        ISimulationClock clock,
        IProcessManager processManager,
        Func<AppIntentDispatcher>? intentDispatcherProvider = null,
        LogFileWriter? logWriter = null,
        IProcessEnvironmentTable? environments = null,
        Func<string>? machineName = null,
        AppCatalogGatewayServices? appCatalog = null,
        ISimulatedNetworkService? network = null,
        IServerConnectionService? serverConnection = null,
        IProxyClient? proxy = null,
        Func<Shell.ShellHostService>? shellHostProvider = null,
        SystemMetricsServices? metrics = null,
        Clipboard.SystemClipboard? clipboard = null,
        SystemAdministrationGatewayServices? administration = null,
        Network.Local.LocalNetworkServices? localNetwork = null,
        WebData.IWebSiteDatabaseStore? webDatabases = null,
        Keyring.UserKeyringService? keyring = null,
        Appearance.AccessibilityPreferenceService? accessibility = null)
    {
        _grantRepository = grantRepository ?? throw new ArgumentNullException(nameof(grantRepository));
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
        _topicBus = topicBus ?? throw new ArgumentNullException(nameof(topicBus));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _processManager = processManager ?? throw new ArgumentNullException(nameof(processManager));
        _intentDispatcherProvider = intentDispatcherProvider;
        _logWriter = logWriter;
        _environments = environments ?? (processManager as Processes.InMemoryProcessManager)?.Environments;
        _machineName = machineName ?? (static () => Processes.LoginEnvironment.DefaultHostName);
        _appCatalog = appCatalog;
        _network = network;
        _serverConnection = serverConnection;
        _proxy = proxy;
        RelayPolicy = serverConnection is not null && proxy is not null ? new Network.RelayPolicyCache(serverConnection, proxy) : null;
        _shellHostProvider = shellHostProvider;
        _metrics = metrics;
        _administration = administration;
        _clipboard = clipboard ?? new Clipboard.SystemClipboard();
        _localNetwork = localNetwork;
        _webDatabases = webDatabases;
        _keyring = keyring;
        _accessibility = accessibility;
    }

    /// <summary>
    /// Gets the per-user event journals behind <see cref="IAppExecutionContext.UserEvents"/> (ADR 0254);
    /// <see langword="null"/> leaves every app without one.
    /// </summary>
    public Diagnostics.IUserEventLog? UserEvents { get; init; }

    /// <summary>
    /// Gets the service behind <see cref="IAppExecutionContext.Background"/> (ADR 0128): each task
    /// becomes a child process of the app. Lazy because the service reaches the orchestrator (the app's
    /// descriptor) and the remote host, which depend on this factory. <see langword="null"/> keeps the
    /// SDK's default, which runs the task at once on the calling thread.
    /// </summary>
    public Func<BackgroundJobService>? BackgroundJobs { get; init; }

    /// <summary>
    /// Gets the session's time zone behind <see cref="IAppExecutionContext.TimeZone"/> (ADR 0193): a
    /// process without its own <c>TZ</c> follows it, live. <see langword="null"/> keeps the SDK's
    /// default, the device's zone.
    /// </summary>
    public Globalization.SessionTimeZoneService? TimeZones { get; init; }

    /// <summary>
    /// Creates the app-management gateway the OS itself uses for <paramref name="principal"/>, as if
    /// <paramref name="callerAppId"/> asked (ADR 0258 §3): the direct link <c>?autolaunch=</c> installs
    /// through it for the guest exactly as the Store does, with the same signature, block-list and
    /// version checks and the same approval window when one is needed. It holds only
    /// <c>apps.manage</c>.
    /// </summary>
    /// <param name="principal">The session user the install is for.</param>
    /// <param name="callerAppId">The app named in an approval window, such as <c>org.kazoos.store</c>.</param>
    /// <param name="language">Language of the texts it shows (ADR 0104); English when <see langword="null"/>.</param>
    /// <returns>The gateway, or <see langword="null"/> when this host cannot manage apps or has no such caller.</returns>
    public Kazo.Os.AppSdk.Apps.IAppManagementGateway? CreateManagementGateway(
        AuthenticatedPrincipal principal, string callerAppId, Func<System.Globalization.CultureInfo>? language = null)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentException.ThrowIfNullOrWhiteSpace(callerAppId);
        if (_appCatalog is null || !_appCatalog.Catalog.Manifests.TryGetValue(callerAppId, out AppManifest? caller))
        {
            return null;
        }

        return CreateManagementGateway(
            new OsCapabilityChecker(AppCapabilities.AppsManage),
            caller,
            principal,
            isRootElevated: false,
            language ?? (static () => Kazo.Os.AppSdk.Globalization.KazoLocale.DefaultLanguage));
    }

    /// <summary>The management gateway of one caller, shared by an app's context and the OS's own use.</summary>
    private AppManagementGateway? CreateManagementGateway(
        ICapabilityChecker capabilities,
        AppManifest caller,
        AuthenticatedPrincipal principal,
        bool isRootElevated,
        Func<System.Globalization.CultureInfo> language) =>
        _appCatalog?.Installation is null
            ? null
            : new AppManagementGateway(
                _appCatalog.Catalog,
                _appCatalog.Installation,
                _appCatalog.AuthenticationAgent,
                capabilities,
                caller,
                principal,
                isRootElevated,
                _fileSystem,
                _clock,
                language,
                _appCatalog.Assets,
                _appCatalog.Packages,
                _appCatalog.InstallApproval,
                _appCatalog.InstalledPackages)
            {
                UpdateMonitor = _appCatalog.UpdateMonitor,
                RestartForPackages = _appCatalog.RestartForPackages,
                InstalledAppsActivator = _appCatalog.InstalledAppsActivator,
                InstalledLibraries = _appCatalog.InstalledLibraries,
                Capabilities = _appCatalog.Capabilities,
                PermissionStore = _appCatalog.PermissionStore,
                UserEvents = UserEvents,
            };

    /// <summary>
    /// Creates a new trusted context for one running app instance, wiring every scoped gateway to
    /// the acting app/user/process.
    /// </summary>
    /// <param name="manifest">Validated manifest of the running application.</param>
    /// <param name="principal">Authenticated principal that owns the hosting session.</param>
    /// <param name="process">Process record hosting this app instance; must already be active.</param>
    /// <param name="grantedCapabilities">Exact capabilities trusted policy granted for this instance.</param>
    /// <param name="instanceId">Explicit instance ID, or <see langword="null"/> to generate one.</param>
    /// <param name="isRootElevated">
    /// Whether this one launch was elevated to full unrestricted root via <c>sudo</c> (`ADR 0042`),
    /// after a caller-supplied elevation ticket was already consumed.
    /// </param>
    /// <param name="oneShotElevation">
    /// A live one-shot elevation ticket set to bind into this instance, when the caller pre-filled
    /// one from an already-consumed capability-approval ticket; otherwise a fresh empty set is used
    /// so an app can still receive a same-instance admin-approval grant later.
    /// </param>
    public IAppExecutionContext Create(
        AppManifest manifest,
        AuthenticatedPrincipal principal,
        ProcessRecord process,
        IReadOnlySet<string> grantedCapabilities,
        Guid? instanceId = null,
        bool isRootElevated = false,
        OneShotElevationGrantSet? oneShotElevation = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(process);
        ArgumentNullException.ThrowIfNull(grantedCapabilities);

        string userId = principal.UserId.ToString();
        string userName = principal.LoginName.Value;
        string[] groupIds = [.. principal.GroupIds.Select(g => g.ToString())];

        AppOperationContext operationContext = new()
        {
            AppId = manifest.Id,
            UserId = userId,
            UserName = userName,
            ProcessId = process.Pid.Value,
            UserAuthority = principal.Authority,
            GrantedCapabilities = grantedCapabilities,
            IsSystemOperation = false,
            IsRootElevated = isRootElevated,
            OneShotElevation = oneShotElevation ?? new OneShotElevationGrantSet()
        };

        ICapabilityChecker capabilities = new AppCapabilityChecker(
            _grantRepository, manifest.Id, userId, principal.Authority)
        {
            // ADR 0246: the permissions of the installed features, and what they cover.
            Capabilities = _appCatalog?.Capabilities?.Invoke(),
        };

        CancellationToken cancellationToken = _processManager.GetCancellationToken(process.Pid);

        IAppIntentGateway intents = _intentDispatcherProvider is not null
            ? new AppIntentGateway(_intentDispatcherProvider, manifest.Id, userId, principal)
            : UnsupportedIntentGateway.Instance;

        IAppServiceControlGateway services = _intentDispatcherProvider is not null
            ? new AppServiceControlGateway(_intentDispatcherProvider, manifest.Id, userId, principal)
            : UnsupportedServiceControlGateway.Instance;

        IAppEnvironmentGateway environment = _environments is null
            ? new DetachedAppEnvironmentGateway(manifest.Id, principal.HomePath, userName, _machineName)
            : new AppEnvironmentGateway(_environments, process.Pid, userName, _machineName, principal.HomePath);

        // The process's language (ADR 0104), read at each use: the OS texts it asks for (the
        // operation shown in an administrator prompt) follow its LANG, as its own texts do.
        Func<System.Globalization.CultureInfo> language = () => Kazo.Os.AppSdk.Globalization.KazoLocale.ResolveLanguage(environment.GetVariable);
        AppPermissionErrorGateway permissionErrors = new();
        AppEventGateway events = new(_eventBus, _topicBus, manifest.Id, userId, process.Pid.ToString());
        AppClockGateway clock = new(_clock);
        AppCatalogGateway? catalogGateway = _appCatalog is null
            ? null
            : new AppCatalogGateway(
                _appCatalog.Catalog, _appCatalog.Enablement, _appCatalog.FileAssociations, _appCatalog.Installation, principal, capabilities,
                _appCatalog.ProgramFormats);
        AppManagementGateway? managementGateway = CreateManagementGateway(capabilities, manifest, principal, isRootElevated, language);
        AppClipboardGateway clipboardGateway = new(_clipboard, capabilities, process.SessionId, process.Pid);

        // ADR 0278: the device's relay policy cache is shared by every app, and the gateway stops
        // following the relay when the process ends.
        AppNetworkGateway? networkGateway = _network is null
            ? null
            : new AppNetworkGateway(
                _network,
                capabilities,
                manifest.Id,
                _serverConnection,
                _proxy,
                _metrics?.Network,
                _metrics?.ProcessIo,
                process.Pid,
                _metrics?.KernelMemory,
                _localNetwork is null ? null : new Network.Local.LocalNetworkCaller(_localNetwork, manifest, principal, isRootElevated))
            {
                RelayPolicy = RelayPolicy,
                Lifetime = cancellationToken,
                // ADR 0255 §1, ADR 0292 §1: only a Feature files its connections under flow identities.
                IsFeature = manifest.Kind == AppKind.Feature,
                UserId = userId,
                // ADR 0282 §4 and ADR 0284: the only hosts a direct request may reach.
                DirectHosts = manifest.DirectNetworkHosts ?? [],
                ProviderHosts = AppDriveProviders.HostsOf(manifest),
                ServerHosts = DriveServerHosts
            };

        AppFileSystemGateway fileSystem = new(
            _fileSystem, _clock, operationContext, groupIds, notifyPermissionError: permissionErrors.Raise, kernelMemory: _metrics?.KernelMemory)
        {
            // ADR 0125: every open of the app counts toward its process's nofile limit.
            Descriptors = (_processManager as Processes.InMemoryProcessManager)?.FileDescriptors
        };
        AdministrationGateways administration = CreateAdministrationGateways(manifest, principal, isRootElevated, capabilities, fileSystem, language);

        AppAccessibilityGateway? accessibilityGateway = _accessibility is null ? null : new AppAccessibilityGateway(_accessibility);
        AppExecutionContext context = new(
            manifest,
            instanceId ?? process.AppInstanceId.Value,
            userId,
            principal.Authority,
            grantedCapabilities,
            process.SessionId,
            process.Pid,
            cancellationToken,
            capabilities,
            fileSystem,
            events,
            new AppNotificationGateway(_notifications, _clock, capabilities, manifest.Id, principal.UserId),
            new AppLoggingGateway(
                _diagnostics, _clock, manifest.Id, _logWriter, process.Pid.Value,
                isSystemApp: _appCatalog?.Catalog.IsSystemApp(manifest.Id) == true,
                isWebApp: manifest.Kind == AppKind.Web),
            clock,
            new AppProcessGateway(_processManager, capabilities, process.Pid)
            {
                // ADR 0125 section 4: setrlimit/prlimit, under the caller's identity and elevation.
                ResourceLimits = (_processManager as Processes.InMemoryProcessManager)?.ResourceLimits,
                IsRootElevated = isRootElevated
            },
            intents,
            new AppFileSystemWatchGateway(_fileSystem, _topicBus, _clock, operationContext, groupIds, process.Pid.ToString()),
            permissionErrors,
            services,
            operationContext.OneShotElevation,
            principal.HomePath,
            environment,
            isRootElevated,
            userName,
            principal.DisplayName,
            catalogGateway,
            managementGateway,
            networkGateway,
            // ADR 0270: the shared drive gateway, with this app's check of cloud-accounts.manage.
            _metrics?.Drives is { } drives ? new CapabilityCheckedDriveGateway(drives, capabilities) : null,
            clipboardGateway,
            administration.SystemSettings,
            administration.Permissions,
            administration.ServerConnection,
            administration.SystemPower,
            administration.StorageDiagnostics,
            // ADR 0069: the process manager's block carries the stop request and the kill to the context.
            (_processManager as Processes.InMemoryProcessManager)?.GetControlBlock(process.Pid),
            // ADR 0088: kazoweb.<app id>, for web apps only.
            new WebData.AppWebDatabaseGateway(_webDatabases, manifest),
            // ADR 0100 section 2: the session user's keyring, confined to this app's entries.
            _keyring is null ? null : new Keyring.AppKeyringGateway(_keyring, principal.UserId, manifest.Id, capabilities),
            // ADR 0105 section 3: the session's accessibility preferences, no capability needed.
            accessibilityGateway);

        // ADR 0043: callbacks these gateways invoke on the app's behalf re-enter its ambient context.
        events.BindAmbientContext(context);
        clock.BindAmbientContext(context);
        networkGateway?.BindAmbientContext(context);
        catalogGateway?.BindAmbientContext(context);
        accessibilityGateway?.BindAmbientContext(context);
        // ADR 0262 §2: the services of the features of the page, answered for this app's manifest.
        if (_appCatalog?.FeatureServices?.Invoke() is { } featureServices)
        {
            Features.AppFeatureGateway features = new(featureServices, manifest);
            features.BindAmbientContext(context);
            context.Features = features;
        }

        if (_appCatalog?.Roles?.Invoke() is { } roleService)
        {
            // ADR 0247: the roles the user holds (all of them for an administrator), and the OS's
            // authentication of a feature's operations for a feature and its entry points.
            context.Roles = roleService.RolesOf(principal, isRootElevated);
            string? ownerName = manifest.Parent is { } owner && _appCatalog.Catalog.Manifests.TryGetValue(owner, out AppManifest? ownerManifest)
                ? ownerManifest.Name
                : null;
            context.FeatureAuthentication = new Roles.AppFeatureAuthenticationGateway(
                _appCatalog.AuthenticationAgent, () => roleService, manifest, principal, isRootElevated, ownerName, language);
        }

        administration.SystemSettings?.BindAmbientContext(context);
        if (administration.SystemBackup is not null)
        {
            context.SystemBackup = administration.SystemBackup;
        }

        if (TimeZones is { } timeZones)
        {
            context.SessionTimeZone = () => timeZones.TimeZone;
        }

        if (UserEvents is { } userEvents)
        {
            // ADR 0254: the journal of the user the app runs for, behind events.write; the app and the
            // process come from this context, the sender from the launch, read at each write.
            context.UserEvents = new AppUserEventsGateway(
                userEvents,
                capabilities,
                Diagnostics.UserEventOwner.Of(principal),
                manifest.Id,
                process.Pid.Value,
                () => context.Sender);
        }

        if (_metrics?.CrossOriginIsolation is { } isolation)
        {
            // ADR 0146: the page's isolation, no capability, set after construction like the backup gateway.
            context.CrossOriginIsolation = isolation;
        }

        if (administration.UserAccounts is not null)
        {
            // ADR 0120: accounts and passwords, set after construction like the backup gateway.
            context.UserAccounts = administration.UserAccounts;
        }

        if (_administration?.CloudAccounts is { } cloudAccounts)
        {
            // ADR 0270: the session user's cloud accounts, behind cloud-accounts.manage, set like the backup gateway.
            context.CloudAccounts = new CloudAccounts.AppCloudAccountsGateway(cloudAccounts, capabilities);
        }

        if (administration.ComponentProviders is not null)
        {
            // ADR 0156: who provides the file view and the file dialogs, set like the backup gateway.
            context.ComponentProviderAdministration = administration.ComponentProviders;
        }

        if (administration.FileMenuEntries is not null)
        {
            // ADR 0159 §8: the entries apps added to the file menus, set like the backup gateway.
            context.FileMenuEntryAdministration = administration.FileMenuEntries;
        }

        if (_administration?.Screens is { } screens)
        {
            // ADR 0184: the secondary screens, for the windows this instance owns, set like the backup gateway.
            AppScreensGateway screensGateway = new(screens, capabilities, context.InstanceId);
            screensGateway.BindAmbientContext(context);
            context.Screens = screensGateway;
        }

        if (_administration?.WhatsNew is { } whatsNew)
        {
            // ADR 0186: the change list of the session user, no capability, set like the backup gateway.
            Kazo.Os.Platform.Core.WhatsNew.AppWhatsNewGateway whatsNewGateway = new(whatsNew);
            whatsNewGateway.BindAmbientContext(context);
            context.WhatsNew = whatsNewGateway;
        }

        if (_administration?.OriginStorage is { } originStorage)
        {
            // ADR 0250: the origin's storage, no capability to read, set like the backup gateway. An
            // entry point of a feature acts for its feature, whose name the catalog gives.
            string? featureName = manifest.Parent is { } parent && _appCatalog?.Catalog.Manifests.TryGetValue(parent, out AppManifest? feature) == true
                ? feature!.Name
                : null;
            Storage.AppStorageGateway storageGateway = new(
                originStorage, manifest, _appCatalog?.Catalog.IsSystemApp(manifest.Id) == true, featureName);
            storageGateway.BindAmbientContext(context);
            context.Storage = storageGateway;
        }

        if (_shellHostProvider is not null)
        {
            // ADR 0056 section 7: the shell is a child process of this one, with this instance's
            // capabilities for its own redirections and the same root elevation, if any.
            context.ShellHost = new AppShellHostGateway(
                _shellHostProvider,
                capabilities,
                principal,
                () => context,
                shellProcess => Create(
                    Shell.ShellHostService.ShellManifest, principal, shellProcess, grantedCapabilities,
                    shellProcess.AppInstanceId.Value, isRootElevated));
        }

        if (BackgroundJobs is { } backgroundJobs)
        {
            // ADR 0128 section 3: a task is a child process of this one, with this instance's identity,
            // capabilities and root elevation, like a helper the app would fork.
            context.Background = new AppBackgroundGateway(
                backgroundJobs,
                () => context,
                jobProcess => Create(
                    manifest, principal, jobProcess, grantedCapabilities, jobProcess.AppInstanceId.Value, isRootElevated));
        }

        clipboardGateway.BindAmbientContext(context);
        return context;
    }

    /// <summary>Builds the administration gateways of ADR 0056 (sections 8 to 11) for one app instance.</summary>
    private AdministrationGateways CreateAdministrationGateways(
        AppManifest manifest,
        AuthenticatedPrincipal principal,
        bool isRootElevated,
        ICapabilityChecker capabilities,
        AppFileSystemGateway fileSystem,
        Func<System.Globalization.CultureInfo> language)
    {
        if (_administration is null)
        {
            return new AdministrationGateways(null, null, null, null, null, null, null, null, null);
        }

        AdministratorGate gate = new(_administration.AuthenticationAgent, manifest, principal, isRootElevated, language);
        return new AdministrationGateways(
            _administration.Settings is { } settings ? new AppSystemSettingsGateway(settings, fileSystem) : null,
            _administration.Permissions is { } permissions ? new AppPermissionAdministrationGateway(permissions, capabilities, gate) : null,
            new AppServerConnectionGateway(_administration.Server, capabilities, language),
            new AppSystemPowerGateway(_administration.Power, capabilities, gate),
            new AppStorageDiagnosticsGateway(_administration.Storage, capabilities, _webDatabases),
            new AppSystemBackupGateway(_administration.Backup, capabilities, gate),
            new AppUserAccountsGateway(_administration.Passwords, capabilities, gate)
            {
                Accounts = _administration.Accounts,
                Passkeys = _administration.Passkeys,
                GuestRequests = _administration.GuestRequests,
                // ADR 0247 §1: Settings ▸ Users and kazorole grant and revoke the roles of the features.
                Roles = _appCatalog?.Roles,
                // ADR 0254 §3: an administrator reads another account's event journal.
                UserEvents = UserEvents,
                Audit = _administration.Audit,
                Clock = () => _clock.UtcNow,
            },
            new AppComponentProviderAdministrationGateway(_administration.ComponentProviders, _administration.ApprovalPrompt, capabilities, gate),
            new AppFileMenuEntryAdministrationGateway(_administration.FileMenuEntries, capabilities, language));
    }

    private sealed record AdministrationGateways(
        AppSystemSettingsGateway? SystemSettings,
        AppPermissionAdministrationGateway? Permissions,
        AppServerConnectionGateway? ServerConnection,
        AppSystemPowerGateway? SystemPower,
        AppStorageDiagnosticsGateway? StorageDiagnostics,
        AppSystemBackupGateway? SystemBackup,
        AppUserAccountsGateway? UserAccounts,
        AppComponentProviderAdministrationGateway? ComponentProviders,
        AppFileMenuEntryAdministrationGateway? FileMenuEntries);

    private sealed class UnsupportedIntentGateway : IAppIntentGateway
    {
        public static readonly UnsupportedIntentGateway Instance = new();

        public ValueTask<AppIntentLaunchResult> LaunchAsync(
            string appId, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(
                "This execution context factory was not configured with an app-intent dispatcher.");

        public ValueTask<AppIntentOpenFileResult> OpenFileAsync(
            VirtualPath path, string? mediaType = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(
                "This execution context factory was not configured with an app-intent dispatcher.");
    }

    private sealed class UnsupportedServiceControlGateway : IAppServiceControlGateway
    {
        public static readonly UnsupportedServiceControlGateway Instance = new();

        public ValueTask<ServiceControlResult> StartAsync(string serviceAppId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(
                "This execution context factory was not configured with an app-intent dispatcher.");

        public ValueTask<ServiceControlResult> StopAsync(string serviceAppId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(
                "This execution context factory was not configured with an app-intent dispatcher.");

        public ValueTask<ServiceStartMode> GetStartModeAsync(string serviceAppId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(
                "This execution context factory was not configured with an app-intent dispatcher.");

        public ValueTask<ServiceControlResult> SetStartModeAsync(
            string serviceAppId, ServiceStartMode mode, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException(
                "This execution context factory was not configured with an app-intent dispatcher.");
    }
}

/// <summary>
/// Platform services behind the app catalog gateways (ADR 0056, sections 2 and 3). The
/// installation service, the file association resolver and the authentication agent are resolved
/// lazily: the installation service depends, through the lifecycle orchestrator, on the very
/// factory that receives this bundle.
/// </summary>
/// <param name="Catalog">Catalog of this build, with its system app list.</param>
/// <param name="Enablement">Launch checkpoint deciding which apps are installed (ADR 0048).</param>
/// <param name="FileAssociations">Resolves "Open with" candidates; <see langword="null"/> leaves <c>GetHandlersAsync</c> unsupported.</param>
/// <param name="Installation">Uninstall/reinstall service; <see langword="null"/> leaves <c>AppManagement</c> unsupported and <c>Changed</c> silent.</param>
/// <param name="AuthenticationAgent">OS authentication agent (ADR 0055, section 5); <see langword="null"/> refuses every machine-scope change.</param>
/// <param name="Assets">Asset integrity checks (ADR 0098 §5): Settings lists the apps it found damaged; <see langword="null"/> reports none.</param>
public sealed record AppCatalogGatewayServices(
    AppCatalog Catalog,
    Lifecycle.IAppEnablementRegistry Enablement,
    Func<Intents.FileAssociationResolver>? FileAssociations = null,
    Func<Apps.IAppInstallationService>? Installation = null,
    Func<Elevation.IAdministratorAuthenticationAgent>? AuthenticationAgent = null,
    Func<Apps.AppAssetStore>? Assets = null)
{
    /// <summary>Finds the type of a file, behind <c>KazoApps.GetFileTypeAsync</c> (ADR 0289 §5); resolved at the first use.</summary>
    public Func<Kazo.Os.Platform.Core.Programs.ProgramFormatService?>? ProgramFormats { get; init; }

    /// <summary>
    /// Gets the installer of apps from their GitHub repository (ADR 0182) behind
    /// <c>KazoAppPackages</c>; <see langword="null"/> leaves it unsupported.
    /// </summary>
    public Func<Apps.Packages.AppPackageInstaller?>? Packages { get; init; }

    /// <summary>
    /// Gets the window of the two-step approval (ADR 0189 §4) behind <c>KazoAppPackages</c>;
    /// <see langword="null"/> refuses every install that needs an administrator.
    /// </summary>
    public Func<Elevation.IAppInstallApprovalPrompt?>? InstallApproval { get; init; }

    /// <summary>Gets the installed apps of the running catalog, with who sees them (ADR 0189 §3).</summary>
    public Func<Apps.Packages.InstalledPackageCatalog?>? InstalledPackages { get; init; }

    /// <summary>Gets the update check whose count the Kazo OS Store's icon shows (ADR 0212 §5).</summary>
    public Func<Apps.Packages.AppUpdateMonitor?>? UpdateMonitor { get; init; }

    /// <summary>
    /// Gets the restart of « Restart to finish » (ADR 0212 §3): the same as Start ▸ Restart, without
    /// an administrator; <see langword="null"/> leaves it unsupported.
    /// </summary>
    public Func<Task>? RestartForPackages { get; init; }

    /// <summary>
    /// Gets what adds, updates and removes installed apps in the running catalog without a restart
    /// (ADR 0214 §1); <see langword="null"/> leaves every change for the next start of the OS.
    /// </summary>
    public Func<Apps.Packages.IInstalledAppsActivator?>? InstalledAppsActivator { get; init; }

    /// <summary>
    /// Gets what the page loaded of the installed apps' libraries (ADR 0261 §3);
    /// <see langword="null"/> for a host that loads no installed app.
    /// </summary>
    public Func<Apps.Packages.IInstalledLibraryState?>? InstalledLibraries { get; init; }

    /// <summary>
    /// Gets the services the features of the page provide (ADR 0262), behind each app's
    /// <c>KazoFeatures</c>; <see langword="null"/> (or a <see langword="null"/> result) for a host
    /// without them, where every contract is « not installed ».
    /// </summary>
    public Func<Features.FeatureServiceResolver?>? FeatureServices { get; init; }

    /// <summary>
    /// Gets the catalog of capabilities of the running OS (ADR 0246): the built-in catalog and the
    /// permissions of the installed features; <see langword="null"/> checks the grants alone.
    /// </summary>
    public Func<ICapabilityCatalog?>? Capabilities { get; init; }

    /// <summary>
    /// Gets the roles of the features (ADR 0247): the roles of each context, and the OS's authentication
    /// of a feature's operations; <see langword="null"/> gives no role and no authentication.
    /// </summary>
    public Func<Roles.FeatureRoleService?>? Roles { get; init; }

    /// <summary>
    /// Gets the machine permission decisions (ADR 0049 §4) a feature's installation writes
    /// <c>allow</c> lines to (ADR 0260 §3); <see langword="null"/> leaves the first launch of its
    /// entry points to ask.
    /// </summary>
    public Func<Policy.IAppPermissionStore?>? PermissionStore { get; init; }
}

/// <summary>
/// Services behind the measurements of ADR 0057 that the factory hands to each context.
/// </summary>
/// <param name="Network">Interface counters charged with each app's traffic (<c>/proc/net/dev</c>).</param>
/// <param name="ProcessIo">Per-process I/O accounting charged with each app's traffic (<c>/proc/&lt;pid&gt;/io</c>).</param>
/// <param name="Drives">Drive information behind <see cref="IAppExecutionContext.Drives"/>; shared by every context.</param>
/// <param name="KernelMemory">
/// Ledger charged with the memory the OS holds for each app (write-stream buffers, sockets in
/// flight; ADR 0068); <see langword="null"/> or not tracking when memory is not measured.
/// </param>
public sealed record SystemMetricsServices(
    INetworkInterfaceStatistics? Network = null,
    IProcessIoAccounting? ProcessIo = null,
    Kazo.Os.AppSdk.IO.IAppDriveGateway? Drives = null,
    IKernelMemoryLedger? KernelMemory = null)
{
    /// <summary>
    /// Gets the page's cross-origin isolation behind <see cref="IAppExecutionContext.CrossOriginIsolation"/>
    /// (ADR 0146); shared by every context. <see langword="null"/> leaves it unsupported.
    /// </summary>
    public Kazo.Os.AppSdk.Diagnostics.IAppCrossOriginIsolationGateway? CrossOriginIsolation { get; init; }
}
