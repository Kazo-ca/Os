namespace Kazo.Os.App.Abstractions;

/// <summary>
/// A format detector a feature declares in <see cref="FeatureDefinition.FormatDetectors"/> (ADR 0251
/// §1): the class that recognizes program files from their first bytes and their extension. The
/// manifest generator writes it to <c>formatDetectors</c> as an <see cref="AppFormatDetectorManifest"/>.
/// </summary>
/// <param name="Type">
/// The class, in the feature's assembly, that implements <c>Kazo.Os.AppSdk.Programs.IFormatDetector</c>
/// and has a public parameterless constructor.
/// </param>
/// <param name="MediaTypes">The MIME types it can answer; the OS ignores any other answer.</param>
public sealed record FormatDetector(Type Type, IReadOnlyList<string> MediaTypes);
