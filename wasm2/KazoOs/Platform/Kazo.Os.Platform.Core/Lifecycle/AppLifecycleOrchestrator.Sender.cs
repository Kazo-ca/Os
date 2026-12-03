using Kazo.Os.App.Abstractions;
using Microsoft.Extensions.Logging;

namespace Kazo.Os.Platform.Core.Lifecycle;

/// <summary>
/// The sender marked by the OS on every launch (ADR 0253, adjusted by ADR 0291): filled in when the
/// request has none, copied onto its intent, and written to <c>/var/log/syslog</c>. It is for the
/// logs only: nothing here, nor anywhere in the launch path, reads it to grant or refuse anything.
/// </summary>
public sealed partial class AppLifecycleOrchestrator
{
    /// <summary>
    /// Gives <paramref name="request"/> its sender: the one set by the part of the OS that received the
    /// request, or <see cref="KazoIntentSenderKind.System"/> for a launch the OS makes on its own; and
    /// marks the request's intent with the same sender, so the process and its intent never disagree.
    /// </summary>
    /// <param name="request">The launch request.</param>
    /// <returns>The request, with <see cref="AppLaunchRequest.Sender"/> set.</returns>
    internal static AppLaunchRequest MarkSender(AppLaunchRequest request)
    {
        KazoIntentSender sender = request.Sender ?? new KazoIntentSender(
            KazoIntentSender.SystemAppId, request.Principal.UserId.ToString(), KazoIntentSenderKind.System);
        AppIntentDelivery? intent = request.Intent is { } delivery && !Equals(delivery.Sender, sender)
            ? delivery with { Sender = sender }
            : request.Intent;
        return request with { Sender = sender, Intent = intent };
    }

    /// <summary>
    /// Gets whether a launch is written to <c>/var/log/syslog</c> (ADR 0291, 343 A): every launch but a
    /// command started by a shell with no program, so that <c>ls</c> or a pipeline stage does not fill
    /// the log while a window, a service or <c>./x.exe</c> (ADR 0251) is recorded.
    /// </summary>
    /// <param name="kind">Kind of the launched app.</param>
    /// <param name="request">The marked request.</param>
    internal static bool IsLogged(AppKind kind, AppLaunchRequest request) =>
        !(kind == AppKind.Terminal
          && request.Sender?.Kind == KazoIntentSenderKind.Shell
          && request.Program is null);

    /// <summary>
    /// Writes <c>apps: launched &lt;app&gt; by &lt;kind&gt;:&lt;appId&gt; user=&lt;id&gt;</c> (ADR 0253 §2), or
    /// <c>activated</c> when a running single instance received the request instead.
    /// </summary>
    private void LogLaunch(AppManifest manifest, AppLaunchRequest request, bool activated)
    {
        if (request.Sender is not { } sender || !IsLogged(manifest.Kind, request))
        {
            return;
        }

        _logger.LogInformation(
            "apps: {Verb} {AppId} by {Sender} user={UserId}",
            activated ? "activated" : "launched",
            manifest.Id,
            sender.ToString(),
            request.Principal.UserId.ToString());
    }
}
