using System.Net.Sockets;
using Kazo.Os.App.Abstractions;
using Kazo.Os.AppSdk;
using Kazo.Os.AppSdk.Net;
using Kazo.Os.Commands.Ping;
using Kazo.Os.Platform.Core.Network;
using Kazo.Os.Server.Contracts.Proxy;
using Kazo.Os.Simulation.Abstractions.Gateways;
using Xunit;

namespace Kazo.Os.Network.Tests;

/// <summary>
/// ADR 0255 and ADR 0292 on the OS side: a Feature files its relayed connections under flow
/// identities, records each identity's decision on the server, reads the server's audit back, and
/// tells a refused identity (4003) from an undecided one (4004). The relay is a fake.
/// </summary>
public sealed partial class Wave4NetworkTests
{
    private const string FlowIdentity = "bottle:office:explorer.exe";
    private const string FeatureAppId = "org.kazoos.feature.test";

    [Fact]
    public async Task A_feature_connection_carries_its_flow_identity_to_the_relay()
    {
        RecordingStreamProxyClient relay = new();
        UseServer(new ConnectedServerConnectionService(), relay);
        EnterFeature(new GrantAllCapabilityChecker());

        await using KazoNetworkStream stream = await KazoTcpClient.ConnectAsync(
            "real-external-site.example", 443, new KazoTcpConnectOptions { FlowIdentity = FlowIdentity }, CancellationToken.None);

        Assert.Equal(FlowIdentity, Assert.Single(relay.Requests).Identity);
    }

    [Fact]
    public async Task A_connection_without_a_flow_identity_sends_none()
    {
        RecordingStreamProxyClient relay = new();
        UseServer(new ConnectedServerConnectionService(), relay);
        EnterFeature(new GrantAllCapabilityChecker());

        await using KazoNetworkStream stream = await KazoTcpClient.ConnectAsync("real-external-site.example", 443);

        Assert.Null(Assert.Single(relay.Requests).Identity);
    }

    [Fact]
    public async Task An_app_that_is_not_a_feature_cannot_use_flow_identities()
    {
        RecordingStreamProxyClient relay = new();
        UseServer(new ConnectedServerConnectionService(), relay);
        EnterApp(new GrantAllCapabilityChecker());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => KazoTcpClient.ConnectAsync(
            "real-external-site.example", 443, new KazoTcpConnectOptions { FlowIdentity = FlowIdentity }, CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            KazoRelayIdentities.DecideAsync(new KazoRelayIdentityDecision(FlowIdentity, true)).AsTask());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => KazoRelayAudit.ReadAsync().AsTask());

