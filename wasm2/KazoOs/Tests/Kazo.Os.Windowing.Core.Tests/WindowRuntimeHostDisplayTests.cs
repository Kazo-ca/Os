using Kazo.Os.Windowing.Abstractions;
using Kazo.Os.Windowing.Core;

namespace Kazo.Os.Windowing.Core.Tests;

/// <summary>Host screens of the window runtime: one app window on the computer's desktop (ADR 0294 §2).</summary>
public sealed class WindowRuntimeHostDisplayTests
{
    private static readonly WindowBounds PrimaryArea = new(0, 0, 1280, 720);
    private static readonly WindowBounds SecondArea = new(0, 0, 1920, 1040);
    private static readonly WindowBounds HostArea = new(0, 0, 800, 600);
    private static readonly DisplayId Second = DisplayId.FromNumber(2);
    private static readonly DisplayId Host = DisplayId.FromNumber(DisplayId.FirstHostNumber);

    [Fact]
    public void Host_numbers_start_above_the_numbers_of_the_user()
    {
        Assert.Equal(100, DisplayId.FirstHostNumber);
        Assert.True(Host.IsHost);
        Assert.False(DisplayId.Primary.IsHost);
        Assert.False(DisplayId.FromNumber(9).IsHost);
        Assert.Equal(DisplayKind.Screen, new AddDisplayCommand(Second, SecondArea).Kind);
        Assert.Equal(DisplayKind.Screen, default(DisplayKind));
    }

    [Fact]
    public void A_host_screen_is_listed_apart_from_the_screens_of_the_user()
    {
        WindowRuntime runtime = new(PrimaryArea);
        Assert.Equal(Host, runtime.NextHostDisplayId);
        runtime.Apply(new AddDisplayCommand(Second, SecondArea));

        IReadOnlyList<WindowEvent> added = runtime.Apply(new AddDisplayCommand(Host, HostArea, DisplayKind.HostWindow));
        runtime.Apply(new AddDisplayCommand(DisplayId.FromNumber(101), HostArea, DisplayKind.PictureInPicture));

        Assert.Equal(new DisplayAddedEvent(Host, HostArea, DisplayKind.HostWindow), Assert.Single(added));
        Assert.Equal([DisplayId.Primary, Second, Host, DisplayId.FromNumber(101)], runtime.Displays);
        Assert.Equal([DisplayId.Primary, Second], runtime.UserDisplays);
        Assert.Equal(DisplayId.FromNumber(3), runtime.NextDisplayId);
        Assert.Equal(DisplayId.FromNumber(102), runtime.NextHostDisplayId);
        Assert.Equal(DisplayKind.Screen, runtime.GetDisplayKind(DisplayId.Primary));
        Assert.Equal(DisplayKind.Screen, runtime.GetDisplayKind(Second));
        Assert.Equal(DisplayKind.HostWindow, runtime.GetDisplayKind(Host));
        Assert.Equal(DisplayKind.PictureInPicture, runtime.GetDisplayKind(DisplayId.FromNumber(101)));
        Assert.Throws<KeyNotFoundException>(() => runtime.GetDisplayKind(DisplayId.FromNumber(7)));
    }

    [Fact]
    public void A_screen_number_must_match_its_kind()
    {
        WindowRuntime runtime = new(PrimaryArea);

        Assert.Throws<ArgumentException>(() => runtime.Apply(new AddDisplayCommand(Second, HostArea, DisplayKind.HostWindow)));
        Assert.Throws<ArgumentException>(() => runtime.Apply(new AddDisplayCommand(Host, HostArea)));
        Assert.Throws<ArgumentOutOfRangeException>(() => runtime.Apply(new AddDisplayCommand(Host, HostArea, (DisplayKind)42)));
        Assert.Equal([DisplayId.Primary], runtime.Displays);
    }

