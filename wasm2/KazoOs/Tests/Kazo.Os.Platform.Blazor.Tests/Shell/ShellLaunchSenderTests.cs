using Kazo.Os.App.Abstractions;
using Kazo.Os.App.Abstractions.Policy;
using Kazo.Os.Platform.Blazor.Shell;
using Kazo.Os.Simulation.Abstractions.Notifications;
using Kazo.Os.Simulation.Abstractions.Sessions;

namespace Kazo.Os.Platform.Blazor.Tests.Shell;

/// <summary>ADR 0253 §1 and ADR 0291 (342 A): the senders the desktop shell marks on its own launches.</summary>
public sealed class ShellLaunchSenderTests
{
    private static readonly AuthenticatedPrincipal Alice = CreatePrincipal();

    [Fact]
    public void The_start_menu_and_the_desktop_send_as_the_shell()
    {
        Assert.Equal(
            new KazoIntentSender("org.kazoos.shell", Alice.UserId.ToString(), KazoIntentSenderKind.Desktop),
            ShellLaunchSender.Desktop(Alice));
    }

    [Fact]
    public void A_notification_action_is_sent_by_the_app_that_posted_it()
    {
        Notification notification = new(
            NotificationId.FromGuid(Guid.NewGuid()),
            Alice.UserId,
            "org.example.mail",
            NotificationSeverity.Information,
            "Title",
            "Message",
            [new NotificationAction("open", "Open")],
            DateTimeOffset.UnixEpoch,
            expiresAtUtc: null);

        Assert.Equal(
            new KazoIntentSender("org.example.mail", Alice.UserId.ToString(), KazoIntentSenderKind.Notification),
            ShellLaunchSender.FromNotification(Alice, notification));
    }

    private static AuthenticatedPrincipal CreatePrincipal()
    {
        LocalGroupId group = LocalGroupId.FromGuid(Guid.NewGuid());
        return new AuthenticatedPrincipal(
            SessionId.FromGuid(Guid.NewGuid()),
            LocalUserId.FromGuid(Guid.NewGuid()),
            LocalLoginName.Parse("alice"),
            "Alice",
            AppAuthority.User,
            group,
            [group],
            InstallationId.FromGuid(Guid.NewGuid()),
            DeviceId.FromGuid(Guid.NewGuid()),
            DateTimeOffset.UnixEpoch);
    }
}
