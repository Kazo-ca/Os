using System.Text.Json;
using Kazo.Os.AppSdk.Administration;
using Kazo.Os.AppSdk.Blazor.Display;
using Kazo.Os.AppSdk.Blazor;
using Kazo.Os.Platform.Blazor.Display;
using Kazo.Os.Platform.Blazor.Windows;
using Kazo.Os.Platform.Core.Settings;
using Kazo.Os.Platform.Core.Shell;
using Kazo.Os.Simulation.Abstractions;
using Kazo.Os.Simulation.Abstractions.Gateways;
using Kazo.Os.Simulation.Abstractions.Settings;
using Kazo.Os.Windowing.Abstractions;
using Kazo.Os.Windowing.Core;
using Microsoft.JSInterop;

namespace Kazo.Os.Platform.Blazor.Tests.Display;

/// <summary>
/// <see cref="HostDesktopWindowService"/> (ADR 0294 §3, §4, §5, §8): an app window shown in its own
/// browser window, registered as a host screen, against a scripted <c>displaySurfaces.js</c>. The
/// browser windows themselves are covered by the UI E2E tests (<c>HostDesktopWindowTests</c>).
/// </summary>
public sealed partial class HostDesktopWindowServiceTests
{
    private const string AppId = "org.kazoos.texteditor";

    [Fact]
    public async Task A_window_goes_to_a_host_screen_that_its_browser_window_fills()
    {
        Harness harness = new();
        WindowId window = harness.CreateWindow(title: "Notes — draft.txt", icon: "_content/Kazo.Os.Apps.TextEditor/icon.svg");
        harness.Surfaces.OpenReply = """{"status":"opened","width":640,"height":420}""";

        HostDesktopOpenResult result = await harness.Service.ShowAsync(window);

        Assert.Equal(HostDesktopOpenStatus.Opened, result.Status);
        HostDesktopWindow host = Assert.IsType<HostDesktopWindow>(result.Window);
        Assert.Same(host, Assert.Single(harness.Service.Windows));
        Assert.Equal(DisplayId.FromNumber(DisplayId.FirstHostNumber), host.DisplayId);
        Assert.Equal(DisplayKind.HostWindow, harness.Runtime.GetDisplayKind(host.DisplayId));
        Assert.Equal(window, harness.Runtime.GetHostedWindow(host.DisplayId));
        Assert.DoesNotContain(host.DisplayId, harness.Runtime.UserDisplays);
        WindowRuntimeState state = harness.State(window);
        Assert.Equal(host.DisplayId, state.DisplayId);
        Assert.Equal(new WindowBounds(0, 0, 640, 420), state.Bounds);
        Assert.True(state.IsFocused);

        // Title, the window to measure, no remembered place, the app's icon.
        (_, object?[] arguments) = Assert.Single(harness.Surfaces.Calls, call => call.Identifier == "openHost");
        Assert.Equal("Notes — draft.txt", arguments[2]);
        Assert.Equal(window.ToString(), arguments[5]);
        Assert.Null(arguments[6]);
        Assert.Equal("_content/Kazo.Os.Apps.TextEditor/icon.svg", arguments[7]);
        Assert.False(harness.Service.CanShow(window));
    }

    [Fact]
    public async Task Before_the_desktop_shell_starts_it_nothing_opens()
    {
        Harness harness = new(start: false);
        WindowId window = harness.CreateWindow();

        HostDesktopOpenResult result = await harness.Service.ShowAsync(window);

        Assert.Equal(HostDesktopOpenStatus.Unavailable, result.Status);
        Assert.DoesNotContain(harness.Surfaces.Calls, call => call.Identifier == "openHost");
    }

