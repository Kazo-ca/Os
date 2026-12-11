namespace Kazo.Os.App.Abstractions;

/// <summary>
/// Converts an <see cref="AppDefinition"/> into the schema-version-1 <see cref="AppManifest"/>
/// (ADR 0047 §1). Pure and deterministic: it only reads the definition's getters, its
/// <see cref="AppManifestAttribute"/> and the entry-point types' names, never loads or activates anything.
/// </summary>
public static class AppDefinitionMapper
{
    /// <summary>
    /// Maps <paramref name="definition"/> using the App SDK version of the current process
    /// (<see cref="KazoOsSdk.Version"/>) as <c>sdkCompatibility.minimumVersion</c>.
    /// </summary>
    /// <param name="definition">Definition to map.</param>
    /// <returns>The equivalent manifest. Not validated: call <see cref="AppManifestValidator.Validate"/>.</returns>
    public static AppManifest ToManifest(AppDefinition definition) =>
        ToManifest(definition, KazoOsSdk.Version);

    /// <summary>
    /// Maps <paramref name="definition"/> with an explicit SDK minimum version. The manifest generator
    /// uses this overload with the App SDK version the app was <i>compiled</i> against (ADR 0098 §3).
    /// A definition that declares its own <see cref="AppDefinition.SdkCompatibility"/> keeps it.
    /// </summary>
    /// <param name="definition">Definition to map.</param>
    /// <param name="sdkMinimumVersion">Value written to <c>sdkCompatibility.minimumVersion</c> when the definition declares no range.</param>
    /// <returns>The equivalent manifest. Not validated: call <see cref="AppManifestValidator.Validate"/>.</returns>
    public static AppManifest ToManifest(AppDefinition definition, string sdkMinimumVersion)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentException.ThrowIfNullOrWhiteSpace(sdkMinimumVersion);
        if (definition is FeatureDefinition feature)
        {
            return ToFeatureManifests(feature, sdkMinimumVersion).Feature;
        }

        Type entryPoint = definition.EntryPoint
            ?? throw new InvalidOperationException($"'{definition.GetType().FullName}' returned a null EntryPoint.");
        Type? mobileEntryPoint = definition.MobileEntryPoint;
        TerminalCommand? terminal = definition.Terminal;
        IReadOnlyList<AppComponent> components = definition.Components;
        IReadOnlyList<string> urls = definition.Urls;
        Type? blazorRoot = definition.BlazorRoot;

