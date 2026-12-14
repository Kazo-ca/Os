using Kazo.Os.App.Abstractions;
using Kazo.Os.App.Abstractions.Policy;
using Kazo.Os.Platform.Core.Lifecycle;
using Kazo.Os.Simulation.Abstractions.Sessions;

namespace Kazo.Os.Platform.Core.Tests.Lifecycle;

/// <summary>ADR 0253 §1-2 and ADR 0291 (342 A, 343 A): the sender the orchestrator marks and logs.</summary>
public sealed class LaunchSenderTests
{
    private readonly AuthenticatedPrincipal _alice = Principal("alice");

    [Fact]
    public void A_request_with_no_sender_is_marked_as_the_system()
    {
        AppLaunchRequest marked = AppLifecycleOrchestrator.MarkSender(new AppLaunchRequest("org.kazoos.notepad", _alice, []));

        Assert.Equal(
            new KazoIntentSender(KazoIntentSender.SystemAppId, _alice.UserId.ToString(), KazoIntentSenderKind.System),
            marked.Sender);
        Assert.Null(marked.Intent);
    }

    [Fact]
    public void The_intent_of_a_request_receives_its_sender()
    {
        KazoIntentSender sender = new(KazoIntentSender.ShellAppId, _alice.UserId.ToString(), KazoIntentSenderKind.Desktop);
        AppLaunchRequest request = new(
            "org.kazoos.desktop", _alice, [], Intent: new AppIntentDelivery("org.kazoos.desktop.shortcut", SenderAppId: "org.forged"))
        {
            Sender = sender,
        };

        AppLaunchRequest marked = AppLifecycleOrchestrator.MarkSender(request);

        Assert.Equal(sender, marked.Intent!.Sender);
        // The sender's app wins over the one given with the intent (ADR 0253 §3).
        Assert.Equal(KazoIntentSender.ShellAppId, marked.Intent.SenderAppId);
    }

    [Fact]
    public void An_intent_always_carries_the_sender_of_its_request()
    {
        KazoIntentSender requestSender = new("org.kazoos.file-explorer", _alice.UserId.ToString(), KazoIntentSenderKind.Desktop);
        KazoIntentSender other = new("org.example.forged", _alice.UserId.ToString(), KazoIntentSenderKind.System);
        AppLaunchRequest request = new(
            "org.kazoos.notepad", _alice, [], Intent: new AppIntentDelivery(AppIntentIds.EditFile) { Sender = other })
        {
            Sender = requestSender,
        };

        AppLaunchRequest marked = AppLifecycleOrchestrator.MarkSender(request);

        Assert.Equal(requestSender, marked.Intent!.Sender);
        Assert.Equal(requestSender, marked.Sender);
    }

    [Theory]
    [InlineData(AppKind.Terminal, KazoIntentSenderKind.Shell, false)]
    [InlineData(AppKind.Terminal, KazoIntentSenderKind.App, true)]
    [InlineData(AppKind.Window, KazoIntentSenderKind.Shell, true)]
    [InlineData(AppKind.Service, KazoIntentSenderKind.System, true)]
    [InlineData(AppKind.Window, KazoIntentSenderKind.Notification, true)]
    public void Only_a_command_of_a_shell_is_left_out_of_the_log(AppKind kind, KazoIntentSenderKind senderKind, bool logged)
    {
        AppLaunchRequest request = new("org.test.app", _alice, []) { Sender = new KazoIntentSender("org.test.from", "4d2c", senderKind) };

        Assert.Equal(logged, AppLifecycleOrchestrator.IsLogged(kind, request));
    }

    [Theory]
    [InlineData(KazoIntentSenderKind.App, "app")]
    [InlineData(KazoIntentSenderKind.Shell, "shell")]
    [InlineData(KazoIntentSenderKind.Desktop, "desktop")]
    [InlineData(KazoIntentSenderKind.Notification, "notification")]
    [InlineData(KazoIntentSenderKind.System, "system")]
    public void A_kind_is_written_and_read_back_by_its_name(KazoIntentSenderKind kind, string name)
    {
        KazoIntentSender sender = new("org.test.from", "4d2c", kind);

        Assert.Equal(name, sender.KindName);
        Assert.Equal($"{name}:org.test.from", sender.ToString());
        Assert.True(KazoIntentSender.TryParseKind(name, out KazoIntentSenderKind read));
        Assert.Equal(kind, read);
        Assert.False(KazoIntentSender.TryParseKind("root", out _));
    }

    private static AuthenticatedPrincipal Principal(string login)
    {
        LocalGroupId group = LocalGroupId.FromGuid(Guid.NewGuid());
        return new AuthenticatedPrincipal(
            SessionId.FromGuid(Guid.NewGuid()),
            LocalUserId.FromGuid(Guid.NewGuid()),
            LocalLoginName.Parse(login),
            login,
            AppAuthority.User,
            group,
            [group],
            InstallationId.FromGuid(Guid.NewGuid()),
            DeviceId.FromGuid(Guid.NewGuid()),
            DateTimeOffset.UnixEpoch);
    }
}
