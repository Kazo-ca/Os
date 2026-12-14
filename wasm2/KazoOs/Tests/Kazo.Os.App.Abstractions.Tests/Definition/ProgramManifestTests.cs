using System.Text.Json;

namespace Kazo.Os.App.Abstractions.Tests.Definition;

/// <summary>ADR 0251 §1 and ADR 0289 §1: format detectors, and the <c>execute</c> action of file handlers.</summary>
public sealed class ProgramManifestTests
{
    [Fact]
    public void A_feature_writes_its_detectors_and_the_handlers_of_its_entry_points()
    {
        FeatureManifests manifests = AppDefinitionMapper.ToFeatureManifests(new ProgramsFeature(), "1.0.0");

        AppFormatDetectorManifest detector = Assert.Single(manifests.Feature.FormatDetectors!);
        Assert.Equal(typeof(Detector).FullName, detector.DetectorType);
        Assert.Equal(typeof(Detector).Assembly.GetName().Name, detector.DetectorAssembly);
        Assert.Equal(["application/x-executable", "application/x-dosexec"], detector.MediaTypes);
        FileHandlerManifest handler = Assert.Single(Assert.Single(manifests.Children).FileHandlers);
        Assert.Equal(("application/x-executable", FileHandlerActions.Execute), (handler.MediaType, Assert.Single(handler.Actions)));
        Assert.Empty(AppManifestValidator.Validate(manifests.Feature).Errors);
        Assert.Empty(AppManifestValidator.Validate(manifests.Children[0]).Errors);
    }

    [Fact]
    public void The_detectors_survive_the_canonical_json_with_sorted_types()
    {
        AppManifest feature = AppDefinitionMapper.ToFeatureManifests(new ProgramsFeature(), "1.0.0").Feature;

        string json = AppManifestJsonSerializer.SerializeCanonical(feature);
        AppManifest read = AppManifestJsonSerializer.DeserializeStrict(json);

        Assert.Equal(["application/x-dosexec", "application/x-executable"], Assert.Single(read.FormatDetectors!).MediaTypes);
        Assert.Equal(json, AppManifestJsonSerializer.SerializeCanonical(AppManifestJsonSerializer.NormalizeOptionalCollections(read)));
        Assert.DoesNotContain("formatDetectors", AppManifestJsonSerializer.SerializeCanonical(feature with { FormatDetectors = [] }));
        Assert.Throws<JsonException>(() => AppManifestJsonSerializer.DeserializeStrict(
            json.Replace("\"mediaTypes\"", "\"magic\"", StringComparison.Ordinal)));
    }

    [Fact]
    public void Only_a_feature_declares_detectors()
    {
        AppManifest command = Command() with { FormatDetectors = [new AppFormatDetectorManifest("A.B, C", ["application/x-executable"])] };

        Assert.Contains(AppManifestValidator.Validate(command).Errors, static error =>
            error is { Code: "manifest.feature.only", Path: "formatDetectors" });
    }

    [Theory]
    [InlineData("NoAssembly", "application/x-executable", "manifest.format-detector.type")]
    [InlineData("A.B, C", "Application/X-Executable", "manifest.format-detector.media-type")]
    [InlineData("A.B, C", "executable", "manifest.format-detector.media-type")]
    [InlineData("A.B, C", null, "manifest.format-detector.media-type")]
    public void A_detector_names_its_class_and_its_types(string detector, string? mediaType, string code)
    {
        AppManifest feature = AppDefinitionMapper.ToFeatureManifests(new ProgramsFeature(), "1.0.0").Feature with
        {
            FormatDetectors = [new AppFormatDetectorManifest(detector, mediaType is null ? [] : [mediaType])]
        };

        Assert.Contains(AppManifestValidator.Validate(feature).Errors, error => error.Code == code);
    }

    [Fact]
    public void A_detector_is_declared_once()
    {
        AppFormatDetectorManifest detector = new("A.B, C", ["application/x-executable"]);
        AppManifest feature = AppDefinitionMapper.ToFeatureManifests(new ProgramsFeature(), "1.0.0").Feature with
        {
            FormatDetectors = [detector, detector]
        };

        Assert.Contains(AppManifestValidator.Validate(feature).Errors, static error => error.Code == "manifest.format-detector.duplicate");
    }

    [Theory]
    [InlineData(true, "execute")]
    [InlineData(false, "open")]
    [InlineData(false, "open", "execute")]
    [InlineData(false)]
    public void A_command_declares_handlers_only_for_the_programs_it_runs(bool valid, params string[] actions)
    {
        AppManifest command = Command() with { FileHandlers = [new FileHandlerManifest("application/x-executable", [], actions, 0)] };

        Assert.Equal(!valid, AppManifestValidator.Validate(command).Errors.Any(static error => error.Code == "manifest.fileHandlers.forbidden"));
    }

    [Theory]
    [InlineData(null, ".sh")]
    [InlineData(null, ".BASH")]
    [InlineData(null, ".hsh")]
    [InlineData("application/x-shellscript", ".run")]
    [InlineData("text/x-sh", ".run")]
    public void No_app_takes_the_scripts_of_the_shell(string? mediaType, string extension)
    {
        AppManifest command = Command() with { FileHandlers = [new FileHandlerManifest(mediaType, [extension], ["execute"], 0)] };

        Assert.Contains(AppManifestValidator.Validate(command).Errors, static error => error.Code == "manifest.fileHandler.execute.script");
    }

    private static AppManifest Command() => AppDefinitionMapper.ToFeatureManifests(new ProgramsFeature(), "1.0.0").Children[0];

    private sealed class Detector;

    private sealed class Program;

    private sealed class ProgramsFeature : FeatureDefinition
    {
        public override string Id => "ca.example.programs";

        public override string Name => "Programs";

        public override string PublisherId => "ca.example";

        public override IReadOnlyList<FormatDetector> FormatDetectors =>
            [new(typeof(Detector), ["application/x-executable", "application/x-dosexec"])];

        public override IReadOnlyList<FeatureEntryPoint> EntryPoints =>
        [
            new("cli", "run-program", AppKind.Terminal, typeof(Program))
            {
                Terminal = new TerminalCommand("run-program", "run-program FILE"),
                FileHandlers = [new FileHandler("application/x-executable", [], [FileHandlerActions.Execute])],
            }
        ];
    }
}
