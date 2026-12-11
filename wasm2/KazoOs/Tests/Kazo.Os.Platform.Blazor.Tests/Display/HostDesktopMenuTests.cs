using Kazo.Os.AppSdk.Blazor;
using Kazo.Os.AppSdk.Blazor.ContextMenus;
using Kazo.Os.Platform.Blazor.Display;
using Kazo.Os.Platform.Blazor.Shell;
using Kazo.Os.Platform.Blazor.Tests.Localization;
using Kazo.Os.Platform.Blazor.Windows;
using Kazo.Os.Platform.Core.Shell;
using Kazo.Os.Windowing.Abstractions;
using Kazo.Os.Windowing.Blazor;
using Kazo.Os.Windowing.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace Kazo.Os.Platform.Blazor.Tests.Display;

/// <summary>
/// « Afficher sur le bureau de l'ordinateur » and « Ramener dans Kazo OS » (ADR 0294 §6): the entry of
/// the three window menus, the <see cref="WindowKeyboardAction.ToggleHostDesktop"/> shortcut, and
/// the taskbar button of a window shown on the computer's desktop (ADR 0294 §3), against a scripted
/// <c>displaySurfaces.js</c>.
/// </summary>
public sealed partial class HostDesktopMenuTests
{
    private const string AppId = "org.kazoos.texteditor";

    [Fact]
    public void A_main_window_offers_to_go_to_the_computer_s_desktop_with_its_shortcut()
    {
        using Harness harness = new();
        WindowId window = harness.CreateWindow();

        WindowHostDesktopMenuItem item = Assert.IsType<WindowHostDesktopMenuItem>(harness.Commands.GetHostDesktopMenuItem(window));

        Assert.False(item.BringsBack);
        Assert.Equal("Show on the computer's desktop", item.Label);
        Assert.Equal("Ctrl+Alt+Shift+Up", item.Shortcut);
        Assert.True(item.IsEnabled);
        Assert.False(item.RestartsApp);
        Assert.False(item.MustStayOnScreen);
        Assert.Equal("toggle-host-desktop", WindowKeyBindingsSettingsDocuments.KeyOf(WindowKeyboardAction.ToggleHostDesktop));
    }

    [Fact]
    public void Modal_windows_dialogs_windows_without_a_button_and_hosts_without_the_service_have_no_entry()
    {
        using Harness harness = new();
        WindowId main = harness.CreateWindow();
        WindowId modal = harness.CreateWindow(modality: WindowModality.OwnerModal, owner: main);
        WindowId noButton = harness.CreateWindow(frame: WindowFrame.Default with { ShowInTaskbar = false });

        Assert.Null(harness.Commands.GetHostDesktopMenuItem(modal));
        Assert.Null(harness.Commands.GetHostDesktopMenuItem(noButton));
        Assert.NotNull(harness.Commands.GetHostDesktopMenuItem(main));

        using Harness phone = new(start: false);
        Assert.Null(phone.Commands.GetHostDesktopMenuItem(phone.CreateWindow()));
        harness.Commands.HostDesktop = null;
        Assert.Null(harness.Commands.GetHostDesktopMenuItem(main));
    }

    [Fact]
    public async Task The_entry_takes_the_window_out_then_brings_it_back()
    {
        using Harness harness = new();
        WindowId window = harness.CreateWindow();
        WindowBounds before = harness.State(window).Bounds;

        Assert.True(await harness.Commands.ToggleHostDesktopAsync(window));
        Assert.True(harness.State(window).DisplayId.IsHost);
        WindowHostDesktopMenuItem back = harness.Commands.GetHostDesktopMenuItem(window)!;
        Assert.True(back.BringsBack);
        Assert.Equal("Bring back into Kazo OS", back.Label);
        Assert.True(back.IsEnabled);

        Assert.True(await harness.Commands.ToggleHostDesktopAsync(window));
        Assert.Equal(DisplayId.Primary, harness.State(window).DisplayId);
        Assert.Equal(before, harness.State(window).Bounds);
        Assert.Empty(harness.Service.Windows);
    }

    [Fact]
    public async Task The_shortcut_toggles_the_active_window()
    {
        using Harness harness = new();
        WindowId window = harness.CreateWindow();
        harness.Runtime.Apply(new FocusWindowCommand(window));

        Assert.True(await harness.Commands.ExecuteAsync(WindowKeyboardAction.ToggleHostDesktop));
        Assert.NotNull(harness.Service.Find(window));

        Assert.True(await harness.Commands.ExecuteAsync(WindowKeyboardAction.ToggleHostDesktop));
        Assert.Null(harness.Service.Find(window));
    }

