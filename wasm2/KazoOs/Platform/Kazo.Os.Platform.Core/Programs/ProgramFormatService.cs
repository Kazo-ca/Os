using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Kazo.Os.App.Abstractions;
using Kazo.Os.AppSdk.Programs;
using Kazo.Os.Platform.Core.Apps;
using Kazo.Os.Platform.Core.Features;
using Kazo.Os.Platform.Core.Lifecycle;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kazo.Os.Platform.Core.Programs;

/// <summary>What the OS knows of a program file (ADR 0251 §2, step 3).</summary>
/// <param name="MediaType">Its MIME type, or <see langword="null"/> when only its extension is known.</param>
/// <param name="Detail">What kind of program it is.</param>
public sealed record ProgramFormat(string? MediaType, ProgramDetail Detail = ProgramDetail.None)
{
    /// <summary>Gets the feature whose detector answered, or <see langword="null"/> when none did.</summary>
    public string? DetectedBy { get; init; }

    /// <summary>Gets why the extension contradicts the header, or <see langword="null"/>: such a file never runs.</summary>
    public string? MismatchReason { get; init; }

    /// <summary>Gets whether a detector recognized the format: the file is then never read as a script (ADR 0289 §3).</summary>
    public bool IsDetected => DetectedBy is not null && MismatchReason is null;
}

/// <summary>
/// Finds the format of a program file (ADR 0251 §2, ADR 0289 §2): asks the format detectors of the
/// installed, enabled features in the installation order of their features, then takes the MIME type
/// an installed app declares for the extension.
/// </summary>
/// <remarks>
/// A detector is the code of a feature, so it runs outside any app context: it is created and called
/// in a task that captured no <see cref="ExecutionContext"/>, and no façade of the SDK works there. A
/// detector that throws, is too slow or answers a type it did not declare is skipped with a line in
/// the system log. One that loops without ever awaiting cannot be interrupted on a single thread.
/// </remarks>
public sealed class ProgramFormatService
{
    /// <summary>How many bytes of the file a detector receives at most.</summary>
    public const int HeaderLength = 64;

    private readonly AppCatalog _catalog;
    private readonly IAppEnablementRegistry _enablement;
    private readonly FeatureAssemblyLoader _load;
    private readonly Func<CancellationToken, ValueTask<string?>> _readFeaturesConfig;
    private readonly Func<string, bool> _isBuiltIn;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, IFormatDetector> _detectors = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _warned = new(StringComparer.Ordinal);