    [Fact]
    public async Task Modal_hidden_and_single_screen_windows_stay_in_the_os()
    {
        Harness harness = new();
        WindowId main = harness.CreateWindow();
        WindowId modal = harness.CreateWindow(modality: WindowModality.OwnerModal, owner: main);
        WindowId noButton = harness.CreateWindow(frame: WindowFrame.Default with { ShowInTaskbar = false });
        WindowId singleScreen = harness.CreateWindow(frame: WindowFrame.Default with { CanChangeScreen = false });

        foreach (WindowId refused in new[] { modal, noButton, singleScreen, WindowId.FromGuid(Guid.NewGuid()) })
        {
            Assert.False(harness.Service.CanShow(refused));
            Assert.Equal(HostDesktopOpenStatus.Refused, (await harness.Service.ShowAsync(refused)).Status);
        }

        Assert.DoesNotContain(harness.Surfaces.Calls, call => call.Identifier == "openHost");
        Assert.True(harness.Service.CanShow(main));
    }

    [Fact]
    public async Task A_blocked_browser_window_leaves_the_app_where_it_was()
    {
        Harness harness = new();
        WindowId window = harness.CreateWindow();
        WindowRuntimeState before = harness.State(window);
        harness.Surfaces.OpenReply = """{"status":"blocked","width":0,"height":0}""";

        HostDesktopOpenResult result = await harness.Service.ShowAsync(window);

        Assert.Equal(HostDesktopOpenStatus.Blocked, result.Status);
        Assert.Empty(harness.Service.Windows);
        Assert.Equal([DisplayId.Primary], harness.Runtime.Displays);
        Assert.Equal(before.Bounds, harness.State(window).Bounds);
    }

    [Fact]
    public async Task Closing_the_browser_window_brings_the_app_back_to_its_place()
    {
        Harness harness = new();
        WindowId window = harness.CreateWindow();
        WindowRuntimeState before = harness.State(window);
        HostDesktopWindow host = (await harness.Service.ShowAsync(window)).Window!;

        harness.SurfaceService.OnSurfaceEvent(host.Surface.Id, "closed", 0, 0);
        await harness.Service.WhenIdleAsync();

        Assert.Empty(harness.Service.Windows);
        Assert.Equal([DisplayId.Primary], harness.Runtime.Displays);
        WindowRuntimeState after = harness.State(window);
        Assert.Equal(DisplayId.Primary, after.DisplayId);
        Assert.Equal(before.Bounds, after.Bounds);
        Assert.True(harness.Service.CanShow(window));
    }

    [Fact]
    public async Task A_window_from_screen_two_comes_back_to_screen_two()
    {
        Harness harness = new();
        DisplayId second = DisplayId.FromNumber(2);
        harness.Runtime.Apply(new AddDisplayCommand(second, new WindowBounds(0, 0, 1920, 1080)));
        WindowId window = harness.CreateWindow();
        harness.Runtime.Apply(new MoveWindowToDisplayCommand(window, second));
        WindowRuntimeState before = harness.State(window);
        HostDesktopWindow host = (await harness.Service.ShowAsync(window)).Window!;
        Assert.Equal(second, host.Origin);

        await harness.Service.ReturnAsync(window);

        Assert.Empty(harness.Service.Windows);
        Assert.Equal(DisplaySurfaceState.Closed, host.Surface.State);
        Assert.Contains(harness.Surfaces.Calls, call => call.Identifier == "close" && (string?)call.Arguments[0] == host.Surface.Id);
        Assert.Equal([DisplayId.Primary, second], harness.Runtime.Displays);
        Assert.Equal(second, harness.State(window).DisplayId);
        Assert.Equal(before.Bounds, harness.State(window).Bounds);
    }

    [Fact]
    public async Task Closing_the_app_window_closes_its_browser_window()
    {
        Harness harness = new();
        WindowId window = harness.CreateWindow();
        HostDesktopWindow host = (await harness.Service.ShowAsync(window)).Window!;

        harness.Runtime.Apply(new ForceWindowCloseCommand(window));
        await harness.Service.WhenIdleAsync();

        Assert.Empty(harness.Service.Windows);
        Assert.Equal(DisplaySurfaceState.Closed, host.Surface.State);
        Assert.Equal([DisplayId.Primary], harness.Runtime.Displays);
    }

