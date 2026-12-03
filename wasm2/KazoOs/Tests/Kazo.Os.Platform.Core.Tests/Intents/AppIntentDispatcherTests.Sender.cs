using Kazo.Os.App.Abstractions;
using Kazo.Os.App.Abstractions.Policy;
using Kazo.Os.Platform.Core.Intents;
using Kazo.Os.Simulation.Abstractions.Sessions;

namespace Kazo.Os.Platform.Core.Tests.Intents;

/// <summary>ADR 0253 and ADR 0291 (341 A): the OS marks the sender of a launch and of a file opening.</summary>
public sealed partial class AppIntentDispatcherTests
{
    private const string SenderTestCallerId = "org.test.caller";

    [Fact]
    public async Task A_launch_asked_by_an_app_carries_that_app_as_its_sender()
    {
        Fixture fixture = new(NotepadManifest());
        AuthenticatedPrincipal principal = await fixture.LoginAsync();
        fixture.Grant(SenderTestCallerId, principal, AppCapabilities.AppsLaunch);
        AppIntentRequest request = new(
            Guid.NewGuid(), SenderTestCallerId, principal.UserId.ToString(), new LaunchAppIntent("org.kazoos.notepad", []));

        AppIntentDispatchResult result = await fixture.Dispatcher.DispatchAsync(request, principal);

        Assert.Equal(AppIntentDispatchStatus.Dispatched, result.Status);
        Assert.Equal(
            new KazoIntentSender(SenderTestCallerId, principal.UserId.ToString(), KazoIntentSenderKind.App),
            result.Context!.Sender);
        // A plain launch still has no intent (ADR 0291, 340 A).
        Assert.Null(result.Context.Intent);
    }

    [Fact]
    public async Task A_from_argument_does_not_change_the_sender()
    {
        Fixture fixture = new(NotepadManifest());
        AuthenticatedPrincipal principal = await fixture.LoginAsync();
        fixture.Grant(SenderTestCallerId, principal, AppCapabilities.AppsLaunch);
        AppIntentRequest request = new(
            Guid.NewGuid(), SenderTestCallerId, principal.UserId.ToString(),
            new LaunchAppIntent("org.kazoos.notepad", ["--from=org.kazoos.shell", "--sender=desktop"]));

        AppIntentDispatchResult result = await fixture.Dispatcher.DispatchAsync(request, principal);

        Assert.Equal(SenderTestCallerId, result.Context!.Sender!.AppId);
        Assert.Equal(KazoIntentSenderKind.App, result.Context.Sender.Kind);
    }

    [Fact]
    public async Task A_file_opened_from_the_file_manager_is_marked_desktop()
    {
        Fixture fixture = new(NotepadManifest());
        AuthenticatedPrincipal principal = await fixture.LoginAsync();
        fixture.Grant("org.kazoos.file-explorer", principal, AppCapabilities.AppsLaunch);
        AppIntentRequest request = new(
            Guid.NewGuid(), "org.kazoos.file-explorer", principal.UserId.ToString(),
            new OpenFileIntent(VirtualPath.Parse("/home/alice/notes.txt"), FileIntentAction.Open));

        AppIntentDispatchResult result = await fixture.Dispatcher.DispatchAsync(request, principal);

        Assert.Equal(AppIntentDispatchStatus.Dispatched, result.Status);
        Assert.Equal(
            new KazoIntentSender("org.kazoos.file-explorer", principal.UserId.ToString(), KazoIntentSenderKind.Desktop),
            result.Context!.Sender);
    }

    [Fact]
    public async Task A_file_opened_by_another_app_is_marked_app()
    {
        Fixture fixture = new(NotepadManifest());
        AuthenticatedPrincipal principal = await fixture.LoginAsync();
        fixture.Grant(SenderTestCallerId, principal, AppCapabilities.AppsLaunch);
        AppIntentRequest request = new(
            Guid.NewGuid(), SenderTestCallerId, principal.UserId.ToString(),
            new OpenFileIntent(VirtualPath.Parse("/home/alice/notes.txt"), FileIntentAction.Open));

        AppIntentDispatchResult result = await fixture.Dispatcher.DispatchAsync(request, principal);

        Assert.Equal(KazoIntentSenderKind.App, result.Context!.Sender!.Kind);
        Assert.Equal(SenderTestCallerId, result.Context.Sender.AppId);
    }

