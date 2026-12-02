using System.Reflection;
using Kazo.Os.App.Abstractions;
using Kazo.Os.Platform.Core;
using Kazo.Os.Platform.Core.Discovery;

namespace Kazo.Os.Tools.ManifestGenerator;

/// <summary>One manifest successfully produced from an <c>[AppManifest]</c> class.</summary>
/// <param name="DefinitionType">Full name of the definition class.</param>
/// <param name="Manifest">The produced manifest.</param>
/// <param name="CanonicalJson">The manifest's canonical JSON bytes (ADR 0010), as written to disk.</param>
public sealed record GeneratedManifest(string DefinitionType, AppManifest Manifest, string CanonicalJson)
{
    /// <summary>
    /// Gets the entry-point types of the definition (<c>EntryPoint</c>, then <c>MobileEntryPoint</c>
    /// when set). The SDK boundary check inspects their constructors (ADR 0055 §3).
    /// </summary>
    public IReadOnlyList<Type> EntryPointTypes { get; init; } = [];

    /// <summary>
    /// Gets the children of a feature (ADR 0260 §2), one per <c>FeatureDefinition.EntryPoints</c>
    /// entry, each with its own canonical JSON, written to <c>entrypoints/&lt;suffix&gt;.json</c>;
    /// empty for an app.
    /// </summary>
    public IReadOnlyList<GeneratedManifest> Children { get; init; } = [];

    /// <summary>Gets this manifest followed by its children.</summary>
    public IEnumerable<GeneratedManifest> All => Children.Prepend(this);
}

/// <summary>Result of inspecting one app assembly: manifests when valid, diagnostics otherwise.</summary>
/// <param name="Manifests">Produced manifests, ordered by app id. Empty when any diagnostic exists.</param>
/// <param name="Diagnostics">Every problem found, in deterministic order.</param>
public sealed record InspectionResult(IReadOnlyList<GeneratedManifest> Manifests, IReadOnlyList<GeneratorDiagnostic> Diagnostics)
{
    /// <summary>Gets whether the assembly produced manifests with no error.</summary>
    public bool IsSuccess => Diagnostics.Count == 0;
}

/// <summary>
/// Applies the ADR 0047 §1 rules to every <c>[AppManifest]</c> class of an app assembly and maps the
/// valid ones to manifests. Never writes files: <see cref="ManifestWriter"/> does that, and only when
/// the whole assembly is valid (no partial manifest is ever written).
/// </summary>
public static class AppDefinitionInspector
{
    private const string AppManifestAttributeFullName = "Kazo.Os.App.Abstractions.AppManifestAttribute";
    private const string AbstractionsAssemblyName = "Kazo.Os.App.Abstractions";

    /// <summary>Inspects every type of <paramref name="assembly"/>.</summary>
    /// <param name="assembly">Compiled app assembly, typically loaded in an <see cref="AppAssemblyLoadContext"/>.</param>
    /// <returns>The manifests, or the diagnostics that must fail the build.</returns>
    public static InspectionResult Inspect(Assembly assembly) => Inspect(assembly, [], assetRoot: null);

    /// <summary>Inspects every type of <paramref name="assembly"/>, with the app's dependency list.</summary>
    /// <param name="assembly">Compiled app assembly, typically loaded in an <see cref="AppAssemblyLoadContext"/>.</param>
    /// <param name="dependencyPaths">The app's resolved dependencies, where the SDK version it was compiled against is read.</param>
    /// <param name="assetRoot">
    /// The folder declared asset paths are relative to (the app project's <c>wwwroot/</c>), whose
    /// files are hashed into <c>assets[].sha256</c> (ADR 0098 §5); <see langword="null"/> keeps the
    /// hashes the definition declares.
    /// </param>
    /// <returns>The manifests, or the diagnostics that must fail the build.</returns>
    public static InspectionResult Inspect(Assembly assembly, IEnumerable<string> dependencyPaths, string? assetRoot) =>
        Inspect(assembly, dependencyPaths, assetRoot, projectDirectory: null);