    [Fact]
    public void A_window_sent_to_a_host_screen_fills_it_and_keeps_its_place_for_its_return()
    {
        WindowRuntime runtime = RuntimeWithHost();
        WindowRuntimeState window = CreateState(1);
        runtime.Apply(new CreateWindowCommand(window));

        IReadOnlyList<WindowEvent> moved = runtime.Apply(new MoveWindowToDisplayCommand(window.Id, Host));

        Assert.Equal(new WindowDisplayChangedEvent(window.Id, DisplayId.Primary, Host, HostArea, null), Assert.Single(moved));
        WindowRuntimeState hosted = Find(runtime, window.Id);
        Assert.Equal(Host, hosted.DisplayId);
        Assert.Equal(HostArea, hosted.Bounds);
        Assert.Equal(WindowVisualState.Normal, hosted.VisualState);
        Assert.Equal(window.Id, runtime.GetHostedWindow(Host));
        Assert.Null(runtime.GetHostedWindow(DisplayId.Primary));

        IReadOnlyList<WindowEvent> back = runtime.Apply(new MoveWindowToDisplayCommand(window.Id, DisplayId.Primary));

        Assert.Equal(new WindowDisplayChangedEvent(window.Id, Host, DisplayId.Primary, window.Bounds, null), Assert.Single(back));
        Assert.Equal(window.Bounds, Find(runtime, window.Id).Bounds);
        Assert.Null(runtime.GetHostedWindow(Host));
    }

    [Fact]
    public void A_maximized_window_comes_back_maximized_with_its_restore_geometry()
    {
        WindowRuntime runtime = RuntimeWithHost();
        WindowRuntimeState window = CreateState(1);
        runtime.Apply(new CreateWindowCommand(window));
        runtime.Apply(new MaximizeWindowCommand(window.Id));

        IReadOnlyList<WindowEvent> moved = runtime.Apply(new MoveWindowToDisplayCommand(window.Id, Host));

        Assert.Collection(
            moved,
            first => Assert.Equal(new WindowDisplayChangedEvent(window.Id, DisplayId.Primary, Host, HostArea, null), first),
            second => Assert.Equal(
                new WindowVisualStateChangedEvent(window.Id, WindowVisualState.Maximized, WindowVisualState.Normal, HostArea, null),
                second));

        IReadOnlyList<WindowEvent> removed = runtime.Apply(new RemoveDisplayCommand(Host));

        WindowRuntimeState back = Find(runtime, window.Id);
        Assert.Equal(DisplayId.Primary, back.DisplayId);
        Assert.Equal(WindowVisualState.Maximized, back.VisualState);
        Assert.Equal(PrimaryArea, back.Bounds);
        Assert.Equal(window.Bounds, back.RestoreBounds);
        Assert.Contains(
            new WindowVisualStateChangedEvent(window.Id, WindowVisualState.Normal, WindowVisualState.Maximized, PrimaryArea, window.Bounds),
            removed);
    }

    [Fact]
    public void A_minimized_window_shows_on_the_host_screen_and_comes_back_normal()
    {
        WindowRuntime runtime = RuntimeWithHost();
        WindowRuntimeState window = CreateState(1);
        runtime.Apply(new CreateWindowCommand(window));
        runtime.Apply(new MinimizeWindowCommand(window.Id));

        runtime.Apply(new MoveWindowToDisplayCommand(window.Id, Host));
        Assert.Equal(WindowVisualState.Normal, Find(runtime, window.Id).VisualState);

        runtime.Apply(new MoveWindowToDisplayCommand(window.Id, DisplayId.Primary));
        WindowRuntimeState back = Find(runtime, window.Id);
        Assert.Equal(WindowVisualState.Normal, back.VisualState);
        Assert.Equal(window.Bounds, back.Bounds);
    }

    [Fact]
    public void Removing_the_host_screen_brings_the_window_back_to_screen_one_even_from_another_screen()
    {
        WindowRuntime runtime = RuntimeWithHost();
        runtime.Apply(new AddDisplayCommand(Second, SecondArea));
        WindowRuntimeState window = CreateState(1) with { DisplayId = Second };
        runtime.Apply(new CreateWindowCommand(window));
        WindowBounds onSecond = Find(runtime, window.Id).Bounds;
        runtime.Apply(new MoveWindowToDisplayCommand(window.Id, Host));
        runtime.Apply(new RemoveDisplayCommand(Second));

        IReadOnlyList<WindowEvent> removed = runtime.Apply(new RemoveDisplayCommand(Host));

        WindowBounds expected = new(onSecond.X * 1280 / 1920, onSecond.Y * 720 / 1040, onSecond.Width, onSecond.Height);
        Assert.Collection(
            removed,
            first => Assert.Equal(new WindowDisplayChangedEvent(window.Id, Host, DisplayId.Primary, expected, null), first),
            second => Assert.Equal(new DisplayRemovedEvent(Host), second));
        Assert.Equal([DisplayId.Primary], runtime.Displays);
    }