    [Fact]
    public async Task A_window_moved_out_of_its_host_screen_closes_the_browser_window()
    {
        Harness harness = new();
        WindowId window = harness.CreateWindow();
        HostDesktopWindow host = (await harness.Service.ShowAsync(window)).Window!;

        harness.Runtime.Apply(new MoveWindowToDisplayCommand(window, DisplayId.Primary));
        await harness.Service.WhenIdleAsync();

        Assert.Empty(harness.Service.Windows);
        Assert.Equal(DisplaySurfaceState.Closed, host.Surface.State);
        Assert.Equal([DisplayId.Primary], harness.Runtime.Displays);
    }

    [Fact]
    public async Task The_browser_window_follows_the_title_and_the_icon()
    {
        Harness harness = new();
        WindowId window = harness.CreateWindow(title: "Notes");
        HostDesktopWindow host = (await harness.Service.ShowAsync(window)).Window!;

        harness.Runtime.SetTitle(window, "Notes — saved");
        harness.Runtime.Apply(new SetWindowIconCommand(window, "icons/other.png"));
        await harness.Service.WhenIdleAsync();

        Assert.Equal("Notes — saved", host.Surface.Title);
        Assert.Contains(harness.Surfaces.Calls, call => call.Identifier == "setTitle" && (string?)call.Arguments[1] == "Notes — saved");
        Assert.Contains(harness.Surfaces.Calls, call => call.Identifier == "setIcon" && (string?)call.Arguments[1] == "icons/other.png");
    }

    [Fact]
    public async Task The_place_is_remembered_per_app_and_used_next_time()
    {
        Harness harness = new();
        WindowId window = harness.CreateWindow();
        HostDesktopWindow host = (await harness.Service.ShowAsync(window)).Window!;

        harness.SurfaceService.OnSurfaceGeometry(host.Surface.Id, 120, 80, 900, 640);
        harness.SurfaceService.OnSurfaceGeometry(host.Surface.Id, 10, 10, 50, 50);
        await harness.Service.WhenIdleAsync();
        Assert.Equal("120,80,900,640", harness.Settings.Values[$"host-windows.{AppId}"]);
        Assert.Equal(1, harness.Settings.Writes);

        await harness.Service.ReturnAsync(window);
        await harness.Service.ShowAsync(window);

        object?[] second = harness.Surfaces.Calls.Last(call => call.Identifier == "openHost").Arguments;
        ScreenPlacementRect remembered = Assert.IsType<ScreenPlacementRect>(second[6]);
        Assert.Equal(new ScreenPlacementRect(120, 80, 900, 640), remembered);
    }

    [Fact]
    public async Task Two_windows_take_two_host_screens()
    {
        Harness harness = new();
        WindowId first = harness.CreateWindow();
        WindowId second = harness.CreateWindow();

        HostDesktopWindow one = (await harness.Service.ShowAsync(first)).Window!;
        HostDesktopWindow two = (await harness.Service.ShowAsync(second)).Window!;

        Assert.Equal(DisplayId.FirstHostNumber, one.DisplayId.Number);
        Assert.Equal(DisplayId.FirstHostNumber + 1, two.DisplayId.Number);
        Assert.Equal(HostDesktopOpenStatus.Refused, (await harness.Service.ShowAsync(first)).Status);
    }

    [Fact]
    public async Task The_os_closing_its_surfaces_brings_every_window_back()
    {
        Harness harness = new();
        WindowId window = harness.CreateWindow();
        await harness.Service.ShowAsync(window);

        await harness.SurfaceService.CloseAllAsync();
        await harness.Service.WhenIdleAsync();

        Assert.Empty(harness.Service.Windows);
        Assert.Equal(DisplayId.Primary, harness.State(window).DisplayId);
    }

