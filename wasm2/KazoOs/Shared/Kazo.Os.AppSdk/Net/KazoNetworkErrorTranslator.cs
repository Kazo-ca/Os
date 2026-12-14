using System.Net.Http;
using System.Net.Sockets;
using Kazo.Os.Simulation.Abstractions.Gateways;

namespace Kazo.Os.AppSdk.Net;

/// <summary>
/// Turns gateway outcomes into the exceptions the matching <c>System.Net</c> API throws, so code
/// written for .NET reads the same against Kazo OS.
/// </summary>
internal static class KazoNetworkErrorTranslator
{
    /// <summary>Gets the ambient app's network gateway.</summary>
    public static IAppNetworkGateway Gateway => KazoExecutionContext.Current.Network;

    /// <summary>The <see cref="SocketError"/> a socket API reports for <paramref name="error"/>.</summary>
    public static SocketError ToSocketError(KazoNetworkError error) => error switch
    {
        KazoNetworkError.HostNotFound or KazoNetworkError.RelayNoServer or KazoNetworkError.RelayDisabled
            or KazoNetworkError.RelayGrantPending => SocketError.HostNotFound,
        KazoNetworkError.HostUnreachable => SocketError.HostUnreachable,
        KazoNetworkError.ConnectionRefused => SocketError.ConnectionRefused,
        KazoNetworkError.ConnectionFailed or KazoNetworkError.TimedOut => SocketError.TimedOut,
        KazoNetworkError.BlockedByAdministrator or KazoNetworkError.RelayIdentityDenied
            or KazoNetworkError.RelayIdentityUndecided => SocketError.AccessDenied,
        _ => SocketError.SocketError
    };

    /// <summary>
    /// Returns the value, or throws the <see cref="SocketException"/> of a DNS or socket API. A
    /// refusal of the Kazo server's relay throws <see cref="KazoRelayException"/> with the
    /// <see cref="SocketError"/> earlier versions threw (ADR 0278 §2): <see cref="SocketError.HostNotFound"/>,
    /// or <see cref="SocketError.ConnectionRefused"/> for a port the operator blocks.
    /// </summary>
    public static T UnwrapSocket<T>(KazoNetworkResult<T> result)
    {
        if (result.Succeeded)
        {
            return result.Value!;
        }

        throw result.Error switch
        {
            KazoNetworkError.RelayNoServer or KazoNetworkError.RelayDisabled or KazoNetworkError.RelayGrantPending =>
                new KazoRelayException(result.Error, SocketError.HostNotFound, result.Message),
            KazoNetworkError.BlockedByAdministrator =>
                new KazoRelayException(result.Error, SocketError.ConnectionRefused, result.Message),
            // ADR 0255 §2: a refusal of a Feature's flow identity is an access refusal (EACCES).
            KazoNetworkError.RelayIdentityDenied or KazoNetworkError.RelayIdentityUndecided =>
                new KazoRelayException(result.Error, SocketError.AccessDenied, result.Message),
            _ => new SocketException((int)ToSocketError(result.Error))
        };
    }

    /// <summary>
    /// Returns the value of a call made to the relay itself (a decision, the audit, ADR 0255), or
    /// throws <see cref="KazoRelayException"/> with the reason.
    /// </summary>
    public static T UnwrapRelay<T>(KazoNetworkResult<T> result)
    {
        if (result.Succeeded)
        {
            return result.Value!;
        }

        throw new KazoRelayException(result.Error, ToSocketError(result.Error), result.Message);
    }

    /// <summary>Returns the value, or throws <see cref="KazoHttpRequestException"/> as <c>HttpClient</c> does.</summary>
    public static T UnwrapHttp<T>(KazoNetworkResult<T> result, Uri requestUri)
    {
        if (result.Succeeded)
        {
            return result.Value!;
        }

        HttpRequestError httpError = result.Error switch
        {
            // ADR 0278 §2: each relay refusal keeps the HttpRequestError it had before (no server was
            // "host not found", a refusal of the operator a connection error).
            KazoNetworkError.HostNotFound or KazoNetworkError.RelayNoServer => HttpRequestError.NameResolutionError,
            KazoNetworkError.TooManyRedirects => HttpRequestError.Unknown,
            _ => HttpRequestError.ConnectionError
        };
        string message = result.Message ?? result.Error switch
        {
            KazoNetworkError.HostNotFound => $"Could not resolve host: {requestUri.Host}",
            KazoNetworkError.TooManyRedirects => "Maximum (10) redirects followed",
            KazoNetworkError.TimedOut => $"Connection to {requestUri.Host} timed out",
            KazoNetworkError.BlockedByAdministrator => $"Access to {requestUri.Host} is blocked by the administrator",
            KazoNetworkError.RelayNoServer => $"Could not resolve host: {requestUri.Host} (no Kazo server is connected to relay it)",
            KazoNetworkError.RelayDisabled => $"Access to {requestUri.Host} is blocked: the Kazo server's relay is turned off",
            KazoNetworkError.RelayGrantPending => $"Access to {requestUri.Host} is blocked: the Kazo server has not received this app's permission yet",
            _ => $"Failed to connect to {requestUri.Host}"
        };
        throw new KazoHttpRequestException(result.Error, httpError, message);
    }

    /// <summary>Runs a gateway call and maps a capability denial to <see cref="UnauthorizedAccessException"/>.</summary>
    public static async ValueTask<T> CallAsync<T>(Func<IAppNetworkGateway, ValueTask<T>> call)
    {
        IAppNetworkGateway gateway = Gateway;
        try
        {
            return await call(gateway).ConfigureAwait(false);
        }
        catch (AppGatewayAccessDeniedException denied)
        {
            throw new UnauthorizedAccessException(
                $"The app does not hold the '{denied.Capability}' capability needed for this network call.", denied);
        }
    }
}