    [Fact]
    public void A_host_screen_takes_a_single_main_window()
    {
        WindowRuntime runtime = RuntimeWithHost();
        WindowRuntimeState first = CreateState(1);
        WindowRuntimeState second = CreateState(2);
        runtime.Apply(new CreateWindowCommand(first));
        runtime.Apply(new CreateWindowCommand(second));
        runtime.Apply(new MoveWindowToDisplayCommand(first.Id, Host));

        Assert.Throws<InvalidOperationException>(() => runtime.Apply(new MoveWindowToDisplayCommand(second.Id, Host)));
        Assert.Equal(DisplayId.Primary, Find(runtime, second.Id).DisplayId);
        Assert.Empty(runtime.Apply(new MoveWindowToDisplayCommand(first.Id, Host)));
    }

    [Fact]
    public void The_modal_family_opens_and_moves_with_the_hosted_window()
    {
        WindowRuntime runtime = RuntimeWithHost();
        WindowRuntimeState owner = CreateState(1);
        runtime.Apply(new CreateWindowCommand(owner));
        WindowRuntimeState before = CreateState(2, WindowModality.OwnerModal, owner.Id, new WindowBounds(100, 100, 400, 300));
        runtime.Apply(new CreateWindowCommand(before));

        runtime.Apply(new MoveWindowToDisplayCommand(before.Id, Host));

        Assert.Equal(Host, Find(runtime, owner.Id).DisplayId);
        Assert.Equal(HostArea, Find(runtime, owner.Id).Bounds);
        WindowRuntimeState movedModal = Find(runtime, before.Id);
        Assert.Equal(Host, movedModal.DisplayId);
        Assert.Equal(new WindowBounds(100 * 800 / 1280.0, 100 * 600 / 720.0, 400, 300), movedModal.Bounds);
        Assert.Equal(owner.Id, runtime.GetHostedWindow(Host));

        runtime.Apply(new ForceWindowCloseCommand(before.Id));
        WindowRuntimeState after = CreateState(3, WindowModality.OwnerModal, owner.Id, new WindowBounds(10, 10, 300, 200));
        runtime.Apply(new CreateWindowCommand(after));
        Assert.Equal(Host, Find(runtime, after.Id).DisplayId);

        // A modal window keeps its frame on the host screen: it still moves.
        Assert.Single(runtime.Apply(new MoveWindowCommand(after.Id, 50, 60)));
    }

    [Fact]
    public void Another_window_asked_on_a_host_screen_opens_on_screen_one()
    {
        WindowRuntime runtime = RuntimeWithHost();
        WindowRuntimeState hosted = CreateState(1);
        runtime.Apply(new CreateWindowCommand(hosted));
        runtime.Apply(new MoveWindowToDisplayCommand(hosted.Id, Host));

        WindowRuntimeState other = CreateState(2) with { DisplayId = Host };
        runtime.Apply(new CreateWindowCommand(other));

        Assert.Equal(DisplayId.Primary, Find(runtime, other.Id).DisplayId);
        Assert.Equal(hosted.Id, runtime.GetHostedWindow(Host));
    }

    [Fact]
    public void Maximize_minimize_snap_move_and_resize_do_nothing_on_the_hosted_window()
    {
        WindowRuntime runtime = RuntimeWithHost();
        WindowRuntimeState window = CreateState(1);
        runtime.Apply(new CreateWindowCommand(window));
        runtime.Apply(new MoveWindowToDisplayCommand(window.Id, Host));

        Assert.Empty(runtime.Apply(new MaximizeWindowCommand(window.Id)));
        Assert.Empty(runtime.Apply(new MinimizeWindowCommand(window.Id)));
        Assert.Empty(runtime.Apply(new RestoreWindowCommand(window.Id)));
        Assert.Empty(runtime.Apply(new SnapWindowCommand(window.Id, new WindowBounds(0, 0, 400, 600))));
        Assert.Empty(runtime.Apply(new MoveWindowCommand(window.Id, 10, 10)));
        Assert.Empty(runtime.Apply(new ResizeWindowCommand(window.Id, new WindowBounds(0, 0, 500, 500))));

        WindowRuntimeState hosted = Find(runtime, window.Id);
        Assert.Equal(HostArea, hosted.Bounds);
        Assert.Equal(WindowVisualState.Normal, hosted.VisualState);
        Assert.False(hosted.IsSnapped);
    }

