using System.Text.Json;
using Kazo.Os.App.Abstractions;
using Kazo.Os.AppSdk.Apps;
using Kazo.Os.Platform.WorkerHost.Protocol;
using Xunit;

namespace Kazo.Os.Platform.WorkerHost.Tests;

/// <summary>ADR 0293: an app in a worker sees each file type's icon and priority, like an app on the main thread.</summary>
public sealed class WireCodecAppFileHandlerTests
{
    [Fact]
    public void A_file_handler_keeps_its_icon_url_and_priority_across_the_worker_boundary()
    {
        KazoAppInfo app = new(
            "org.contoso.writer", "Writer", "Test", AppKind.Window, "office", null, "1.0.0", "org.contoso", false, false,
            [
                new KazoAppFileHandler("application/x-writer", [".wtr"], ["open"]) { IconUrl = "_content/Contoso.Writer/icons/wtr.svg", Priority = 2 },
                new KazoAppFileHandler("text/plain", [".txt"], ["open"]),
            ]);

        KazoAppInfo copy = Assert.Single(RoundTrip([app]));

        Assert.Equal("_content/Contoso.Writer/icons/wtr.svg", copy.FileHandlers[0].IconUrl);
        Assert.Equal(2, copy.FileHandlers[0].Priority);
        Assert.Null(copy.FileHandlers[1].IconUrl);
        Assert.Equal(0, copy.FileHandlers[1].Priority);
    }

    private static IReadOnlyList<KazoAppInfo> RoundTrip(IReadOnlyList<KazoAppInfo> apps)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            WireCodec.WriteApps(writer, apps);
            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());
        return WireCodec.ReadApps(document.RootElement);
    }
}
