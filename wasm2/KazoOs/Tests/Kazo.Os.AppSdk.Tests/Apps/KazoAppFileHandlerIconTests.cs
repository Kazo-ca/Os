using Kazo.Os.App.Abstractions;
using Kazo.Os.AppSdk.Apps;

namespace Kazo.Os.AppSdk.Tests.Apps;

/// <summary>ADR 0293 §1: the public description of an app carries each file type's icon URL and priority.</summary>
public sealed class KazoAppFileHandlerIconTests
{
    [Fact]
    public void A_handler_icon_becomes_a_static_asset_url_and_the_priority_is_kept()
    {
        AppManifest manifest = new()
        {
            Id = "org.contoso.writer",
            Name = "Writer",
            Version = "1.0.0",
            PublisherId = "org.contoso",
            Description = "File type icon test application.",
            Kind = AppKind.Window,
            EntryPoint = new AppEntryPointManifest("Contoso.Writer", "Contoso.Writer.WriterWindow"),
            SdkCompatibility = new AppSdkCompatibilityManifest(KazoOsSdk.Version),
            Presentation = new PresentationManifest("office", AppLaunchVisibility.Visible, []),
            Resources = AppResourceProfileManifest.None,
            FileHandlers =
            [
                new FileHandlerManifest("application/x-writer", [".wtr"], ["open", "edit"], Priority: 3) { Icon = "icons/wtr.svg" },
                new FileHandlerManifest("text/plain", [".txt"], ["open"]),
            ]
        };

        KazoAppInfo app = KazoAppInfo.FromManifest(manifest, isSystemApp: false);

        KazoAppFileHandler own = Assert.Single(app.FileHandlers, handler => handler.Extensions.Contains(".wtr"));
        Assert.Equal("_content/Contoso.Writer/icons/wtr.svg", own.IconUrl);
        Assert.Equal(3, own.Priority);
        KazoAppFileHandler other = Assert.Single(app.FileHandlers, handler => handler.Extensions.Contains(".txt"));
        Assert.Null(other.IconUrl);
        Assert.Equal(0, other.Priority);
    }
}
