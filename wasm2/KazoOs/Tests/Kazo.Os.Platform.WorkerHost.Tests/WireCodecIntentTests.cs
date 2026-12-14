using System.Text.Json;
using Kazo.Os.App.Abstractions;
using Kazo.Os.Platform.WorkerHost.Protocol;
using Kazo.Os.Simulation.Abstractions.Gateways;
using Xunit;

namespace Kazo.Os.Platform.WorkerHost.Tests;

/// <summary>
/// ADR 0096: the intents' results and an intent delivered to a running process cross the worker
/// boundary (ADR 0070) unchanged.
/// </summary>
public sealed class WireCodecIntentTests
{
    [Fact]
    public void Intent_result_keeps_its_outcome_candidates_and_code()
    {
        AppIntentResult result = new(AppIntentOutcome.ChooserRequired, ["org.a", "org.b"], "intent.custom.chooser-required");

        AppIntentResult copy = RoundTrip(writer => WireCodec.WriteIntentResult(writer, result), WireCodec.ReadIntentResult);

        Assert.Equal(result.Outcome, copy.Outcome);
        Assert.Equal(result.CandidateAppIds, copy.CandidateAppIds);
        Assert.Equal(result.ErrorCode, copy.ErrorCode);
    }

    [Fact]
    public void Open_file_result_keeps_the_fall_back_to_open_flag()
    {
        AppIntentOpenFileResult result = new(AppIntentOpenFileOutcome.Opened, FellBackToOpen: true);

        AppIntentOpenFileResult copy = RoundTrip(writer => WireCodec.WriteOpenFileResult(writer, result), WireCodec.ReadOpenFileResult);

        Assert.True(copy.FellBackToOpen);
        Assert.Null(copy.CandidateAppIds);
    }

    [Fact]
    public void Open_file_result_keeps_the_proposed_store_apps()
    {
        AppIntentOpenFileResult result = new(AppIntentOpenFileOutcome.NoHandler, ErrorCode: "intent.open-file.no-handler")
        {
            SuggestedCatalogApps = [new AppIntentSuggestedCatalogApp("ca.kazo.word", "Kazo Word", "official")],
        };

        AppIntentOpenFileResult copy = RoundTrip(writer => WireCodec.WriteOpenFileResult(writer, result), WireCodec.ReadOpenFileResult);

        Assert.Equal(result.SuggestedCatalogApps, copy.SuggestedCatalogApps);
        Assert.Null(Assert.Single(copy.SuggestedCatalogApps).IconUri);
        Assert.Empty(RoundTrip(writer => WireCodec.WriteOpenFileResult(writer, new AppIntentOpenFileResult(AppIntentOpenFileOutcome.Opened)), WireCodec.ReadOpenFileResult).SuggestedCatalogApps);
    }

    [Fact]
    public void Open_file_result_keeps_the_icon_and_short_descriptions_of_the_store_apps()
    {
        AppIntentSuggestedCatalogApp word = new("ca.kazo.word", "Kazo Word", "official")
        {
            IconUri = "https://example.test/packages/ca.kazo.word/0.1.0/icon.png",
            ShortDescriptions = new Dictionary<string, string> { ["en"] = "A word processor", ["fr"] = "Un traitement de texte" },
        };
        AppIntentOpenFileResult result = new(AppIntentOpenFileOutcome.NoHandler) { SuggestedCatalogApps = [word] };

        AppIntentOpenFileResult copy = RoundTrip(writer => WireCodec.WriteOpenFileResult(writer, result), WireCodec.ReadOpenFileResult);

        AppIntentSuggestedCatalogApp read = Assert.Single(copy.SuggestedCatalogApps);
        Assert.Equal(word, read);
        Assert.Equal("Un traitement de texte", read.ShortDescriptions["fr"]);
    }

    [Fact]
    public void Intent_delivery_keeps_id_payload_sender_and_arguments()
    {
        AppIntentDelivery delivery = new("org.test.intent.share.v1", "{\"text\":\"hi\"}", "org.kazoos.shell")
        {
            Arguments = ["/home/alice", "--select=/home/alice/notes.txt"]
        };

        AppIntentDelivery copy = RoundTrip(
            writer => WireCodec.WriteIntentDelivery(writer, "it", delivery),
            root => WireCodec.ReadIntentDelivery(root.GetProperty("it")));

        Assert.Equal(delivery.IntentId, copy.IntentId);
        Assert.Equal(delivery.PayloadJson, copy.PayloadJson);
        Assert.Equal(delivery.SenderAppId, copy.SenderAppId);
        Assert.Equal(delivery.Arguments, copy.Arguments);
    }

    [Fact]
    public void Intent_delivery_keeps_the_sender_marked_by_the_os()
    {
        // ADR 0253 §1: a process in a worker reads the same sender as one on the main thread.
        KazoIntentSender sender = new("org.kazoos.file-explorer", "4d2c", KazoIntentSenderKind.Desktop);
        AppIntentDelivery delivery = new(AppIntentIds.OpenUri, SenderAppId: "org.kazoos.file-explorer") { Sender = sender };

        AppIntentDelivery copy = RoundTrip(
            writer => WireCodec.WriteIntentDelivery(writer, "it", delivery),
            root => WireCodec.ReadIntentDelivery(root.GetProperty("it")));
        KazoIntentSender alone = RoundTrip(
            writer => WireCodec.WriteIntentSender(writer, "sd", sender),
            root => WireCodec.ReadIntentSender(root.GetProperty("sd")));

        Assert.Equal(sender, copy.Sender);
        Assert.Equal("org.kazoos.file-explorer", copy.SenderAppId);
        Assert.Equal(sender, alone);
    }

    [Fact]
    public void A_sender_kind_this_os_does_not_know_reads_as_the_system()
    {
        KazoIntentSender read = RoundTrip(
            writer =>
            {
                writer.WriteStartObject("sd");
                writer.WriteString("a", "org.example.forged");
                writer.WriteString("u", "4d2c");
                writer.WriteNumber("k", 99);
                writer.WriteEndObject();
            },
            root => WireCodec.ReadIntentSender(root.GetProperty("sd")));

        Assert.Equal(KazoIntentSenderKind.System, read.Kind);
    }

    [Fact]
    public void Default_handlers_keep_target_action_app_and_layer()
    {
        // ADR 0121: cat.defaults carries both layers to xdg-mime in a worker.
        Kazo.Os.AppSdk.Apps.KazoFileAssociation[] rows =
        [
            new(".md", "open", "org.kazoos.code-editor", Kazo.Os.AppSdk.Apps.KazoFileAssociationLayer.User),
            new("x-scheme-handler/https", "open", "org.kazoos.browser", Kazo.Os.AppSdk.Apps.KazoFileAssociationLayer.System)
        ];

        IReadOnlyList<Kazo.Os.AppSdk.Apps.KazoFileAssociation> copy = RoundTrip(
            writer => WireCodec.WriteAssociations(writer, rows), WireCodec.ReadAssociations);

        Assert.Equal(rows, copy);
    }

    private static T RoundTrip<T>(Action<Utf8JsonWriter> write, Func<JsonElement, T> read)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());
        return read(document.RootElement);
    }
}
