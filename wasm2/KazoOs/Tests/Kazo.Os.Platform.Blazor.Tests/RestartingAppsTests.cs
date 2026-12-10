using Kazo.Os.App.Abstractions;
using Kazo.Os.AppSdk.Blazor;
using Kazo.Os.AppSdk;
using Kazo.Os.Platform.Blazor.Windows;
using Kazo.Os.Platform.Core.Shell;
using Kazo.Os.Tests.Support;
using Kazo.Os.Windowing.Abstractions;
using Kazo.Os.Windowing.Core;

namespace Kazo.Os.Platform.Blazor.Tests;

/// <summary>
/// Apps that restart to change screen (ADR 0295): the « Autre écran » routing, the restart itself
/// (warning, context, close, relaunch at the target with the old size), the forced restart when a
/// screen goes away, and what the OS keeps for each instance.
/// </summary>
public sealed class RestartingAppsTests
{
    private static readonly WindowBounds Area = new(0, 0, 1280, 720);
    private static readonly DisplayId Second = DisplayId.FromNumber(2);
    private static readonly Guid OldInstance = Guid.Parse("80000000-0000-0000-0000-000000000001");

    [Fact]
    public void The_manifest_switch_becomes_the_window_frame_flag()
    {
        Assert.True(WindowLaunchCoordinator.ToFrame(new WindowOptions { ScreenChange = WindowScreenChange.Restart }).RestartsToChangeScreen);
        Assert.False(WindowLaunchCoordinator.ToFrame(new WindowOptions()).RestartsToChangeScreen);
        WindowFrame blocked = WindowLaunchCoordinator.ToFrame(new WindowOptions { ScreenChange = WindowScreenChange.Restart, CanChangeScreen = false });
        Assert.False(blocked.MovesBetweenScreens);
    }

    [Fact]
    public void A_restarting_window_lists_its_screens_and_marks_them_with_the_warning_icon()
    {
        (_, WindowKeyboardCommands commands, _, WindowId id) = Create(screens: 3);

        Assert.True(commands.RestartsToChangeScreen(id));
        Assert.Equal([false, true, true], commands.GetScreenMenuItems(id).Select(item => item.IsEnabled));
    }

    [Fact]
    public async Task Without_a_restart_routine_the_move_is_refused_with_a_notice()
    {
        (WindowRuntime runtime, WindowKeyboardCommands commands, _, WindowId id) = Create(screens: 2);
        List<WindowId> refused = [];
        commands.ScreenChangeRefused += refused.Add;

        Assert.False(await commands.MoveToScreenAsync(id, Second));
        Assert.False(commands.MoveToScreen(id, Second));

        Assert.Equal([id], refused);
        Assert.Equal(DisplayId.Primary, runtime.Windows.Single().DisplayId);
    }

    [Fact]
    public async Task Screen_entries_and_shortcuts_go_through_the_restart_routine()
    {
        (_, WindowKeyboardCommands commands, _, WindowId id) = Create(screens: 2);
        List<DisplayId?> asked = [];
        commands.RestartOnScreen = async (window, destination) =>
        {
            asked.Add(await destination());
            return true;
        };

        Assert.True(await commands.MoveToScreenAsync(id, Second));
        Assert.True(await commands.ExecuteAsync(WindowKeyboardAction.MoveToNextScreen));
        Assert.False(await commands.MoveToScreenAsync(id, DisplayId.Primary));

        Assert.Equal([Second, Second], asked);
    }

    [Fact]
    public async Task A_new_screen_opens_only_once_the_user_accepted()
    {
        (_, WindowKeyboardCommands commands, _, WindowId id) = Create(screens: 1);
        int opened = 0;
        commands.OpenScreen = () =>
        {
            opened++;
            return Task.FromResult<DisplayId?>(Second);
        };
        commands.RestartOnScreen = (_, _) => Task.FromResult(false);

        Assert.False(await commands.MoveToNewScreenAsync(id));

        Assert.Equal(0, opened);
    }

    [Fact]
    public async Task Cancelling_the_warning_leaves_the_app_as_it_is()
    {
        (WindowRuntime runtime, _, WindowRestartCoordinator coordinator, WindowId id) = Create(screens: 2);
        FakeHost host = new(runtime) { Accept = false };
        coordinator.Host = host;
        bool destinationAsked = false;

        bool restarted = await coordinator.RestartAsync(
            id,
            () =>
            {
                destinationAsked = true;
                return Task.FromResult<DisplayId?>(Second);
            },
            WindowRestartReason.ScreenChange);

        Assert.False(restarted);
        Assert.False(destinationAsked);
        Assert.Equal(0, host.Closed);
        Assert.Empty(host.Relaunched);
        Assert.Equal(id, runtime.Windows.Single().Id);
    }