    [Fact]
    public async Task An_intent_carries_the_same_sender_as_the_process()
    {
        Fixture fixture = new(DirectoryHandlerManifest("org.kazoos.file-explorer"));
        AuthenticatedPrincipal principal = await fixture.LoginAsync();
        fixture.Grant("org.kazoos.shell", principal, AppCapabilities.AppsLaunch);

        AppIntentDispatchResult result = await fixture.DispatchAsync(principal, new RevealFileIntent(VirtualPath.Parse("/home/alice/Documents")));

        KazoIntentSender expected = new("org.kazoos.shell", principal.UserId.ToString(), KazoIntentSenderKind.App);
        Assert.Equal(expected, result.Context!.Sender);
        Assert.Equal(expected, result.Context.Intent!.Sender);
        // ADR 0253 §3: SenderAppId stays, an alias of Sender.AppId.
        Assert.Equal("org.kazoos.shell", result.Context.Intent.SenderAppId);
    }

    [Fact]
    public async Task The_sender_never_changes_what_a_caller_may_launch()
    {
        // ADR 0253 §2: a surface app without apps.launch is refused like any other app.
        Fixture fixture = new(NotepadManifest());
        AuthenticatedPrincipal principal = await fixture.LoginAsync();
        AppIntentRequest request = new(
            Guid.NewGuid(), "org.kazoos.file-explorer", principal.UserId.ToString(),
            new OpenFileIntent(VirtualPath.Parse("/home/alice/notes.txt"), FileIntentAction.Open));

        AppIntentDispatchResult result = await fixture.Dispatcher.DispatchAsync(request, principal);

        Assert.Equal(AppIntentDispatchStatus.CapabilityDenied, result.Status);
    }

    [Fact]
    public async Task A_second_activation_hands_its_own_sender_to_the_open_instance()
    {
        Fixture fixture = new(NotepadManifest() with { SingleInstancePerUser = true });
        AuthenticatedPrincipal principal = await fixture.LoginAsync();
        fixture.Grant(SenderTestCallerId, principal, AppCapabilities.AppsLaunch);
        fixture.Grant("org.kazoos.file-explorer", principal, AppCapabilities.AppsLaunch);
        AppIntentDispatchResult first = await fixture.Dispatcher.DispatchAsync(
            new AppIntentRequest(Guid.NewGuid(), SenderTestCallerId, principal.UserId.ToString(), new LaunchAppIntent("org.kazoos.notepad", [])),
            principal);
        List<AppIntentDelivery> received = [];
        first.Context!.IntentReceived += (_, delivery) => received.Add(delivery);

        await fixture.Dispatcher.DispatchAsync(
            new AppIntentRequest(
                Guid.NewGuid(), "org.kazoos.file-explorer", principal.UserId.ToString(),
                new OpenFileIntent(VirtualPath.Parse("/home/alice/notes.txt"), FileIntentAction.Open)),
            principal);

        AppIntentDelivery delivery = Assert.Single(received);
        Assert.Equal(AppIntentIds.LaunchApp, delivery.IntentId);
        Assert.Equal(
            new KazoIntentSender("org.kazoos.file-explorer", principal.UserId.ToString(), KazoIntentSenderKind.Desktop),
            delivery.Sender);
        // The process keeps the sender of its first launch.
        Assert.Equal(KazoIntentSenderKind.App, first.Context.Sender!.Kind);
    }

    [Theory]
    [InlineData("org.kazoos.desktop", KazoIntentSenderKind.Desktop)]
    [InlineData("org.kazoos.file-explorer", KazoIntentSenderKind.Desktop)]
    [InlineData("org.kazoos.terminal", KazoIntentSenderKind.App)]
    [InlineData("org.example.boxed", KazoIntentSenderKind.App)]
    public void Only_the_surface_apps_of_the_os_are_marked_desktop(string callerAppId, KazoIntentSenderKind kind)
    {
        AppIntentRequest request = new(Guid.NewGuid(), callerAppId, "4d2c", new LaunchAppIntent("org.kazoos.notepad", []));

        Assert.Equal(new KazoIntentSender(callerAppId, "4d2c", kind), AppIntentDispatcher.SenderOf(request));
    }
}
