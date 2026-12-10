using Kazo.Os.AppSdk.Blazor;
using Kazo.Os.AppSdk.Blazor.Display;
using Kazo.Os.Platform.Blazor.Windows;
using Kazo.Os.Platform.Core.Settings;
using Kazo.Os.Platform.Core.Shell;
using Kazo.Os.Simulation.Abstractions.Settings;
using Kazo.Os.Windowing.Abstractions;
using Kazo.Os.Windowing.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kazo.Os.Platform.Blazor.Display;

/// <summary>How a request to show a window on the computer's desktop ended (ADR 0294).</summary>
public enum HostDesktopOpenStatus
{
    /// <summary>The window is in its own window of the browser; <see cref="HostDesktopOpenResult.Window"/> is set.</summary>
    Opened,

    /// <summary>The browser refused the window (pop-up blocker, no user gesture); the app stays where it was.</summary>
    Blocked,

    /// <summary>This host cannot open windows (phone shell, no JavaScript runtime, prerendering).</summary>
    Unavailable,

    /// <summary>
    /// The window cannot leave the OS: it does not exist, it is a modal window or has no taskbar
    /// button, it declares <c>canChangeScreen: false</c> (ADR 0263), or it is already outside.
    /// </summary>
    Refused,

    /// <summary>
    /// The app restarts to change place (ADR 0295) and the user declined the warning: the window stays
    /// where it was.
    /// </summary>
    Cancelled,
}

/// <summary>Result of <see cref="HostDesktopWindowService.ShowAsync"/>.</summary>
/// <param name="Status">Whether the window went out.</param>
/// <param name="Window">The window of the computer's desktop when <paramref name="Status"/> is <see cref="HostDesktopOpenStatus.Opened"/>.</param>
public sealed record HostDesktopOpenResult(HostDesktopOpenStatus Status, HostDesktopWindow? Window);

/// <summary>
/// An app window shown on the computer's desktop (ADR 0294 §2-§3): one window of the host browser
/// that shows one app window, registered in <see cref="WindowRuntime"/> as a host screen.
/// </summary>
public sealed class HostDesktopWindow
{
    internal HostDesktopWindow(WindowId windowId, string appId, DisplayId displayId, DisplayId origin, IDisplaySurface surface)
    {
        WindowId = windowId;
        AppId = appId;
        DisplayId = displayId;
        Origin = origin;
        Surface = surface;
    }

    /// <summary>Gets the app window shown.</summary>
    public WindowId WindowId { get; }

    /// <summary>Gets the app that owns the window: its place is remembered under this id.</summary>
    public string AppId { get; }

    /// <summary>Gets the host screen of the window in the window manager (100 or more, <see cref="DisplayKind.HostWindow"/>).</summary>
    public DisplayId DisplayId { get; }

    /// <summary>Gets the screen of Kazo OS the window left, where it comes back when it still exists.</summary>
    public DisplayId Origin { get; }

    /// <summary>Gets the window of the browser that shows it.</summary>
    public IDisplaySurface Surface { get; }

    /// <summary>Gets the last place of the browser window on the computer's desktop, once known.</summary>
    public ScreenGeometry? Geometry { get; internal set; }

    /// <summary>Gets whether the service is ending this window (return, close), so its end is not handled twice.</summary>
    internal bool IsEnding { get; set; }
}

/// <summary>
/// The windows of the computer's desktop (ADR 0294 §3, §4, §5, §8): shows an app window in its own
/// window of the host browser, as a display surface (<see cref="DisplaySurfaceService"/>) registered
/// as a host screen of <see cref="WindowRuntime"/>, and brings it back. The window's element moves
/// there through the window portal (ADR 0178 §3): the app is not recreated. The surface's title
/// follows the window's title and its favicon the window's icon; its place is remembered per app in
/// the <c>[host-windows]</c> section of <c>~/.config/kazoos/screens.config</c>.
/// </summary>
/// <remarks>
/// <para>
/// A host browser opens a window only during a user gesture: <see cref="ShowAsync"/> is called from a
/// click or a key press. One instance per session scope, like <see cref="WindowRuntime"/>. The phone
/// shell never starts it, so it answers <see cref="HostDesktopOpenStatus.Unavailable"/> there.
/// </para>
/// <para>
/// Closing either side closes the other (§8): the user closing the browser window brings the app
/// window back to the screen it left; closing the app window closes the browser window; the OS tab
/// closing takes the browser windows with it.
/// </para>
/// </remarks>
public sealed class HostDesktopWindowService : IAsyncDisposable
{
    private readonly DisplaySurfaceService _surfaces;
    private readonly WindowRuntime _runtime;
    private readonly IOsSettingsService? _settings;
    private readonly WindowRestartCoordinator? _restarts;
    private readonly ILogger _logger;
    private readonly List<HostDesktopWindow> _windows = [];
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private Task _work = Task.CompletedTask;
    private bool _started;
    private bool _disposed;