    [Fact]
    public async Task An_app_that_restarts_goes_out_by_restarting_in_the_browser_window()
    {
        Harness harness = new();
        WindowId old = harness.CreateWindow(frame: WindowFrame.Default with { RestartsToChangeScreen = true });
        harness.Surfaces.OpenReply = """{"status":"opened","width":640,"height":420}""";

        HostDesktopOpenResult result = await harness.Service.ShowAsync(old);

        Assert.Equal(HostDesktopOpenStatus.Opened, result.Status);
        HostDesktopWindow host = Assert.IsType<HostDesktopWindow>(result.Window);
        Assert.Equal(1, harness.RestartHost.Asked);
        Assert.Equal(host.DisplayId, Assert.Single(harness.RestartHost.Relaunched).Display);
        Assert.DoesNotContain(harness.Runtime.Windows, window => window.Id == old);
        Assert.NotEqual(old, host.WindowId);
        Assert.Equal(host.DisplayId, harness.State(host.WindowId).DisplayId);
        Assert.Equal(DisplayId.Primary, host.Origin);

        // ADR 0295 §5: closing that browser window asks the browser's confirmation first.
        (_, object?[] guard) = Assert.Single(harness.Surfaces.Calls, call => call.Identifier == "setCloseGuard");
        Assert.Equal(true, guard[1]);
    }

    [Fact]
    public async Task An_app_that_restarts_stays_when_the_user_cancels_the_warning()
    {
        Harness harness = new();
        WindowId old = harness.CreateWindow(frame: WindowFrame.Default with { RestartsToChangeScreen = true });
        harness.RestartHost.Accept = false;

        HostDesktopOpenResult result = await harness.Service.ShowAsync(old);

        Assert.Equal(HostDesktopOpenStatus.Cancelled, result.Status);
        Assert.DoesNotContain(harness.Surfaces.Calls, call => call.Identifier == "openHost");
        Assert.Equal(DisplayId.Primary, harness.State(old).DisplayId);
        Assert.Empty(harness.Service.Windows);
    }

    [Fact]
    public async Task An_app_that_restarts_stays_when_the_browser_blocks_its_window()
    {
        Harness harness = new();
        WindowId old = harness.CreateWindow(frame: WindowFrame.Default with { RestartsToChangeScreen = true });
        harness.Surfaces.OpenReply = """{"status":"blocked","width":0,"height":0}""";

        HostDesktopOpenResult result = await harness.Service.ShowAsync(old);

        Assert.Equal(HostDesktopOpenStatus.Blocked, result.Status);
        Assert.Empty(harness.RestartHost.Relaunched);
        Assert.Equal(DisplayId.Primary, harness.State(old).DisplayId);
        Assert.DoesNotContain(harness.Runtime.Displays, display => display.IsHost);
    }

    [Fact]
    public async Task An_app_that_restarts_comes_back_by_restarting_on_its_screen()
    {
        Harness harness = new();
        WindowId old = harness.CreateWindow(frame: WindowFrame.Default with { RestartsToChangeScreen = true });
        harness.Surfaces.OpenReply = """{"status":"opened","width":640,"height":420}""";
        HostDesktopWindow host = (await harness.Service.ShowAsync(old)).Window!;

        await harness.Service.ReturnAsync(host.WindowId);
        await harness.Service.WhenIdleAsync();

        Assert.Equal(2, harness.RestartHost.Asked);
        Assert.Equal(DisplayId.Primary, harness.RestartHost.Relaunched[^1].Display);
        Assert.DoesNotContain(harness.Runtime.Windows, window => window.Id == host.WindowId);
        Assert.Equal(DisplayId.Primary, Assert.Single(harness.Runtime.Windows).DisplayId);
        Assert.Empty(harness.Service.Windows);
        Assert.DoesNotContain(harness.Runtime.Displays, display => display.IsHost);
        Assert.Contains(harness.Surfaces.Calls, call => call.Identifier == "close");
    }