    [Fact]
    public async Task Accepting_restarts_the_app_on_the_target_with_its_context_and_old_size()
    {
        (WindowRuntime runtime, _, WindowRestartCoordinator coordinator, WindowId id) = Create(screens: 2);
        WindowRestartRegistry registry = Registry(coordinator);
        FakeHost host = new(runtime) { Arguments = ["/home/user/old.txt", "--readonly"] };
        coordinator.Host = host;
        List<WindowRestartReason> notified = [];
        registry.SetHandler(OldInstance, (reason, _) =>
        {
            notified.Add(reason);
            registry.SetState(OldInstance, new byte[] { 1, 2, 3 });
            return ValueTask.CompletedTask;
        });
        registry.SetCurrentDocument(OldInstance, "/home/user/new.txt");
        runtime.Apply(new ResizeWindowCommand(id, new WindowBounds(40, 40, 700, 500)));
        runtime.Apply(new CompleteWindowResizeCommand(id));

        bool restarted = await coordinator.RestartAsync(id, () => Task.FromResult<DisplayId?>(Second), WindowRestartReason.ScreenChange);

        Assert.True(restarted);
        Assert.Equal([WindowRestartReason.ScreenChange], notified);
        Assert.Equal(1, host.Closed);
        WindowRelaunchRequest request = Assert.Single(host.Relaunched);
        Assert.Equal("org.kazoos.test", request.AppId);
        Assert.Equal(Second, request.Display);
        Assert.Equal(["/home/user/new.txt", "--readonly"], request.Arguments);

        WindowRuntimeState window = runtime.Windows.Single();
        Assert.Equal(Second, window.DisplayId);
        Assert.Equal(700, window.Bounds.Width);
        Assert.Equal(500, window.Bounds.Height);
        WindowRestartContext context = Assert.IsType<WindowRestartContext>(registry.ContextOf(window.OwnerInstanceId.Value));
        Assert.Equal(WindowRestartReason.ScreenChange, context.Reason);
        Assert.Equal("/home/user/new.txt", context.LastOpenedFile);
        Assert.Equal(new byte[] { 1, 2, 3 }, context.State.ToArray());
        Assert.True(context.HasState);
    }

    [Fact]
    public async Task A_maximized_window_comes_back_maximized()
    {
        (WindowRuntime runtime, _, WindowRestartCoordinator coordinator, WindowId id) = Create(screens: 2);
        coordinator.Host = new FakeHost(runtime);
        runtime.Apply(new MaximizeWindowCommand(id));

        Assert.True(await coordinator.RestartAsync(id, () => Task.FromResult<DisplayId?>(Second), WindowRestartReason.ScreenChange));

        Assert.Equal(WindowVisualState.Maximized, runtime.Windows.Single().VisualState);
    }

    [Fact]
    public async Task A_refused_destination_keeps_the_app_open()
    {
        (WindowRuntime runtime, _, WindowRestartCoordinator coordinator, WindowId id) = Create(screens: 1);
        FakeHost host = new(runtime);
        coordinator.Host = host;

        Assert.False(await coordinator.RestartAsync(id, () => Task.FromResult<DisplayId?>(null), WindowRestartReason.ScreenChange));

        Assert.Equal(0, host.Closed);
        Assert.Equal(id, runtime.Windows.Single().Id);
    }

    [Fact]
    public async Task An_app_that_does_not_answer_is_restarted_after_three_seconds()
    {
        (WindowRuntime runtime, _, WindowRestartCoordinator coordinator, WindowId id) = Create(screens: 2);
        WindowRestartRegistry registry = Registry(coordinator);
        coordinator.Host = new FakeHost(runtime);
        registry.SetState(OldInstance, new byte[] { 9 });
        registry.SetHandler(OldInstance, (_, _) => new ValueTask(new TaskCompletionSource().Task));
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();

        Assert.True(await coordinator.RestartAsync(id, () => Task.FromResult<DisplayId?>(Second), WindowRestartReason.ScreenChange));

        Assert.InRange(watch.Elapsed, WindowRestartCoordinator.RestartNoticeTimeout - TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(30));
        Guid restarted = runtime.Windows.Single().OwnerInstanceId.Value;
        Assert.Equal(new byte[] { 9 }, registry.ContextOf(restarted)!.State.ToArray());
    }