        Assert.Empty(relay.Requests);
        Assert.Empty(relay.Decisions);
    }

    [Fact]
    public async Task A_feature_without_real_network_access_cannot_set_a_flow_identity()
    {
        RecordingStreamProxyClient relay = new();
        UseServer(new ConnectedServerConnectionService(), relay);
        EnterFeature(new GrantAllCapabilityChecker(AppCapabilities.NetworkRealAccess));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => KazoTcpClient.ConnectAsync(
            "real-external-site.example", 443, new KazoTcpConnectOptions { FlowIdentity = FlowIdentity }, CancellationToken.None));

        Assert.Empty(relay.Requests);
    }

    [Fact]
    public async Task A_malformed_flow_identity_is_an_argument_error()
    {
        UseServer(new ConnectedServerConnectionService(), new RecordingStreamProxyClient());
        EnterFeature(new GrantAllCapabilityChecker());

        await Assert.ThrowsAsync<ArgumentException>(() => KazoTcpClient.ConnectAsync(
            "real-external-site.example", 443, new KazoTcpConnectOptions { FlowIdentity = "bad identity" }, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => KazoRelayIdentities.RevokeAsync("bad/identity").AsTask());
        await Assert.ThrowsAsync<ArgumentException>(() => KazoRelayAudit.ReadAsync("bad identity").AsTask());
    }

    [Theory]
    [InlineData(ProxyErrorCode.IdentityUndecided, KazoNetworkError.RelayIdentityUndecided)]
    [InlineData(ProxyErrorCode.IdentityDenied, KazoNetworkError.RelayIdentityDenied)]
    public async Task A_refused_flow_identity_throws_a_relay_exception_with_access_denied(string refusal, KazoNetworkError expected)
    {
        UseServer(new ConnectedServerConnectionService(), new RecordingStreamProxyClient { Refusal = refusal });
        EnterFeature(new GrantAllCapabilityChecker());

        KazoRelayException refused = await Assert.ThrowsAsync<KazoRelayException>(() => KazoTcpClient.ConnectAsync(
            "real-external-site.example", 443, new KazoTcpConnectOptions { FlowIdentity = FlowIdentity }, CancellationToken.None));

        Assert.Equal(expected, refused.Reason);
        Assert.Equal(SocketError.AccessDenied, refused.SocketErrorCode);
    }

    [Fact]
    public async Task A_decision_is_sent_to_the_relay_with_the_features_app_and_user()
    {
        RecordingStreamProxyClient relay = new();
        UseServer(new ConnectedServerConnectionService(), relay);
        EnterFeature(new GrantAllCapabilityChecker(), userId: "alice");
        DateTimeOffset until = DateTimeOffset.UtcNow.AddHours(2);

        await KazoRelayIdentities.DecideAsync(new KazoRelayIdentityDecision(FlowIdentity, Allow: true)
        {
            Scope = ["example.com:443"],
            Duration = KazoRelayDecisionDuration.ProgramEnd,
            ExpiresUtc = until,
            MaxStreams = 3,
            AllowedPorts = [443]
        });

        ProxyGrantIssueRequest sent = Assert.Single(relay.Decisions);
        Assert.Equal((FeatureAppId, "alice", (string?)FlowIdentity), (sent.AppId, sent.UserId, sent.Identity));
        Assert.Equal(ProxyIdentityDecision.Allow, sent.Decision);
        Assert.Equal(["example.com:443"], sent.Scope!);
        Assert.Equal(ProxyIdentityDuration.ProgramEnd, sent.Until);
        Assert.Equal(until, sent.ExpiresUtc);
        Assert.Equal(3, sent.Limits!.MaxStreams);
        Assert.Null(sent.Limits.IdleTimeoutSeconds);
        Assert.Equal([443], sent.Limits.AllowedPorts!);
        Assert.False(sent.Revoked);
    }

    [Fact]
    public async Task An_always_decision_sends_no_deadline_and_no_limits()
    {
        RecordingStreamProxyClient relay = new();
        UseServer(new ConnectedServerConnectionService(), relay);
        EnterFeature(new GrantAllCapabilityChecker());

        await KazoRelayIdentities.DecideAsync(new KazoRelayIdentityDecision(FlowIdentity, Allow: false)
        {
            ExpiresUtc = DateTimeOffset.UtcNow.AddHours(1)
        });

        ProxyGrantIssueRequest sent = Assert.Single(relay.Decisions);
        Assert.Equal(ProxyIdentityDecision.Deny, sent.Decision);
        Assert.Equal(ProxyIdentityDuration.Always, sent.Until);
        Assert.Null(sent.ExpiresUtc);
        Assert.Null(sent.Limits);
        Assert.Equal("root", sent.UserId);
    }

    [Fact]
    public async Task A_revocation_is_sent_to_the_relay()
    {
        RecordingStreamProxyClient relay = new();
        UseServer(new ConnectedServerConnectionService(), relay);
        EnterFeature(new GrantAllCapabilityChecker());

        await KazoRelayIdentities.RevokeAsync(FlowIdentity);

        ProxyGrantIssueRequest sent = Assert.Single(relay.Decisions);
        Assert.True(sent.Revoked);
        Assert.Equal(FlowIdentity, sent.Identity);
    }

    [Fact]
    public async Task A_malformed_decision_is_refused_before_it_is_sent()
    {
        RecordingStreamProxyClient relay = new();
        UseServer(new ConnectedServerConnectionService(), relay);
        EnterFeature(new GrantAllCapabilityChecker());

        await Assert.ThrowsAsync<ArgumentException>(() => KazoRelayIdentities.DecideAsync(
            new KazoRelayIdentityDecision(FlowIdentity, true) { Duration = KazoRelayDecisionDuration.Session }).AsTask());
        await Assert.ThrowsAsync<ArgumentException>(() => KazoRelayIdentities.DecideAsync(
            new KazoRelayIdentityDecision(FlowIdentity, true) { Scope = ["example.com"] }).AsTask());
        await Assert.ThrowsAsync<ArgumentException>(() => KazoRelayIdentities.DecideAsync(
            new KazoRelayIdentityDecision(FlowIdentity, true) { Scope = [.. Enumerable.Range(1, 65).Select(port => $"example.com:{port}")] }).AsTask());

        Assert.Empty(relay.Decisions);
    }

    [Fact]
    public async Task Without_a_server_a_decision_and_the_audit_throw_relay_no_server()
    {
        UseServer(new NeverConnectedServerConnectionService(), new UnusedProxyClient());
        EnterFeature(new GrantAllCapabilityChecker());

        KazoRelayException decide = await Assert.ThrowsAsync<KazoRelayException>(() =>
            KazoRelayIdentities.DecideAsync(new KazoRelayIdentityDecision(FlowIdentity, true)).AsTask());
        KazoRelayException audit = await Assert.ThrowsAsync<KazoRelayException>(() => KazoRelayAudit.ReadAsync().AsTask());

        Assert.Equal(KazoNetworkError.RelayNoServer, decide.Reason);
        Assert.Equal(KazoNetworkError.RelayNoServer, audit.Reason);
    }

    [Fact]
    public async Task A_decision_the_server_refuses_for_a_missing_grant_is_relay_grant_pending()
    {
        UseServer(new ConnectedServerConnectionService(), new RecordingStreamProxyClient { DecisionRefusal = ProxyErrorCode.GrantMissing });
        EnterFeature(new GrantAllCapabilityChecker());

        KazoRelayException refused = await Assert.ThrowsAsync<KazoRelayException>(() =>
            KazoRelayIdentities.DecideAsync(new KazoRelayIdentityDecision(FlowIdentity, true)).AsTask());

        Assert.Equal(KazoNetworkError.RelayGrantPending, refused.Reason);
    }

    [Fact]
    public async Task The_audit_is_read_from_the_relay_for_the_features_app()
    {
        DateTimeOffset when = DateTimeOffset.UtcNow;
        RecordingStreamProxyClient relay = new()
        {
            Audit = [new ProxyAuditEntry(when, "PROXY_IDENTITY_DENIED", FlowIdentity, "{\"host\":\"a\"}")]
        };
        UseServer(new ConnectedServerConnectionService(), relay);
        EnterFeature(new GrantAllCapabilityChecker());

        IReadOnlyList<KazoRelayAuditEntry> entries = await KazoRelayAudit.ReadAsync(FlowIdentity);

        Assert.Equal(new KazoRelayAuditEntry(when, "PROXY_IDENTITY_DENIED", FlowIdentity, "{\"host\":\"a\"}"), Assert.Single(entries));
        Assert.Equal((FeatureAppId, (string?)FlowIdentity), Assert.Single(relay.AuditReads));
    }

    [Theory]
    [InlineData(KazoNetworkError.RelayIdentityDenied, "ERR_KAZO_RELAY_IDENTITY_DENIED")]
    [InlineData(KazoNetworkError.RelayIdentityUndecided, "ERR_KAZO_RELAY_IDENTITY_UNDECIDED")]
    public void The_identity_errors_have_their_own_codes(KazoNetworkError error, string code) =>
        Assert.Equal(code, new KazoRelayException(error, SocketError.AccessDenied).Code);

    /// <summary>Makes a Feature (ADR 0249) with the given capabilities ambient for the rest of the calling test.</summary>
    private void EnterFeature(ICapabilityChecker capabilities, string? userId = null)
    {
        AppManifest manifest = AppDefinitionMapper.ToManifest(new PingApp()) with { Id = FeatureAppId, Kind = AppKind.Feature };
        KazoExecutionContext.Enter(new StubAppExecutionContext(
            manifest,
            new AppNetworkGateway(_network, capabilities, manifest.Id, _serverConnection, _proxy) { IsFeature = true, UserId = userId }));
    }
}