    [Fact]
    public async Task Always_on_top_opens_a_picture_in_picture_window_on_its_own_host_screen()
    {
        Harness harness = new();
        await harness.DetectAsync(supported: true);
        WindowId window = harness.CreateWindow(title: "Notes", icon: "icons/notes.svg");
        harness.Surfaces.PipReply = """{"status":"opened","width":480,"height":300}""";

        Assert.True(harness.Service.IsAlwaysOnTopSupported);
        Assert.True(harness.Service.CanShow(window, HostDesktopMode.AlwaysOnTop));
        HostDesktopOpenResult result = await harness.Service.ShowAsync(window, HostDesktopMode.AlwaysOnTop);

        Assert.Equal(HostDesktopOpenStatus.Opened, result.Status);
        HostDesktopWindow host = Assert.IsType<HostDesktopWindow>(result.Window);
        Assert.Equal(HostDesktopMode.AlwaysOnTop, host.Mode);
        Assert.Same(host, harness.Service.AlwaysOnTop);
        Assert.Equal(DisplayKind.PictureInPicture, harness.Runtime.GetDisplayKind(host.DisplayId));
        Assert.Equal(window, harness.Runtime.GetHostedWindow(host.DisplayId));
        Assert.Equal(new WindowBounds(0, 0, 480, 300), harness.State(window).Bounds);
        Assert.False(harness.Service.CanShow(window, HostDesktopMode.AlwaysOnTop));

        // ADR 0294 §1, §4, §5: no remembered place, no icon; the content's size is asked.
        (_, object?[] arguments) = Assert.Single(harness.Surfaces.Calls, call => call.Identifier == "openPip");
        Assert.Equal("Notes", arguments[2]);
        Assert.Equal(window.ToString(), arguments[5]);
        Assert.DoesNotContain(harness.Surfaces.Calls, call => call.Identifier is "openHost" or "setIcon");
        Assert.Equal(0, harness.Settings.Reads);
    }

    [Fact]
    public async Task Without_the_browser_api_always_on_top_is_unavailable()
    {
        Harness harness = new();
        await harness.DetectAsync(supported: false);
        WindowId window = harness.CreateWindow();

        Assert.False(harness.Service.IsAlwaysOnTopSupported);
        Assert.False(harness.Service.CanShow(window, HostDesktopMode.AlwaysOnTop));
        Assert.True(harness.Service.CanShow(window, HostDesktopMode.Window));
        Assert.Equal(HostDesktopOpenStatus.Unavailable, (await harness.Service.ShowAsync(window, HostDesktopMode.AlwaysOnTop)).Status);
        Assert.DoesNotContain(harness.Surfaces.Calls, call => call.Identifier == "openPip");
    }

    [Fact]
    public async Task A_module_that_answers_unavailable_leaves_the_app_and_posts_nothing()
    {
        Harness harness = new();
        await harness.DetectAsync(supported: true);
        WindowId window = harness.CreateWindow();
        harness.Surfaces.PipReply = """{"status":"unavailable","width":0,"height":0}""";

        HostDesktopOpenResult result = await harness.Service.ShowAsync(window, HostDesktopMode.AlwaysOnTop);

        Assert.Equal(HostDesktopOpenStatus.Unavailable, result.Status);
        Assert.Empty(harness.Service.Windows);
        Assert.Equal([DisplayId.Primary], harness.Runtime.Displays);
    }

    [Fact]
    public async Task A_second_window_always_on_top_brings_the_first_back()
    {
        Harness harness = new();
        await harness.DetectAsync(supported: true);
        WindowId first = harness.CreateWindow();
        WindowId second = harness.CreateWindow();
        WindowRuntimeState before = harness.State(first);
        HostDesktopWindow one = (await harness.Service.ShowAsync(first, HostDesktopMode.AlwaysOnTop)).Window!;

        HostDesktopWindow two = (await harness.Service.ShowAsync(second, HostDesktopMode.AlwaysOnTop)).Window!;
        await harness.Service.WhenIdleAsync();

        Assert.Same(two, Assert.Single(harness.Service.Windows));
        Assert.Same(two, harness.Service.AlwaysOnTop);
        Assert.Equal(DisplaySurfaceState.Closed, one.Surface.State);
        Assert.DoesNotContain(one.DisplayId, harness.Runtime.Displays);
        Assert.Equal(DisplayId.Primary, harness.State(first).DisplayId);
        Assert.Equal(before.Bounds, harness.State(first).Bounds);
        Assert.Equal(two.DisplayId, harness.State(second).DisplayId);
    }

