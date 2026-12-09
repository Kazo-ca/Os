using System.Text.Json.Serialization;

namespace Kazo.Os.Server.Contracts.Proxy;

// =============================================================================
// Flow identities of a Feature at the relay — ADR 0255, adjusted by ADR 0292
//
// A Feature holding network.real.access (Os-x86) gives each flow an opaque identity
// (prefix:<guid>, vm:<guid>) and records, per identity, a decision, a duration and limits with
// POST /api/proxy/grants. The relay applies them and writes its audit entries per identity; the
// Feature reads them back with GET /api/proxy/audit.
// =============================================================================

/// <summary>Whether a flow identity's streams are allowed (ADR 0255 §2).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProxyIdentityDecision>))]
public enum ProxyIdentityDecision
{
    /// <summary>The identity's streams are allowed to the targets of its scope.</summary>
    Allow,

    /// <summary>The identity's streams are refused with <c>4003</c>.</summary>
    Deny
}

/// <summary>How long a flow identity's decision lasts (ADR 0255 §2, ADR 0292 §4).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProxyIdentityDuration>))]
public enum ProxyIdentityDuration
{
    /// <summary>Until the user's session ends; the Feature revokes it, its expiry protects otherwise.</summary>
    Session,

    /// <summary>Until the program ends; the Feature revokes it, its expiry protects otherwise.</summary>
    ProgramEnd,

    /// <summary>Until the Feature revokes it.</summary>
    Always
}

/// <summary>
/// The limits of one flow identity, applied on top of the device's (ADR 0255 §2): each is capped
/// by the device's policy; <see langword="null"/> keeps the default.
/// </summary>
/// <param name="MaxStreams">Streams the identity may hold open at once; default <c>MaxStreamsPerIdentityDefault</c> (2).</param>
/// <param name="IdleTimeoutSeconds">Seconds without traffic before an identity's stream is closed; default the device's (300).</param>
/// <param name="AllowedPorts">
/// TCP or UDP ports the identity may reach, intersected with the app's ports and never one of
/// <c>BlockedPorts</c>; <see langword="null"/> for the app's ports.
/// </param>
public sealed record ProxyIdentityLimits(
    int? MaxStreams = null,
    int? IdleTimeoutSeconds = null,
    IReadOnlyList<int>? AllowedPorts = null);

/// <summary>One audit entry of the relay about a flow identity (ADR 0255 §3).</summary>
/// <param name="OccurredUtc">When the server wrote it.</param>
/// <param name="EventCode"><c>PROXY_TCP_OPEN</c>, <c>PROXY_TCP_CLOSE</c>, <c>PROXY_IDENTITY_DENIED</c>, <c>PROXY_IDENTITY_GRANT</c>…</param>
/// <param name="Identity">The flow identity.</param>
/// <param name="DetailsJson">The entry's details, as JSON (host, port, reason, bytes…).</param>
public sealed record ProxyAuditEntry(
    DateTimeOffset OccurredUtc,
    string EventCode,
    string Identity,
    string? DetailsJson);

/// <summary>The answer of <c>GET /api/proxy/audit</c>: at most 1000 entries of the last 7 days, newest first.</summary>
/// <param name="AppId">The app whose identities were read.</param>
/// <param name="Entries">The entries.</param>
public sealed record ProxyAuditResponse(string AppId, IReadOnlyList<ProxyAuditEntry> Entries);
