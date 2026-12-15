using Kazo.Os.App.Abstractions;
using Kazo.Os.AppSdk.Blazor;
using Kazo.Os.Tests.Support;

namespace Kazo.Os.AppSdk.Blazor.Tests;

/// <summary>
/// ADR 0294 §7: a window app shows its own window on the computer's desktop, brings it back and
/// follows where it is through <see cref="WindowAppBase"/>.
/// </summary>
public sealed partial class WindowAppBaseWindowTitleTests
{
    [Fact]
    public async Task The_app_reads_its_support_and_placement_and_its_requests_reach_its_gateway()
    {
        HostDesktopGateway gateway = new();
        using TitleRenderer renderer = new();
        TitleHost host = new() { Gateway = gateway, Context = new MinimalAppExecutionContext(Manifest()) };
        await renderer.RenderAsync(host);

        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            TitleApp app = host.App!;
            Assert.Equal(HostDesktopSupport.Window, app.Support);
            Assert.Equal(HostDesktopPlacement.Desktop, app.Placement);
            Assert.Equal(HostDesktopShowResult.Opened, await app.ShowOutsideAsync());
            Assert.Equal(HostDesktopPlacement.HostWindow, app.Placement);
            Assert.True(await app.ReturnAsync());
        });

        Assert.Equal(["show Window", "return"], gateway.Requests);
    }

    [Fact]
    public async Task A_placement_change_calls_the_hook_on_the_app_s_thread_and_renders_it_again()
    {
        HostDesktopGateway gateway = new();
        using TitleRenderer renderer = new();
        TitleHost host = new() { Gateway = gateway, Context = new MinimalAppExecutionContext(Manifest()) };
        await renderer.RenderAsync(host);

        // The platform raises it outside any Blazor event, for example when the user closes the
        // browser window.
        await Task.Run(() => gateway.Raise(HostDesktopPlacement.HostWindow));
        await Task.Run(() => gateway.Raise(HostDesktopPlacement.Desktop));
        await renderer.Dispatcher.InvokeAsync(() => { });

        Assert.Equal([HostDesktopPlacement.HostWindow, HostDesktopPlacement.Desktop], host.App!.PlacementChanges);
        Assert.True(host.App.RendersAfterPlacement >= 1);
        Assert.Equal(1, gateway.Listeners);
    }

    [Fact]
    public async Task A_gateway_from_before_the_host_desktop_api_answers_unavailable()
    {
        using TitleRenderer renderer = new();
        TitleHost host = new() { Gateway = new RecordingGateway("Title App"), Context = new MinimalAppExecutionContext(Manifest()) };
        await renderer.RenderAsync(host);

        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            TitleApp app = host.App!;
            Assert.Equal(HostDesktopSupport.None, app.Support);
            Assert.Equal(HostDesktopPlacement.Desktop, app.Placement);
            Assert.Equal(HostDesktopShowResult.Unavailable, await app.ShowOutsideAsync());
            Assert.False(await app.ReturnAsync());
        });
    }

    [Fact]
    public async Task Without_a_window_manager_the_window_stays_in_kazo_os()
    {
        TitleApp app = new() { InitialTitle = null };
        app.Bind(new MinimalAppExecutionContext(Manifest()));

        Assert.Equal(HostDesktopSupport.None, app.Support);
        Assert.Equal(HostDesktopPlacement.Desktop, app.Placement);
        Assert.Equal(HostDesktopShowResult.Unavailable, await app.ShowOutsideAsync(HostDesktopMode.AlwaysOnTop));
        Assert.False(await app.ReturnAsync());
    }

    /// <summary>A platform gateway that records the requests and lets the test move the window.</summary>
    private sealed class HostDesktopGateway : IAppWindowGateway
    {
        private Action<HostDesktopPlacement>? _changed;

        public List<string> Requests { get; } = [];

        public int Listeners => _changed?.GetInvocationList().Length ?? 0;

        public string Title => "Title App";

        public string DefaultTitle => "Title App";

        public HostDesktopSupport HostDesktopSupport => HostDesktopSupport.Window;

        public HostDesktopPlacement HostDesktopPlacement { get; private set; }

        public event Action<HostDesktopPlacement>? HostDesktopPlacementChanged
        {
            add => _changed += value;
            remove => _changed -= value;
        }

        public ValueTask<string> SetTitleAsync(string? title, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(title ?? Title);

        public ValueTask<HostDesktopShowResult> ShowOnHostDesktopAsync(HostDesktopMode mode, CancellationToken cancellationToken = default)
        {
            Requests.Add($"show {mode}");
            HostDesktopPlacement = HostDesktopPlacement.HostWindow;
            return ValueTask.FromResult(HostDesktopShowResult.Opened);
        }

        public ValueTask<bool> ReturnToDesktopAsync(CancellationToken cancellationToken = default)
        {
            Requests.Add("return");
            HostDesktopPlacement = HostDesktopPlacement.Desktop;
            return ValueTask.FromResult(true);
        }

        public void Raise(HostDesktopPlacement placement)
        {
            HostDesktopPlacement = placement;
            _changed?.Invoke(placement);
        }
    }
}
