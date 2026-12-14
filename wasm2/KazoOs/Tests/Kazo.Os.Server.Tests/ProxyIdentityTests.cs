using System.Net;
using System.Text;
using Kazo.Os.Server.Contracts.Proxy;
using Kazo.Os.Server.Data;
using Kazo.Os.Server.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Kazo.Os.Server.Tests;

// =============================================================================
// Flow identities of a Feature at the relay — ADR 0255 §2 and §3, ADR 0292: the decisions
// (record, scope, duration, revocation), the checks of a stream with an identity (4003/4004,
// UDP 53, IPv6, per-identity limits), the audit entries and the audit read.
// No real Internet: DNS is a fake resolver and sockets land on a loopback echo.
// =============================================================================

public sealed class ProxyIdentityTests : IDisposable
{
    private const string TestApp = "org.kazoos.test";
    private const string Identity = "bottle:office:explorer.exe";
    private readonly KazoOsServerDbContext _db;
    private readonly AuditService _audit;
    private readonly ProxyConnectionPinAccessor _pin = new();
    private readonly FakeHttpMessageHandler _handler;
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
    private readonly Guid _accountId = Guid.NewGuid();

    public ProxyIdentityTests()
    {
        _db = new KazoOsServerDbContext(new DbContextOptionsBuilder<KazoOsServerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
        _audit = new AuditService(_db);
        _handler = new FakeHttpMessageHandler(_pin);
    }

    public void Dispose() => _db.Dispose();

    // ── Decisions (ADR 0292 §3, §4, §8) ─────────────────────────────────────

    [Fact]
    public async Task Decide_Allow_IsStoredInTheServerOnlyDomain_WithItsScopeCanonical()
    {
        Guid device = AddDevice();

        ProxyGrantIssued issued = await Issuer().IssueAsync(_accountId, device,
            Decision(ProxyIdentityDecision.Allow, ["Echo.LAN.example:7", "echo.lan.example:7"]), CancellationToken.None);

        Assert.True(issued.Changed);
        Assert.Equal(Identity, issued.Identity);
        Assert.Equal(ProxyIdentityStore.RecordIdOf(_accountId, TestApp, Identity), issued.RecordId);
        SyncRecordEntity stored = Assert.Single(_db.SyncRecords);
        Assert.Equal(ProxyIdentityStore.Domain, stored.Domain);
        ProxyIdentityRecord? record = await Store().GetAsync(_accountId, TestApp, Identity, CancellationToken.None);
        Assert.NotNull(record);
        Assert.Equal(["echo.lan.example:7"], record.Scope);
        Assert.Contains(_db.AuditEntries, entry => entry.EventCode == "PROXY_IDENTITY_GRANT");
    }

    [Fact]
    public async Task Decide_TheSameDecisionTwice_WritesOnlyOnce()
    {
        Guid device = AddDevice();
        ProxyGrantIssuer issuer = Issuer();

        await issuer.IssueAsync(_accountId, device, Decision(ProxyIdentityDecision.Allow), CancellationToken.None);
        ProxyGrantIssued again = await issuer.IssueAsync(_accountId, device, Decision(ProxyIdentityDecision.Allow), CancellationToken.None);

        Assert.False(again.Changed);
        Assert.Single(_db.SyncRecords);
    }

    [Fact]
    public async Task Decide_WithoutTheAppsGrant_IsRefusedWithGrantMissing()
    {
        Guid device = AddDevice();

        var ex = await Assert.ThrowsAsync<ProxyRequestException>(() => Issuer(new ProxyOptions { GrantedApps = [] })
            .IssueAsync(_accountId, device, Decision(ProxyIdentityDecision.Allow), CancellationToken.None));

        Assert.Equal(ProxyErrorCode.GrantMissing, ex.ErrorCode);
        Assert.Empty(_db.SyncRecords);
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("slash/inside")]
    public async Task Decide_WithAnIdentityOfTheWrongShape_IsMalformed(string identity)
    {
        Guid device = AddDevice();

        var ex = await Assert.ThrowsAsync<ProxyRequestException>(() => Issuer().IssueAsync(_accountId, device,
            Decision(ProxyIdentityDecision.Allow) with { Identity = identity }, CancellationToken.None));

        Assert.Equal(ProxyErrorCode.MalformedRequest, ex.ErrorCode);
    }

    [Theory]
    [InlineData("example.com")]
    [InlineData("example.com:0")]
    [InlineData("*.example.com:443")]
    [InlineData("[2001:db8::1]:443")]
    public async Task Decide_WithAScopeEntryThatIsNotHostPort_IsMalformed(string entry)
    {
        Guid device = AddDevice();

        var ex = await Assert.ThrowsAsync<ProxyRequestException>(() => Issuer().IssueAsync(_accountId, device,
            Decision(ProxyIdentityDecision.Allow, [entry]), CancellationToken.None));

        Assert.Equal(ProxyErrorCode.MalformedRequest, ex.ErrorCode);
    }

    [Fact]
    public async Task Decide_WithMoreThan64ScopeEntries_IsMalformed()
    {
        Guid device = AddDevice();
        string[] scope = [.. Enumerable.Range(1, ProxyIdentityStore.MaxScopeEntries + 1).Select(port => $"example.com:{port}")];

        var ex = await Assert.ThrowsAsync<ProxyRequestException>(() => Issuer().IssueAsync(_accountId, device,
            Decision(ProxyIdentityDecision.Allow, scope), CancellationToken.None));

        Assert.Equal(ProxyErrorCode.MalformedRequest, ex.ErrorCode);
    }

    [Theory]
    [InlineData(ProxyIdentityDuration.Session)]
    [InlineData(ProxyIdentityDuration.ProgramEnd)]
    public async Task Decide_Temporary_WithoutADeadline_IsMalformed(ProxyIdentityDuration until)
    {
        Guid device = AddDevice();

        var ex = await Assert.ThrowsAsync<ProxyRequestException>(() => Issuer().IssueAsync(_accountId, device,
            Decision(ProxyIdentityDecision.Allow) with { Until = until }, CancellationToken.None));

        Assert.Equal(ProxyErrorCode.MalformedRequest, ex.ErrorCode);
    }

    [Fact]
    public async Task Decide_Temporary_WithADeadlineInThePast_IsMalformed()
    {
        Guid device = AddDevice();

        var ex = await Assert.ThrowsAsync<ProxyRequestException>(() => Issuer().IssueAsync(_accountId, device,
            Decision(ProxyIdentityDecision.Allow) with { Until = ProxyIdentityDuration.Session, ExpiresUtc = _time.GetUtcNow().AddMinutes(-1) },
            CancellationToken.None));

        Assert.Equal(ProxyErrorCode.MalformedRequest, ex.ErrorCode);
    }

    [Fact]
    public async Task Decide_Temporary_IsCappedAt24Hours()
    {
        Guid device = AddDevice();

        ProxyGrantIssued issued = await Issuer().IssueAsync(_accountId, device,
            Decision(ProxyIdentityDecision.Allow) with { Until = ProxyIdentityDuration.ProgramEnd, ExpiresUtc = _time.GetUtcNow().AddDays(3) },
            CancellationToken.None);

        Assert.Equal(_time.GetUtcNow() + ProxyIdentityStore.MaxTemporaryDuration, issued.ExpiresUtc);
    }

    [Fact]
    public async Task Decide_Always_IgnoresADeadline()
    {
        Guid device = AddDevice();

        ProxyGrantIssued issued = await Issuer().IssueAsync(_accountId, device,
            Decision(ProxyIdentityDecision.Allow) with { ExpiresUtc = _time.GetUtcNow().AddHours(1) }, CancellationToken.None);

        Assert.Null(issued.ExpiresUtc);
    }

    [Fact]
    public async Task Decide_Limits_AreCappedByTheDevice()
    {
        Guid device = AddDevice();
        ProxyOptions options = new()
        {
            Quotas = new ProxyQuotaOptions { MaxStreamsPerDevice = 3, StreamIdleTimeoutSeconds = 60 }
        };

        ProxyGrantIssued issued = await Issuer(options).IssueAsync(_accountId, device,
            Decision(ProxyIdentityDecision.Allow) with { Limits = new ProxyIdentityLimits(10, 600, [443, 80, 443, 0]) },
            CancellationToken.None);

        Assert.Equal(3, issued.Limits!.MaxStreams);
        Assert.Equal(60, issued.Limits.IdleTimeoutSeconds);
        Assert.Equal([80, 443], issued.Limits.AllowedPorts!);
    }

    [Fact]
    public async Task Decide_WithoutLimits_HasTwoStreamsByDefault()
    {
        Guid device = AddDevice();

        ProxyGrantIssued issued = await Issuer().IssueAsync(_accountId, device, Decision(ProxyIdentityDecision.Allow), CancellationToken.None);

        Assert.Equal(ProxyRelayPolicy.DefaultMaxStreamsPerIdentity, issued.Limits!.MaxStreams);
    }

    [Fact]
    public async Task Revoke_WithdrawsTheDecision_AndAnotherRevokeWritesNothing()
    {
        Guid device = AddDevice();
        ProxyGrantIssuer issuer = Issuer();
        await issuer.IssueAsync(_accountId, device, Decision(ProxyIdentityDecision.Allow), CancellationToken.None);

        ProxyGrantIssued revoked = await issuer.IssueAsync(_accountId, device,
            Decision(ProxyIdentityDecision.Allow) with { Revoked = true }, CancellationToken.None);
        ProxyGrantIssued again = await issuer.IssueAsync(_accountId, device,
            Decision(ProxyIdentityDecision.Allow) with { Revoked = true }, CancellationToken.None);

        Assert.True(revoked.Changed);
        Assert.False(again.Changed);
        Assert.Equal(2, _db.SyncRecords.Count());
        Assert.Null(await Store().GetAsync(_accountId, TestApp, Identity, CancellationToken.None));
        Assert.Contains(_db.AuditEntries, entry => entry.EventCode == "PROXY_IDENTITY_REVOKE");
    }

    [Fact]
    public async Task Revoke_OfAnUnknownIdentity_WritesNothing()
    {
        Guid device = AddDevice();

        ProxyGrantIssued revoked = await Issuer().IssueAsync(_accountId, device,
            Decision(ProxyIdentityDecision.Allow) with { Revoked = true }, CancellationToken.None);

        Assert.False(revoked.Changed);
        Assert.Empty(_db.SyncRecords);
    }

    [Fact]
    public async Task IdentityRecord_IsNeverReadAsTheAppsGrant()
    {
        Guid device = AddDevice();
        await Issuer().IssueAsync(_accountId, device, Decision(ProxyIdentityDecision.Allow), CancellationToken.None);

        // Without the configured list, the only grant the relay could find is a synchronized one.
        ProxyGrantAuthority authority = new(Policy(new ProxyOptions { GrantedApps = [] }), _db);

        Assert.Null(await authority.GetGrantAsync(_accountId, TestApp, CancellationToken.None));
    }

    [Fact]
    public async Task Decision_OfAnotherAccountOrApp_IsNotSeen()
    {
        Guid device = AddDevice();
        await Issuer().IssueAsync(_accountId, device, Decision(ProxyIdentityDecision.Allow), CancellationToken.None);

        Assert.Null(await Store().GetAsync(Guid.NewGuid(), TestApp, Identity, CancellationToken.None));
        Assert.Null(await Store().GetAsync(_accountId, "org.kazoos.other", Identity, CancellationToken.None));
    }

    // ── Streams with an identity (ADR 0255 §2, ADR 0292 §4 to §9) ───────────

    [Fact]
    public async Task Stream_WithAnUndecidedIdentity_IsRefusedWithIdentityUndecided_AndAudited()
    {
        using TcpEchoServer echo = new();
        Guid device = AddDevice();

        var ex = await Assert.ThrowsAsync<ProxyRequestException>(() => StreamProxy(echo.Port).OpenStreamAsync(
            _accountId, device, ProxyProtocol.Tcp, Request("echo.lan.example", 7), CancellationToken.None));

        Assert.Equal(ProxyErrorCode.IdentityUndecided, ex.ErrorCode);
        Assert.Equal(ProxyStreamCloseCodes.IdentityUndecided, ProxyStreamCloseCodes.OfRefusal(ex.ErrorCode));
        AuditEntryEntity denied = Assert.Single(_db.AuditEntries, entry => entry.EventCode == "PROXY_IDENTITY_DENIED");
        Assert.Contains($"\"identity\":\"{Identity}\"", denied.Details);
        Assert.Contains("\"host\":\"echo.lan.example\"", denied.Details);
        Assert.Contains("\"code\":\"IDENTITY_UNDECIDED\"", denied.Details);
    }

    [Fact]
    public async Task Stream_AllowedOnItsHostAndPort_IsRelayed_AndItsEntriesCarryTheIdentity()
    {
        using TcpEchoServer echo = new();
        Guid device = AddDevice();
        await Decide(device, ProxyIdentityDecision.Allow, ["ECHO.lan.example:7"]);

        await using (IProxyStreamChannel channel = await StreamProxy(echo.Port).OpenStreamAsync(
            _accountId, device, ProxyProtocol.Tcp, Request("echo.lan.example", 7), CancellationToken.None))
        {
            await channel.SendAsync(Encoding.ASCII.GetBytes("ping"));
            Assert.Equal("ping", Encoding.ASCII.GetString(await ReadAtLeastAsync(channel, 4)));
        }

        AuditEntryEntity open = Assert.Single(_db.AuditEntries, entry => entry.EventCode == "PROXY_TCP_OPEN");
        Assert.Contains($"\"identity\":\"{Identity}\"", open.Details);
        await WaitForAsync(() => _db.AuditEntries.Any(entry => entry.EventCode == "PROXY_TCP_CLOSE"));
        AuditEntryEntity close = Assert.Single(_db.AuditEntries, entry => entry.EventCode == "PROXY_TCP_CLOSE");
        Assert.Contains($"\"appId\":\"{TestApp}\"", close.Details);
        Assert.Contains($"\"identity\":\"{Identity}\"", close.Details);
    }

    [Fact]
    public async Task Stream_ToAnotherHost_IsDenied()
    {
        using TcpEchoServer echo = new();
        Guid device = AddDevice();
        await Decide(device, ProxyIdentityDecision.Allow, ["echo.lan.example:7"]);

        var ex = await Assert.ThrowsAsync<ProxyRequestException>(() => StreamProxy(echo.Port).OpenStreamAsync(
            _accountId, device, ProxyProtocol.Tcp, Request("other.lan.example", 7), CancellationToken.None));

        Assert.Equal(ProxyErrorCode.IdentityDenied, ex.ErrorCode);
        Assert.Equal(ProxyStreamCloseCodes.IdentityDenied, ProxyStreamCloseCodes.OfRefusal(ex.ErrorCode));
    }

    [Fact]
    public async Task Stream_OfADeniedIdentity_IsDenied()
    {
        using TcpEchoServer echo = new();
        Guid device = AddDevice();
        await Decide(device, ProxyIdentityDecision.Deny);

        var ex = await Assert.ThrowsAsync<ProxyRequestException>(() => StreamProxy(echo.Port).OpenStreamAsync(
            _accountId, device, ProxyProtocol.Tcp, Request("echo.lan.example", 7), CancellationToken.None));

        Assert.Equal(ProxyErrorCode.IdentityDenied, ex.ErrorCode);
    }

    [Fact]
    public async Task Stream_AfterAProgramEndDecisionExpired_IsDenied()
    {
        using TcpEchoServer echo = new();
        Guid device = AddDevice();
        await Issuer().IssueAsync(_accountId, device,
            Decision(ProxyIdentityDecision.Allow) with { Until = ProxyIdentityDuration.ProgramEnd, ExpiresUtc = _time.GetUtcNow().AddMinutes(10) },
            CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(11));

        var ex = await Assert.ThrowsAsync<ProxyRequestException>(() => StreamProxy(echo.Port).OpenStreamAsync(
            _accountId, device, ProxyProtocol.Tcp, Request("echo.lan.example", 7), CancellationToken.None));

        Assert.Equal(ProxyErrorCode.IdentityDenied, ex.ErrorCode);
        Assert.StartsWith("expired", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stream_AfterARevocation_IsUndecided()
    {
        using TcpEchoServer echo = new();
        Guid device = AddDevice();
        await Decide(device, ProxyIdentityDecision.Allow);
        await Issuer().IssueAsync(_accountId, device, Decision(ProxyIdentityDecision.Allow) with { Revoked = true }, CancellationToken.None);

        var ex = await Assert.ThrowsAsync<ProxyRequestException>(() => StreamProxy(echo.Port).OpenStreamAsync(
            _accountId, device, ProxyProtocol.Tcp, Request("echo.lan.example", 7), CancellationToken.None));

        Assert.Equal(ProxyErrorCode.IdentityUndecided, ex.ErrorCode);
    }

    [Fact]
    public async Task Stream_ToAPortTheIdentityDoesNotAllow_IsDenied()
    {
        using TcpEchoServer echo = new();
        Guid device = AddDevice();
        await Issuer().IssueAsync(_accountId, device,
            Decision(ProxyIdentityDecision.Allow) with { Limits = new ProxyIdentityLimits(AllowedPorts: [443]) }, CancellationToken.None);

        var ex = await Assert.ThrowsAsync<ProxyRequestException>(() => StreamProxy(echo.Port).OpenStreamAsync(
            _accountId, device, ProxyProtocol.Tcp, Request("echo.lan.example", 7), CancellationToken.None));

        Assert.Equal(ProxyErrorCode.IdentityDenied, ex.ErrorCode);
    }

    [Fact]
    public async Task Stream_OverTheIdentitysLimit_IsRefusedBeforeTheDevicesLimit()
    {
        using TcpEchoServer echo = new();
        Guid device = AddDevice();
        await Decide(device, ProxyIdentityDecision.Allow);
        ProxyService proxy = StreamProxy(echo.Port);

        await using IProxyStreamChannel first = await proxy.OpenStreamAsync(
            _accountId, device, ProxyProtocol.Tcp, Request("echo.lan.example", 7), CancellationToken.None);
        await using IProxyStreamChannel second = await proxy.OpenStreamAsync(
            _accountId, device, ProxyProtocol.Tcp, Request("echo.lan.example", 7), CancellationToken.None);
        var ex = await Assert.ThrowsAsync<ProxyRequestException>(() => proxy.OpenStreamAsync(
            _accountId, device, ProxyProtocol.Tcp, Request("echo.lan.example", 7), CancellationToken.None));

        // The device allows 4 streams by default: the identity's 2 are reached first, and a stream
        // without an identity still opens.
        Assert.Equal(ProxyErrorCode.QuotaExceeded, ex.ErrorCode);
        Assert.Contains("flow identity", ex.Message, StringComparison.Ordinal);
        await using IProxyStreamChannel plain = await proxy.OpenStreamAsync(
            _accountId, device, ProxyProtocol.Tcp, new ProxyStreamRequest("echo.lan.example", 7, TestApp), CancellationToken.None);
        Assert.NotNull(plain.Remote);
    }

    [Fact]
    public async Task Stream_OfAnIdentity_FreesItsSlotOnClose()
    {
        using TcpEchoServer echo = new();
        Guid device = AddDevice();
        await Issuer().IssueAsync(_accountId, device,
            Decision(ProxyIdentityDecision.Allow) with { Limits = new ProxyIdentityLimits(MaxStreams: 1) }, CancellationToken.None);
        ProxyService proxy = StreamProxy(echo.Port);

        IProxyStreamChannel first = await proxy.OpenStreamAsync(
            _accountId, device, ProxyProtocol.Tcp, Request("echo.lan.example", 7), CancellationToken.None);
        await first.DisposeAsync();
        await using IProxyStreamChannel second = await proxy.OpenStreamAsync(
            _accountId, device, ProxyProtocol.Tcp, Request("echo.lan.example", 7), CancellationToken.None);

        Assert.NotNull(second.Remote);
    }

    [Fact]
    public async Task Stream_OfAnIdentity_UsesItsOwnIdleTimeout()
    {
        using TcpEchoServer echo = new();
        Guid device = AddDevice();
        await Issuer().IssueAsync(_accountId, device,
            Decision(ProxyIdentityDecision.Allow) with { Limits = new ProxyIdentityLimits(IdleTimeoutSeconds: 1) }, CancellationToken.None);

        await using IProxyStreamChannel channel = await StreamProxy(echo.Port).OpenStreamAsync(
            _accountId, device, ProxyProtocol.Tcp, Request("echo.lan.example", 7), CancellationToken.None);

        Assert.Null(await channel.ReceiveAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(ProxyStreamCloseCodes.IdleTimeout, channel.Closure!.CloseCode);
    }

    [Fact]
    public async Task Stream_OfAnIdentity_ToUdp53_IsDenied()
    {
        Guid device = AddDevice();
        await Decide(device, ProxyIdentityDecision.Allow);

        var ex = await Assert.ThrowsAsync<ProxyRequestException>(() => StreamProxy(1).OpenStreamAsync(
            _accountId, device, ProxyProtocol.Udp, Request("dns.lan.example", 53), CancellationToken.None));

        Assert.Equal(ProxyErrorCode.IdentityDenied, ex.ErrorCode);
    }

    [Fact]
    public async Task Stream_OfAnIdentity_ToAnIpv6Literal_IsDenied()
    {
        Guid device = AddDevice();
        await Decide(device, ProxyIdentityDecision.Allow);

        var ex = await Assert.ThrowsAsync<ProxyRequestException>(() => StreamProxy(1).OpenStreamAsync(
            _accountId, device, ProxyProtocol.Tcp, Request("2001:db8::7", 7), CancellationToken.None));

        Assert.Equal(ProxyErrorCode.IdentityDenied, ex.ErrorCode);
    }

    [Fact]
    public async Task Stream_OfAnIdentity_ToANameWithOnlyIpv6Answers_IsDenied()
    {
        Guid device = AddDevice();
        await Decide(device, ProxyIdentityDecision.Allow);

        var ex = await Assert.ThrowsAsync<ProxyRequestException>(() => StreamProxy(1, IPAddress.Parse("2001:db8::7")).OpenStreamAsync(
            _accountId, device, ProxyProtocol.Tcp, Request("v6only.lan.example", 7), CancellationToken.None));

        Assert.Equal(ProxyErrorCode.IdentityDenied, ex.ErrorCode);
        Assert.Contains(_db.AuditEntries, entry => entry.EventCode == "PROXY_IDENTITY_DENIED");
    }

    [Fact]
    public async Task Stream_OfAnIdentity_ToANameWithBothFamilies_KeepsIpv4()
    {
        using TcpEchoServer echo = new();
        Guid device = AddDevice();
        await Decide(device, ProxyIdentityDecision.Allow);

        await using IProxyStreamChannel channel = await StreamProxy(echo.Port, IPAddress.Parse("2001:db8::7"), IPAddress.Parse("10.0.0.7"))
            .OpenStreamAsync(_accountId, device, ProxyProtocol.Tcp, Request("dual.lan.example", 7), CancellationToken.None);

        Assert.Equal("10.0.0.7", channel.Remote.RemoteAddress);
    }

    [Fact]
    public async Task Stream_WithAnIdentityOfTheWrongShape_IsMalformed()
    {
        Guid device = AddDevice();

        var ex = await Assert.ThrowsAsync<ProxyRequestException>(() => StreamProxy(1).OpenStreamAsync(
            _accountId, device, ProxyProtocol.Tcp, Request("echo.lan.example", 7) with { Identity = "bad identity" }, CancellationToken.None));

        Assert.Equal(ProxyErrorCode.MalformedRequest, ex.ErrorCode);
        Assert.DoesNotContain(_db.AuditEntries, entry => entry.EventCode == "PROXY_IDENTITY_DENIED");
    }

    [Fact]
    public async Task Stream_WithAnIdentity_ButWithoutTheAppsGrant_IsRefusedWithGrantMissing()
    {
        Guid device = AddDevice();

        var ex = await Assert.ThrowsAsync<ProxyRequestException>(() => StreamProxy(1, new ProxyOptions { GrantedApps = [] })
            .OpenStreamAsync(_accountId, device, ProxyProtocol.Tcp, Request("echo.lan.example", 7), CancellationToken.None));

        Assert.Equal(ProxyErrorCode.GrantMissing, ex.ErrorCode);
    }

    // ── Audit read (ADR 0255 §3, ADR 0292 §10) ──────────────────────────────

    [Fact]
    public async Task Audit_ReturnsTheAppsIdentityEntries_NewestFirst_FilteredByIdentity()
    {
        DateTimeOffset now = _time.GetUtcNow();
        AddAudit("PROXY_TCP_OPEN", $$"""{"host":"a","port":7,"appId":"{{TestApp}}","identity":"{{Identity}}"}""", now.AddHours(-2));
        AddAudit("PROXY_IDENTITY_DENIED", $$"""{"appId":"{{TestApp}}","identity":"{{Identity}}","host":"b","port":7}""", now.AddHours(-1));
        AddAudit("PROXY_TCP_OPEN", $$"""{"host":"c","port":7,"appId":"{{TestApp}}","identity":"{{Identity}}x"}""", now);
        AddAudit("PROXY_TCP_OPEN", $$"""{"host":"d","port":7,"appId":"{{TestApp}}"}""", now);
        AddAudit("PROXY_TCP_OPEN", $$"""{"host":"e","port":7,"appId":"org.kazoos.other","identity":"{{Identity}}"}""", now);
        AddAudit("PROXY_TCP_OPEN", $$"""{"host":"f","port":7,"appId":"{{TestApp}}","identity":"{{Identity}}"}""", now.AddDays(-8));
        AddAudit("SYNC_PUSH", $$"""{"appId":"{{TestApp}}","identity":"{{Identity}}"}""", now);

        ProxyAuditResponse filtered = await AuditReader().ReadAsync(_accountId, TestApp, Identity, CancellationToken.None);
        ProxyAuditResponse all = await AuditReader().ReadAsync(_accountId, TestApp, null, CancellationToken.None);

        Assert.Equal(["PROXY_IDENTITY_DENIED", "PROXY_TCP_OPEN"], filtered.Entries.Select(entry => entry.EventCode));
        Assert.All(filtered.Entries, entry => Assert.Equal(Identity, entry.Identity));
        Assert.Equal(3, all.Entries.Count);
        Assert.Equal(Identity + "x", all.Entries[0].Identity);
    }

    [Fact]
    public async Task Audit_OfAnotherAccount_IsNotReturned()
    {
        _db.AuditEntries.Add(new AuditEntryEntity
        {
            AuditId = Guid.NewGuid(),
            AccountId = Guid.NewGuid(),
            EventCode = "PROXY_TCP_OPEN",
            OccurredUtc = _time.GetUtcNow(),
            Details = $$"""{"appId":"{{TestApp}}","identity":"{{Identity}}"}"""
        });
        _db.SaveChanges();

        ProxyAuditResponse response = await AuditReader().ReadAsync(_accountId, TestApp, Identity, CancellationToken.None);

        Assert.Empty(response.Entries);
    }

    [Fact]
    public async Task Audit_WithoutTheAppsGrant_IsRefused()
    {
        var ex = await Assert.ThrowsAsync<ProxyRequestException>(() => AuditReader(new ProxyOptions { GrantedApps = [] })
            .ReadAsync(_accountId, TestApp, null, CancellationToken.None));

        Assert.Equal(ProxyErrorCode.GrantMissing, ex.ErrorCode);
    }

    [Fact]
    public async Task Audit_WithAnIdentityOfTheWrongShape_IsMalformed()
    {
        var ex = await Assert.ThrowsAsync<ProxyRequestException>(() => AuditReader()
            .ReadAsync(_accountId, TestApp, "\"identity\"", CancellationToken.None));

        Assert.Equal(ProxyErrorCode.MalformedRequest, ex.ErrorCode);
    }

    [Fact]
    public async Task Audit_ReturnsAtMost1000Entries()
    {
        DateTimeOffset now = _time.GetUtcNow();
        for (int index = 0; index < ProxyAuditReader.MaxEntries + 5; index++)
        {
            _db.AuditEntries.Add(new AuditEntryEntity
            {
                AuditId = Guid.NewGuid(),
                AccountId = _accountId,
                EventCode = "PROXY_TCP_OPEN",
                OccurredUtc = now.AddSeconds(-index),
                Details = $$"""{"appId":"{{TestApp}}","identity":"{{Identity}}"}"""
            });
        }

        _db.SaveChanges();

        ProxyAuditResponse response = await AuditReader().ReadAsync(_accountId, TestApp, Identity, CancellationToken.None);

        Assert.Equal(ProxyAuditReader.MaxEntries, response.Entries.Count);
        Assert.Equal(now, response.Entries[0].OccurredUtc);
    }

    // ── Contracts ───────────────────────────────────────────────────────────

    [Theory]
    [InlineData(ProxyErrorCode.IdentityDenied, ProxyStreamCloseCodes.IdentityDenied)]
    [InlineData(ProxyErrorCode.IdentityUndecided, ProxyStreamCloseCodes.IdentityUndecided)]
    [InlineData(ProxyErrorCode.GrantMissing, ProxyStreamCloseCodes.Rejected)]
    public void CloseCode_OfARefusal_FollowsItsErrorCode(string errorCode, int closeCode)
    {
        Assert.Equal(closeCode, ProxyStreamCloseCodes.OfRefusal(errorCode));
        Assert.True(ProxyStreamCloseCodes.IsRefusal(closeCode));
    }

    [Theory]
    [InlineData("bottle:office:explorer.exe", true)]
    [InlineData("a-b_c.d:e", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("with space", false)]
    [InlineData("quote\"", false)]
    public void Identity_Shape_IsChecked(string? identity, bool valid) =>
        Assert.Equal(valid, ProxyIdentities.IsValid(identity));

    [Fact]
    public void Identity_LongerThan128Characters_IsRefused() =>
        Assert.False(ProxyIdentities.IsValid(new string('a', ProxyIdentities.MaxLength + 1)));

    // ── Helpers ─────────────────────────────────────────────────────────────

    private static ProxyGrantIssueRequest Decision(ProxyIdentityDecision decision, IReadOnlyList<string>? scope = null) =>
        new(TestApp, "root", null)
        {
            Identity = Identity,
            Decision = decision,
            Scope = scope,
            Until = ProxyIdentityDuration.Always
        };

    private Task<ProxyGrantIssued> Decide(Guid device, ProxyIdentityDecision decision, IReadOnlyList<string>? scope = null) =>
        Issuer().IssueAsync(_accountId, device, Decision(decision, scope), CancellationToken.None);

    private static ProxyStreamRequest Request(string host, int port) => new(host, port, TestApp) { Identity = Identity };

    private ProxyGrantIssuer Issuer(ProxyOptions? options = null)
    {
        ProxyRelayPolicy policy = Policy(options);
        return new ProxyGrantIssuer(policy, _db, _audit, IdentityStore(policy));
    }

    private ProxyIdentityStore Store() => IdentityStore(Policy(null));

    private ProxyIdentityStore IdentityStore(ProxyRelayPolicy policy) =>
        new(policy, _db, new ProxyGrantAuthority(policy, _db), _audit, _time);

    private ProxyAuditReader AuditReader(ProxyOptions? options = null) =>
        new(_db, new ProxyGrantAuthority(Policy(options), _db), _time);

    /// <summary>A relay whose DNS answers <paramref name="addresses"/> (10.0.0.7 by default) and whose sockets land on a loopback echo.</summary>
    private ProxyService StreamProxy(int echoPort, params IPAddress[] addresses) => StreamProxy(echoPort, null, addresses);

    private ProxyService StreamProxy(int echoPort, ProxyOptions? options, params IPAddress[] addresses)
    {
        options ??= new ProxyOptions();
        options.AllowPrivateNetworks = true;
        options.AllowAllPorts = true;
        ProxyRelayPolicy policy = Policy(options);
        return new ProxyService(new FakeHttpClientFactory(_handler), _audit, _db,
            new FakeProxyAddressResolver(addresses.Length == 0 ? [IPAddress.Parse("10.0.0.7")] : addresses),
            _pin, new FakeProxyTcpConnector(),
            new LoopbackStreamConnector(echoPort),
            policy,
            identities: IdentityStore(policy),
            time: _time);
    }

    private static ProxyRelayPolicy Policy(ProxyOptions? options)
    {
        options ??= new ProxyOptions();
        options.GrantedApps ??= [TestApp];
        return ProxyRelayPolicy.From(options);
    }

    private Guid AddDevice()
    {
        Guid device = Guid.NewGuid();
        _db.Devices.Add(new DeviceEntity
        {
            DeviceId = device,
            AccountId = _accountId,
            DeviceName = "Identity test device",
            DeviceFingerprint = Guid.NewGuid().ToString("N"),
            RegisteredUtc = DateTimeOffset.UtcNow
        });
        _db.SaveChanges();
        return device;
    }

    private void AddAudit(string eventCode, string details, DateTimeOffset occurredUtc)
    {
        _db.AuditEntries.Add(new AuditEntryEntity
        {
            AuditId = Guid.NewGuid(),
            AccountId = _accountId,
            EventCode = eventCode,
            OccurredUtc = occurredUtc,
            Details = details
        });
        _db.SaveChanges();
    }

    private static async Task<byte[]> ReadAtLeastAsync(IProxyStreamChannel channel, int count)
    {
        List<byte> bytes = [];
        while (bytes.Count < count)
        {
            byte[]? chunk = await channel.ReceiveAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.NotNull(chunk);
            bytes.AddRange(chunk);
        }

        return [.. bytes];
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 100 && !condition(); attempt++)
        {
            await Task.Delay(50);
        }

        Assert.True(condition());
    }

    /// <summary>A clock the test moves by hand.</summary>
    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
