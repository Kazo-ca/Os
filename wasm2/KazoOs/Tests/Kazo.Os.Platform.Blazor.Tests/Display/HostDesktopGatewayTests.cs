using Kazo.Os.App.Abstractions;
using Kazo.Os.AppSdk;
using Kazo.Os.AppSdk.Blazor;
using Kazo.Os.AppSdk.Blazor.Display;
using Kazo.Os.Platform.Blazor.Display;
using Kazo.Os.Platform.Blazor.Windows;
using Kazo.Os.Windowing.Abstractions;
using Kazo.Os.Windowing.Core;

namespace Kazo.Os.Platform.Blazor.Tests.Display;

/// <summary>
/// The SDK's side of the computer's desktop (ADR 0294 §7): an app's <see cref="IAppWindowGateway"/>
/// reads what its own window may do and where it is, shows it outside and brings it back through
/// <see cref="HostDesktopWindowService"/>.
/// </summary>
public sealed partial class HostDesktopWindowServiceTests
{
    [Fact]
    public async Task The_gateway_shows_its_window_on_the_computer_s_desktop_and_brings_it_back()
    {
        Harness harness = new();
        WindowId window = harness.CreateWindow();
        IAppWindowGateway gateway = harness.Gateway(window);
        Assert.Equal(HostDesktopSupport.Window, gateway.HostDesktopSupport);
        Assert.Equal(HostDesktopPlacement.Desktop, gateway.HostDesktopPlacement);

        Assert.Equal(HostDesktopShowResult.Opened, await gateway.ShowOnHostDesktopAsync(HostDesktopMode.Window));

        Assert.Equal(HostDesktopPlacement.HostWindow, gateway.HostDesktopPlacement);
        Assert.Equal(HostDesktopSupport.Window, gateway.HostDesktopSupport);
        Assert.NotNull(harness.Service.Find(window));

        // Asking again changes nothing and opens no second browser window.
        Assert.Equal(HostDesktopShowResult.Opened, await gateway.ShowOnHostDesktopAsync(HostDesktopMode.Window));
        Assert.Single(harness.Surfaces.Calls, call => call.Identifier == "openHost");

        Assert.True(await gateway.ReturnToDesktopAsync());

        Assert.Equal(HostDesktopPlacement.Desktop, gateway.HostDesktopPlacement);
        Assert.Equal(DisplayId.Primary, harness.State(window).DisplayId);
        Assert.True(await gateway.ReturnToDesktopAsync());
    }

    [Fact]
    public async Task The_placement_event_follows_the_window_out_and_back_when_the_user_closes_the_browser_window()
    {
        Harness harness = new();
        WindowId window = harness.CreateWindow();
        IAppWindowGateway gateway = harness.Gateway(window);
        List<HostDesktopPlacement> changes = [];
        gateway.HostDesktopPlacementChanged += changes.Add;

        await gateway.ShowOnHostDesktopAsync(HostDesktopMode.Window);
        HostDesktopWindow host = harness.Service.Find(window)!;
        harness.SurfaceService.OnSurfaceEvent(host.Surface.Id, "closed", 0, 0);
        await harness.Service.WhenIdleAsync();

        Assert.Equal([HostDesktopPlacement.HostWindow, HostDesktopPlacement.Desktop], changes);
    }

    [Fact]
    public async Task A_closed_window_s_gateway_stops_following_the_service()
    {
        Harness harness = new();
        WindowId window = harness.CreateWindow();
        WindowId other = harness.CreateWindow();
        IAppWindowGateway gateway = harness.Gateway(window);
        List<HostDesktopPlacement> changes = [];
        gateway.HostDesktopPlacementChanged += changes.Add;

        harness.Runtime.Apply(new ForceWindowCloseCommand(window));
        await harness.Service.ShowAsync(other);

        Assert.Empty(changes);
    }

    [Fact]
    public async Task Always_on_top_needs_the_browser_api_and_windows_that_cannot_change_screen_are_unavailable()
    {
        Harness harness = new();
        await harness.DetectAsync(supported: false);
        WindowId window = harness.CreateWindow();
        WindowId singleScreen = harness.CreateWindow(frame: WindowFrame.Default with { CanChangeScreen = false });

        Assert.Equal(HostDesktopShowResult.Unavailable, await harness.Gateway(window).ShowOnHostDesktopAsync(HostDesktopMode.AlwaysOnTop));
        Assert.Equal(HostDesktopSupport.Window, harness.Gateway(window).HostDesktopSupport);

        IAppWindowGateway refused = harness.Gateway(singleScreen);
        Assert.Equal(HostDesktopSupport.None, refused.HostDesktopSupport);
        Assert.Equal(HostDesktopShowResult.Unavailable, await refused.ShowOnHostDesktopAsync(HostDesktopMode.Window));
        Assert.DoesNotContain(harness.Surfaces.Calls, call => call.Identifier is "openHost" or "openPip");
    }

