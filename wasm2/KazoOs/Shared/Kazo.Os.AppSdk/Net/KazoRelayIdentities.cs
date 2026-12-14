namespace Kazo.Os.AppSdk.Net;

/// <summary>
/// Decisions of a Feature's flow identities on the Kazo server's relay (ADR 0255 §2, ADR 0292):
/// a Feature that relays the traffic of many programs (Os-x86 and its prefixes) gives each flow an
/// identity with <see cref="KazoTcpConnectOptions.FlowIdentity"/>, and records here, per identity,
/// whether its connections are allowed, to which targets, for how long and within which limits.
/// </summary>
/// <remarks>
/// <para>
/// Only a Feature holding <c>network.real.access</c> may call these methods; any other app gets
/// <see cref="UnauthorizedAccessException"/>. The relay keeps the decisions; the OS keeps none
/// (ADR 0292 §2): when a connection fails with <see cref="KazoNetworkError.RelayIdentityUndecided"/>
/// (a new server, a revoked decision), the Feature sends its standing rule again or asks its user.
/// </para>
/// <para>
/// A failure of the relay throws <see cref="KazoRelayException"/>, whose
/// <see cref="KazoRelayException.Reason"/> says why (<see cref="KazoNetworkError.RelayNoServer"/>,
/// <see cref="KazoNetworkError.RelayGrantPending"/>…).
/// </para>
/// </remarks>
/// <example>
/// <code>
/// await KazoRelayIdentities.DecideAsync(new KazoRelayIdentityDecision("prefix:5b0c", Allow: true)
/// {
///     Scope = ["example.com:443"],
///     Duration = KazoRelayDecisionDuration.ProgramEnd,
///     ExpiresUtc = DateTimeOffset.UtcNow.AddHours(8)
/// });
/// </code>
/// </example>
public static class KazoRelayIdentities
{
    /// <summary>The most characters of a flow identity.</summary>
    public const int MaxIdentityLength = 128;

