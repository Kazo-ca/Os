using Kazo.Os.Platform.Core.Apps;

namespace Kazo.Os.Platform.Core.Tests.Apps;

/// <summary>ADR 0289 §2 (317 B): the installation dates of <c>/etc/kazoos/features.config</c>.</summary>
public sealed class FeatureInstallDatesTests
{
    private const string Feature = "ca.example.feature";

    [Fact]
    public void A_date_is_written_in_utc_and_read_back()
    {
        string content = FeaturesConfigDocument.MarkInstalled(null, Feature, new DateTimeOffset(2026, 11, 30, 9, 5, 0, TimeSpan.FromHours(-5)));

        FeatureInstallDates read = FeaturesConfigDocument.ReadInstallDates(content);

        Assert.StartsWith(FeaturesConfigDocument.DefaultContent, content, StringComparison.Ordinal);
        Assert.Contains($"{Feature}=2026-11-30T14:05:00Z", content);
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 14, 5, 0, TimeSpan.Zero), read.Dates[Feature]);
        Assert.Empty(read.Warnings);
    }

    [Fact]
    public void Forgetting_a_feature_removes_its_state_and_its_date_only()
    {
        string content = $"# mine\n[disabled]\n{Feature}=true\norg.other=true\n[installed]\n{Feature}=2026-11-30T14:05:00Z\norg.other=2026-11-30T14:05:00Z\n";

        string forgotten = FeaturesConfigDocument.Forget(content, Feature);

        Assert.Equal("# mine\n[disabled]\norg.other=true\n[installed]\norg.other=2026-11-30T14:05:00Z\n", forgotten);
    }

    [Fact]
    public void An_unreadable_date_is_reported_and_counts_as_no_date()
    {
        FeatureInstallDates read = FeaturesConfigDocument.ReadInstallDates(
            $"[installed]\n{Feature}=2026-11-30T14:05:00Z\n{Feature}=soon\n[disabled]\norg.other=true\n");

        Assert.Empty(read.Dates);
        Assert.Contains("'soon' is not a date", Assert.Single(read.Warnings));
        Assert.Empty(FeaturesConfigDocument.ReadInstallDates(null).Dates);
    }
}
