using Kazo.Os.App.Abstractions;

namespace Kazo.Os.App.Abstractions.Tests;

/// <summary>ADR 0293 §1: a file handler may name the icon of its file type, an image the manifest declares.</summary>
public sealed class FileHandlerIconTests
{
    private static readonly string Hash = new('a', 64);

    private static AppManifest Manifest(string? icon, AssetKind kind = AssetKind.Image, string assetPath = "icons/docx.svg") =>
        AppManifestValidatorTests.CreateValidManifest() with
        {
            Assets = [new AssetManifest(assetPath, kind, Hash, "file-icon")],
            FileHandlers = [new FileHandlerManifest("application/x-doc", [".doc"], ["open"]) { Icon = icon }]
        };

    [Fact]
    public void A_declared_image_is_a_valid_file_type_icon()
    {
        ManifestValidationResult result = AppManifestValidator.Validate(Manifest("icons/docx.svg"));

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(error => error.Code)));
    }

    [Fact]
    public void An_icon_missing_from_the_assets_is_refused()
    {
        ManifestValidationResult result = AppManifestValidator.Validate(Manifest("icons/other.svg"));

        Assert.Contains(result.Errors, error => error.Code == "manifest.fileHandler.icon.undeclared");
    }

    [Fact]
    public void An_icon_declared_as_another_kind_of_asset_is_refused()
    {
        ManifestValidationResult result = AppManifestValidator.Validate(Manifest("icons/docx.svg", AssetKind.Css));

        Assert.Contains(result.Errors, error => error.Code == "manifest.fileHandler.icon.not-image");
    }

    [Fact]
    public void An_icon_outside_the_package_is_refused()
    {
        ManifestValidationResult result = AppManifestValidator.Validate(Manifest("../docx.svg", assetPath: "../docx.svg"));

        Assert.False(result.IsValid);
    }

    [Fact]
    public void The_icon_round_trips_and_is_omitted_when_undeclared()
    {
        string withIcon = AppManifestJsonSerializer.SerializeCanonical(Manifest("icons/docx.svg"));
        string without = AppManifestJsonSerializer.SerializeCanonical(Manifest(icon: null));

        Assert.Contains("\"icon\":\"icons/docx.svg\"", withIcon, StringComparison.Ordinal);
        Assert.Equal("icons/docx.svg", Assert.Single(AppManifestJsonSerializer.DeserializeStrict(withIcon).FileHandlers).Icon);
        Assert.DoesNotContain("\"icon\"", without, StringComparison.Ordinal);
        Assert.Null(Assert.Single(AppManifestJsonSerializer.DeserializeStrict(without).FileHandlers).Icon);
    }
}
