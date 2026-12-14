using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kazo.Os.Server.Contracts.Proxy;
using Kazo.Os.Server.Data;
using Microsoft.EntityFrameworkCore;

namespace Kazo.Os.Server.Services;

/// <summary>
/// The decision a Feature recorded for one of its flow identities (ADR 0255 §2, ADR 0292), as the
/// relay applies it. Its limits are already capped by the device's policy.
/// </summary>
/// <param name="AppId">The Feature the identity belongs to.</param>
/// <param name="UserId">The OS user the Feature decided for (kept, not part of the key: a stream has no user).</param>
/// <param name="Identity">The flow identity.</param>
/// <param name="Decision">Allow or deny.</param>
/// <param name="Scope">The <c>host:port</c> targets covered, canonical (lower-case host); empty for every target.</param>
/// <param name="Until">How long the decision lasts.</param>
/// <param name="ExpiresUtc">When it ends; <see langword="null"/> for <see cref="ProxyIdentityDuration.Always"/>.</param>
/// <param name="Limits">The identity's limits, capped by the device's policy.</param>
/// <param name="Revoked">Whether the Feature withdrew the decision.</param>
public sealed record ProxyIdentityRecord(
    string AppId,
    string UserId,
    string Identity,
    ProxyIdentityDecision Decision,
    IReadOnlyList<string> Scope,
    ProxyIdentityDuration Until,
    DateTimeOffset? ExpiresUtc,
    ProxyIdentityLimits Limits,
    bool Revoked)
{
    /// <summary>Whether the decision has ended at <paramref name="now"/>.</summary>
    /// <param name="now">The current time.</param>
    public bool IsExpired(DateTimeOffset now) => ExpiresUtc is { } expires && expires <= now;

    /// <summary>
    /// Whether the scope covers <paramref name="host"/> and <paramref name="port"/> (ADR 0292 §8):
    /// an empty scope covers everything, otherwise the host is compared exactly, case ignored.
    /// </summary>
    /// <param name="host">The host of the stream request, as the Feature sent it.</param>
    /// <param name="port">The target port.</param>
    public bool Covers(string host, int port) =>
        Scope.Count == 0 || Scope.Contains(ProxyIdentityStore.ScopeEntry(host, port), StringComparer.Ordinal);
}

/// <summary>
/// Reads and writes the decisions of flow identities (ADR 0255 §2). They live in the
/// <c>SyncRecords</c> table under <see cref="ProxyIdentityStore.Domain"/>, a domain the OS can
/// neither pull nor push (ADR 0292 §3): they are never read as an app's capability grant.
/// </summary>
public interface IProxyIdentityStore
{
    /// <summary>
    /// The latest decision for <paramref name="identity"/> of <paramref name="appId"/> in the account,
    /// or <see langword="null"/> when there is none or it was revoked.
    /// </summary>
    /// <param name="accountId">The account.</param>
    /// <param name="appId">The Feature.</param>
    /// <param name="identity">The flow identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<ProxyIdentityRecord?> GetAsync(Guid accountId, string appId, string identity, CancellationToken cancellationToken);