    [Fact]
    public async Task The_gateway_shows_its_window_always_on_top_and_switches_mode()
    {
        Harness harness = new();
        await harness.DetectAsync(supported: true);
        WindowId window = harness.CreateWindow();
        IAppWindowGateway gateway = harness.Gateway(window);
        List<HostDesktopPlacement> changes = [];
        gateway.HostDesktopPlacementChanged += changes.Add;
        Assert.Equal(HostDesktopSupport.Window | HostDesktopSupport.AlwaysOnTop, gateway.HostDesktopSupport);

        Assert.Equal(HostDesktopShowResult.Opened, await gateway.ShowOnHostDesktopAsync(HostDesktopMode.AlwaysOnTop));
        Assert.Equal(HostDesktopPlacement.AlwaysOnTop, gateway.HostDesktopPlacement);
        Assert.Equal(HostDesktopSupport.Window | HostDesktopSupport.AlwaysOnTop, gateway.HostDesktopSupport);

        // Asking again opens nothing; the other mode switches the window.
        Assert.Equal(HostDesktopShowResult.Opened, await gateway.ShowOnHostDesktopAsync(HostDesktopMode.AlwaysOnTop));
        Assert.Single(harness.Surfaces.Calls, call => call.Identifier == "openPip");
        Assert.Equal(HostDesktopShowResult.Opened, await gateway.ShowOnHostDesktopAsync(HostDesktopMode.Window));
        await harness.Service.WhenIdleAsync();
        Assert.Equal(HostDesktopPlacement.HostWindow, gateway.HostDesktopPlacement);

        Assert.True(await gateway.ReturnToDesktopAsync());
        Assert.Equal(HostDesktopPlacement.Desktop, gateway.HostDesktopPlacement);
        Assert.Equal([HostDesktopPlacement.AlwaysOnTop, HostDesktopPlacement.HostWindow, HostDesktopPlacement.Desktop], changes);
    }

    [Fact]
    public async Task Before_the_desktop_shell_starts_nothing_is_supported()
    {
        Harness harness = new(start: false);
        IAppWindowGateway gateway = harness.Gateway(harness.CreateWindow());

        Assert.Equal(HostDesktopSupport.None, gateway.HostDesktopSupport);
        Assert.Equal(HostDesktopShowResult.Unavailable, await gateway.ShowOnHostDesktopAsync(HostDesktopMode.Window));
    }

    [Fact]
    public async Task A_blocked_browser_window_is_reported_to_the_app()
    {
        Harness harness = new();
        harness.Surfaces.OpenReply = """{"status":"blocked","width":0,"height":0}""";
        IAppWindowGateway gateway = harness.Gateway(harness.CreateWindow());

        Assert.Equal(HostDesktopShowResult.Blocked, await gateway.ShowOnHostDesktopAsync(HostDesktopMode.Window));
        Assert.Equal(HostDesktopPlacement.Desktop, gateway.HostDesktopPlacement);
    }

    [Fact]
    public async Task An_app_that_restarts_reports_a_declined_warning_as_cancelled()
    {
        Harness harness = new();
        harness.RestartHost.Accept = false;
        IAppWindowGateway gateway = harness.Gateway(harness.CreateWindow(frame: WindowFrame.Default with { RestartsToChangeScreen = true }));

        Assert.Equal(HostDesktopShowResult.Cancelled, await gateway.ShowOnHostDesktopAsync(HostDesktopMode.Window));
        Assert.Equal(HostDesktopPlacement.Desktop, gateway.HostDesktopPlacement);
    }

    [Fact]
    public async Task A_gateway_without_the_service_keeps_its_window_in_kazo_os()
    {
        Harness harness = new();
        WindowId window = harness.CreateWindow();
        IAppWindowGateway gateway = new AppWindowGatewayFactory(harness.Runtime).Create(window, GatewayManifest());

        Assert.Equal(HostDesktopSupport.None, gateway.HostDesktopSupport);
        Assert.Equal(HostDesktopShowResult.Unavailable, await gateway.ShowOnHostDesktopAsync(HostDesktopMode.Window));
        Assert.True(await gateway.ReturnToDesktopAsync());
    }

    private static AppManifest GatewayManifest() => new()
    {
        Id = AppId,
        Name = "Notes",
        Version = "1.0.0",
        PublisherId = "pub.kazoos",
        Description = "Host desktop gateway test app.",
        Kind = AppKind.Window,
        EntryPoint = new AppEntryPointManifest("Test.dll", "Test.Window"),
        SdkCompatibility = new AppSdkCompatibilityManifest(KazoOsSdk.Version),
        Presentation = new PresentationManifest("test", AppLaunchVisibility.Visible, []),
        Resources = AppResourceProfileManifest.None,
    };

    private sealed partial class Harness
    {
        public IAppWindowGateway Gateway(WindowId window) =>
            new AppWindowGatewayFactory(Runtime, Service).Create(window, GatewayManifest());
    }
}
