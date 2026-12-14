namespace Kazo.Os.App.Abstractions;

/// <summary>
/// The checks of ADR 0251 §1 and ADR 0289 §1 on <see cref="AppManifest.FormatDetectors"/> and on the
/// <c>execute</c> action of <see cref="AppManifest.FileHandlers"/>.
/// </summary>
public static partial class AppManifestValidator
{
    /// <summary>
    /// Only a feature declares format detectors (<c>manifest.feature.only</c>). Each class is written
    /// <c>Full.Type.Name, Assembly</c>, is declared once and names the MIME types it can answer.
    /// Whether the class implements <c>IFormatDetector</c> is checked by the manifest generator, which
    /// loads the assembly.
    /// </summary>
    private static void ValidateFormatDetectors(AppManifest manifest, List<ManifestValidationError> errors)
    {
        if (manifest.FormatDetectors is not { Count: > 0 } detectors)
        {
            return;
        }

        if (manifest.Kind != AppKind.Feature)
        {
            AddError(errors, "manifest.feature.only", "formatDetectors", "Only a feature declares format detectors (ADR 0251 §1).");
            return;
        }

        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (AppFormatDetectorManifest detector in detectors)
        {
            if (detector is null || !AppProvidedServiceManifest.TryParseName(detector.Detector, out _, out _))
            {
                AddError(errors, "manifest.format-detector.type", "formatDetectors",
                    "A format detector names its class as 'Full.Type.Name, Assembly'.");
                continue;
            }

            string path = $"formatDetectors[{detector.DetectorType}]";
            if (!names.Add(detector.Detector))
            {
                AddError(errors, "manifest.format-detector.duplicate", path, $"'{detector.DetectorType}' is declared more than once.");
            }

            IReadOnlyList<string> mediaTypes = detector.MediaTypes ?? [];
            if (mediaTypes.Count == 0)
            {
                AddError(errors, "manifest.format-detector.media-type", $"{path}.mediaTypes", "A format detector names at least one MIME type.");
            }

            foreach (string mediaType in mediaTypes.Where(static mediaType => !IsMediaType(mediaType)))
            {
                AddError(errors, "manifest.format-detector.media-type", $"{path}.mediaTypes",
                    $"'{mediaType}' is not a MIME type in lowercase, such as application/x-executable.");
            }

            ValidateUniqueValues(mediaTypes, $"{path}.mediaTypes", errors);
        }
    }

    /// <summary>
    /// A window app declares any action. A command declares file handlers only for the programs it
    /// runs (<c>execute</c>, ADR 0251 §1). No other kind declares one.
    /// </summary>
    private static void ValidateFileHandlerKind(AppManifest manifest, List<ManifestValidationError> errors)
    {
        if (manifest.Kind == AppKind.Window || manifest.FileHandlers.Count == 0)
        {
            return;
        }

        bool runsProgramsOnly = manifest.FileHandlers.All(static handler =>
            handler.Actions.Count > 0
            && handler.Actions.All(static action => string.Equals(action, FileHandlerActions.Execute, StringComparison.Ordinal)));
        if (manifest.Kind != AppKind.Terminal || !runsProgramsOnly)
        {
            AddError(errors, "manifest.fileHandlers.forbidden", "fileHandlers",
                "Only window apps can declare file handlers, and commands whose handlers have the single action 'execute' (ADR 0251 §1).");
        }
    }

    /// <summary>No app takes the scripts of the shell (ADR 0289 §1): <c>./deploy.sh</c> is always the shell's.</summary>
    private static void ValidateExecuteAction(FileHandlerManifest handler, List<ManifestValidationError> errors)
    {
        if (!handler.Actions.Contains(FileHandlerActions.Execute, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        IEnumerable<string> scripts = handler.Extensions.Where(FileHandlerActions.IsShellScriptExtension);
        if (FileHandlerActions.IsShellScriptMediaType(handler.MediaType))
        {
            scripts = scripts.Append(handler.MediaType!);
        }

        foreach (string script in scripts)
        {
            AddError(errors, "manifest.fileHandler.execute.script", "fileHandlers.actions",
                $"No app can declare 'execute' for '{script}': the shell always runs its scripts itself (ADR 0289 §1).");
        }
    }

    private static bool IsMediaType(string? value)
    {
        string[] parts = value?.Split('/') ?? [];
        return parts.Length == 2 && parts.All(static part =>
            part.Length > 0
            && (char.IsAsciiLetterLower(part[0]) || char.IsAsciiDigit(part[0]))
            && part.All(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-' or '+' or '_'));
    }
}