    /// <summary>Whether <paramref name="identity"/> is a well-formed flow identity: 1 to 128 characters of <c>[A-Za-z0-9._:-]</c>.</summary>
    /// <param name="identity">The candidate.</param>
    public static bool IsValidIdentity(string? identity)
    {
        if (string.IsNullOrEmpty(identity) || identity.Length > MaxIdentityLength)
        {
            return false;
        }

        foreach (char character in identity)
        {
            if (!(char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or ':' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Records the decision of one flow identity on the relay; it replaces the identity's previous one.</summary>
    /// <param name="decision">The identity and its decision.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="ArgumentException">The identity or a scope entry is malformed, or a temporary decision has no deadline.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller is not a Feature holding <c>network.real.access</c>.</exception>
    /// <exception cref="KazoRelayException">The relay could not record it.</exception>
    public static async ValueTask DecideAsync(KazoRelayIdentityDecision decision, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(decision);
        decision.Validate();
        KazoNetworkErrorTranslator.UnwrapRelay(await KazoNetworkErrorTranslator
            .CallAsync(gateway => gateway.DecideRelayIdentityAsync(decision, cancellationToken))
            .ConfigureAwait(false));
    }

    /// <summary>Withdraws the decision of one flow identity: its next connection fails with <see cref="KazoNetworkError.RelayIdentityUndecided"/>.</summary>
    /// <param name="identity">The flow identity.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="ArgumentException">The identity is malformed.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller is not a Feature holding <c>network.real.access</c>.</exception>
    /// <exception cref="KazoRelayException">The relay could not record it.</exception>
    public static async ValueTask RevokeAsync(string identity, CancellationToken cancellationToken = default)
    {
        if (!IsValidIdentity(identity))
        {
            throw new ArgumentException("A flow identity has 1 to 128 characters among A-Z, a-z, 0-9, '.', '_', ':' and '-'.", nameof(identity));
        }

        KazoNetworkErrorTranslator.UnwrapRelay(await KazoNetworkErrorTranslator
            .CallAsync(gateway => gateway.RevokeRelayIdentityAsync(identity, cancellationToken))
            .ConfigureAwait(false));
    }
}

/// <summary>How long a flow identity's decision lasts (ADR 0255 §2, ADR 0292 §4).</summary>
public enum KazoRelayDecisionDuration
{
    /// <summary>Until the user's session ends; needs <see cref="KazoRelayIdentityDecision.ExpiresUtc"/> (at most 24 hours ahead).</summary>
    Session,

    /// <summary>Until the program ends; needs <see cref="KazoRelayIdentityDecision.ExpiresUtc"/> (at most 24 hours ahead).</summary>
    ProgramEnd,

    /// <summary>Until the Feature revokes it.</summary>
    Always
}

/// <summary>The decision of one flow identity (ADR 0255 §2).</summary>
/// <param name="Identity">The flow identity, as <see cref="KazoTcpConnectOptions.FlowIdentity"/> sets it.</param>
/// <param name="Allow">Whether its connections are allowed (to <see cref="Scope"/>) or refused.</param>
public sealed record KazoRelayIdentityDecision(string Identity, bool Allow)
{
    /// <summary>
    /// Gets the targets covered, written <c>host:port</c> (at most 64; the host compared exactly, case
    /// ignored, with the host given to <c>ConnectAsync</c>); empty for every target.
    /// </summary>
    public IReadOnlyList<string> Scope { get; init; } = [];

    /// <summary>Gets how long the decision lasts; <see cref="KazoRelayDecisionDuration.Always"/> by default.</summary>
    public KazoRelayDecisionDuration Duration { get; init; } = KazoRelayDecisionDuration.Always;

    /// <summary>
    /// Gets when a <see cref="KazoRelayDecisionDuration.Session"/> or <see cref="KazoRelayDecisionDuration.ProgramEnd"/>
    /// decision ends, so it ends even if the Feature cannot revoke it; the relay keeps at most 24 hours.
    /// </summary>
    public DateTimeOffset? ExpiresUtc { get; init; }

    /// <summary>Gets the connections the identity may hold open at once; the relay's default (2) when <see langword="null"/>, never above the device's.</summary>
    public int? MaxStreams { get; init; }

    /// <summary>Gets the seconds without traffic before a connection of the identity is closed; the device's (300) when <see langword="null"/>.</summary>
    public int? IdleTimeoutSeconds { get; init; }

    /// <summary>Gets the ports the identity may reach, among the app's; all of the app's when <see langword="null"/>.</summary>
    public IReadOnlyList<int>? AllowedPorts { get; init; }

    /// <summary>Checks the shape the relay requires, before anything is sent.</summary>
    /// <exception cref="ArgumentException">The decision is malformed.</exception>
    internal void Validate()
    {
        if (!KazoRelayIdentities.IsValidIdentity(Identity))
        {
            throw new ArgumentException("A flow identity has 1 to 128 characters among A-Z, a-z, 0-9, '.', '_', ':' and '-'.", nameof(Identity));
        }

        if (Duration != KazoRelayDecisionDuration.Always && ExpiresUtc is null)
        {
            throw new ArgumentException($"A '{Duration}' decision needs ExpiresUtc.", nameof(ExpiresUtc));
        }

        if ((Scope ?? []).Count > 64)
        {
            throw new ArgumentException("A decision covers at most 64 targets.", nameof(Scope));
        }

        foreach (string entry in Scope ?? [])
        {
            int colon = entry?.LastIndexOf(':') ?? -1;
            if (colon <= 0 || !int.TryParse(entry![(colon + 1)..], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out int port) || port is < 1 or > 65535)
            {
                throw new ArgumentException($"Scope entry '{entry}' is not 'host:port'.", nameof(Scope));
            }
        }
    }
}

/// <summary>The relay's audit of a Feature's flow identities (ADR 0255 §3): the server's journal is the source of truth.</summary>
public static class KazoRelayAudit
{
    /// <summary>
    /// Reads the relay's entries about the calling Feature's flow identities: the last 7 days, at
    /// most 1000, newest first (connections opened and closed, refusals, decisions).
    /// </summary>
    /// <param name="identity">One identity, or <see langword="null"/> for all of the Feature's.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="ArgumentException">The identity is malformed.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller is not a Feature holding <c>network.real.access</c>.</exception>
    /// <exception cref="KazoRelayException">The relay could not be read.</exception>
    public static async ValueTask<IReadOnlyList<KazoRelayAuditEntry>> ReadAsync(string? identity = null, CancellationToken cancellationToken = default)
    {
        if (identity is not null && !KazoRelayIdentities.IsValidIdentity(identity))
        {
            throw new ArgumentException("A flow identity has 1 to 128 characters among A-Z, a-z, 0-9, '.', '_', ':' and '-'.", nameof(identity));
        }

        return KazoNetworkErrorTranslator.UnwrapRelay(await KazoNetworkErrorTranslator
            .CallAsync(gateway => gateway.ReadRelayAuditAsync(identity, cancellationToken))
            .ConfigureAwait(false));
    }
}

/// <summary>One entry of the relay's audit about a flow identity (ADR 0255 §3).</summary>
/// <param name="OccurredUtc">When the server wrote it.</param>
/// <param name="EventCode"><c>PROXY_TCP_OPEN</c>, <c>PROXY_TCP_CLOSE</c>, <c>PROXY_IDENTITY_DENIED</c>, <c>PROXY_IDENTITY_GRANT</c>…</param>
/// <param name="Identity">The flow identity.</param>
/// <param name="DetailsJson">The entry's details as JSON (host, port, reason, bytes…), or <see langword="null"/>.</param>
public sealed record KazoRelayAuditEntry(DateTimeOffset OccurredUtc, string EventCode, string Identity, string? DetailsJson);