    [Fact]
    public async Task A_screen_that_goes_away_restarts_its_apps_on_screen_1_without_warning()
    {
        (WindowRuntime runtime, _, WindowRestartCoordinator coordinator, WindowId id) = Create(screens: 2, display: Second);
        FakeHost host = new(runtime) { Accept = false };
        coordinator.Host = host;
        TaskCompletionSource<bool> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.Restarted += (_, started) => done.TrySetResult(started);

        runtime.Apply(new RemoveDisplayCommand(Second));

        Assert.True(await done.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(0, host.Asked);
        WindowRelaunchRequest request = Assert.Single(host.Relaunched);
        Assert.Equal(DisplayId.Primary, request.Display);
        Assert.NotEqual(id, runtime.Windows.Single().Id);
    }

    [Theory]
    [InlineData(new string[0], null, new string[0])]
    [InlineData(new string[0], "/a.txt", new[] { "/a.txt" })]
    [InlineData(new[] { "/old.txt", "-x" }, "/a.txt", new[] { "/a.txt", "-x" })]
    [InlineData(new[] { "-x" }, "/a.txt", new[] { "/a.txt", "-x" })]
    [InlineData(new[] { "-x", "/a.txt" }, "/a.txt", new[] { "-x", "/a.txt" })]
    public void The_last_opened_file_takes_the_place_of_the_file_argument(string[] arguments, string? lastFile, string[] expected) =>
        Assert.Equal(expected, WindowRestartCoordinator.WithLastFile(arguments, lastFile));

    [Fact]
    public void The_registry_keeps_a_copy_of_the_state_and_refuses_a_state_too_large()
    {
        using WindowRestartRegistry registry = new(new WindowRuntime(Area));
        byte[] buffer = [1, 2];

        Assert.True(registry.SetState(OldInstance, buffer));
        buffer[0] = 7;
        Assert.Equal(new byte[] { 1, 2 }, registry.StateOf(OldInstance).ToArray());
        Assert.False(registry.SetState(OldInstance, new byte[WindowRestartContext.MaxStateBytes + 1]));
        Assert.Equal(2, registry.StateOf(OldInstance).Length);
        Assert.True(registry.SetState(OldInstance, ReadOnlyMemory<byte>.Empty));
        Assert.True(registry.StateOf(OldInstance).IsEmpty);
    }

    [Fact]
    public void The_last_opened_file_is_the_most_recent_of_the_announced_and_given_files()
    {
        using WindowRestartRegistry registry = new(new WindowRuntime(Area));

        Assert.Null(registry.LastOpenedFileOf(OldInstance));
        registry.NoteFileGiven(OldInstance, "/given.txt");
        Assert.Equal("/given.txt", registry.LastOpenedFileOf(OldInstance));
        Assert.True(registry.SetCurrentDocument(OldInstance, null));
        Assert.Null(registry.LastOpenedFileOf(OldInstance));
        Assert.False(registry.SetCurrentDocument(OldInstance, "relative.txt"));
        Assert.True(registry.SetCurrentDocument(OldInstance, "/announced.txt"));
        Assert.Equal("/announced.txt", registry.LastOpenedFileOf(OldInstance));
        registry.NoteFileGiven(OldInstance, "/saved-as.txt");
        Assert.Equal("/saved-as.txt", registry.LastOpenedFileOf(OldInstance));
    }

    [Fact]
    public void An_instance_is_forgotten_when_its_last_window_closes()
    {
        (WindowRuntime runtime, _, _, WindowId id) = Create(screens: 1);
        using WindowRestartRegistry registry = new(runtime);
        runtime.Apply(new CreateWindowCommand(State(Guid.NewGuid(), OldInstance, DisplayId.Primary)));
        registry.SetState(OldInstance, new byte[] { 1 });

        runtime.Apply(new ForceWindowCloseCommand(id));
        Assert.True(registry.Knows(OldInstance));
        runtime.Apply(new ForceWindowCloseCommand(runtime.Windows.Single().Id));

        Assert.False(registry.Knows(OldInstance));
    }

    [Fact]
    public void A_context_handed_over_before_the_window_exists_is_kept()
    {
        using WindowRestartRegistry registry = new(new WindowRuntime(Area));
        Guid instance = Guid.NewGuid();
        WindowRestartContext context = new(WindowRestartReason.ScreenClosed, [], "/a.txt", new byte[] { 4 });

        registry.HandOver(instance, context);

        Assert.Same(context, registry.ContextOf(instance));
        Assert.Equal("/a.txt", registry.LastOpenedFileOf(instance));
        Assert.Equal(new byte[] { 4 }, registry.StateOf(instance).ToArray());
    }

    [Fact]
    public async Task The_gateway_gives_the_app_its_context_and_takes_its_state()
    {
        WindowRuntime runtime = new(Area);
        using WindowRestartRegistry registry = new(runtime);
        MinimalAppExecutionContext app = new(Manifest());
        Guid instance = app.InstanceId;
        WindowRestartContext context = new(WindowRestartReason.ScreenChange, [], null, ReadOnlyMemory<byte>.Empty);
        registry.HandOver(instance, context);
        IAppWindowGateway gateway = new AppWindowGatewayFactory(runtime, registry)
            .Create(WindowId.FromGuid(Guid.NewGuid()), app);

        Assert.Same(context, gateway.RestartContext);
        Assert.True(await gateway.SetRestartStateAsync(new byte[] { 5 }));
        Assert.True(await gateway.SetCurrentDocumentAsync("/doc.txt"));
        Assert.Equal(new byte[] { 5 }, registry.StateOf(instance).ToArray());
        Assert.Equal("/doc.txt", registry.LastOpenedFileOf(instance));
    }

    private static AppManifest Manifest() => new()
    {
        Id = "org.kazoos.test",
        Name = "Test",
        Version = "1.0.0",
        PublisherId = "pub.kazoos",
        Description = "Restart test app.",
        Kind = AppKind.Window,
        EntryPoint = new AppEntryPointManifest("Test.dll", "Test.Window"),
        SdkCompatibility = new AppSdkCompatibilityManifest(KazoOsSdk.Version),
        Presentation = new PresentationManifest("test", AppLaunchVisibility.Visible, []),
        Resources = AppResourceProfileManifest.None,
        Window = new WindowOptions { ScreenChange = WindowScreenChange.Restart },
    };

    private static WindowRestartRegistry Registry(WindowRestartCoordinator coordinator) =>
        (WindowRestartRegistry)typeof(WindowRestartCoordinator)
            .GetField("_registry", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(coordinator)!;

    private static WindowRuntimeState State(Guid windowId, Guid instanceId, DisplayId display) =>
        new(
            WindowId.FromGuid(windowId),
            "org.kazoos.test",
            WindowOwnerId.FromGuid(instanceId),
            "Test",
            null,
            new WindowBounds(40, 40, 640, 480),
            null,
            0,
            WindowVisualState.Normal,
            new WindowConstraints(true, 320, 240))
        {
            Frame = WindowFrame.Default with { RestartsToChangeScreen = true },
            DisplayId = display,
        };

    private static (WindowRuntime Runtime, WindowKeyboardCommands Commands, WindowRestartCoordinator Coordinator, WindowId Id) Create(
        int screens,
        DisplayId? display = null)
    {
        WindowRuntime runtime = new(Area);
        for (int number = 2; number <= screens; number++)
        {
            runtime.Apply(new AddDisplayCommand(DisplayId.FromNumber(number), Area));
        }

        WindowRuntimeState state = State(Guid.Parse("70000000-0000-0000-0000-000000000001"), OldInstance, display ?? DisplayId.Primary);
        runtime.Apply(new CreateWindowCommand(state));
        runtime.Apply(new FocusWindowCommand(state.Id));
        WindowRestartRegistry registry = new(runtime);
        return (runtime, new WindowKeyboardCommands(runtime), new WindowRestartCoordinator(runtime, registry), state.Id);
    }

    /// <summary>The shell's side: answers the warning, closes the window and opens the new instance's window.</summary>
    private sealed class FakeHost(WindowRuntime runtime) : IWindowRestartHost
    {
        public bool Accept { get; init; } = true;

        public IReadOnlyList<string> Arguments { get; init; } = [];

        public int Asked { get; private set; }

        public int Closed { get; private set; }

        public List<WindowRelaunchRequest> Relaunched { get; } = [];

        public ValueTask<bool> ConfirmAsync(WindowId windowId, CancellationToken cancellationToken)
        {
            Asked++;
            return ValueTask.FromResult(Accept);
        }

        public IReadOnlyList<string> ArgumentsOf(Guid instanceId) => Arguments;

        public Task CloseAsync(WindowId windowId)
        {
            Closed++;
            runtime.Apply(new ForceWindowCloseCommand(windowId));
            return Task.CompletedTask;
        }

        public Task<bool> RelaunchAsync(WindowRelaunchRequest request)
        {
            Relaunched.Add(request);
            Guid instance = Guid.NewGuid();
            request.Started(instance);
            runtime.Apply(new CreateWindowCommand(State(Guid.NewGuid(), instance, request.Display)));
            return Task.FromResult(true);
        }
    }
}