    [Fact]
    public async Task The_browser_closing_the_first_picture_in_picture_window_itself_is_not_handled_twice()
    {
        Harness harness = new();
        await harness.DetectAsync(supported: true);
        WindowId first = harness.CreateWindow();
        WindowId second = harness.CreateWindow();
        HostDesktopWindow one = (await harness.Service.ShowAsync(first, HostDesktopMode.AlwaysOnTop)).Window!;

        // The browser closes the first window when it opens the next one: its "closed" arrives during the open.
        harness.Surfaces.BeforePipReply = () => harness.SurfaceService.OnSurfaceEvent(one.Surface.Id, "closed", 0, 0);
        HostDesktopWindow two = (await harness.Service.ShowAsync(second, HostDesktopMode.AlwaysOnTop)).Window!;
        await harness.Service.WhenIdleAsync();

        Assert.Same(two, Assert.Single(harness.Service.Windows));
        Assert.Equal(DisplayId.Primary, harness.State(first).DisplayId);
        Assert.Equal([DisplayId.Primary, two.DisplayId], harness.Runtime.Displays);
    }

    [Fact]
    public async Task A_blocked_second_picture_in_picture_window_keeps_the_first()
    {
        Harness harness = new();
        await harness.DetectAsync(supported: true);
        WindowId first = harness.CreateWindow();
        WindowId second = harness.CreateWindow();
        HostDesktopWindow one = (await harness.Service.ShowAsync(first, HostDesktopMode.AlwaysOnTop)).Window!;
        harness.Surfaces.PipReply = """{"status":"blocked","width":0,"height":0}""";

        HostDesktopOpenResult result = await harness.Service.ShowAsync(second, HostDesktopMode.AlwaysOnTop);
        await harness.Service.WhenIdleAsync();

        Assert.Equal(HostDesktopOpenStatus.Blocked, result.Status);
        Assert.Same(one, Assert.Single(harness.Service.Windows));
        Assert.Equal(one.DisplayId, harness.State(first).DisplayId);

        // The first one still comes back when its window closes later.
        harness.SurfaceService.OnSurfaceEvent(one.Surface.Id, "closed", 0, 0);
        await harness.Service.WhenIdleAsync();
        Assert.Empty(harness.Service.Windows);
        Assert.Equal(DisplayId.Primary, harness.State(first).DisplayId);
    }

    [Fact]
    public async Task A_window_switches_between_its_browser_window_and_always_on_top()
    {
        Harness harness = new();
        await harness.DetectAsync(supported: true);
        DisplayId second = DisplayId.FromNumber(2);
        harness.Runtime.Apply(new AddDisplayCommand(second, new WindowBounds(0, 0, 1920, 1080)));
        WindowId window = harness.CreateWindow();
        harness.Runtime.Apply(new MoveWindowToDisplayCommand(window, second));
        WindowRuntimeState before = harness.State(window);
        HostDesktopWindow outside = (await harness.Service.ShowAsync(window)).Window!;

        Assert.True(harness.Service.CanShow(window, HostDesktopMode.AlwaysOnTop));
        Assert.False(harness.Service.CanShow(window, HostDesktopMode.Window));
        HostDesktopWindow onTop = (await harness.Service.ShowAsync(window, HostDesktopMode.AlwaysOnTop)).Window!;
        await harness.Service.WhenIdleAsync();

        Assert.Same(onTop, Assert.Single(harness.Service.Windows));
        Assert.Equal(DisplaySurfaceState.Closed, outside.Surface.State);
        Assert.DoesNotContain(outside.DisplayId, harness.Runtime.Displays);
        Assert.Equal(onTop.DisplayId, harness.State(window).DisplayId);
        Assert.Equal(second, onTop.Origin);

        HostDesktopWindow again = (await harness.Service.ShowAsync(window, HostDesktopMode.Window)).Window!;
        await harness.Service.WhenIdleAsync();
        Assert.Equal(HostDesktopMode.Window, again.Mode);
        Assert.Equal(DisplaySurfaceState.Closed, onTop.Surface.State);
        Assert.Equal(second, again.Origin);

        // Back where it was before it left, on screen 2.
        await harness.Service.ReturnAsync(window);
        Assert.Equal([DisplayId.Primary, second], harness.Runtime.Displays);
        Assert.Equal(second, harness.State(window).DisplayId);
        Assert.Equal(before.Bounds, harness.State(window).Bounds);
    }

