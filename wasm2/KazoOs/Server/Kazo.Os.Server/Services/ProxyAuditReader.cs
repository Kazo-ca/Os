using System.Text.Json;
using Kazo.Os.Server.Contracts.Proxy;
using Kazo.Os.Server.Data;
using Microsoft.EntityFrameworkCore;

namespace Kazo.Os.Server.Services;

/// <summary>
/// Reads the relay's audit entries about the flow identities of one app (<c>GET /api/proxy/audit</c>,
/// ADR 0255 §3, ADR 0292 §10): the server's audit is the source of truth, the Feature reads it back.
/// </summary>
public interface IProxyAuditReader
{
    /// <summary>
    /// The entries of the last <see cref="ProxyAuditReader.RetentionDays"/> days carrying an identity of
    /// <paramref name="appId"/> (or only <paramref name="identity"/>), newest first, at most
    /// <see cref="ProxyAuditReader.MaxEntries"/>.
    /// </summary>
    /// <param name="accountId">The authenticated account.</param>
    /// <param name="appId">The Feature.</param>
    /// <param name="identity">One identity, or <see langword="null"/> for all of the app's.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="ProxyRequestException">The shape is wrong, or the app holds no grant of the relay.</exception>
    Task<ProxyAuditResponse> ReadAsync(Guid accountId, string appId, string? identity, CancellationToken cancellationToken);
}

/// <summary>
/// Default <see cref="IProxyAuditReader"/>. The entries are filtered in the database by account and
/// by the text of their details, then checked one by one on their parsed JSON, so an identity that
/// is a prefix of another never brings the other's entries.
/// </summary>
/// <param name="db">The server database.</param>
/// <param name="grants">Checks the app holds the relay's grant.</param>
/// <param name="time">The clock; the system clock when omitted.</param>
public sealed class ProxyAuditReader(KazoOsServerDbContext db, IProxyGrantAuthority grants, TimeProvider? time = null) : IProxyAuditReader
{
    /// <summary>How many days back the route reads.</summary>
    public const int RetentionDays = 7;

    /// <summary>The most entries one read returns.</summary>
    public const int MaxEntries = 1000;

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <inheritdoc />
    public async Task<ProxyAuditResponse> ReadAsync(Guid accountId, string appId, string? identity, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(appId) || appId.Length > ProxyGrantIssuer.MaxIdLength)
        {
            throw new ProxyRequestException(ProxyErrorCode.CapabilityDenied, "A valid registered application identifier is required.");
        }

        if (identity is not null && !ProxyIdentities.IsValid(identity))
        {
            throw new ProxyRequestException(ProxyErrorCode.MalformedRequest,
                $"A flow identity has 1 to {ProxyIdentities.MaxLength} characters among A-Z, a-z, 0-9, '.', '_', ':' and '-'.");
        }

        _ = await grants.GetGrantAsync(accountId, appId, cancellationToken).ConfigureAwait(false)
            ?? throw new ProxyRequestException(ProxyErrorCode.GrantMissing,
                $"The server does not grant 'network.real.access' to '{appId}'.");

        // The JSON details are written with "appId":"…" and "identity":"…" (camelCase, no spaces).
        string appText = $"\"appId\":{JsonSerializer.Serialize(appId)}";
        string identityText = identity is null ? "\"identity\":\"" : $"\"identity\":\"{identity}\"";
        List<AuditEntryEntity> candidates = await db.AuditEntries.AsNoTracking()
            .Where(entry => entry.AccountId == accountId
                && entry.EventCode.StartsWith("PROXY_")
                && entry.Details != null
                && entry.Details.Contains(appText)
                && entry.Details.Contains(identityText))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // SQLite cannot compare DateTimeOffset in SQL: the date window and the order are applied here.
        DateTimeOffset since = _time.GetUtcNow().AddDays(-RetentionDays);
        List<ProxyAuditEntry> entries = [.. candidates
            .Where(entry => entry.OccurredUtc >= since)
            .Select(entry => (Entry: entry, Identity: IdentityOf(entry.Details!, appId)))
            .Where(item => item.Identity is not null && (identity is null || item.Identity == identity))
            .OrderByDescending(static item => item.Entry.OccurredUtc)
            .Take(MaxEntries)
            .Select(static item => new ProxyAuditEntry(item.Entry.OccurredUtc, item.Entry.EventCode, item.Identity!, item.Entry.Details))];
        return new ProxyAuditResponse(appId, entries);
    }

    /// <summary>The identity of an entry whose details name <paramref name="appId"/>, or <see langword="null"/>.</summary>
    private static string? IdentityOf(string details, string appId)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(details);
            JsonElement root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("appId", out JsonElement app) && app.ValueKind == JsonValueKind.String && app.GetString() == appId
                && root.TryGetProperty("identity", out JsonElement value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString()
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
