using Kazo.Os.App.Abstractions;
using Kazo.Os.AppSdk.Net;
using Kazo.Os.Platform.Core.ServerConnection;
using Kazo.Os.Server.Contracts.Proxy;

namespace Kazo.Os.Platform.Core.Network;

/// <summary>
/// The flow identities of a Feature at the relay (ADR 0255, ADR 0292): a Feature holding
/// <c>network.real.access</c> files its connections under identities, records each identity's
/// decision on the server and reads the server's audit back. The OS keeps no decision itself
/// (ADR 0292 §2); it only checks who asks, then relays the request with its own token.
/// </summary>
public sealed partial class AppNetworkGateway
{
    /// <summary>
    /// Gets whether the app is a Feature (its manifest's kind, ADR 0249): only a Feature may give its
    /// connections a flow identity and record decisions (ADR 0292 §1).
    /// </summary>
    public bool IsFeature { get; init; }

    /// <summary>Gets the OS user the app runs for, sent with a decision (the relay keeps it, ADR 0292 §3).</summary>
    public string? UserId { get; init; }

    /// <inheritdoc />
    public async ValueTask<KazoNetworkResult<bool>> DecideRelayIdentityAsync(
        KazoRelayIdentityDecision decision, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(decision);
        using Kazo.Os.AppSdk.KazoExecutionContext.KernelScope kernel = Kazo.Os.AppSdk.KazoExecutionContext.EnterKernel();
        RequireFlowIdentity(decision.Identity);
        ProxyGrantIssueRequest request = new(_appId, UserIdOrRoot, null)
        {
            Identity = decision.Identity,
            Decision = decision.Allow ? ProxyIdentityDecision.Allow : ProxyIdentityDecision.Deny,
            Scope = decision.Scope,
            Until = decision.Duration switch
            {
                KazoRelayDecisionDuration.Session => ProxyIdentityDuration.Session,
                KazoRelayDecisionDuration.ProgramEnd => ProxyIdentityDuration.ProgramEnd,
                _ => ProxyIdentityDuration.Always
            },
            ExpiresUtc = decision.Duration == KazoRelayDecisionDuration.Always ? null : decision.ExpiresUtc,
            Limits = decision.MaxStreams is null && decision.IdleTimeoutSeconds is null && decision.AllowedPorts is null
                ? null
                : new ProxyIdentityLimits(decision.MaxStreams, decision.IdleTimeoutSeconds, decision.AllowedPorts)
        };
        return await IssueIdentityRequestAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<KazoNetworkResult<bool>> RevokeRelayIdentityAsync(string identity, CancellationToken cancellationToken = default)
    {
        using Kazo.Os.AppSdk.KazoExecutionContext.KernelScope kernel = Kazo.Os.AppSdk.KazoExecutionContext.EnterKernel();
        RequireFlowIdentity(identity);
        return await IssueIdentityRequestAsync(
            new ProxyGrantIssueRequest(_appId, UserIdOrRoot, null, Revoked: true) { Identity = identity },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<KazoNetworkResult<IReadOnlyList<KazoRelayAuditEntry>>> ReadRelayAuditAsync(
        string? identity, CancellationToken cancellationToken = default)
    {
        using Kazo.Os.AppSdk.KazoExecutionContext.KernelScope kernel = Kazo.Os.AppSdk.KazoExecutionContext.EnterKernel();
        RequireFlowIdentity(identity);
        if (await TryOpenRealRouteAsync(cancellationToken).ConfigureAwait(false) is not { } route)
        {
            return KazoNetworkResult<IReadOnlyList<KazoRelayAuditEntry>>.Failure(KazoNetworkError.RelayNoServer);
        }

        try
        {
            ProxyAuditResponse response = await _proxy!.ReadAuditAsync(
                route.ServerBaseUrl, route.AccessToken, _appId, identity, cancellationToken).ConfigureAwait(false);
            return KazoNetworkResult<IReadOnlyList<KazoRelayAuditEntry>>.Success(
                [.. response.Entries.Select(static entry => new KazoRelayAuditEntry(entry.OccurredUtc, entry.EventCode, entry.Identity, entry.DetailsJson))]);
        }
        catch (Exception exception) when (exception is ServerConnectionException or HttpRequestException or NotSupportedException)
        {
            return KazoNetworkResult<IReadOnlyList<KazoRelayAuditEntry>>.Failure(RelayRequestError(exception), exception.Message);
        }
    }

    /// <summary>
    /// Checks that the app may use flow identities (ADR 0292 §1): a Feature, holding
    /// <c>network.real.access</c>, naming a well-formed identity (or none, for the audit of all).
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">The app is not a Feature.</exception>
    /// <exception cref="Simulation.Abstractions.Gateways.AppGatewayAccessDeniedException">It does not hold <c>network.real.access</c>.</exception>
    /// <exception cref="ArgumentException">The identity is malformed.</exception>
    private void RequireFlowIdentity(string? identity)
    {
        if (!IsFeature)
        {
            throw new UnauthorizedAccessException(
                $"'{_appId}' is not a Feature: flow identities on the relay are reserved for Features (ADR 0255).");
        }

        _capabilities.Require(AppCapabilities.NetworkRealAccess);
        if (identity is not null && !ProxyIdentities.IsValid(identity))
        {
            throw new ArgumentException(
                $"A flow identity has 1 to {ProxyIdentities.MaxLength} characters among A-Z, a-z, 0-9, '.', '_', ':' and '-'.",
                nameof(identity));
        }
    }

    private string UserIdOrRoot => string.IsNullOrWhiteSpace(UserId) ? "root" : UserId;

    /// <summary>Sends a decision or a revocation to <c>POST api/proxy/grants</c>; a relay failure is a result.</summary>
    private async ValueTask<KazoNetworkResult<bool>> IssueIdentityRequestAsync(ProxyGrantIssueRequest request, CancellationToken cancellationToken)
    {
        if (await TryOpenRealRouteAsync(cancellationToken).ConfigureAwait(false) is not { } route)
        {
            return KazoNetworkResult<bool>.Failure(KazoNetworkError.RelayNoServer);
        }

        try
        {
            ProxyGrantIssued issued = await _proxy!.IssueGrantAsync(route.ServerBaseUrl, route.AccessToken, request, cancellationToken)
                .ConfigureAwait(false);
            return KazoNetworkResult<bool>.Success(issued.Changed);
        }
        catch (Exception exception) when (exception is ServerConnectionException or HttpRequestException or NotSupportedException)
        {
            return KazoNetworkResult<bool>.Failure(RelayRequestError(exception), exception.Message);
        }
    }

    /// <summary>What a refused or failed request to the relay itself means for the Feature.</summary>
    private static KazoNetworkError RelayRequestError(Exception exception) =>
        (exception as ServerConnectionException)?.ProxyErrorCode switch
        {
            ProxyErrorCode.GrantMissing => KazoNetworkError.RelayGrantPending,
            ProxyErrorCode.RelayDisabled => KazoNetworkError.RelayDisabled,
            ProxyErrorCode.GrantIssuingDisabled or ProxyErrorCode.CapabilityDenied => KazoNetworkError.BlockedByAdministrator,
            _ => KazoNetworkError.ConnectionFailed
        };
}
