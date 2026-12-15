using Kazo.Os.Windowing.Abstractions;
using Kazo.Os.Windowing.Core;

namespace Kazo.Os.Windowing.Core.Tests;

/// <summary>Windows whose app restarts to change screen (ADR 0295): what the runtime refuses and allows.</summary>
public sealed class WindowRuntimeRestartTests
{
    private static readonly WindowBounds Area = new(0, 0, 1280, 720);
    private static readonly WindowBounds HostArea = new(0, 0, 800, 600);
    private static readonly DisplayId Second = DisplayId.FromNumber(2);
    private static readonly DisplayId Host = DisplayId.FromNumber(DisplayId.FirstHostNumber);

    [Fact]
    public void A_restarting_window_is_never_moved_to_another_screen_by_the_runtime()
    {
        WindowRuntime runtime = new(Area);
        runtime.Apply(new AddDisplayCommand(Second, Area));
        WindowRuntimeState window = State(1, restarts: true);
        runtime.Apply(new CreateWindowCommand(window));

        Assert.True(runtime.CanChangeScreen(window.Id));
        Assert.True(runtime.RestartsToChangeScreen(window.Id));
        Assert.Empty(runtime.Apply(new MoveWindowToDisplayCommand(window.Id, Second)));
        Assert.Equal(DisplayId.Primary, runtime.Windows.Single().DisplayId);
    }

    [Fact]
    public void A_window_that_cannot_change_screen_does_not_restart_either()
    {
        // canChangeScreen: false keeps blocking everything (ADR 0295 Q8).
        WindowRuntime runtime = new(Area);
        WindowRuntimeState window = State(1, restarts: true, canChangeScreen: false);
        runtime.Apply(new CreateWindowCommand(window));

        Assert.False(runtime.CanChangeScreen(window.Id));
        Assert.False(runtime.RestartsToChangeScreen(window.Id));
    }

    [Fact]
    public void A_modal_dialog_of_a_restarting_app_restarts_with_it()
    {
        WindowRuntime runtime = new(Area);
        WindowRuntimeState owner = State(1, restarts: true);
        runtime.Apply(new CreateWindowCommand(owner));
        WindowRuntimeState dialog = State(2, modality: WindowModality.OwnerModal, ownerId: owner.Id);
        runtime.Apply(new CreateWindowCommand(dialog));

        Assert.True(runtime.RestartsToChangeScreen(dialog.Id));
        Assert.True(runtime.RestartsToChangeScreen(owner.Id));
    }

    [Fact]
    public void An_ordinary_window_does_not_restart_to_change_screen()
    {
        WindowRuntime runtime = new(Area);
        runtime.Apply(new AddDisplayCommand(Second, Area));
        WindowRuntimeState window = State(1);
        runtime.Apply(new CreateWindowCommand(window));

        Assert.False(runtime.RestartsToChangeScreen(window.Id));
        Assert.NotEmpty(runtime.Apply(new MoveWindowToDisplayCommand(window.Id, Second)));
    }

    [Fact]
    public void A_main_window_created_on_an_empty_host_screen_enters_it_and_comes_back_to_screen_1()
    {
        // ADR 0295 §4: an app restarted on the computer's desktop opens there directly.
        WindowRuntime runtime = new(Area);
        runtime.Apply(new AddDisplayCommand(Host, HostArea, DisplayKind.HostWindow));
        WindowRuntimeState window = State(1, restarts: true) with { DisplayId = Host };

        IReadOnlyList<WindowEvent> events = runtime.Apply(new CreateWindowCommand(window));

        Assert.Contains(events, static e => e is WindowCreatedEvent);
        WindowRuntimeState created = runtime.Windows.Single();
        Assert.Equal(Host, created.DisplayId);
        Assert.Equal(HostArea, created.Bounds);
        Assert.Equal(created.Id, runtime.GetHostedWindow(Host));

        runtime.Apply(new RemoveDisplayCommand(Host));

        Assert.Equal(DisplayId.Primary, runtime.Windows.Single().DisplayId);
        Assert.Equal(window.Bounds, runtime.Windows.Single().Bounds);
    }

    [Fact]
    public void A_second_main_window_asked_on_a_taken_host_screen_opens_on_screen_1()
    {
        WindowRuntime runtime = new(Area);
        runtime.Apply(new AddDisplayCommand(Host, HostArea, DisplayKind.HostWindow));
        runtime.Apply(new CreateWindowCommand(State(1, restarts: true) with { DisplayId = Host }));

        runtime.Apply(new CreateWindowCommand(State(2) with { DisplayId = Host }));

        Assert.Equal(DisplayId.Primary, runtime.Windows.Single(window => window.Title == "Test 2").DisplayId);
    }

    private static WindowRuntimeState State(
        int seed,
        bool restarts = false,
        bool canChangeScreen = true,
        WindowModality modality = WindowModality.Modeless,
        WindowId? ownerId = null) =>
        new(
            WindowId.FromGuid(Guid.Parse($"30000000-0000-0000-0000-{seed:D12}")),
            $"org.kazoos.test{seed}",
            WindowOwnerId.FromGuid(Guid.Parse("40000000-0000-0000-0000-000000000001")),
            $"Test {seed}",
            null,
            new WindowBounds(20 * seed, 30 * seed, 640, 480),
            null,
            0,
            WindowVisualState.Normal,
            new WindowConstraints(true, 320, 240, 2000, 1200),
            modality,
            ownerId)
        {
            Frame = WindowFrame.Default with { CanChangeScreen = canChangeScreen, RestartsToChangeScreen = restarts },
        };
}