    /// <summary>Creates the service.</summary>
    /// <param name="surfaces">Opens the browser windows.</param>
    /// <param name="runtime">The window manager the host screens are registered in.</param>
    /// <param name="settings">Reads and writes <c>screens.config</c>; without it no place is remembered.</param>
    /// <param name="logger">Receives the reads and writes that failed.</param>
    /// <param name="restarts">
    /// Restarts the apps that cannot move into another document (ADR 0295); without it, their
    /// windows stay in Kazo OS.
    /// </param>
    public HostDesktopWindowService(
        DisplaySurfaceService surfaces,
        WindowRuntime runtime,
        IOsSettingsService? settings = null,
        ILogger<HostDesktopWindowService>? logger = null,
        WindowRestartCoordinator? restarts = null)
    {
        _restarts = restarts;
        _surfaces = surfaces ?? throw new ArgumentNullException(nameof(surfaces));
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _settings = settings;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    /// <summary>Raised after a window went out, came back, or its browser window changed. Raised outside any Blazor event.</summary>
    public event Action? Changed;

    /// <summary>Gets the app windows shown on the computer's desktop, in the order they went out.</summary>
    public IReadOnlyList<HostDesktopWindow> Windows => [.. _windows];

    /// <summary>Gets whether the desktop shell started the service (<see cref="Start"/>); the phone shell never does.</summary>
    public bool IsStarted => _started && !_disposed;

    /// <summary>
    /// Starts the service: the desktop shell calls it once its layer of host windows is rendered.
    /// Safe to call more than once.
    /// </summary>
    public void Start()
    {
        if (_started || _disposed)
        {
            return;
        }

        _started = true;
        _runtime.EventsApplied += OnRuntimeEvents;
        _surfaces.SurfaceGeometryChanged += OnSurfaceGeometry;
        Changed?.Invoke();
    }

    /// <summary>Gets the window of the computer's desktop that shows <paramref name="windowId"/>, or <see langword="null"/>.</summary>
    /// <param name="windowId">The app window.</param>
    public HostDesktopWindow? Find(WindowId windowId) => _windows.FirstOrDefault(window => window.WindowId == windowId);

    /// <summary>
    /// Gets whether <paramref name="windowId"/> may go to the computer's desktop: a main window of
    /// Kazo OS with a taskbar button, that may change screen (ADR 0294 §6), not already outside.
    /// </summary>
    /// <param name="windowId">The app window.</param>
    public bool CanShow(WindowId windowId) => Find(windowId) is null && IsEligible(StateOf(windowId));

    /// <summary>
    /// Shows an app window in its own window of the browser (ADR 0294 §3). Call it from a user
    /// gesture. A refused window leaves the app where it is and posts the « window blocked »
    /// notification of the surfaces.
    /// </summary>
    /// <param name="windowId">The app window.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public async Task<HostDesktopOpenResult> ShowAsync(WindowId windowId, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_started)
        {
            return new HostDesktopOpenResult(HostDesktopOpenStatus.Unavailable, null);
        }

        WindowRuntimeState? window = StateOf(windowId);
        if (window is null || !IsEligible(window) || Find(windowId) is not null)
        {
            return new HostDesktopOpenResult(HostDesktopOpenStatus.Refused, null);
        }

        bool restarts = _runtime.RestartsToChangeScreen(windowId);
        if (restarts && _restarts is null)
        {
            return new HostDesktopOpenResult(HostDesktopOpenStatus.Refused, null);
        }

        // Read before the window opens: the place goes in the open call. A user gesture lasts a few
        // seconds (transient activation), so a read of the settings file keeps it.
        ScreenGeometry? remembered = await ReadGeometryAsync(window.AppId, cancellationToken);
        if (restarts)
        {
            return await ShowByRestartAsync(window, remembered, cancellationToken);
        }

        DisplaySurfaceOptions options = new(
            window.Title,
            (int)Math.Round(window.Bounds.Width),
            (int)Math.Round(window.Bounds.Height));
        DisplaySurfaceOpenResult opened = await _surfaces.OpenHostSurfaceAsync(
            options,
            windowId.ToString(),
            remembered is { } place ? new ScreenPlacementRect(place.Left, place.Top, place.Width, place.Height) : null,
            window.IconAssetPath,
            cancellationToken);
        if (opened.Status != DisplaySurfaceOpenStatus.Opened || opened.Surface is not { } surface)
        {
            return new HostDesktopOpenResult(
                opened.Status == DisplaySurfaceOpenStatus.Blocked ? HostDesktopOpenStatus.Blocked : HostDesktopOpenStatus.Unavailable,
                null);
        }

        // The window may have closed or left while the browser window opened.
        window = StateOf(windowId);
        if (window is null || !IsEligible(window) || Find(windowId) is not null)
        {
            await surface.CloseAsync();
            return new HostDesktopOpenResult(HostDesktopOpenStatus.Refused, null);
        }

        DisplayId displayId = _runtime.NextHostDisplayId;
        _runtime.Apply(new AddDisplayCommand(
            displayId,
            new WindowBounds(0, 0, Math.Max(1, surface.Width), Math.Max(1, surface.Height)),
            DisplayKind.HostWindow));
        HostDesktopWindow host = new(windowId, window.AppId, displayId, window.DisplayId, surface) { Geometry = remembered };
        _windows.Add(host);
        surface.Changed += OnSurfaceChanged;
        _runtime.Apply(new MoveWindowToDisplayCommand(windowId, displayId));
        _runtime.Apply(new FocusWindowCommand(windowId));
        Changed?.Invoke();
        return new HostDesktopOpenResult(HostDesktopOpenStatus.Opened, host);
    }