    /// <summary>
    /// Records or revokes the decision of <paramref name="request"/> (its <see cref="ProxyGrantIssueRequest.Identity"/>
    /// is set). The caller has checked the device and that the relay accepts the OS's grants.
    /// </summary>
    /// <param name="accountId">The account.</param>
    /// <param name="deviceId">The device, written as the record's origin.</param>
    /// <param name="request">The decision.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <exception cref="ProxyRequestException">The shape is wrong, or the app holds no grant of the relay.</exception>
    Task<ProxyGrantIssued> DecideAsync(Guid accountId, Guid deviceId, ProxyGrantIssueRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Default <see cref="IProxyIdentityStore"/>: one record per account, app and identity, each
/// decision or revocation a new revision; a request equal to the latest revision writes nothing.
/// </summary>
/// <param name="policy">The relay policy, which caps the identity's limits.</param>
/// <param name="db">The server database.</param>
/// <param name="grants">Checks the Feature holds the relay's grant (ADR 0292 §1).</param>
/// <param name="audit">Records <c>PROXY_IDENTITY_GRANT</c> and <c>PROXY_IDENTITY_REVOKE</c>.</param>
/// <param name="time">The clock; the system clock when omitted.</param>
public sealed class ProxyIdentityStore(
    ProxyRelayPolicy policy,
    KazoOsServerDbContext db,
    IProxyGrantAuthority grants,
    IAuditService audit,
    TimeProvider? time = null) : IProxyIdentityStore
{
    /// <summary>The server-only sync domain of identity decisions (ADR 0292 §3).</summary>
    public const string Domain = "proxy-identities";

    /// <summary>The most entries of a decision's scope (ADR 0292 §8).</summary>
    public const int MaxScopeEntries = 64;

    /// <summary>The most ports an identity's limits may name.</summary>
    public const int MaxAllowedPorts = 64;

    /// <summary>The longest a <c>Session</c> or <c>ProgramEnd</c> decision lasts (ADR 0292 §4).</summary>
    public static readonly TimeSpan MaxTemporaryDuration = TimeSpan.FromHours(24);

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>
    /// The stable record id of an identity's decision: the first 16 bytes of a SHA-256 of the
    /// account, the app and the identity. The user is not part of it (ADR 0292 §3).
    /// </summary>
    /// <param name="accountId">The account.</param>
    /// <param name="appId">The Feature.</param>
    /// <param name="identity">The flow identity.</param>
    public static Guid RecordIdOf(Guid accountId, string appId, string identity)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"kazoos.proxy.identity\n{accountId:N}\n{appId}\n{identity}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    /// <summary>The canonical scope entry of a target: the host in lower case, a colon, the port.</summary>
    /// <param name="host">The host.</param>
    /// <param name="port">The port.</param>
    public static string ScopeEntry(string host, int port)
    {
        ArgumentNullException.ThrowIfNull(host);
        return $"{host.Trim().ToLowerInvariant()}:{port.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
    }

    /// <inheritdoc />
    public async Task<ProxyIdentityRecord?> GetAsync(Guid accountId, string appId, string identity, CancellationToken cancellationToken)
    {
        Guid recordId = RecordIdOf(accountId, appId, identity);
        SyncRecordEntity? latest = await LatestAsync(accountId, recordId, cancellationToken).ConfigureAwait(false);
        ProxyIdentityRecord? record = Read(latest?.PayloadJson);
        return record is null || record.Revoked || record.AppId != appId || record.Identity != identity ? null : record;
    }

    /// <inheritdoc />
    public async Task<ProxyGrantIssued> DecideAsync(Guid accountId, Guid deviceId, ProxyGrantIssueRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string? identity = request.Identity;
        if (!ProxyIdentities.IsValid(identity))
        {
            throw new ProxyRequestException(ProxyErrorCode.MalformedRequest,
                $"A flow identity has 1 to {ProxyIdentities.MaxLength} characters among A-Z, a-z, 0-9, '.', '_', ':' and '-'.");
        }

        if (string.IsNullOrWhiteSpace(request.UserId) || request.UserId.Length > ProxyGrantIssuer.MaxIdLength)
        {
            throw new ProxyRequestException(ProxyErrorCode.MalformedRequest, "A valid user identifier is required.");
        }

        // ADR 0292 §1: only an app the relay serves may decide for its identities.
        _ = await grants.GetGrantAsync(accountId, request.AppId, cancellationToken).ConfigureAwait(false)
            ?? throw new ProxyRequestException(ProxyErrorCode.GrantMissing,
                $"The server does not grant 'network.real.access' to '{request.AppId}'.");

        ProxyIdentityRecord record = Build(request, identity!);
        Guid recordId = RecordIdOf(accountId, request.AppId, identity!);
        string payload = JsonSerializer.Serialize(record, ProxyIdentityJsonContext.Default.ProxyIdentityRecord);
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();

        SyncRecordEntity? latest = await LatestAsync(accountId, recordId, cancellationToken).ConfigureAwait(false);
        if (latest is not null && latest.ContentHash == hash)
        {
            return Issued(record, recordId, latest.Revision, changed: false);
        }

        if (record.Revoked && (latest is null || Read(latest.PayloadJson) is null or { Revoked: true }))
        {
            // Nothing to withdraw.
            return Issued(record, recordId, latest?.Revision ?? 0, changed: false);
        }

        long revision = (latest?.Revision ?? 0) + 1;
        long sequence = (await db.SyncRecords.MaxAsync(entity => (long?)entity.ServerSequence, cancellationToken).ConfigureAwait(false) ?? 0) + 1;
        DateTimeOffset now = _time.GetUtcNow();
        db.SyncRecords.Add(new SyncRecordEntity
        {
            RecordId = recordId,
            Domain = Domain,
            SchemaVersion = 1,
            OwnerAccountId = accountId,
            OriginDeviceId = deviceId,
            Revision = revision,
            ModifiedUtc = now,
            ServerReceivedUtc = now,
            ServerSequence = sequence,
            ContentHash = hash,
            IsTombstone = false,
            PayloadJson = payload
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        await audit.RecordAsync(accountId, deviceId, record.Revoked ? "PROXY_IDENTITY_REVOKE" : "PROXY_IDENTITY_GRANT",
            JsonSerializer.Serialize(new IdentityGrantAuditDetails(
                record.AppId, record.Identity, record.UserId, record.Decision, record.Until, record.ExpiresUtc,
                record.Scope, record.Limits, revision), ProxyIdentityJsonContext.Default.IdentityGrantAuditDetails),
            cancellationToken).ConfigureAwait(false);

        return Issued(record, recordId, revision, changed: true);
    }

    /// <summary>Checks the decision's shape and returns it with its scope canonical and its limits capped.</summary>
    private ProxyIdentityRecord Build(ProxyGrantIssueRequest request, string identity)
    {
        if (!Enum.IsDefined(request.Decision) || !Enum.IsDefined(request.Until))
        {
            throw new ProxyRequestException(ProxyErrorCode.MalformedRequest, "Unknown decision or duration.");
        }

        if (request.Revoked)
        {
            // A revocation keeps only what identifies it: nothing it carries can open a stream.
            return new ProxyIdentityRecord(request.AppId, request.UserId, identity, ProxyIdentityDecision.Deny, [],
                ProxyIdentityDuration.Always, null, policy.CapIdentityLimits(null), Revoked: true);
        }

        IReadOnlyList<string> scope = ValidateScope(request.Scope);
        DateTimeOffset? expires = null;
        if (request.Until != ProxyIdentityDuration.Always)
        {
            // ADR 0292 §4: a temporary decision needs its deadline, at most 24 hours ahead.
            DateTimeOffset now = _time.GetUtcNow();
            if (request.ExpiresUtc is not { } requested || requested <= now)
            {
                throw new ProxyRequestException(ProxyErrorCode.MalformedRequest,
                    $"A '{request.Until}' decision needs a deadline (ExpiresUtc) in the future.");
            }

            DateTimeOffset cap = now + MaxTemporaryDuration;
            expires = (requested > cap ? cap : requested).ToUniversalTime();
        }

        if (request.Limits?.AllowedPorts is { Count: > MaxAllowedPorts })
        {
            throw new ProxyRequestException(ProxyErrorCode.MalformedRequest, $"An identity allows at most {MaxAllowedPorts} ports.");
        }

        return new ProxyIdentityRecord(request.AppId, request.UserId, identity, request.Decision, scope, request.Until,
            expires, policy.CapIdentityLimits(request.Limits), Revoked: false);
    }

    /// <summary>Validates <c>host:port</c> entries (ADR 0292 §8) and returns them canonical, sorted, without duplicates.</summary>
    private static IReadOnlyList<string> ValidateScope(IReadOnlyList<string>? scope)
    {
        if (scope is null || scope.Count == 0)
        {
            return [];
        }

        if (scope.Count > MaxScopeEntries)
        {
            throw new ProxyRequestException(ProxyErrorCode.MalformedRequest, $"A decision covers at most {MaxScopeEntries} targets.");
        }

        SortedSet<string> entries = new(StringComparer.Ordinal);
        foreach (string entry in scope)
        {
            if (!TryParseScopeEntry(entry, out string? host, out int port))
            {
                throw new ProxyRequestException(ProxyErrorCode.MalformedRequest,
                    $"Scope entry '{entry}' is not 'host:port' (a host name or IPv4 address and a port from 1 to 65535).");
            }

            entries.Add(ScopeEntry(host, port));
        }

        return [.. entries];
    }

    private static bool TryParseScopeEntry(string? entry, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? host, out int port)
    {
        host = null;
        port = 0;
        int colon = entry?.LastIndexOf(':') ?? -1;
        if (colon <= 0)
        {
            return false;
        }

        string candidate = entry![..colon].Trim();
        if (candidate.Length > 253
            || Uri.CheckHostName(candidate) is not (UriHostNameType.Dns or UriHostNameType.IPv4)
            || !int.TryParse(entry[(colon + 1)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out port)
            || port is < 1 or > 65535)
        {
            return false;
        }

        host = candidate;
        return true;
    }

    private static ProxyGrantIssued Issued(ProxyIdentityRecord record, Guid recordId, long revision, bool changed) =>
        new(record.AppId, record.UserId, recordId, revision, changed, [], record.Revoked)
        {
            Identity = record.Identity,
            Limits = record.Revoked ? null : record.Limits,
            ExpiresUtc = record.ExpiresUtc
        };

    private Task<SyncRecordEntity?> LatestAsync(Guid accountId, Guid recordId, CancellationToken cancellationToken) =>
        db.SyncRecords.AsNoTracking()
            .Where(entity => entity.RecordId == recordId && entity.Domain == Domain && entity.OwnerAccountId == accountId)
            .OrderByDescending(entity => entity.Revision)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>Reads a stored decision; an unreadable payload is no decision, never a wider one.</summary>
    private static ProxyIdentityRecord? Read(string? payloadJson)
    {
        if (string.IsNullOrEmpty(payloadJson))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(payloadJson, ProxyIdentityJsonContext.Default.ProxyIdentityRecord);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>The details of a <c>PROXY_IDENTITY_GRANT</c> or <c>PROXY_IDENTITY_REVOKE</c> audit entry.</summary>
internal sealed record IdentityGrantAuditDetails(
    string AppId,
    string Identity,
    string UserId,
    ProxyIdentityDecision Decision,
    ProxyIdentityDuration Until,
    DateTimeOffset? ExpiresUtc,
    IReadOnlyList<string> Scope,
    ProxyIdentityLimits Limits,
    long Revision);

/// <summary>The details of a <c>PROXY_IDENTITY_DENIED</c> audit entry.</summary>
internal sealed record IdentityDeniedAuditDetails(
    string AppId,
    string Identity,
    string Host,
    int Port,
    string Protocol,
    string Code,
    string Reason);

/// <summary>Source-generated JSON of identity records and their audit details: values are escaped, never concatenated.</summary>
[JsonSerializable(typeof(ProxyIdentityRecord))]
[JsonSerializable(typeof(IdentityGrantAuditDetails))]
[JsonSerializable(typeof(IdentityDeniedAuditDetails))]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
internal sealed partial class ProxyIdentityJsonContext : JsonSerializerContext { }