    [Fact]
    public async Task An_app_that_restarts_goes_always_on_top_by_restarting_in_the_picture_in_picture_window()
    {
        Harness harness = new();
        await harness.DetectAsync(supported: true);
        WindowId old = harness.CreateWindow(frame: WindowFrame.Default with { RestartsToChangeScreen = true });

        HostDesktopOpenResult result = await harness.Service.ShowAsync(old, HostDesktopMode.AlwaysOnTop);

        Assert.Equal(HostDesktopOpenStatus.Opened, result.Status);
        HostDesktopWindow host = result.Window!;
        Assert.Equal(HostDesktopMode.AlwaysOnTop, host.Mode);
        Assert.Equal(DisplayKind.PictureInPicture, harness.Runtime.GetDisplayKind(host.DisplayId));
        Assert.Equal(host.DisplayId, Assert.Single(harness.RestartHost.Relaunched).Display);
        Assert.Contains(harness.Surfaces.Calls, call => call.Identifier == "openPip");
        Assert.DoesNotContain(harness.Surfaces.Calls, call => call.Identifier is "openHost" or "setIcon");
    }

    private sealed partial class Harness
    {
        public Harness(bool start = true)
        {
            Runtime = new WindowRuntime(new WindowBounds(0, 0, 1280, 720));
            SurfaceService = new DisplaySurfaceService(new FakeJsRuntime(Surfaces));
            Restarts = new WindowRestartCoordinator(Runtime, new WindowRestartRegistry(Runtime)) { Host = RestartHost = new FakeRestartHost(Runtime) };
            Service = new HostDesktopWindowService(SurfaceService, Runtime, Settings, restarts: Restarts);
            if (start)
            {
                Service.Start();
            }
        }

        public FakeModule Surfaces { get; } = new();

        public FakeSettings Settings { get; } = new();

        public WindowRuntime Runtime { get; }

        public DisplaySurfaceService SurfaceService { get; }

        public HostDesktopWindowService Service { get; }

        public WindowRestartCoordinator Restarts { get; }

        public FakeRestartHost RestartHost { get; }

        /// <summary>Asks the scripted module whether the browser has Document Picture-in-Picture.</summary>
        public Task DetectAsync(bool supported)
        {
            Surfaces.SupportsPictureInPicture = supported;
            return Service.DetectSupportAsync();
        }

        public WindowRuntimeState State(WindowId id) => Runtime.Windows.Single(window => window.Id == id);

        public WindowId CreateWindow(
            string title = "Notes",
            string? icon = null,
            WindowModality modality = WindowModality.Modeless,
            WindowId? owner = null,
            WindowFrame? frame = null)
        {
            WindowId id = WindowId.FromGuid(Guid.NewGuid());
            Runtime.Apply(new CreateWindowCommand(new WindowRuntimeState(
                id,
                AppId,
                WindowOwnerId.FromGuid(Guid.NewGuid()),
                title,
                icon,
                new WindowBounds(40, 30, 500, 360),
                null,
                0,
                WindowVisualState.Normal,
                new WindowConstraints(true, 320, 240, 2000, 1200),
                modality,
                owner) { Frame = frame ?? WindowFrame.Default }));
            return id;
        }
    }

    /// <summary>The shell's side of a restart: answers the warning, closes the window, starts the app again.</summary>
    internal sealed class FakeRestartHost(WindowRuntime runtime) : IWindowRestartHost
    {
        public bool Accept { get; set; } = true;

        public int Asked { get; private set; }

        public List<WindowRelaunchRequest> Relaunched { get; } = [];

        public ValueTask<bool> ConfirmAsync(WindowId windowId, CancellationToken cancellationToken)
        {
            Asked++;
            return ValueTask.FromResult(Accept);
        }

        public IReadOnlyList<string> ArgumentsOf(Guid instanceId) => [];

        public Task CloseAsync(WindowId windowId)
        {
            runtime.Apply(new ForceWindowCloseCommand(windowId));
            return Task.CompletedTask;
        }