    /// <summary>
    /// Brings an app window back into Kazo OS (ADR 0294 §2): on the screen it left when that screen
    /// still exists, on screen 1 otherwise, at its place of before; its browser window closes.
    /// Nothing happens for a window that is not outside.
    /// </summary>
    /// <param name="windowId">The app window.</param>
    /// <remarks>
    /// An app that must restart to change screen (ADR 0295) is restarted there instead, after the
    /// user accepted the warning: its old window closes, which closes its browser window.
    /// </remarks>
    public async Task ReturnAsync(WindowId windowId)
    {
        if (Find(windowId) is not { } host || host.IsEnding)
        {
            return;
        }

        if (_restarts is not null && _runtime.RestartsToChangeScreen(windowId))
        {
            DisplayId back = _runtime.UserDisplays.Contains(host.Origin) ? host.Origin : DisplayId.Primary;
            await _restarts.RestartAsync(windowId, () => Task.FromResult<DisplayId?>(back), WindowRestartReason.ReturnToDesktop);
            return;
        }

        host.IsEnding = true;
        BringBack(host);
        await host.Surface.CloseAsync();
    }

    /// <summary>
    /// Shows an app that must restart to change screen (ADR 0295 §4): once the user accepted the
    /// warning, the browser window opens during the OK click as an empty host screen, and the app
    /// starts again there (a main window created on an empty host screen enters it).
    /// </summary>
    private async Task<HostDesktopOpenResult> ShowByRestartAsync(
        WindowRuntimeState window,
        ScreenGeometry? remembered,
        CancellationToken cancellationToken)
    {
        IDisplaySurface? surface = null;
        DisplayId? displayId = null;
        bool blocked = false;
        bool accepted = false;
        bool restarted = await _restarts!.RestartAsync(
            window.Id,
            async () =>
            {
                accepted = true;
                DisplaySurfaceOpenResult opened = await _surfaces.OpenHostSurfaceAsync(
                    new DisplaySurfaceOptions(window.Title, (int)Math.Round(window.Bounds.Width), (int)Math.Round(window.Bounds.Height)),
                    window.Id.ToString(),
                    remembered is { } place ? new ScreenPlacementRect(place.Left, place.Top, place.Width, place.Height) : null,
                    window.IconAssetPath,
                    cancellationToken);
                if (opened.Status != DisplaySurfaceOpenStatus.Opened || opened.Surface is not { } open)
                {
                    blocked = opened.Status == DisplaySurfaceOpenStatus.Blocked;
                    return null;
                }

                surface = open;
                displayId = _runtime.NextHostDisplayId;
                _runtime.Apply(new AddDisplayCommand(
                    displayId.Value,
                    new WindowBounds(0, 0, Math.Max(1, open.Width), Math.Max(1, open.Height)),
                    DisplayKind.HostWindow));
                return displayId;
            },
            WindowRestartReason.HostDesktop,
            cancellationToken);

        WindowRuntimeState? started = displayId is { } id
            ? _runtime.Windows.FirstOrDefault(candidate => candidate.DisplayId == id && candidate.OwnerId is null)
            : null;
        if (!restarted || surface is null || started is null || surface.State != DisplaySurfaceState.Open)
        {
            // Refused, cancelled, or the browser window closed meanwhile: take the empty screen away.
            // A window that did start there comes back to screen 1 and restarts (ADR 0295 §5).
            if (displayId is { } empty && _runtime.Displays.Contains(empty))
            {
                _runtime.Apply(new RemoveDisplayCommand(empty));
            }

            if (surface is not null)
            {
                await surface.CloseAsync();
            }

            HostDesktopOpenStatus status = blocked ? HostDesktopOpenStatus.Blocked
                : accepted ? HostDesktopOpenStatus.Refused
                : HostDesktopOpenStatus.Cancelled;
            return new HostDesktopOpenResult(status, null);
        }

        HostDesktopWindow host = new(started.Id, started.AppId, displayId!.Value, window.DisplayId, surface) { Geometry = remembered };
        _windows.Add(host);
        surface.Changed += OnSurfaceChanged;
        _runtime.Apply(new FocusWindowCommand(started.Id));

        // ADR 0295 §5: closing this browser window loses what the app did not save, so the browser
        // asks first where it allows it.
        await _surfaces.SetCloseGuardAsync(surface, true);
        await surface.SetTitleAsync(started.Title);
        await _surfaces.SetIconAsync(surface, started.IconAssetPath);
        Changed?.Invoke();
        return new HostDesktopOpenResult(HostDesktopOpenStatus.Opened, host);
    }

