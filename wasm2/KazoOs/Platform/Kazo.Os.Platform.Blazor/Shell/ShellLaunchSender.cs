using Kazo.Os.App.Abstractions;
using Kazo.Os.Simulation.Abstractions.Notifications;
using Kazo.Os.Simulation.Abstractions.Sessions;

namespace Kazo.Os.Platform.Blazor.Shell;

/// <summary>
/// The senders the desktop shell marks on the launches it makes itself (ADR 0253 §1, ADR 0291 342 A):
/// the Start menu, the taskbar, the mobile home screen and the desktop are the user's gesture on a
/// surface of the OS, which is not an app; a notification's action is sent by the app that posted it.
/// </summary>
internal static class ShellLaunchSender
{
    /// <summary>A launch from the shell's own surfaces: <c>desktop:org.kazoos.shell</c>.</summary>
    /// <param name="principal">The session user.</param>
    public static KazoIntentSender Desktop(AuthenticatedPrincipal principal) =>
        new(KazoIntentSender.ShellAppId, principal.UserId.ToString(), KazoIntentSenderKind.Desktop);

    /// <summary>A launch from a notification's action: <c>notification:&lt;the app that posted it&gt;</c>.</summary>
    /// <param name="principal">The session user.</param>
    /// <param name="notification">The notification whose action was chosen.</param>
    public static KazoIntentSender FromNotification(AuthenticatedPrincipal principal, Notification notification) =>
        new(notification.SourceAppId, principal.UserId.ToString(), KazoIntentSenderKind.Notification);
}