        return new AppManifest
        {
            SchemaVersion = 1,
            Id = definition.Id,
            Name = definition.Name,
            Version = definition.Version,
            PublisherId = definition.PublisherId,
            Description = definition.Description,
            Kind = definition.Kind,
            EntryPoint = mobileEntryPoint is null ? ToEntryPoint(entryPoint) : null,
            Platform = mobileEntryPoint is null ? null : ToPlatform(entryPoint, mobileEntryPoint),
            SdkCompatibility = definition.SdkCompatibility ?? new AppSdkCompatibilityManifest(sdkMinimumVersion),
            Presentation = new PresentationManifest(definition.Category, definition.LaunchVisibility, [.. definition.Icons]),
            Localizations = [.. definition.Localizations],
            Capabilities = [.. definition.Capabilities],
            // ADR 0235 §3: copied as declared (the validator refuses a bad entry), omitted when empty.
            RealNetworkPorts = definition.RealNetworkPorts.Count == 0 ? null : [.. definition.RealNetworkPorts],
            // ADR 0282 §4: copied as declared (the validator refuses a bad entry), omitted when empty.
            DirectNetworkHosts = definition.DirectNetworkHosts.Count == 0 ? null : [.. definition.DirectNetworkHosts],
            DeclaredTopicPermissions = [.. definition.DeclaredTopicPermissions],
            Resources = definition.Resources,
            Settings = definition.Settings,
            Intents = [.. definition.Intents],
            Dependencies = [.. definition.Dependencies],
            Assets = [.. definition.Assets],
            FileHandlers = ToFileHandlers(definition.FileHandlers),
            Terminal = terminal is null
                ? null
                : new TerminalCommandManifest(terminal.Name, [.. terminal.Aliases ?? []], terminal.Usage),
            // Omitted when empty, so manifests of apps without components keep their bytes.
            Components = components.Count == 0
                ? null
                : [.. components.Select(component => new AppComponentManifest(
                    component.Contract, AssemblyFileName(component.Type), TypeName(component.Type)))],
            SingleInstancePerUser = definition.SingleInstancePerUser,
            AutoStart = definition.AutoStart,
            ServiceStartup = definition.ServiceStartup,
            SupportsBack = definition.SupportsBack,
            // ADR 0095 §2: omitted when undeclared, so manifests of apps using the defaults keep their bytes.
            Window = definition.Window,
            // ADR 0070, section 1: always written resolved, so the host never guesses a default.
            Execution = AppExecutionHosts.Resolve(definition.Kind, DeclaredExecution(definition)),
            // ADR 0073: only a web app has a web part; omitted otherwise so other manifests keep their bytes.
            Web = definition.Kind == AppKind.Web || urls.Count > 0 || blazorRoot is not null
                ? new WebAppManifest(
                    [.. urls.Select(WebAppUrls.Normalize)],
                    // ADR 0084: omitted without a Blazor root, so MVC-only sites keep their bytes.
                    blazorRoot is null ? null : new WebBlazorManifest(AssemblyFileName(blazorRoot), TypeName(blazorRoot)))
                : null,
            // ADR 0126: omitted when undeclared, so manifests of apps using the default keep their bytes.
            OomScoreAdj = definition.OomScoreAdjust
        };
    }

    /// <summary>
    /// Maps a feature (ADR 0260) to its own manifest and one manifest per child, with the SDK version
    /// of the current process as <c>sdkCompatibility.minimumVersion</c>.
    /// </summary>
    /// <param name="definition">The feature.</param>
    /// <returns>The manifests. Not validated: call <see cref="AppManifestValidator.Validate"/> on each and <see cref="AppManifestValidator.ValidateFeature"/> on the set.</returns>
    public static FeatureManifests ToFeatureManifests(FeatureDefinition definition) =>
        ToFeatureManifests(definition, KazoOsSdk.Version);

    /// <summary>
    /// Maps a feature (ADR 0260) to its own manifest (kind <see cref="AppKind.Feature"/>, no entry
    /// point, the capability set) and one manifest per <see cref="FeatureDefinition.EntryPoints"/>
    /// entry: id <c>&lt;feature&gt;.&lt;suffix&gt;</c>, <c>parent</c> set, the child's own kind, entry
    /// point, options and capability subset, and the feature's version, publisher, SDK range,
    /// localizations and assets (one package holds them all). A child runs on the main thread unless
    /// it declares another host: an installed app runs on the page (ADR 0182 §6).
    /// </summary>
    /// <param name="definition">The feature.</param>
    /// <param name="sdkMinimumVersion">Value written to <c>sdkCompatibility.minimumVersion</c> when the feature declares no range.</param>
    /// <returns>The manifests. Not validated: call <see cref="AppManifestValidator.Validate"/> on each and <see cref="AppManifestValidator.ValidateFeature"/> on the set.</returns>
    public static FeatureManifests ToFeatureManifests(FeatureDefinition definition, string sdkMinimumVersion)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentException.ThrowIfNullOrWhiteSpace(sdkMinimumVersion);

        AppSdkCompatibilityManifest sdk = definition.SdkCompatibility ?? new AppSdkCompatibilityManifest(sdkMinimumVersion);
        AppManifest feature = new()
        {
            SchemaVersion = 1,
            Id = definition.Id,
            Name = definition.Name,
            Version = definition.Version,
            PublisherId = definition.PublisherId,
            Description = definition.Description,
            Kind = AppKind.Feature,
            SdkCompatibility = sdk,
            Presentation = new PresentationManifest(definition.Category, definition.LaunchVisibility, [.. definition.Icons]),
            Localizations = [.. definition.Localizations],
            Capabilities = [.. definition.Capabilities],
            RealNetworkPorts = definition.RealNetworkPorts.Count == 0 ? null : [.. definition.RealNetworkPorts],
            // ADR 0282 §4: copied as declared (the validator refuses a bad entry), omitted when empty.
            DirectNetworkHosts = definition.DirectNetworkHosts.Count == 0 ? null : [.. definition.DirectNetworkHosts],
            DeclaredTopicPermissions = [.. definition.DeclaredTopicPermissions],
            Resources = definition.Resources,
            Settings = definition.Settings,
            Intents = [.. definition.Intents],
            Dependencies = [.. definition.Dependencies],
            Assets = [.. definition.Assets],
            // ADR 0260 §1: nothing of the feature runs; the host of its children is theirs.
            Execution = AppExecutionHost.MainThread,
            OomScoreAdj = definition.OomScoreAdjust,
            // ADR 0262 §1: the services the feature provides, in its own assemblies.
            ProvidedServices = ToProvidedServices(definition),
            // ADR 0282 §1: the types of network drive the feature provides.
            DriveProviders = ToDriveProviders(definition),
            // ADR 0251 §1: the classes that recognize program files.
            FormatDetectors = ToFormatDetectors(definition),
            // ADR 0246 §1: the permissions it declares, under its prefix.
            CapabilityPrefix = definition.CapabilityPrefix,
            ProvidedCapabilities = definition.ProvidedCapabilities is not { Count: > 0 } declared
                ? null
                : [.. declared.Select(static capability => new AppProvidedCapabilityManifest(capability.Id, capability.Risk, capability.Title)
                {
                    RiskStatement = capability.RiskStatement,
                    Covers = capability.Covers.Count == 0 ? null : [.. capability.Covers],
                })],
            // ADR 0247 §1: the roles it declares, under the same prefix.
            Roles = definition.Roles is not { Count: > 0 } roles
                ? null
                : [.. roles.Select(static role => new AppRoleManifest(role.Id, role.Title)
                {
                    Description = role.Description,
                    Grants = role.Grants.Count == 0 ? null : [.. role.Grants],
                })]
        };

        IReadOnlyList<FeatureEntryPoint> entryPoints = definition.EntryPoints
            ?? throw new InvalidOperationException($"'{definition.GetType().FullName}' returned null EntryPoints.");
        List<AppManifest> children = [];
        foreach (FeatureEntryPoint entry in entryPoints)
        {
            ArgumentNullException.ThrowIfNull(entry);
            Type entryPoint = entry.EntryPoint
                ?? throw new InvalidOperationException($"Entry point '{entry.Suffix}' of '{definition.Id}' has a null EntryPoint.");
            bool carriesRealNetwork = entry.Capabilities.Contains(AppCapabilities.NetworkRealAccess, StringComparer.Ordinal);
            children.Add(new AppManifest
            {
                SchemaVersion = 1,
                Id = $"{definition.Id}.{entry.Suffix}",
                Parent = definition.Id,
                Name = entry.Name,
                Version = definition.Version,
                PublisherId = definition.PublisherId,
                Description = entry.Description ?? entry.Name,
                Kind = entry.Kind,
                EntryPoint = entry.MobileEntryPoint is null ? ToEntryPoint(entryPoint) : null,
                Platform = entry.MobileEntryPoint is null ? null : ToPlatform(entryPoint, entry.MobileEntryPoint),
                SdkCompatibility = sdk,
                Presentation = new PresentationManifest(entry.Category ?? definition.Category, entry.LaunchVisibility, [.. entry.Icons]),
                Localizations = [.. definition.Localizations],
                Capabilities = [.. entry.Capabilities],
                // ADR 0247 §2: the role that opens this entry point, if any.
                RequiresRole = entry.RequiresRole,
                // ADR 0235 §3: the ports go with the capability that needs them.
                RealNetworkPorts = carriesRealNetwork && definition.RealNetworkPorts.Count > 0 ? [.. definition.RealNetworkPorts] : null,
                // ADR 0282 §4: the hosts go with the capability that needs them.
                DirectNetworkHosts = entry.Capabilities.Contains(AppCapabilities.NetworkDirectAccess, StringComparer.Ordinal) && definition.DirectNetworkHosts.Count > 0
                    ? [.. definition.DirectNetworkHosts]
                    : null,
                DeclaredTopicPermissions = [],
                Resources = entry.Resources ?? definition.Resources,
                Settings = entry.Settings,
                Intents = [.. entry.Intents],
                Dependencies = [],
                // One package: the assets are the feature's, so a child's icon is declared.
                Assets = [.. definition.Assets],
                // ADR 0289 §1: the programs an entry point runs (or the files its window opens).
                FileHandlers = ToFileHandlers(entry.FileHandlers),
                Terminal = entry.Terminal is { } terminal
                    ? new TerminalCommandManifest(terminal.Name, [.. terminal.Aliases ?? []], terminal.Usage)
                    : null,
                SingleInstancePerUser = entry.SingleInstancePerUser,
                AutoStart = entry.AutoStart,
                ServiceStartup = entry.ServiceStartup,
                SupportsBack = entry.SupportsBack,
                Window = entry.Window,
                // ADR 0249 §2: the order and the mobile switch of a settings page.
                SettingsPage = entry.SettingsPage,
                Execution = AppExecutionHosts.Resolve(entry.Kind, entry.Execution ?? AppExecutionHost.MainThread),
                OomScoreAdj = definition.OomScoreAdjust
            });
        }

        return new FeatureManifests(feature, children);
    }

    private static IReadOnlyList<AppProvidedServiceManifest>? ToProvidedServices(FeatureDefinition definition)
    {
        IReadOnlyList<FeatureService> services = definition.ProvidedServices
            ?? throw new InvalidOperationException($"'{definition.GetType().FullName}' returned null ProvidedServices.");
        if (services.Count == 0)
        {
            return null;
        }

        string? entryPoint = definition.ServiceEntryPoint is { } suffix ? $"{definition.Id}.{suffix}" : null;
        return [.. services.Select(service =>
        {
            ArgumentNullException.ThrowIfNull(service);
            Type contract = service.Contract ?? throw new InvalidOperationException($"A service of '{definition.Id}' has a null Contract.");
            Type implementation = service.Implementation ?? throw new InvalidOperationException($"A service of '{definition.Id}' has a null Implementation.");
            return new AppProvidedServiceManifest(AppProvidedServiceManifest.NameOf(contract), AppProvidedServiceManifest.NameOf(implementation))
            {
                EntryPoint = entryPoint,
            };
        })];
    }

    private static IReadOnlyList<AppDriveProviderManifest>? ToDriveProviders(FeatureDefinition definition)
    {
        IReadOnlyList<KazoDriveProviderDeclaration> providers = definition.DriveProviders
            ?? throw new InvalidOperationException($"'{definition.GetType().FullName}' returned null DriveProviders.");
        if (providers.Count == 0)
        {
            return null;
        }

        return [.. providers.Select(declaration =>
        {
            ArgumentNullException.ThrowIfNull(declaration);
            Type provider = declaration.Provider
                ?? throw new InvalidOperationException($"The drive provider '{declaration.Type}' of '{definition.Id}' has a null Provider.");
            AppDriveConnectionManifest connection = declaration.Connection
                ?? throw new InvalidOperationException($"The drive provider '{declaration.Type}' of '{definition.Id}' has a null Connection.");
            return new AppDriveProviderManifest(declaration.Type, declaration.Name, AppProvidedServiceManifest.NameOf(provider), connection)
            {
                Icon = declaration.Icon,
                Hosts = [.. declaration.Hosts ?? []],
            };
        })];
    }

    private static IReadOnlyList<AppFormatDetectorManifest>? ToFormatDetectors(FeatureDefinition definition)
    {
        IReadOnlyList<FormatDetector> detectors = definition.FormatDetectors
            ?? throw new InvalidOperationException($"'{definition.GetType().FullName}' returned null FormatDetectors.");
        return detectors.Count == 0
            ? null
            : [.. detectors.Select(declaration =>
            {
                ArgumentNullException.ThrowIfNull(declaration);
                Type type = declaration.Type
                    ?? throw new InvalidOperationException($"A format detector of '{definition.Id}' has a null Type.");
                return new AppFormatDetectorManifest(AppProvidedServiceManifest.NameOf(type), [.. declaration.MediaTypes ?? []]);
            })];
    }

    private static IReadOnlyList<FileHandlerManifest> ToFileHandlers(IReadOnlyList<FileHandler> handlers) =>
        [.. handlers.Select(static handler => new FileHandlerManifest(
            handler.MediaType, [.. handler.Extensions], [.. handler.Actions], handler.Priority)
        {
            Icon = handler.Icon
        })];

    /// <summary>
    /// Reads <see cref="AppManifestAttribute.Execution"/> from the definition's class, or
    /// <see langword="null"/> when the class is not marked (a definition built by hand in a test).
    /// </summary>
    private static AppExecutionHost? DeclaredExecution(AppDefinition definition) =>
        Attribute.GetCustomAttribute(definition.GetType(), typeof(AppManifestAttribute), inherit: false) is AppManifestAttribute attribute
            ? attribute.Execution
            : null;

    private static AppEntryPointManifest ToEntryPoint(Type type) =>
        new(AssemblyFileName(type), TypeName(type));

    /// <summary>
    /// Builds the <c>platform</c> form. When the mobile entry point is the desktop type, one entry
    /// covers both platforms (a shared component); otherwise each platform gets its own entry.
    /// </summary>
    private static AppManifestPlatform ToPlatform(Type desktop, Type mobile)
    {
        string desktopId = WellKnownAppPlatforms.Desktop.Value;
        string mobileId = WellKnownAppPlatforms.Mobile.Value;
        AppPlatformEntryPointManifest[] entryPoints = desktop == mobile
            ? [new([desktopId, mobileId], AssemblyFileName(desktop), TypeName(desktop))]
            :
            [
                new([desktopId], AssemblyFileName(desktop), TypeName(desktop)),
                new([mobileId], AssemblyFileName(mobile), TypeName(mobile))
            ];
        return new AppManifestPlatform([desktopId, mobileId], entryPoints);
    }

    private static string AssemblyFileName(Type type) => type.Assembly.GetName().Name + ".dll";

    private static string TypeName(Type type) =>
        type.FullName ?? throw new InvalidOperationException($"Entry-point type '{type}' has no full name (generic or nested open type).");
}