    [Fact]
    public void The_hosted_window_follows_the_size_of_its_host_window()
    {
        WindowRuntime runtime = RuntimeWithHost();
        WindowRuntimeState window = CreateState(1);
        runtime.Apply(new CreateWindowCommand(window));
        runtime.Apply(new MoveWindowToDisplayCommand(window.Id, Host));

        // Larger than the window's maximum size (2000 x 1200): the content still fills the browser window.
        WindowBounds larger = new(0, 0, 2400, 1300);
        runtime.Apply(new ChangeViewportCommand(larger, Host));

        Assert.Equal(larger, Find(runtime, window.Id).Bounds);
        runtime.Apply(new MoveWindowToDisplayCommand(window.Id, DisplayId.Primary));
        Assert.Equal(window.Bounds, Find(runtime, window.Id).Bounds);
    }

    [Fact]
    public void A_window_that_cannot_change_screen_stays_out_of_host_screens()
    {
        WindowRuntime runtime = RuntimeWithHost();
        WindowRuntimeState window = CreateState(1) with { Frame = WindowFrame.Default with { CanChangeScreen = false } };
        runtime.Apply(new CreateWindowCommand(window));

        Assert.Empty(runtime.Apply(new MoveWindowToDisplayCommand(window.Id, Host)));
        Assert.Equal(DisplayId.Primary, Find(runtime, window.Id).DisplayId);
    }

    [Fact]
    public void Closing_the_hosted_window_leaves_its_host_screen_empty()
    {
        WindowRuntime runtime = RuntimeWithHost();
        WindowRuntimeState first = CreateState(1);
        WindowRuntimeState second = CreateState(2);
        runtime.Apply(new CreateWindowCommand(first));
        runtime.Apply(new CreateWindowCommand(second));
        runtime.Apply(new MoveWindowToDisplayCommand(first.Id, Host));

        runtime.Apply(new ForceWindowCloseCommand(first.Id));

        Assert.Null(runtime.GetHostedWindow(Host));
        runtime.Apply(new MoveWindowToDisplayCommand(second.Id, Host));
        Assert.Equal(second.Id, runtime.GetHostedWindow(Host));
    }

    [Fact]
    public void A_window_moves_from_one_host_screen_to_another_and_still_returns_to_its_place()
    {
        WindowRuntime runtime = RuntimeWithHost();
        DisplayId pip = runtime.NextHostDisplayId;
        WindowBounds pipArea = new(0, 0, 400, 300);
        runtime.Apply(new AddDisplayCommand(pip, pipArea, DisplayKind.PictureInPicture));
        WindowRuntimeState window = CreateState(1);
        runtime.Apply(new CreateWindowCommand(window));
        runtime.Apply(new MoveWindowToDisplayCommand(window.Id, Host));

        runtime.Apply(new MoveWindowToDisplayCommand(window.Id, pip));

        Assert.Equal(pipArea, Find(runtime, window.Id).Bounds);
        Assert.Null(runtime.GetHostedWindow(Host));
        Assert.Equal(window.Id, runtime.GetHostedWindow(pip));
        runtime.Apply(new RemoveDisplayCommand(pip));
        Assert.Equal(window.Bounds, Find(runtime, window.Id).Bounds);
    }

    private static WindowRuntime RuntimeWithHost()
    {
        WindowRuntime runtime = new(PrimaryArea);
        runtime.Apply(new AddDisplayCommand(Host, HostArea, DisplayKind.HostWindow));
        return runtime;
    }

    private static WindowRuntimeState Find(WindowRuntime runtime, WindowId id) =>
        runtime.Windows.Single(window => window.Id == id);

    private static WindowRuntimeState CreateState(
        int seed,
        WindowModality modality = WindowModality.Modeless,
        WindowId? ownerId = null,
        WindowBounds? bounds = null) =>
        new(
            WindowId.FromGuid(Guid.Parse($"10000000-0000-0000-0000-{seed:D12}")),
            $"org.kazoos.test{seed}",
            WindowOwnerId.FromGuid(Guid.Parse($"20000000-0000-0000-0000-{seed:D12}")),
            $"Test {seed}",
            null,
            bounds ?? new WindowBounds(20 * seed, 30 * seed, 640, 480),
            null,
            0,
            WindowVisualState.Normal,
            new WindowConstraints(true, 320, 240, 2000, 1200),
            modality,
            ownerId);
}
