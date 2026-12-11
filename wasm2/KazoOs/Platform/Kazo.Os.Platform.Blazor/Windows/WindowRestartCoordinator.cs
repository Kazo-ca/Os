using Kazo.Os.AppSdk.Blazor;
using Kazo.Os.Windowing.Abstractions;
using Kazo.Os.Windowing.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kazo.Os.Platform.Blazor.Windows;

/// <summary>A restarted app to start again (ADR 0295 §4).</summary>
/// <param name="AppId">The app.</param>
/// <param name="Arguments">Its launch arguments, without <c>argv[0]</c>.</param>
/// <param name="Display">The screen its window opens on.</param>
/// <param name="Started">
/// Called with the new instance's id as soon as its process exists, before its window is drawn:
/// the coordinator hands it its <see cref="WindowRestartContext"/> there.
/// </param>
public sealed record WindowRelaunchRequest(
    string AppId,
    IReadOnlyList<string> Arguments,
    DisplayId Display,
    Action<Guid> Started);

/// <summary>
/// What the shell does for <see cref="WindowRestartCoordinator"/> (ADR 0295 §3-4): the OS message
/// box, the launch arguments of a running instance, the close without the app's own question, and
/// the new launch. The desktop shell implements it over the lifecycle orchestrator and the dialogs.
/// </summary>
public interface IWindowRestartHost
{
    /// <summary>
    /// Shows the OS message box, modal to the window, with the warning icon and OK/Cancel:
    /// « &lt;App&gt; doit redémarrer pour changer de place. Tout ce qui n'est pas enregistré sera perdu. »
    /// </summary>
    /// <param name="windowId">The app's main window.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    /// <returns><see langword="true"/> when the user chose OK.</returns>
    ValueTask<bool> ConfirmAsync(WindowId windowId, CancellationToken cancellationToken);

    /// <summary>Gets the launch arguments of a running instance, without <c>argv[0]</c>; empty when unknown.</summary>
    /// <param name="instanceId">The app instance.</param>
    IReadOnlyList<string> ArgumentsOf(Guid instanceId);

    /// <summary>Stops the instance and closes its window, without the app's « save? » question.</summary>
    /// <param name="windowId">The app's main window.</param>
    Task CloseAsync(WindowId windowId);

    /// <summary>Launches the app again; shows the usual launch error when it fails (ADR 0295 §4.5).</summary>
    /// <param name="request">What to launch, and where.</param>
    /// <returns><see langword="true"/> when the app started.</returns>
    Task<bool> RelaunchAsync(WindowRelaunchRequest request);
}

/// <summary>
/// Restarts an app whose window cannot be moved into another browser document (ADR 0295): an app
/// that runs in an iframe, which the browser reloads when its element changes document. The user is
/// warned; once they accept, the destination is opened during their click, the app deposits its
/// state, the OS notes its context, closes it and starts it again at its new place with the size of
/// its old window. When a screen goes away on its own, the apps it showed are restarted on screen 1
/// with their last deposited state, without warning (§5).
/// </summary>
/// <remarks>
/// Like a session manager restarting a client that cannot follow a change of display: the client
/// is told to save itself (<c>SaveYourself</c>), killed, and started again with its restart command.
/// </remarks>
public sealed class WindowRestartCoordinator : IDisposable
{
    /// <summary>How long the OS waits for the app to deposit its state before restarting it anyway.</summary>
    public static readonly TimeSpan RestartNoticeTimeout = TimeSpan.FromSeconds(3);

    private readonly WindowRuntime _runtime;
    private readonly WindowRestartRegistry _registry;
    private readonly ILogger _logger;
    private readonly HashSet<Guid> _restarting = [];

