using System.Text.Json.Serialization;

namespace Kazo.Os.App.Abstractions;

/// <summary>
/// One format detector a feature provides (ADR 0251 §1, ADR 0289 §1), as <c>manifest.json</c> writes it
/// in <c>formatDetectors</c>. When a program is run by its path, the OS gives the class the first bytes
/// of the file and its extension, outside any app context, and the class answers the file's MIME type.
/// </summary>
/// <param name="Detector">
/// The class of the feature that implements <c>Kazo.Os.AppSdk.Programs.IFormatDetector</c>, written
/// <c>Full.Type.Name, Assembly</c> like a provided service (ADR 0262).
/// </param>
/// <param name="MediaTypes">The MIME types it can answer (<c>application/x-executable</c>).</param>
public sealed record AppFormatDetectorManifest(string Detector, IReadOnlyList<string> MediaTypes)
{
    /// <summary>Gets the full name of the detector's class, e.g. <c>OsX86.ProgramDetector</c>.</summary>
    [JsonIgnore]
    public string DetectorType => AppProvidedServiceManifest.TryParseName(Detector, out string typeName, out _) ? typeName : Detector;

    /// <summary>Gets the simple assembly name of the detector's class, e.g. <c>OsX86</c>.</summary>
    [JsonIgnore]
    public string DetectorAssembly => AppProvidedServiceManifest.TryParseName(Detector, out _, out string assemblyName) ? assemblyName : string.Empty;
}