    /// <summary>Lets the work started by the window manager's and the surfaces' events finish (tests).</summary>
    internal Task WhenIdleAsync() => _work;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _runtime.EventsApplied -= OnRuntimeEvents;
        _surfaces.SurfaceGeometryChanged -= OnSurfaceGeometry;
        foreach (HostDesktopWindow host in _windows.ToArray())
        {
            host.Surface.Changed -= OnSurfaceChanged;
            host.IsEnding = true;
            try
            {
                await host.Surface.CloseAsync();
            }
            catch (Exception exception) when (exception is InvalidOperationException or ObjectDisposedException)
            {
                // The surfaces went first: their windows went with them.
            }
        }

        _windows.Clear();
        await _work;
    }

    private WindowRuntimeState? StateOf(WindowId windowId) =>
        _runtime.Windows.FirstOrDefault(window => window.Id == windowId);

    /// <summary>Only a main window of a screen of the user leaves (ADR 0294 §6); ADR 0263 windows stay.</summary>
    private bool IsEligible(WindowRuntimeState? window) =>
        window is not null
        && window.Modality != WindowModality.OwnerModal
        && window.OwnerId is null
        && window.Frame.ShowInTaskbar
        && window.Frame.CanChangeScreen
        && !window.DisplayId.IsHost
        && _runtime.UserDisplays.Contains(window.DisplayId);

    /// <summary>
    /// Moves the window back to the screen it left when it is not screen 1, then removes the host
    /// screen: its removal brings a window still there back to screen 1, at its place of before.
    /// </summary>
    private void BringBack(HostDesktopWindow host)
    {
        _windows.Remove(host);
        host.Surface.Changed -= OnSurfaceChanged;
        if (StateOf(host.WindowId) is { } window
            && window.DisplayId == host.DisplayId
            && !host.Origin.IsPrimary
            && _runtime.UserDisplays.Contains(host.Origin))
        {
            _runtime.Apply(new MoveWindowToDisplayCommand(host.WindowId, host.Origin));
        }

        if (_runtime.Displays.Contains(host.DisplayId))
        {
            _runtime.Apply(new RemoveDisplayCommand(host.DisplayId));
        }

        Changed?.Invoke();
    }

    /// <summary>The browser window ended: closed by the user, lost, or closed with the OS (ADR 0294 §8).</summary>
    private void OnSurfaceChanged(IDisplaySurface surface)
    {
        if (surface.State == DisplaySurfaceState.Open
            || _windows.FirstOrDefault(candidate => ReferenceEquals(candidate.Surface, surface)) is not { } host
            || host.IsEnding)
        {
            return;
        }

        host.IsEnding = true;
        Enqueue(() =>
        {
            BringBack(host);
            return Task.CompletedTask;
        });
    }

    /// <summary>Follows the window manager: a window that closed or left its host screen takes its browser window with it.</summary>
    private void OnRuntimeEvents(IReadOnlyList<WindowEvent> events)
    {
        foreach (WindowEvent windowEvent in events)
        {
            switch (windowEvent)
            {
                case WindowClosedEvent closed when Find(closed.WindowId) is { IsEnding: false } host:
                    EndFromRuntime(host);
                    break;
                case WindowDisplayChangedEvent moved when Find(moved.WindowId) is { IsEnding: false } host
                    && moved.PreviousDisplayId == host.DisplayId
                    && moved.DisplayId != host.DisplayId:
                    EndFromRuntime(host);
                    break;
                case DisplayRemovedEvent removed when _windows.FirstOrDefault(host => host.DisplayId == removed.DisplayId) is { IsEnding: false } host:
                    EndFromRuntime(host);
                    break;
                case WindowTitleChangedEvent title when Find(title.WindowId) is { IsEnding: false } host:
                    Enqueue(() => host.Surface.SetTitleAsync(title.Title).AsTask());
                    break;
                case WindowIconChangedEvent icon when Find(icon.WindowId) is { IsEnding: false } host:
                    Enqueue(() => _surfaces.SetIconAsync(host.Surface, icon.IconAssetPath).AsTask());
                    break;
            }
        }
    }

    private void EndFromRuntime(HostDesktopWindow host)
    {
        host.IsEnding = true;
        Enqueue(async () =>
        {
            BringBack(host);
            await host.Surface.CloseAsync();
        });
    }

    /// <summary>
    /// Runs a step after the current command of the window manager has finished: its events are
    /// handled outside <see cref="WindowRuntime.Apply"/>, one step after the other.
    /// </summary>
    private void Enqueue(Func<Task> step) => _work = RunAfterAsync(_work, step);

    private async Task RunAfterAsync(Task previous, Func<Task> step)
    {
        await previous;
        await Task.Yield();
        try
        {
            await step();
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "host-desktop: a window of the computer's desktop could not follow its app window");
        }
    }

    private void OnSurfaceGeometry(IDisplaySurface surface, ScreenGeometry geometry)
    {
        if (_windows.FirstOrDefault(candidate => ReferenceEquals(candidate.Surface, surface)) is not { } host
            || host.Geometry == geometry)
        {
            return;
        }

        host.Geometry = geometry;
        Enqueue(() => WriteGeometryAsync(host.AppId, geometry));
    }

    private async Task<ScreenGeometry?> ReadGeometryAsync(string appId, CancellationToken cancellationToken)
    {
        if (_settings is null || !IsKey(appId))
        {
            return null;
        }

        try
        {
            LayeredConfigSnapshot snapshot = await _settings.ReadAsync(ScreensSettingsDocuments.HostWindowsDocument([appId]), cancellationToken);
            return ScreensSettingsDocuments.ReadHostWindowGeometry(snapshot, appId);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(exception, "host-desktop: screens.config could not be read; the window opens at the size of its content");
            return null;
        }
    }

    private async Task WriteGeometryAsync(string appId, ScreenGeometry geometry)
    {
        if (_settings?.CurrentHomeDirectory is null || _disposed || !IsKey(appId))
        {
            return;
        }

        await _writeLock.WaitAsync();
        try
        {
            await _settings.SetAsync(
                ScreensSettingsDocuments.HostWindowsDocument([appId]),
                ScreensSettingsDocuments.HostWindowQualifiedKey(appId),
                geometry.ToString());
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "host-desktop: screens.config could not be written");
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>An app id that cannot be a key of the file is not remembered.</summary>
    private static bool IsKey(string appId)
    {
        try
        {
            _ = ScreensSettingsDocuments.HostWindowQualifiedKey(appId);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
