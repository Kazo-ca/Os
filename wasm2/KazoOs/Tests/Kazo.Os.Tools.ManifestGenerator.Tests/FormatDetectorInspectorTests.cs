using System.Reflection;
using Kazo.Os.App.Abstractions;
using Kazo.Os.AppSdk.Programs;

namespace Kazo.Os.Tools.ManifestGenerator.Tests;

/// <summary>The build checks of ADR 0251 §1: a format detector the OS can create (<c>KOSAPP0037</c>).</summary>
public sealed class FormatDetectorInspectorTests
{
    private static readonly Assembly Fixtures = typeof(ValidCommandApp).Assembly;

    private static InspectionResult Inspect(Type type) => AppDefinitionInspector.Inspect(Fixtures, [type], "1.0.0");

    [Fact]
    public void A_valid_detector_is_written_in_the_feature_manifest()
    {
        InspectionResult result = Inspect(typeof(DetectingFeature));

        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(static diagnostic => diagnostic.Message)));
        AppFormatDetectorManifest detector = Assert.Single(Assert.Single(result.Manifests).Manifest.FormatDetectors!);
        Assert.Equal(typeof(FixtureDetector).FullName, detector.DetectorType);
    }

    [Theory]
    [InlineData(typeof(FeatureWithNonDetector), "does not implement IFormatDetector")]
    [InlineData(typeof(FeatureWithAbstractDetector), "concrete class")]
    [InlineData(typeof(FeatureWithUncreatableDetector), "parameterless constructor")]
    [InlineData(typeof(FeatureWithForeignDetector), "not in the feature's assembly")]
    public void KOSAPP0037_a_detector_the_os_cannot_create(Type feature, string reason)
    {
        InspectionResult result = Inspect(feature);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, diagnostic =>
            diagnostic.Code == GeneratorCodes.FormatDetector && diagnostic.Message.Contains(reason, StringComparison.Ordinal));
    }
}

/// <summary>A detector the OS can create.</summary>
public class FixtureDetector : IFormatDetector
{
    /// <inheritdoc />
    public ValueTask<FormatDetection?> DetectAsync(ReadOnlyMemory<byte> header, string? extension, CancellationToken cancellationToken) =>
        ValueTask.FromResult<FormatDetection?>(null);
}

/// <summary>A detector that cannot be created: it is abstract.</summary>
public abstract class AbstractFixtureDetector : FixtureDetector;

/// <summary>A detector that cannot be created: its constructor needs an argument.</summary>
public sealed class UncreatableFixtureDetector(string name) : FixtureDetector
{
    /// <summary>Gets the argument.</summary>
    public string Name { get; } = name;
}

/// <summary>A feature with a valid detector.</summary>
public class DetectingFeature : ValidFeature
{
    /// <summary>Gets the class of the detector.</summary>
    protected virtual Type DetectorType => typeof(FixtureDetector);

    /// <inheritdoc />
    public override string Id => "org.kazoos.tests.detecting";

    /// <inheritdoc />
    public override IReadOnlyList<FormatDetector> FormatDetectors => [new(DetectorType, ["application/x-fixture"])];
}

/// <summary>The class is not a detector.</summary>
public sealed class FeatureWithNonDetector : DetectingFeature
{
    /// <inheritdoc />
    protected override Type DetectorType => typeof(NotAWindow);
}

/// <summary>The class is abstract.</summary>
public sealed class FeatureWithAbstractDetector : DetectingFeature
{
    /// <inheritdoc />
    protected override Type DetectorType => typeof(AbstractFixtureDetector);
}

/// <summary>The class has no parameterless constructor.</summary>
public sealed class FeatureWithUncreatableDetector : DetectingFeature
{
    /// <inheritdoc />
    protected override Type DetectorType => typeof(UncreatableFixtureDetector);
}

/// <summary>The class is in another assembly.</summary>
public sealed class FeatureWithForeignDetector : DetectingFeature
{
    /// <inheritdoc />
    protected override Type DetectorType => typeof(System.Text.StringBuilder);
}
