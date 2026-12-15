using Kazo.Os.AppSdk.Blazor;
using Kazo.Os.AppSdk.Blazor.ContextMenus;
using Kazo.Os.Platform.Blazor.Windows;
using Kazo.Os.Platform.Core.Shell;
using Kazo.Os.Windowing.Abstractions;
using Kazo.Os.Windowing.Blazor;
using Kazo.Os.Windowing.Core;

namespace Kazo.Os.Platform.Blazor.Tests.Display;

/// <summary>
/// « Toujours au-dessus » (ADR 0294 §1 and §6): the entry of the three window menus and the
/// <see cref="WindowKeyboardAction.ToggleAlwaysOnTop"/> shortcut, against a scripted
/// <c>displaySurfaces.js</c>.
/// </summary>
public sealed partial class HostDesktopMenuTests
{
    [Fact]
    public async Task A_main_window_offers_always_on_top_with_its_shortcut_when_the_browser_has_the_api()
    {
        using Harness harness = new();
        WindowId window = harness.CreateWindow();
        Assert.Null(harness.Commands.GetAlwaysOnTopMenuItem(window));

        await harness.DetectAsync(supported: true);
        WindowAlwaysOnTopMenuItem item = Assert.IsType<WindowAlwaysOnTopMenuItem>(harness.Commands.GetAlwaysOnTopMenuItem(window));

        Assert.False(item.LeavesAlwaysOnTop);
        Assert.Equal("Always on top", item.Label);
        Assert.Equal("Ctrl+Alt+Shift+Down", item.Shortcut);
        Assert.True(item.IsEnabled);
        Assert.False(item.RestartsApp);
        Assert.Equal("toggle-always-on-top", WindowKeyBindingsSettingsDocuments.KeyOf(WindowKeyboardAction.ToggleAlwaysOnTop));
        Assert.Null(harness.Commands.GetAlwaysOnTopMenuItem(harness.CreateWindow(modality: WindowModality.OwnerModal, owner: window)));
    }

    [Fact]
    public async Task The_menu_puts_always_on_top_after_the_desktop_entry_and_before_other_screen()
    {
        using Harness harness = new();
        WindowId window = harness.CreateWindow();
        await harness.DetectAsync(supported: true);

        KazoMenuGroupDefinition places = harness.Menu(window, WindowMenuKind.MaximizeButton).Groups.Last();

        Assert.Equal(
            [WindowManagerOverlays.ShowOnHostDesktopItemId, WindowManagerOverlays.AlwaysOnTopItemId, WindowManagerOverlays.OtherScreenItemId],
            places.Items.Select(item => item.Id));
        Assert.Equal("Ctrl+Alt+Shift+Down", places.Items[1].Shortcut);
        Assert.False(places.Items[1].IsDisabled);
    }

    [Fact]
    public async Task Always_on_top_the_menu_offers_a_window_of_its_own_and_the_way_back()
    {
        using Harness harness = new();
        WindowId window = harness.CreateWindow();
        await harness.DetectAsync(supported: true);
        KazoMenuItemDefinition onTop = harness.Menu(window, WindowMenuKind.Window).Groups.Last().Items[1];

        await onTop.OnClick.InvokeAsync(null);
        Assert.Equal(HostDesktopMode.AlwaysOnTop, harness.Service.Find(window)?.Mode);

        KazoMenuGroupDefinition places = harness.Menu(window, WindowMenuKind.Window).Groups.Last();
        Assert.Equal(
            [WindowManagerOverlays.ReturnToDesktopItemId, WindowManagerOverlays.LeaveAlwaysOnTopItemId, WindowManagerOverlays.OtherScreenItemId],
            places.Items.Select(item => item.Id));
        Assert.Equal("Show on the computer's desktop", places.Items[1].Title);

        await places.Items[1].OnClick.InvokeAsync(null);
        Assert.Equal(HostDesktopMode.Window, harness.Service.Find(window)?.Mode);
        Assert.Contains(harness.Surfaces.Calls, call => call.Identifier == "openHost");

        // From a window of its own, « Toujours au-dessus » is offered again.
        Assert.Equal(WindowManagerOverlays.AlwaysOnTopItemId, harness.Menu(window, WindowMenuKind.Window).Groups.Last().Items[1].Id);
    }

    [Fact]
    public async Task The_shortcut_sends_the_active_window_always_on_top_and_brings_it_back()
    {
        using Harness harness = new();
        WindowId window = harness.CreateWindow();
        harness.Runtime.Apply(new FocusWindowCommand(window));
        await harness.DetectAsync(supported: true);

        Assert.True(await harness.Commands.ExecuteAsync(WindowKeyboardAction.ToggleAlwaysOnTop));
        Assert.Equal(HostDesktopMode.AlwaysOnTop, harness.Service.Find(window)?.Mode);
        Assert.Contains(harness.Surfaces.Calls, call => call.Identifier == "openPip");

        Assert.True(await harness.Commands.ExecuteAsync(WindowKeyboardAction.ToggleAlwaysOnTop));
        Assert.Null(harness.Service.Find(window));
        Assert.Equal(DisplayId.Primary, harness.State(window).DisplayId);
    }

    [Fact]
    public async Task Without_the_api_the_shortcut_does_nothing()
    {
        using Harness harness = new();
        WindowId window = harness.CreateWindow();
        harness.Runtime.Apply(new FocusWindowCommand(window));
        await harness.DetectAsync(supported: false);

        Assert.False(await harness.Commands.ExecuteAsync(WindowKeyboardAction.ToggleAlwaysOnTop));
        Assert.DoesNotContain(harness.Surfaces.Calls, call => call.Identifier == "openPip");
    }

    [Fact]
    public async Task A_window_that_must_stay_has_always_on_top_greyed_and_a_restarting_app_carries_the_warning()
    {
        using Harness harness = new();
        WindowId stays = harness.CreateWindow(frame: WindowFrame.Default with { CanChangeScreen = false });
        WindowId restarts = harness.CreateWindow(frame: WindowFrame.Default with { RestartsToChangeScreen = true });
        await harness.DetectAsync(supported: true);
        List<WindowId> refused = [];
        harness.Commands.ScreenChangeRefused += refused.Add;

        WindowAlwaysOnTopMenuItem greyed = harness.Commands.GetAlwaysOnTopMenuItem(stays)!;
        Assert.False(greyed.IsEnabled);
        Assert.True(greyed.MustStayOnScreen);
        Assert.False(await harness.Commands.ToggleAlwaysOnTopAsync(stays));
        Assert.Equal([stays], refused);

        KazoMenuGroupDefinition places = harness.Menu(stays, WindowMenuKind.Window).Groups.Last();
        Assert.Equal(
            [WindowManagerOverlays.ShowOnHostDesktopItemId, WindowManagerOverlays.HostDesktopUnavailableItemId, WindowManagerOverlays.AlwaysOnTopItemId, WindowManagerOverlays.OtherScreenItemId],
            places.Items.Select(item => item.Id));
        Assert.True(places.Items[2].IsDisabled);

        WindowAlwaysOnTopMenuItem warned = harness.Commands.GetAlwaysOnTopMenuItem(restarts)!;
        Assert.True(warned.IsEnabled);
        Assert.True(warned.RestartsApp);
        Assert.Equal(WindowMenuDefinitions.RestartWarningIcon, harness.Menu(restarts, WindowMenuKind.Window).Groups.Last().Items[1].Icon);
    }
}
