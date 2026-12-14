using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using Kazo.Os.Platform.Core.ServerConnection;
using Kazo.Os.Server.Contracts.Proxy;
using Kazo.Os.Server.Data;
using Kazo.Os.Server.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Kazo.Os.Server.Tests;

/// <summary>
/// The TCP/UDP stream relay through the real server composition (ADR 0102 §2, §3): the WebSocket
/// routes, the access_token query parameter, and the browser client (<see cref="HttpProxyClient"/>)
/// on the other end, including a refusal reported as a close code.
/// </summary>
[Collection(ServerEnvironmentCollection.Name)]
public sealed class ProxyStreamEndpointTests : IAsyncLifetime
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"kazoos-relay-{Guid.NewGuid():N}.db");
    private readonly TcpEchoServer _tcpEcho = new();
    private readonly UdpEchoServer _udpEcho = new();
    private string? _previousConnectionString;
    private RelayApplicationFactory? _factory;
    private string _accessToken = string.Empty;

    public async Task InitializeAsync()
    {
        _previousConnectionString = Environment.GetEnvironmentVariable("KAZOOS_ConnectionStrings__KazoOsDb");
        Environment.SetEnvironmentVariable("KAZOOS_ConnectionStrings__KazoOsDb", $"Data Source={_databasePath}");
        _factory = new RelayApplicationFactory(_tcpEcho.Port, _udpEcho.Port);

        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        KazoOsServerDbContext db = scope.ServiceProvider.GetRequiredService<KazoOsServerDbContext>();
        Guid accountId = Guid.NewGuid();
        Guid deviceId = Guid.NewGuid();
        db.Accounts.Add(new AccountEntity { AccountId = accountId, Username = "relay-owner", PasswordHash = "h", Salt = "s", CreatedUtc = DateTimeOffset.UtcNow });
        db.Devices.Add(new DeviceEntity { DeviceId = deviceId, AccountId = accountId, DeviceName = "relay", DeviceFingerprint = "fp-relay", RegisteredUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        (_accessToken, _) = await _factory.Services.GetRequiredService<ITokenService>().IssueAccessTokenAsync(accountId, deviceId, CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        _tcpEcho.Dispose();
        _udpEcho.Dispose();
        Environment.SetEnvironmentVariable("KAZOOS_ConnectionStrings__KazoOsDb", _previousConnectionString);
    }

    [Fact]
    public async Task TcpStream_OverTheWebSocket_RoundTripsBytes()
    {
        await using IProxyStreamChannel channel = await Client().OpenStreamAsync(
            ServerUrl, _accessToken, ProxyProtocol.Tcp, new ProxyStreamRequest("echo.example.com", 7, "org.kazoos.test"));

        await channel.SendAsync(Encoding.ASCII.GetBytes("GET / HTTP/1.0\r\n\r\n"));
        byte[]? echoed = await channel.ReceiveAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("93.184.216.34", channel.Remote.RemoteAddress);
        Assert.Equal("GET / HTTP/1.0\r\n\r\n", Encoding.ASCII.GetString(echoed!));
    }

    [Fact]
    public async Task UdpStream_OverTheWebSocket_RoundTripsOneDatagram()
    {
        await using IProxyStreamChannel channel = await Client().OpenStreamAsync(
            ServerUrl, _accessToken, ProxyProtocol.Udp, new ProxyStreamRequest("dns.example.com", 53, "org.kazoos.test"));

        await channel.SendAsync(Encoding.ASCII.GetBytes("dns?"));
        byte[]? datagram = await channel.ReceiveAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("dns?", Encoding.ASCII.GetString(datagram!));
    }

    [Fact]
    public async Task Refusal_ReachesTheClient_AsACloseCodeWithItsErrorCode()
    {
        var ungranted = await Assert.ThrowsAsync<ProxyStreamException>(() => Client().OpenStreamAsync(
            ServerUrl, _accessToken, ProxyProtocol.Tcp, new ProxyStreamRequest("echo.example.com", 7, "org.example.unknown")));
        var blockedPort = await Assert.ThrowsAsync<ProxyStreamException>(() => Client().OpenStreamAsync(
            ServerUrl, _accessToken, ProxyProtocol.Tcp, new ProxyStreamRequest("echo.example.com", 22, "org.kazoos.test")));

        Assert.Equal(ProxyErrorCode.GrantMissing, ungranted.ErrorCode);
        Assert.Equal(ProxyErrorCode.BlockedPort, blockedPort.ErrorCode);
    }

    // ── ADR 0255, ADR 0292: flow identities of a Feature ────────────────────

    [Fact]
    public async Task FlowIdentity_Undecided_ClosesWith4004_AndTheClientReadsItsCode()
    {
        WebSocketCloseStatus? status = await RawCloseStatusAsync("echo.example.com", 7, FlowIdentity);
        var undecided = await Assert.ThrowsAsync<ProxyStreamException>(() => Client().OpenStreamAsync(
            ServerUrl, _accessToken, ProxyProtocol.Tcp, IdentityRequest("echo.example.com")));

        Assert.Equal(ProxyStreamCloseCodes.IdentityUndecided, (int?)status);
        Assert.Equal(ProxyErrorCode.IdentityUndecided, undecided.ErrorCode);
    }

    [Fact]
    public async Task FlowIdentity_Decided_OpensItsTarget_AndClosesWith4003_ForAnother()
    {
        using HttpClient http = _factory!.CreateClient();
        ProxyGrantIssued issued = await Client(http).IssueGrantAsync(ServerUrl, _accessToken,
            new ProxyGrantIssueRequest("org.kazoos.test", "root", null)
            {
                Identity = FlowIdentity,
                Decision = ProxyIdentityDecision.Allow,
                Scope = ["echo.example.com:7"],
                Until = ProxyIdentityDuration.Always
            });

        await using (IProxyStreamChannel channel = await Client().OpenStreamAsync(
            ServerUrl, _accessToken, ProxyProtocol.Tcp, IdentityRequest("echo.example.com")))
        {
            await channel.SendAsync(Encoding.ASCII.GetBytes("ok"));
            Assert.Equal("ok", Encoding.ASCII.GetString((await channel.ReceiveAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)))!));
        }

        WebSocketCloseStatus? status = await RawCloseStatusAsync("other.example.com", 7, FlowIdentity);
        var denied = await Assert.ThrowsAsync<ProxyStreamException>(() => Client().OpenStreamAsync(
            ServerUrl, _accessToken, ProxyProtocol.Tcp, IdentityRequest("other.example.com")));

        Assert.True(issued.Changed);
        Assert.Equal(ProxyStreamCloseCodes.IdentityDenied, (int?)status);
        Assert.Equal(ProxyErrorCode.IdentityDenied, denied.ErrorCode);
    }

    [Fact]
    public async Task AuditRoute_ReturnsTheIdentitysEntries_AndRefusesAnUngrantedApp()
    {
        await Assert.ThrowsAsync<ProxyStreamException>(() => Client().OpenStreamAsync(
            ServerUrl, _accessToken, ProxyProtocol.Tcp, IdentityRequest("echo.example.com")));
        using HttpClient http = _factory!.CreateClient();

        ProxyAuditResponse audit = await Client(http).ReadAuditAsync(ServerUrl, _accessToken, "org.kazoos.test", FlowIdentity);
        var ungranted = await Assert.ThrowsAsync<ServerConnectionException>(() => Client(http).ReadAuditAsync(
            ServerUrl, _accessToken, "org.example.unknown", null));

        ProxyAuditEntry entry = Assert.Single(audit.Entries);
        Assert.Equal("PROXY_IDENTITY_DENIED", entry.EventCode);
        Assert.Equal(FlowIdentity, entry.Identity);
        Assert.Equal(ProxyErrorCode.GrantMissing, ungranted.ProxyErrorCode);
    }

    [Fact]
    public async Task AccessTokenInTheQuery_IsAcceptedOnlyOnTheStreamRoutes()
    {
        using HttpClient http = _factory!.CreateClient();

        using HttpResponseMessage policy = await http.GetAsync($"/api/proxy/policy?{ProxyStreamRoutes.AccessTokenParameter}={_accessToken}");
        using HttpResponseMessage notUpgrade = await http.GetAsync($"/{ProxyStreamRoutes.TcpPath}?{ProxyStreamRoutes.AccessTokenParameter}={_accessToken}");
        using HttpResponseMessage anonymous = await http.GetAsync($"/{ProxyStreamRoutes.TcpPath}");

        Assert.Equal(HttpStatusCode.Unauthorized, policy.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, notUpgrade.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task PolicyEndpoint_ReportsTheConfiguredPolicy()
    {
        using HttpClient http = _factory!.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);

        ProxyPolicyResponse policy = await Client(http).GetPolicyAsync(ServerUrl, _accessToken);

        Assert.True(policy.Enabled);
        Assert.Equal([7], policy.TcpPorts!);
        Assert.Contains("org.kazoos.test", policy.GrantedApps!);
    }

    private static Uri ServerUrl => new("http://localhost/");

    private const string FlowIdentity = "bottle:office:explorer.exe";

    private static ProxyStreamRequest IdentityRequest(string host) =>
        new(host, 7, "org.kazoos.test") { Identity = FlowIdentity };

    /// <summary>Opens the TCP route with a raw WebSocket and returns the close status of a refused stream.</summary>
    private async Task<WebSocketCloseStatus?> RawCloseStatusAsync(string host, int port, string identity)
    {
        WebSocketClient sockets = _factory!.Server.CreateWebSocketClient();
        Uri uri = new($"ws://localhost/{ProxyStreamRoutes.TcpPath}?{ProxyStreamRoutes.HostParameter}={host}"
            + $"&{ProxyStreamRoutes.PortParameter}={port}&{ProxyStreamRoutes.AppIdParameter}=org.kazoos.test"
            + $"&{ProxyStreamRoutes.IdentityParameter}={Uri.EscapeDataString(identity)}"
            + $"&{ProxyStreamRoutes.AccessTokenParameter}={Uri.EscapeDataString(_accessToken)}");
        using WebSocket socket = await sockets.ConnectAsync(uri, CancellationToken.None);
        WebSocketReceiveResult result = await socket.ReceiveAsync(new byte[1024], CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(WebSocketMessageType.Close, result.MessageType);
        return result.CloseStatus;
    }

    private HttpProxyClient Client(HttpClient? http = null)
    {
        WebSocketClient sockets = _factory!.Server.CreateWebSocketClient();
        return new HttpProxyClient(
            http ?? _factory.CreateClient(),
            async (uri, cancellationToken) => await sockets.ConnectAsync(uri, cancellationToken));
    }

    private sealed class RelayApplicationFactory(int tcpEchoPort, int udpEchoPort) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ProxyRelayPolicy>();
                services.AddSingleton(ProxyRelayPolicy.From(new ProxyOptions
                {
                    GrantedApps = ["org.kazoos.test"],
                    Tcp = new ProxyPortOptions { AllowedPorts = [7] },
                    Udp = new ProxyPortOptions { AllowedPorts = [53] }
                }));
                services.RemoveAll<IProxyAddressResolver>();
                services.AddSingleton<IProxyAddressResolver>(new FakeProxyAddressResolver(IPAddress.Parse("93.184.216.34")));
                services.RemoveAll<IProxyStreamConnector>();
                services.AddSingleton<IProxyStreamConnector>(new ProtocolLoopbackConnector(tcpEchoPort, udpEchoPort));
            });
        }
    }

    /// <summary>Sends TCP streams to the TCP echo and UDP sockets to the UDP echo.</summary>
    private sealed class ProtocolLoopbackConnector(int tcpPort, int udpPort) : IProxyStreamConnector
    {
        public Task<System.Net.Sockets.Socket> ConnectAsync(ProxyProtocol protocol, IPAddress address, int port, CancellationToken cancellationToken) =>
            new SocketProxyStreamConnector().ConnectAsync(protocol, IPAddress.Loopback, protocol == ProxyProtocol.Udp ? udpPort : tcpPort, cancellationToken);
    }
}