    /// <summary>Creates the coordinator and starts watching for screens that go away.</summary>
    /// <param name="runtime">The desktop window runtime.</param>
    /// <param name="registry">What the OS keeps for each instance.</param>
    /// <param name="logger">Receives the restarts that fail.</param>
    public WindowRestartCoordinator(WindowRuntime runtime, WindowRestartRegistry registry, ILogger<WindowRestartCoordinator>? logger = null)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _runtime.EventsApplied += OnEventsApplied;
    }

    /// <summary>Gets or sets the shell's side of a restart; without it no app restarts.</summary>
    public IWindowRestartHost? Host { get; set; }

    /// <summary>Raised when a restart ended: the old window, and whether the app started again.</summary>
    public event Action<WindowId, bool>? Restarted;

    /// <summary>Gets whether changing the screen of <paramref name="windowId"/> means restarting its app.</summary>
    /// <param name="windowId">The window.</param>
    public bool RestartsToChangeScreen(WindowId windowId) =>
        _runtime.Windows.Any(window => window.Id == windowId) && _runtime.RestartsToChangeScreen(windowId);

    /// <summary>
    /// Restarts the app of <paramref name="windowId"/> on the screen <paramref name="destination"/>
    /// gives (ADR 0295 §3-4), after the user accepted the warning. Call it from the click that chose
    /// the entry: the destination may open a browser window, which needs the gesture of the OK click.
    /// </summary>
    /// <param name="windowId">A window of the app; its whole instance restarts.</param>
    /// <param name="destination">
    /// Gives the target screen once the user accepted, for example by opening a new screen;
    /// <see langword="null"/> when the browser refused it (the app then stays open).
    /// </param>
    /// <param name="reason">Why the app restarts, as the new instance reads it.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    /// <returns><see langword="true"/> when the app started again at its new place.</returns>
    public Task<bool> RestartAsync(
        WindowId windowId,
        Func<Task<DisplayId?>> destination,
        WindowRestartReason reason,
        CancellationToken cancellationToken = default) =>
        RestartCoreAsync(windowId, destination, reason, warn: true, cancellationToken);

    /// <inheritdoc />
    public void Dispose() => _runtime.EventsApplied -= OnEventsApplied;

    private async Task<bool> RestartCoreAsync(
        WindowId windowId,
        Func<Task<DisplayId?>> destination,
        WindowRestartReason reason,
        bool warn,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (Host is not { } host || MainWindowOf(windowId) is not { } main)
        {
            return false;
        }

        Guid instanceId = main.OwnerInstanceId.Value;
        if (!_restarting.Add(instanceId))
        {
            return false;
        }

        bool started = false;
        try
        {
            if (warn && !await host.ConfirmAsync(main.Id, cancellationToken).ConfigureAwait(true))
            {
                return false;
            }

            if (await destination().ConfigureAwait(true) is not { } target
                || !_runtime.Displays.Contains(target))
            {
                return false;
            }

            if (warn)
            {
                await NotifyAsync(instanceId, reason).ConfigureAwait(true);
            }

            // The window may have closed while the user read the warning or the app saved itself.
            if (_runtime.Windows.FirstOrDefault(window => window.Id == main.Id) is not { } current)
            {
                return false;
            }

            WindowRestartContext context = Capture(host, instanceId, reason);
            Placement placement = Placement.Of(current, _runtime);
            await host.CloseAsync(current.Id).ConfigureAwait(true);

            Guid? newInstance = null;
            started = await host.RelaunchAsync(new WindowRelaunchRequest(
                current.AppId,
                context.Arguments,
                target,
                id =>
                {
                    newInstance = id;
                    _registry.HandOver(id, context);
                })).ConfigureAwait(true);
            if (started && newInstance is Guid id)
            {
                placement.ApplyTo(_runtime, id);
            }

            return started;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(exception, "Restarting the app of window {WindowId} failed.", windowId);
            return false;
        }
        finally
        {
            _restarting.Remove(instanceId);
            Restarted?.Invoke(windowId, started);
        }
    }

    /// <summary>The main window of the app instance that owns <paramref name="windowId"/>.</summary>
    private WindowRuntimeState? MainWindowOf(WindowId windowId)
    {
        WindowRuntimeState? window = _runtime.Windows.FirstOrDefault(candidate => candidate.Id == windowId);
        if (window is null)
        {
            return null;
        }

        return _runtime.Windows.FirstOrDefault(candidate => candidate.OwnerInstanceId == window.OwnerInstanceId && candidate.OwnerId is null)
            ?? window;
    }

    /// <summary>Tells the app it is about to restart and waits up to 3 seconds for it (ADR 0295 §4.1).</summary>
    private async Task NotifyAsync(Guid instanceId, WindowRestartReason reason)
    {
        if (_registry.HandlerOf(instanceId) is not { } handler)
        {
            return;
        }

        using CancellationTokenSource timeout = new(RestartNoticeTimeout);
        try
        {
            Task notice = handler(reason, timeout.Token).AsTask();
            Task finished = await Task.WhenAny(notice, Task.Delay(RestartNoticeTimeout)).ConfigureAwait(true);
            if (finished != notice)
            {
                await timeout.CancelAsync().ConfigureAwait(true);
            }
        }
        catch (Exception exception)
        {
            // An app that fails here is restarted anyway, with the last state it deposited.
            _logger.LogWarning(exception, "An app failed while getting ready to restart.");
        }
    }

    /// <summary>
    /// Notes the app's context (ADR 0295 §4.2): its arguments with its last opened file in place of
    /// the file they named, the file itself, and its last deposited state.
    /// </summary>
    private WindowRestartContext Capture(IWindowRestartHost host, Guid instanceId, WindowRestartReason reason)
    {
        IReadOnlyList<string> arguments = host.ArgumentsOf(instanceId);
        string? lastFile = _registry.LastOpenedFileOf(instanceId);
        return new WindowRestartContext(
            reason,
            WithLastFile(arguments, lastFile),
            lastFile,
            _registry.StateOf(instanceId));
    }

    /// <summary>
    /// The arguments of the new instance (ADR 0295 §4.4): the old ones, with the last opened file in
    /// place of the file they named, as an « Ouvrir avec ». A file already among them changes nothing.
    /// </summary>
    /// <param name="arguments">The old instance's arguments, without <c>argv[0]</c>.</param>
    /// <param name="lastFile">Its last opened file, or <see langword="null"/>.</param>
    internal static IReadOnlyList<string> WithLastFile(IReadOnlyList<string> arguments, string? lastFile)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (lastFile is null || arguments.Contains(lastFile, StringComparer.Ordinal))
        {
            return [.. arguments];
        }

        // A document app reads its file as its first argument when it is an absolute path
        // (WindowAppBase.LaunchFile, ADR 0050).
        return arguments.Count > 0 && arguments[0].StartsWith('/')
            ? [lastFile, .. arguments.Skip(1)]
            : [lastFile, .. arguments];
    }

    /// <summary>
    /// A screen that went away by itself (closed, monitor unplugged, browser window closed) restarts
    /// the apps that must restart to change screen, on screen 1, without warning (ADR 0295 §5): the
    /// runtime already brought their windows back, but their iframes reloaded empty.
    /// </summary>
    private void OnEventsApplied(IReadOnlyList<WindowEvent> events)
    {
        HashSet<DisplayId> removed = [.. events.OfType<DisplayRemovedEvent>().Select(static removal => removal.DisplayId)];
        if (removed.Count == 0)
        {
            return;
        }

        List<WindowId> toRestart = [];
        HashSet<Guid> instances = [];
        foreach (WindowDisplayChangedEvent change in events.OfType<WindowDisplayChangedEvent>())
        {
            if (!removed.Contains(change.PreviousDisplayId)
                || _runtime.Windows.FirstOrDefault(window => window.Id == change.WindowId) is not { } window
                || !_runtime.RestartsToChangeScreen(window.Id)
                || !instances.Add(window.OwnerInstanceId.Value))
            {
                continue;
            }

            toRestart.Add(window.Id);
        }

        foreach (WindowId windowId in toRestart)
        {
            _ = RestartAfterScreenClosedAsync(windowId);
        }
    }

    private async Task RestartAfterScreenClosedAsync(WindowId windowId)
    {
        // Out of the runtime's event delivery: the restart applies commands of its own.
        await Task.Yield();
        await RestartCoreAsync(
            windowId,
            static () => Task.FromResult<DisplayId?>(DisplayId.Primary),
            WindowRestartReason.ScreenClosed,
            warn: false,
            CancellationToken.None).ConfigureAwait(true);
    }

    /// <summary>The size and state of the old window, given back to the new one (ADR 0295 §4.4).</summary>
    private readonly record struct Placement(double Width, double Height, bool Maximized)
    {
        public static Placement Of(WindowRuntimeState window, WindowRuntime runtime)
        {
            // A window shown on a host screen fills it: its size on screen 1 is the one it left with.
            WindowBounds normal = window.RestoreBounds ?? window.Bounds;
            bool hosted = runtime.GetDisplayKind(window.DisplayId) != DisplayKind.Screen;
            return new Placement(normal.Width, normal.Height, !hosted && window.VisualState == WindowVisualState.Maximized);
        }

        public void ApplyTo(WindowRuntime runtime, Guid instanceId)
        {
            WindowRuntimeState? window = runtime.Windows.FirstOrDefault(candidate =>
                candidate.OwnerInstanceId.Value == instanceId && candidate.OwnerId is null);
            if (window is null || window.VisualState != WindowVisualState.Normal
                || runtime.GetDisplayKind(window.DisplayId) != DisplayKind.Screen)
            {
                return;
            }

            try
            {
                if (Maximized && window.Frame.UserCanMaximize(window.Constraints))
                {
                    runtime.Apply(new MaximizeWindowCommand(window.Id));
                }
                else if (window.Constraints.IsResizable && (window.Bounds.Width != Width || window.Bounds.Height != Height))
                {
                    runtime.Apply(new ResizeWindowCommand(window.Id, new WindowBounds(window.Bounds.X, window.Bounds.Y, Width, Height)));
                    runtime.Apply(new CompleteWindowResizeCommand(window.Id));
                }
            }
            catch (InvalidOperationException)
            {
                // The new window refused the old geometry (its app changed its constraints): it keeps its own.
            }
        }
    }
}