    /// <summary>Inspects every type of <paramref name="assembly"/>, with the app's dependency list and project directory.</summary>
    /// <param name="assembly">Compiled app assembly, typically loaded in an <see cref="AppAssemblyLoadContext"/>.</param>
    /// <param name="dependencyPaths">The app's resolved dependencies, where the SDK version it was compiled against is read.</param>
    /// <param name="assetRoot">Folder of the declared assets, hashed into the manifest; <see langword="null"/> keeps the declared hashes.</param>
    /// <param name="projectDirectory">
    /// The app project directory, whose <c>Resources/AppManifest*.resx</c> give the titles of the
    /// file menu entries (ADR 0159 §3); <see langword="null"/> makes each title key its English text.
    /// </param>
    /// <returns>The manifests, or the diagnostics that must fail the build.</returns>
    public static InspectionResult Inspect(Assembly assembly, IEnumerable<string> dependencyPaths, string? assetRoot, string? projectDirectory)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            string details = string.Join("; ", exception.LoaderExceptions.Where(e => e is not null).Select(e => e!.Message).Distinct());
            return Failure(new GeneratorDiagnostic(
                GeneratorCodes.AssemblyLoadFailed,
                assembly.GetName().Name ?? "?",
                $"The app assembly's types could not be loaded: {details}"));
        }

        return Inspect(assembly, types.Where(HasAppManifestAttribute), SdkMinimumVersionOf(assembly, dependencyPaths), assetRoot, projectDirectory);
    }

    /// <summary>
    /// Inspects an explicit set of definition types. Used by <see cref="Inspect(Assembly)"/> and by
    /// tests, which keep many deliberately broken definitions in one assembly.
    /// </summary>
    /// <param name="assembly">The assembly the definitions are expected to live in.</param>
    /// <param name="definitionTypes">Types marked <c>[AppManifest]</c>.</param>
    /// <param name="sdkMinimumVersion">Value written to <c>sdkCompatibility.minimumVersion</c>.</param>
    /// <param name="assetRoot">Folder of the declared assets, hashed into the manifest; <see langword="null"/> keeps the declared hashes.</param>
    /// <param name="projectDirectory">The app project directory for the menu titles (ADR 0159 §3); <see langword="null"/> makes each key its English text.</param>
    /// <returns>The manifests, or the diagnostics that must fail the build.</returns>
    public static InspectionResult Inspect(Assembly assembly, IEnumerable<Type> definitionTypes, string sdkMinimumVersion, string? assetRoot = null, string? projectDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(definitionTypes);

        Type[] candidates = [.. definitionTypes.OrderBy(type => type.FullName, StringComparer.Ordinal)];
        if (candidates.Length == 0)
        {
            return Failure(new GeneratorDiagnostic(
                GeneratorCodes.NoDefinition,
                assembly.GetName().Name ?? "?",
                "The app project contains no public class marked [AppManifest]. Add one deriving from AppDefinition (ADR 0047)."));
        }

        List<GeneratorDiagnostic> diagnostics = [];
        List<GeneratedManifest> manifests = [];
        foreach (Type type in candidates)
        {
            GeneratedManifest? manifest = InspectType(assembly, type, sdkMinimumVersion, assetRoot, projectDirectory, candidates.Length > 1, diagnostics);
            if (manifest is not null)
            {
                manifests.Add(manifest);
            }
        }

        foreach (IGrouping<string, GeneratedManifest> duplicate in manifests
            .GroupBy(item => item.Manifest.Id, StringComparer.Ordinal)
            .Where(group => group.Count() > 1))
        {
            foreach (GeneratedManifest item in duplicate.Skip(1))
            {
                diagnostics.Add(new GeneratorDiagnostic(
                    GeneratorCodes.DuplicateIdInAssembly,
                    item.DefinitionType,
                    $"App id '{duplicate.Key}' is already declared by '{duplicate.First().DefinitionType}'."));
            }
        }

        return diagnostics.Count > 0
            ? new InspectionResult([], diagnostics)
            : new InspectionResult([.. manifests.OrderBy(item => item.Manifest.Id, StringComparer.Ordinal)], []);
    }

    /// <summary>
    /// Gets the App SDK version the assembly was compiled against (ADR 0098 §3), e.g.
    /// <c>1.0.0</c>: the informational version of the <c>Kazo.Os.App.Abstractions.dll</c>
    /// found first in <paramref name="candidatePaths"/> (the app's dependency list, as MSBuild
    /// resolved it), read from its metadata without loading it. The tool shares its own copy of that
    /// assembly with the app (one <c>AppDefinition</c> type identity), so the loaded copy can be a
    /// different version than the one the app references, from a package for instance. Falls back to
    /// the tool's own SDK version when no candidate is readable.
    /// </summary>
    /// <param name="assembly">Compiled app assembly.</param>
    /// <param name="candidatePaths">Dependency paths in priority order.</param>
    /// <returns>The SDK minimum version string.</returns>
    public static string SdkMinimumVersionOf(Assembly assembly, IEnumerable<string> candidatePaths)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(candidatePaths);
        foreach (string path in candidatePaths)
        {
            if (string.Equals(Path.GetFileName(path), AbstractionsAssemblyName + ".dll", StringComparison.OrdinalIgnoreCase)
                && File.Exists(path)
                && AssemblyMetadataReader.TryReadInformationalVersion(path, out string? informational, out Version? version))
            {
                return KazoOsSdk.NormalizeVersion(informational, version);
            }
        }

        return SdkMinimumVersionOf(assembly);
    }

    /// <summary>Gets the tool's own App SDK version, for an assembly inspected without a dependency list (tests).</summary>
    /// <param name="assembly">Compiled app assembly.</param>
    /// <returns>The SDK minimum version string.</returns>
    public static string SdkMinimumVersionOf(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return KazoOsSdk.ReadVersion(typeof(AppDefinition).Assembly);
    }

    private static GeneratedManifest? InspectType(
        Assembly assembly,
        Type type,
        string sdkMinimumVersion,
        string? assetRoot,
        string? projectDirectory,
        bool multi,
        List<GeneratorDiagnostic> diagnostics)
    {
        string subject = type.FullName ?? type.Name;
        int before = diagnostics.Count;

        if (!type.IsVisible)
        {
            diagnostics.Add(new(GeneratorCodes.NotPublic, subject, "An [AppManifest] class must be public."));
        }

        if (type.IsAbstract)
        {
            diagnostics.Add(new(GeneratorCodes.Abstract, subject, "An [AppManifest] class must not be abstract."));
        }

        if (!typeof(AppDefinition).IsAssignableFrom(type))
        {
            diagnostics.Add(new(GeneratorCodes.NotAnAppDefinition, subject, "An [AppManifest] class must derive from Kazo.Os.App.Abstractions.AppDefinition."));
        }

        if (type.GetConstructor(BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes) is null)
        {
            diagnostics.Add(new(GeneratorCodes.NoParameterlessConstructor, subject, "An [AppManifest] class must have a public parameterless constructor."));
        }

        if (diagnostics.Count > before)
        {
            return null;
        }

        // Instantiate twice: pure getters give byte-identical canonical JSON (ADR 0047 §1).
        if (!TryProduce(type, sdkMinimumVersion, subject, diagnostics, out AppDefinition? first, out AppManifest? manifest, out IReadOnlyList<AppManifest> children, out string? json)
            || !TryProduce(type, sdkMinimumVersion, subject, diagnostics, out _, out _, out _, out string? secondJson))
        {
            return null;
        }

        if (!string.Equals(json, secondJson, StringComparison.Ordinal))
        {
            diagnostics.Add(new(GeneratorCodes.NonDeterministic, subject,
                "Two instances produced different manifests. Getters must be pure: no service, clock, randomness or I/O."));
            return null;
        }

        // ADR 0260 §1 and §5: a feature is a FeatureDefinition, alone in its project, without an entry point of its own.
        FeatureDefinition? feature = first as FeatureDefinition;
        if (feature is null && manifest!.Kind == AppKind.Feature)
        {
            diagnostics.Add(new(GeneratorCodes.FeatureOnly, subject, "Only a class deriving from FeatureDefinition can be a feature (Kind = Feature, ADR 0260)."));
            return null;
        }

        if (feature is null && manifest!.Kind == AppKind.SettingsPage)
        {
            diagnostics.Add(new(GeneratorCodes.FeatureOnly, subject, "Only an entry point of a feature can be a settings page (Kind = SettingsPage, ADR 0249 §2)."));
            return null;
        }

        // ADR 0282 §1: providing a drive type, and its capability, belong to a feature.
        if (feature is null && (manifest!.Capabilities ?? []).Contains(AppCapabilities.DrivesProvide, StringComparer.Ordinal))
        {
            diagnostics.Add(new(GeneratorCodes.FeatureOnly, subject, $"Only a feature declares '{AppCapabilities.DrivesProvide}' and provides a type of network drive (ADR 0282 §1)."));
            return null;
        }

        if (feature is not null)
        {
            if (type.GetProperty(nameof(AppDefinition.EntryPoint))?.DeclaringType != typeof(FeatureDefinition))
            {
                diagnostics.Add(new(GeneratorCodes.FeatureEntryPoint, subject, "A feature has no entry point of its own: remove EntryPoint and declare its children in EntryPoints (ADR 0260 §1)."));
            }

            if (multi)
            {
                diagnostics.Add(new(GeneratorCodes.FeatureOnly, subject, "A feature is one identity, one package: its project declares no other [AppManifest] class (ADR 0260 §1)."));
            }

            if (diagnostics.Count > before)
            {
                return null;
            }

            // The feature's own JSON is what is written; the concatenation above only checked determinism.
            json = AppManifestJsonSerializer.SerializeCanonical(manifest!);
        }

        if (assetRoot is not null && manifest!.Assets.Count > 0)
        {
            manifest = AssetHasher.Apply(manifest, assetRoot, subject, diagnostics);
            json = AppManifestJsonSerializer.SerializeCanonical(manifest);
            // One package: the children declare the feature's assets, hashed the same way.
            children = [.. children.Select(child => child with { Assets = manifest.Assets })];
        }

        // ADR 0151 §3, ADR 0159 §2: the registration method runs here, at build, never in the OS.
        if (ContextMenuRegistrationInspector.Run(type, subject, diagnostics) is { Count: > 0 } entries)
        {
            IReadOnlyList<AppContextMenuEntryManifest> titled = ContextMenuRegistrationInspector.ResolveTitles(
                entries, projectDirectory, manifest!.Id, multi, subject, diagnostics);
            manifest = manifest with { ContextMenus = titled };
            json = AppManifestJsonSerializer.SerializeCanonical(manifest);
        }

        if (diagnostics.Count > before)
        {
            return null;
        }

        List<Type> entryPointTypes = [];
        if (feature is null)
        {
            CheckEntryPointAssembly(first!.EntryPoint, "EntryPoint", assembly, subject, diagnostics);
            entryPointTypes.Add(first.EntryPoint);
            if (first.MobileEntryPoint is Type mobile)
            {
                CheckEntryPointAssembly(mobile, "MobileEntryPoint", assembly, subject, diagnostics);
                entryPointTypes.Add(mobile);
            }
        }
        else
        {
            foreach (FeatureEntryPoint entry in feature.EntryPoints)
            {
                CheckEntryPointAssembly(entry.EntryPoint, $"EntryPoints[{entry.Suffix}].EntryPoint", assembly, subject, diagnostics);
                entryPointTypes.Add(entry.EntryPoint);
                if (entry.MobileEntryPoint is Type mobile)
                {
                    CheckEntryPointAssembly(mobile, $"EntryPoints[{entry.Suffix}].MobileEntryPoint", assembly, subject, diagnostics);
                    entryPointTypes.Add(mobile);
                }
            }

            CheckProvidedServices(feature, assembly, subject, diagnostics);
            CheckDriveProviders(feature, assembly, subject, diagnostics);
            CheckFormatDetectors(feature, assembly, subject, diagnostics);
        }

        if (diagnostics.Count > before)
        {
            return null;
        }

        ReportValidation(AppManifestValidator.Validate(manifest!), subject, string.Empty, diagnostics);
        foreach (AppManifest child in children)
        {
            ReportValidation(AppManifestValidator.Validate(child), subject, $"{child.Id}: ", diagnostics);
        }

        if (feature is not null)
        {
            ReportValidation(AppManifestValidator.ValidateFeature(manifest!, children), subject, string.Empty, diagnostics);
        }

        if (diagnostics.Count > before)
        {
            return null;
        }

        CheckEntryPointKinds([manifest!, .. children], assembly, subject, diagnostics);
        return diagnostics.Count > before
            ? null
            : new GeneratedManifest(subject, manifest!, json!)
            {
                EntryPointTypes = entryPointTypes,
                Children = [.. children.Select(child => new GeneratedManifest(subject, child, AppManifestJsonSerializer.SerializeCanonical(child)))]
            };
    }

    /// <summary>Turns validator errors into diagnostics, with the codes some rules have of their own.</summary>
    private static void ReportValidation(ManifestValidationResult validation, string subject, string prefix, List<GeneratorDiagnostic> diagnostics)
    {
        foreach (ManifestValidationError error in validation.Errors)
        {
            // ADR 0073, section 3: a site asking for the file system has its own code.
            string code = error.Code switch
            {
                "manifest.web.filesystem" => GeneratorCodes.WebFileSystem,
                // ADR 0151 §6: entries without the capability have their own code.
                "manifest.context-menu.capability" => GeneratorCodes.ContextMenuCapability,
                _ when error.Code.StartsWith("manifest.context-menu.", StringComparison.Ordinal) => GeneratorCodes.InvalidContextMenu,
                _ => GeneratorCodes.InvalidManifest
            };
            diagnostics.Add(new(code, subject, $"{prefix}{error.Path}: {error.Message} ({error.Code})"));
        }
    }

    private static bool TryProduce(
        Type type,
        string sdkMinimumVersion,
        string subject,
        List<GeneratorDiagnostic> diagnostics,
        out AppDefinition? definition,
        out AppManifest? manifest,
        out IReadOnlyList<AppManifest> children,
        out string? json)
    {
        definition = null;
        manifest = null;
        children = [];
        json = null;
        try
        {
            definition = (AppDefinition)Activator.CreateInstance(type)!;
            if (definition is FeatureDefinition feature)
            {
                // ADR 0260 §2: the feature and its children, compared as one for determinism.
                FeatureManifests produced = AppDefinitionMapper.ToFeatureManifests(feature, sdkMinimumVersion);
                manifest = produced.Feature;
                children = produced.Children;
                json = string.Concat(produced.All.Select(AppManifestJsonSerializer.SerializeCanonical));
                return true;
            }

            manifest = AppDefinitionMapper.ToManifest(definition, sdkMinimumVersion);
            json = AppManifestJsonSerializer.SerializeCanonical(manifest);
            return true;
        }
        catch (Exception exception)
        {
            Exception root = exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
            diagnostics.Add(new(GeneratorCodes.DefinitionThrew, subject,
                $"The constructor or a getter threw {root.GetType().Name}: {root.Message}"));
            return false;
        }
    }

    /// <summary>Full name of the context a service's constructor may take (ADR 0262 §1), compared by name across load contexts.</summary>
    private const string FeatureServiceContextTypeName = "Kazo.Os.AppSdk.Features.IFeatureServiceContext";

    /// <summary>
    /// ADR 0262 §1 (<c>KOSAPP0035</c>): each service of a feature pairs an interface of another
    /// assembly (a shared library its clients carry) with a concrete class of the feature's assembly
    /// that implements it and that the OS can create: a public constructor taking an
    /// <c>IFeatureServiceContext</c>, or none. Its entry point, when set, is one of the children.
    /// </summary>
    private static void CheckProvidedServices(FeatureDefinition feature, Assembly assembly, string subject, List<GeneratorDiagnostic> diagnostics)
    {
        foreach (FeatureService service in feature.ProvidedServices)
        {
            string where = $"ProvidedServices[{service.Contract?.Name}]";
            if (service.Contract is not { IsInterface: true } contract)
            {
                diagnostics.Add(new(GeneratorCodes.FeatureService, subject, $"{where}: the contract must be an interface."));
                continue;
            }

            if (contract.Assembly == assembly)
            {
                diagnostics.Add(new(GeneratorCodes.FeatureService, subject,
                    $"{where}: {contract.FullName} lives in the feature's assembly; a contract lives in a shared library its clients carry (ADR 0261)."));
            }

            if (service.Implementation is not { IsClass: true, IsAbstract: false } implementation)
            {
                diagnostics.Add(new(GeneratorCodes.FeatureService, subject, $"{where}: the implementation must be a concrete class."));
                continue;
            }

            if (implementation.Assembly != assembly)
            {
                diagnostics.Add(new(GeneratorCodes.FeatureService, subject,
                    $"{where}: {implementation.FullName} lives in '{implementation.Assembly.GetName().Name}', not in the feature's assembly '{assembly.GetName().Name}'."));
            }

            if (!contract.IsAssignableFrom(implementation))
            {
                diagnostics.Add(new(GeneratorCodes.FeatureService, subject, $"{where}: {implementation.FullName} does not implement {contract.FullName}."));
            }

            bool creatable = implementation.GetConstructors().Any(static constructor =>
                constructor.GetParameters() is { } parameters
                && (parameters.Length == 0 || (parameters.Length == 1 && parameters[0].ParameterType.FullName == FeatureServiceContextTypeName)));
            if (!creatable)
            {
                diagnostics.Add(new(GeneratorCodes.FeatureService, subject,
                    $"{where}: {implementation.FullName} needs a public constructor taking an IFeatureServiceContext, or none."));
            }
        }

        if (feature.ServiceEntryPoint is { } suffix && !feature.EntryPoints.Any(entry => string.Equals(entry.Suffix, suffix, StringComparison.Ordinal)))
        {
            diagnostics.Add(new(GeneratorCodes.FeatureService, subject, $"ServiceEntryPoint '{suffix}' is not the suffix of one of the feature's EntryPoints."));
        }
    }

    /// <summary>Full name of the base class of a drive provider (ADR 0282 §2), compared by name across load contexts.</summary>
    private const string DriveProviderBaseTypeName = "Kazo.Os.AppSdk.Drives.KazoDriveProvider";

    /// <summary>
    /// ADR 0282 §1 and §2 (<c>KOSAPP0036</c>): each drive provider names a concrete class of the
    /// feature's assembly that derives from <c>KazoDriveProvider</c> and that the OS can create (a
    /// public constructor taking an <c>IFeatureServiceContext</c>, or none). The rest of the
    /// declaration (type, hosts, connection) is checked by <see cref="AppManifestValidator"/>.
    /// </summary>
    private static void CheckDriveProviders(FeatureDefinition feature, Assembly assembly, string subject, List<GeneratorDiagnostic> diagnostics)
    {
        foreach (KazoDriveProviderDeclaration declaration in feature.DriveProviders)
        {
            string where = $"DriveProviders[{declaration?.Type}]";
            if (declaration?.Provider is not { IsClass: true, IsAbstract: false } provider)
            {
                diagnostics.Add(new(GeneratorCodes.DriveProvider, subject, $"{where}: the provider must be a concrete class."));
                continue;
            }

            if (provider.Assembly != assembly)
            {
                diagnostics.Add(new(GeneratorCodes.DriveProvider, subject,
                    $"{where}: {provider.FullName} lives in '{provider.Assembly.GetName().Name}', not in the feature's assembly '{assembly.GetName().Name}'."));
            }

            if (!DerivesFrom(provider, DriveProviderBaseTypeName))
            {
                diagnostics.Add(new(GeneratorCodes.DriveProvider, subject, $"{where}: {provider.FullName} does not derive from KazoDriveProvider."));
            }

            bool creatable = provider.GetConstructors().Any(static constructor =>
                constructor.GetParameters() is { } parameters
                && (parameters.Length == 0 || (parameters.Length == 1 && parameters[0].ParameterType.FullName == FeatureServiceContextTypeName)));
            if (!creatable)
            {
                diagnostics.Add(new(GeneratorCodes.DriveProvider, subject,
                    $"{where}: {provider.FullName} needs a public constructor taking an IFeatureServiceContext, or none."));
            }
        }
    }

    private const string FormatDetectorTypeName = "Kazo.Os.AppSdk.Programs.IFormatDetector";

    /// <summary>
    /// ADR 0251 §1 (<c>KOSAPP0037</c>): each format detector names a concrete class of the feature's
    /// assembly that implements <c>IFormatDetector</c>, with a public parameterless constructor: the OS
    /// creates it without any context. The MIME types are checked by <see cref="AppManifestValidator"/>.
    /// </summary>
    private static void CheckFormatDetectors(FeatureDefinition feature, Assembly assembly, string subject, List<GeneratorDiagnostic> diagnostics)
    {
        foreach (FormatDetector declaration in feature.FormatDetectors)
        {
            if (declaration?.Type is not { IsClass: true, IsAbstract: false } type)
            {
                diagnostics.Add(new(GeneratorCodes.FormatDetector, subject, "FormatDetectors: a detector must be a concrete class."));
                continue;
            }

            if (type.Assembly != assembly)
            {
                diagnostics.Add(new(GeneratorCodes.FormatDetector, subject,
                    $"FormatDetectors: {type.FullName} lives in '{type.Assembly.GetName().Name}', not in the feature's assembly '{assembly.GetName().Name}'."));
            }

            if (!type.GetInterfaces().Any(static contract => string.Equals(contract.FullName, FormatDetectorTypeName, StringComparison.Ordinal)))
            {
                diagnostics.Add(new(GeneratorCodes.FormatDetector, subject, $"FormatDetectors: {type.FullName} does not implement IFormatDetector."));
            }

            if (type.GetConstructor(Type.EmptyTypes) is null)
            {
                diagnostics.Add(new(GeneratorCodes.FormatDetector, subject, $"FormatDetectors: {type.FullName} needs a public parameterless constructor."));
            }
        }
    }

    /// <summary>Whether <paramref name="type"/> has a base class named <paramref name="baseTypeName"/>, compared by name across load contexts.</summary>
    private static bool DerivesFrom(Type type, string baseTypeName)
    {
        for (Type? current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (string.Equals(current.FullName, baseTypeName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static void CheckEntryPointAssembly(Type? entryPoint, string property, Assembly assembly, string subject, List<GeneratorDiagnostic> diagnostics)
    {
        if (entryPoint is null)
        {
            diagnostics.Add(new(GeneratorCodes.EntryPointAssembly, subject, $"{property} must not be null."));
        }
        else if (entryPoint.Assembly != assembly)
        {
            diagnostics.Add(new(GeneratorCodes.EntryPointAssembly, subject,
                $"{property} '{entryPoint.FullName}' lives in '{entryPoint.Assembly.GetName().Name}', not in '{assembly.GetName().Name}'. " +
                "Lazy loading loads one DLL per app, so the entry point must be in the definition's assembly."));
        }
    }

    /// <summary>
    /// Runs the runtime <see cref="AppEntryPointDiscovery"/> rules (concrete class, base type matching
    /// the kind, back handler) for every platform the manifest supports, so a build only succeeds
    /// when the host will be able to activate the app.
    /// </summary>
    private static void CheckEntryPointKinds(IReadOnlyList<AppManifest> manifests, Assembly assembly, string subject, List<GeneratorDiagnostic> diagnostics)
    {
        AppManifest manifest = manifests[0];
        // Dependencies and the SDK range are checked by the host's aggregation, where every app and the
        // host's SDK are known; here the catalog runs the app's own minimum so discovery always sees it.
        // The dependencies stay, made optional: the validator accepts the permission of a feature only
        // from an app that declares a dependency (ADR 0246, Os#642).
        // A feature's children (ADR 0260 §2) are in the same catalog, so each is discovered for its kind.
        AppCatalogBuildResult catalogResult = AppCatalog.Build(
            manifests.Select(static item => item with
            {
                Dependencies = [.. item.Dependencies.Select(static dependency => dependency with { Optional = true })]
            }),
            [],
            SemanticVersion.TryParse(manifest.SdkCompatibility.MinimumVersion, out SemanticVersion minimum) ? minimum : KazoOsSdk.SemanticVersion);
        if (catalogResult.Catalog is not AppCatalog catalog)
        {
            foreach (AppCatalogError error in catalogResult.Errors)
            {
                diagnostics.Add(new(GeneratorCodes.InvalidManifest, subject, error.Message));
            }

            return;
        }

        HashSet<AppPlatformId> supported = [];
        foreach (AppManifest item in manifests)
        {
            supported.UnionWith(AppManifestPlatformSupport.Resolve(item)?.SupportedPlatforms ?? []);
        }

        Dictionary<string, Assembly> hostAssemblies = new(StringComparer.Ordinal)
        {
            [assembly.GetName().Name + ".dll"] = assembly
        };
        foreach (AppPlatformId platform in supported.OrderBy(static platform => platform.Value, StringComparer.Ordinal))
        {
            AppDiscoveryResult discovery = AppEntryPointDiscovery.Discover(catalog, hostAssemblies, platform);
            foreach (AppDiscoveryError error in discovery.Errors)
            {
                diagnostics.Add(new(GeneratorCodes.EntryPointKind, subject, $"{platform}: {error.Message} ({error.Code})"));
            }
        }
    }

    private static bool HasAppManifestAttribute(Type type) =>
        type.GetCustomAttributesData().Any(attribute =>
            string.Equals(attribute.AttributeType.FullName, AppManifestAttributeFullName, StringComparison.Ordinal));

    private static InspectionResult Failure(GeneratorDiagnostic diagnostic) => new([], [diagnostic]);
}