        public Task<bool> RelaunchAsync(WindowRelaunchRequest request)
        {
            Relaunched.Add(request);
            Guid instance = Guid.NewGuid();
            request.Started(instance);
            runtime.Apply(new CreateWindowCommand(new WindowRuntimeState(
                WindowId.FromGuid(Guid.NewGuid()),
                request.AppId,
                WindowOwnerId.FromGuid(instance),
                "Craft",
                null,
                new WindowBounds(40, 30, 500, 360),
                null,
                0,
                WindowVisualState.Normal,
                new WindowConstraints(true, 320, 240, 2000, 1200))
            {
                Frame = WindowFrame.Default with { RestartsToChangeScreen = true },
                DisplayId = request.Display,
            }));
            return Task.FromResult(true);
        }
    }

    internal sealed class FakeJsRuntime(FakeModule surfaces) : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            Assert.Equal("import", identifier);
            return ValueTask.FromResult((TValue)(object)surfaces);
        }
    }

    internal sealed class FakeModule : IJSObjectReference
    {
        public string OpenReply { get; set; } = """{"status":"opened","width":800,"height":600}""";

        public string PipReply { get; set; } = """{"status":"opened","width":400,"height":300}""";

        public bool SupportsPictureInPicture { get; set; }

        /// <summary>Runs while <c>openPip</c> is pending, as the browser would.</summary>
        public Action? BeforePipReply { get; set; }

        public List<(string Identifier, object?[] Arguments)> Calls { get; } = [];

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            Calls.Add((identifier, args ?? []));
            if (identifier == "openPip")
            {
                BeforePipReply?.Invoke();
                BeforePipReply = null;
            }

            string json = identifier switch
            {
                "openHost" => OpenReply,
                "openPip" => PipReply,
                "supportsPictureInPicture" => SupportsPictureInPicture ? "true" : "false",
                _ => "null",
            };
            return ValueTask.FromResult(JsonSerializer.Deserialize<TValue>(json)!);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>The layered part of <see cref="IOsSettingsService"/> over one dictionary of qualified keys.</summary>
    private sealed class FakeSettings : IOsSettingsService
    {
        public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);

        public int Writes { get; private set; }

        public int Reads { get; private set; }

        public event EventHandler<OsSettingsChangedEventArgs>? DocumentChanged
        {
            add { }
            remove { }
        }

        public string? CurrentHomeDirectory => "/home/alice";

        public ValueTask<LayeredConfigSnapshot> ReadAsync(OsSettingsDocument document, CancellationToken cancellationToken = default)
        {
            Assert.Equal(ScreensSettingsDocuments.DocumentId, document.DocumentId);
            Reads++;
            return ValueTask.FromResult(new LayeredConfigSnapshot(
                Values.Where(value => document.Schema.Fields.ContainsKey(value.Key)).ToDictionary(StringComparer.Ordinal),
                new Dictionary<string, SettingLayer>(StringComparer.Ordinal),
                new HashSet<string>(StringComparer.Ordinal),
                []));
        }

        public ValueTask SetManyAsync(OsSettingsDocument document, IReadOnlyList<KeyValuePair<string, string>> values, SettingLayer target = SettingLayer.User, IAppFileSystemGateway? writer = null, CancellationToken cancellationToken = default)
        {
            foreach ((string key, string value) in values)
            {
                Assert.True(document.Schema.Fields.ContainsKey(key), key);
                Values[key] = value;
            }

            Writes++;
            return ValueTask.CompletedTask;
        }

        public ValueTask SetAsync(OsSettingsDocument document, string qualifiedKey, string value, SettingLayer target = SettingLayer.User, IAppFileSystemGateway? writer = null, CancellationToken cancellationToken = default) =>
            SetManyAsync(document, [new(qualifiedKey, value)], target, writer, cancellationToken);

        public ValueTask ResetAsync(OsSettingsDocument document, string qualifiedKey, SettingLayer target = SettingLayer.User, IAppFileSystemGateway? writer = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<string?> ReadFileAsync(OsSettingsFile file, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask<string> ReadValidatedFileAsync(OsSettingsFile file, ISettingsDocumentValidator validator, string defaultContent, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask WriteFileAsync(OsSettingsFile file, string content, IAppFileSystemGateway? writer = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask WatchAsync(OsSettingsDocument document, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }
}