    /// <summary>Creates the service of one page.</summary>
    /// <param name="catalog">Installed apps.</param>
    /// <param name="enablement">Launch checkpoint: an uninstalled or disabled feature is not asked.</param>
    /// <param name="load">Loads a feature's assembly by file name.</param>
    /// <param name="readFeaturesConfig">Reads <c>/etc/kazoos/features.config</c> as the system; <see langword="null"/> when it is absent.</param>
    /// <param name="isBuiltIn">Whether a feature came with the host rather than from a package: it is asked first.</param>
    /// <param name="logger">The system log.</param>
    public ProgramFormatService(
        AppCatalog catalog,
        IAppEnablementRegistry enablement,
        FeatureAssemblyLoader load,
        Func<CancellationToken, ValueTask<string?>> readFeaturesConfig,
        Func<string, bool> isBuiltIn,
        ILogger<ProgramFormatService>? logger = null)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _enablement = enablement ?? throw new ArgumentNullException(nameof(enablement));
        _load = load ?? throw new ArgumentNullException(nameof(load));
        _readFeaturesConfig = readFeaturesConfig ?? throw new ArgumentNullException(nameof(readFeaturesConfig));
        _isBuiltIn = isBuiltIn ?? throw new ArgumentNullException(nameof(isBuiltIn));
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    /// <summary>Gets how long one detector may take.</summary>
    public TimeSpan DetectorTimeout { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Finds the format of a file.</summary>
    /// <param name="header">The first bytes of the file; only the first <see cref="HeaderLength"/> count.</param>
    /// <param name="extension">The extension with its dot, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the detection.</param>
    public async ValueTask<ProgramFormat> ResolveAsync(
        ReadOnlyMemory<byte> header, string? extension, CancellationToken cancellationToken = default)
    {
        string? normalized = extension?.ToLowerInvariant();
        byte[] bytes = header[..Math.Min(header.Length, HeaderLength)].ToArray();
        foreach (AppManifest feature in await OrderFeaturesAsync(cancellationToken).ConfigureAwait(false))
        {
            foreach (AppFormatDetectorManifest declaration in feature.FormatDetectors!)
            {
                FormatDetection? answer = await AskAsync(feature, declaration, bytes, normalized, cancellationToken).ConfigureAwait(false);
                if (answer is not null)
                {
                    return new ProgramFormat(answer.MediaType, answer.Detail) { DetectedBy = feature.Id, MismatchReason = answer.MismatchReason };
                }
            }
        }

        return new ProgramFormat(GetDeclaredMediaType(normalized));
    }

    /// <summary>
    /// The enabled features that declare detectors, in the order they are asked (ADR 0289 §2): those of
    /// the host, those without an installation date, then by date; IDs break every tie.
    /// </summary>
    private async ValueTask<IReadOnlyList<AppManifest>> OrderFeaturesAsync(CancellationToken cancellationToken)
    {
        AppManifest[] features = [.. _catalog.Manifests.Values.Where(manifest =>
            manifest is { Kind: AppKind.Feature, FormatDetectors.Count: > 0 } && _enablement.IsEnabled(manifest.Id))];
        if (features.Length < 2)
        {
            return features;
        }

        FeatureInstallDates installed = FeaturesConfigDocument.ReadInstallDates(
            await _readFeaturesConfig(cancellationToken).ConfigureAwait(false));
        foreach (string warning in installed.Warnings.Where(warning => _warned.TryAdd(warning, true)))
        {
            _logger.LogWarning("{Warning}", warning);
        }

        return [.. features
            .Select(feature => (
                Feature: feature,
                Date: _isBuiltIn(feature.Id) || !installed.Dates.TryGetValue(feature.Id, out DateTimeOffset date) ? (DateTimeOffset?)null : date))
            .OrderBy(item => _isBuiltIn(item.Feature.Id) ? 0 : item.Date is null ? 1 : 2)
            .ThenBy(static item => item.Date)
            .ThenBy(static item => item.Feature.Id, StringComparer.Ordinal)
            .Select(static item => item.Feature)];
    }

    private async ValueTask<FormatDetection?> AskAsync(
        AppManifest feature, AppFormatDetectorManifest declaration, byte[] header, string? extension, CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            Assembly? assembly = await _load(declaration.DetectorAssembly + ".dll", cancellationToken).ConfigureAwait(false);
            if (assembly is null)
            {
                Skip(feature, declaration, $"the assembly {declaration.DetectorAssembly} could not be loaded");
                return null;
            }

            string key = $"{feature.Id}@{feature.Version}/{declaration.DetectorType}";
            CancellationToken token = timeout.Token;
            // Each detector gets its own copy: one that writes in the array cannot change what the next reads.
            FormatDetection? answer = await RunOutsideAppContext(async () =>
                {
                    IFormatDetector detector = _detectors.GetOrAdd(key, _ => Create(assembly, declaration));
                    return await detector.DetectAsync(header.ToArray(), extension, token).ConfigureAwait(false);
                })
                .WaitAsync(DetectorTimeout, cancellationToken)
                .ConfigureAwait(false);
            if (answer?.MediaType is { } mediaType && !declaration.MediaTypes.Contains(mediaType, StringComparer.Ordinal))
            {
                Skip(feature, declaration, $"it answered {mediaType}, which it does not declare");
                return null;
            }

            return answer;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TimeoutException)
        {
            await timeout.CancelAsync().ConfigureAwait(false);
            Skip(feature, declaration, $"it did not answer within {DetectorTimeout.TotalSeconds:0.#} s");
            return null;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Third-party code: whatever it throws only makes the OS ask the next detector.
            Exception cause = exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
            Skip(feature, declaration, $"{cause.GetType().Name}: {cause.Message}");
            return null;
        }
    }

    /// <summary>Runs feature code without the caller's <see cref="ExecutionContext"/>, so without its app context.</summary>
    private static Task<FormatDetection?> RunOutsideAppContext(Func<Task<FormatDetection?>> detect)
    {
        if (ExecutionContext.IsFlowSuppressed())
        {
            return Task.Run(detect);
        }

        using (ExecutionContext.SuppressFlow())
        {
            return Task.Run(detect);
        }
    }

    [UnconditionalSuppressMessage(
        "Trimming", "IL2026",
        Justification = "The type comes from a feature's manifest, checked at build time (KOSAPP0037); a trimmed host keeps " +
            "a feature's assembly whole (ADR 0113), and AppPackageApiCheck verified an installed one.")]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "As above: the assembly of a feature is never trimmed.")]
    private static IFormatDetector Create(Assembly assembly, AppFormatDetectorManifest declaration)
    {
        Type type = assembly.GetType(declaration.DetectorType, throwOnError: false)
            ?? throw new InvalidOperationException($"the class is not in {declaration.DetectorAssembly}");
        return Activator.CreateInstance(type) as IFormatDetector
            ?? throw new InvalidOperationException("the class does not implement IFormatDetector");
    }

    private void Skip(AppManifest feature, AppFormatDetectorManifest declaration, string reason) =>
        _logger.LogWarning("exec: detector {Detector} of {Feature} skipped: {Reason}", declaration.DetectorType, feature.Id, reason);

    /// <summary>
    /// The MIME type an installed app declares for an extension, the first in ordinal order (ADR 0121,
    /// section 5: Kazo OS has no shared-mime-info database), or <see langword="null"/>.
    /// </summary>
    private string? GetDeclaredMediaType(string? extension) =>
        extension is null
            ? null
            : _catalog.Manifests.Values
                .Where(manifest => _enablement.IsEnabled(manifest.Id))
                .SelectMany(static manifest => manifest.FileHandlers)
                .Where(handler => handler.MediaType is not null && handler.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
                .Select(static handler => handler.MediaType!.ToLowerInvariant())
                .Order(StringComparer.Ordinal)
                .FirstOrDefault();
}