    [Fact]
    public async Task A_window_that_must_stay_on_its_screen_has_the_entry_greyed_and_is_refused()
    {
        using Harness harness = new();
        WindowId window = harness.CreateWindow(frame: WindowFrame.Default with { CanChangeScreen = false });
        List<WindowId> refused = [];
        harness.Commands.ScreenChangeRefused += refused.Add;

        WindowHostDesktopMenuItem item = harness.Commands.GetHostDesktopMenuItem(window)!;
        Assert.False(item.IsEnabled);
        Assert.True(item.MustStayOnScreen);
        Assert.False(item.RestartsApp);

        Assert.False(await harness.Commands.ToggleHostDesktopAsync(window));
        Assert.Equal([window], refused);
        Assert.DoesNotContain(harness.Surfaces.Calls, call => call.Identifier == "openHost");
    }

    [Fact]
    public void A_window_whose_app_restarts_carries_the_warning()
    {
        using Harness harness = new();
        WindowId window = harness.CreateWindow(frame: WindowFrame.Default with { RestartsToChangeScreen = true });

        WindowHostDesktopMenuItem item = harness.Commands.GetHostDesktopMenuItem(window)!;

        Assert.True(item.IsEnabled);
        Assert.True(item.RestartsApp);
    }

    [Fact]
    public async Task A_blocked_browser_window_leaves_the_app_in_kazo_os()
    {
        using Harness harness = new();
        WindowId window = harness.CreateWindow();
        harness.Surfaces.OpenReply = """{"status":"blocked","width":0,"height":0}""";

        Assert.False(await harness.Commands.ToggleHostDesktopAsync(window));

        Assert.Equal(DisplayId.Primary, harness.State(window).DisplayId);
        Assert.Equal("Show on the computer's desktop", harness.Commands.GetHostDesktopMenuItem(window)!.Label);
    }

    [Theory]
    [InlineData(WindowMenuKind.Window)]
    [InlineData(WindowMenuKind.MaximizeButton)]
    public void Both_title_bar_menus_put_the_entry_beside_other_screen(WindowMenuKind kind)
    {
        using Harness harness = new();
        WindowId window = harness.CreateWindow();

        KazoMenuGroupDefinition places = harness.Menu(window, kind).Groups.Last();

        Assert.Equal(
            [WindowManagerOverlays.ShowOnHostDesktopItemId, WindowManagerOverlays.OtherScreenItemId],
            places.Items.Select(item => item.Id));
        KazoMenuItemDefinition entry = places.Items[0];
        Assert.False(entry.IsDisabled);
        Assert.Null(entry.Icon);
        Assert.Equal("Ctrl+Alt+Shift+Up", entry.Shortcut);
    }

    [Fact]
    public void The_menu_marks_a_restart_with_the_warning_icon_and_greys_a_window_that_must_stay()
    {
        using Harness harness = new();
        WindowId restarts = harness.CreateWindow(frame: WindowFrame.Default with { RestartsToChangeScreen = true });
        WindowId stays = harness.CreateWindow(frame: WindowFrame.Default with { CanChangeScreen = false });

        KazoMenuItemDefinition warned = harness.Menu(restarts, WindowMenuKind.Window).Groups.Last().Items[0];
        Assert.Equal(WindowMenuDefinitions.RestartWarningIcon, warned.Icon);

        KazoMenuGroupDefinition places = harness.Menu(stays, WindowMenuKind.Window).Groups.Last();
        Assert.Equal(
            [WindowManagerOverlays.ShowOnHostDesktopItemId, WindowManagerOverlays.HostDesktopUnavailableItemId, WindowManagerOverlays.OtherScreenItemId],
            places.Items.Select(item => item.Id));
        Assert.True(places.Items[0].IsDisabled);
        Assert.True(places.Items[1].IsDisabled);
        Assert.Equal("Not available yet for this app: known issue, a fix is in progress", places.Items[1].Title);
    }

    [Fact]
    public async Task Outside_the_os_the_menu_brings_the_window_back_and_its_placement_entries_are_off()
    {
        using Harness harness = new();
        WindowId window = harness.CreateWindow();
        await harness.Commands.ToggleHostDesktopAsync(window);

        KazoMenuDefinition menu = harness.Menu(window, WindowMenuKind.Window);

        KazoMenuItemDefinition back = menu.Groups.Last().Items[0];
        Assert.Equal(WindowManagerOverlays.ReturnToDesktopItemId, back.Id);
        Assert.False(back.IsDisabled);
        Dictionary<WindowKeyboardAction, bool> enabled = harness.Commands.GetMenuItems(window).ToDictionary(item => item.Action, item => item.IsEnabled);
        Assert.False(enabled[WindowKeyboardAction.ToggleMaximize]);
        Assert.False(enabled[WindowKeyboardAction.Minimize]);
        Assert.False(enabled[WindowKeyboardAction.Move]);
        Assert.False(enabled[WindowKeyboardAction.Resize]);
        Assert.False(enabled[WindowKeyboardAction.SnapLeft]);
        Assert.True(enabled[WindowKeyboardAction.Close]);

        await back.OnClick.InvokeAsync(null);
        Assert.Equal(DisplayId.Primary, harness.State(window).DisplayId);
    }

    [Fact]
    public async Task The_taskbar_button_is_marked_and_its_click_brings_the_browser_window_forward()
    {
        using Harness harness = new();
        WindowId window = harness.CreateWindow();
        using TaskbarWindowSourceAdapter source = new(harness.Runtime);
        // Activate needs neither the close coordinator nor the close guards.
        TaskbarCommandDispatcherAdapter dispatcher = new(harness.Runtime, null!, null!) { HostDesktop = harness.Service };
        Assert.False(source.Windows.Single().IsOnHostDesktop);

        await harness.Commands.ToggleHostDesktopAsync(window);
        Assert.True(source.Windows.Single().IsOnHostDesktop);

        dispatcher.Activate(window);
        await Task.Yield();
        Assert.Contains(harness.Surfaces.Calls, call => call.Identifier == "focus");
        Assert.True(harness.State(window).IsFocused);
    }

    private sealed class Harness : IDisposable
    {
        private readonly ServiceProvider _provider;

        public Harness(bool start = true)
        {
            ServiceCollection services = new();
            services.AddEnglishLocalizer();
            _provider = services.BuildServiceProvider();
            Runtime = new WindowRuntime(new WindowBounds(0, 0, 1280, 720));
            DisplaySurfaceService surfaces = new(new HostDesktopWindowServiceTests.FakeJsRuntime(Surfaces));
            WindowRestartCoordinator restarts = new(Runtime, new WindowRestartRegistry(Runtime))
            {
                Host = new HostDesktopWindowServiceTests.FakeRestartHost(Runtime),
            };
            Service = new HostDesktopWindowService(surfaces, Runtime, restarts: restarts);
            if (start)
            {
                Service.Start();
            }

            Commands = new WindowKeyboardCommands(Runtime) { HostDesktop = Service };
        }

        public HostDesktopWindowServiceTests.FakeModule Surfaces { get; } = new();

        /// <summary>Says whether the scripted browser has Document Picture-in-Picture, as the shell detects it.</summary>
        public Task DetectAsync(bool supported)
        {
            Surfaces.SupportsPictureInPicture = supported;
            return Service.DetectSupportAsync();
        }

        public WindowRuntime Runtime { get; }

        public HostDesktopWindowService Service { get; }

        public WindowKeyboardCommands Commands { get; }

        public WindowRuntimeState State(WindowId id) => Runtime.Windows.Single(window => window.Id == id);

        /// <summary>Builds a window menu the way the title bar and the taskbar button do.</summary>
        public KazoMenuDefinition Menu(WindowId window, WindowMenuKind kind)
        {
            KazoMenuDefinition definition = new("window-menu");
            WindowMenuDefinitions.AddWindowEntries(
                definition,
                Commands,
                _provider.GetRequiredService<IStringLocalizer<Strings>>(),
                window,
                kind,
                this);
            return definition;
        }

        public WindowId CreateWindow(
            WindowModality modality = WindowModality.Modeless,
            WindowId? owner = null,
            WindowFrame? frame = null)
        {
            WindowId id = WindowId.FromGuid(Guid.NewGuid());
            Runtime.Apply(new CreateWindowCommand(new WindowRuntimeState(
                id,
                AppId,
                WindowOwnerId.FromGuid(Guid.NewGuid()),
                "Notes",
                null,
                new WindowBounds(40, 30, 500, 360),
                null,
                0,
                WindowVisualState.Normal,
                new WindowConstraints(true, 320, 240, 2000, 1200),
                modality,
                owner) { Frame = frame ?? WindowFrame.Default }));
            return id;
        }

        public void Dispose()
        {
            Commands.Dispose();
            _provider.Dispose();
        }
    }
}
