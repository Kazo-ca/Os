using Kazo.Os.Windowing.Abstractions;

namespace Kazo.Os.Windowing.Core;

/// <summary>Owns authoritative window snapshots and applies deterministic transitions.</summary>
public sealed class WindowRuntime
{
    private readonly Dictionary<WindowId, WindowRuntimeState> _windows = [];
    private readonly HashSet<WindowId> _pendingClose = [];
    private readonly Dictionary<DisplayId, WindowBounds> _workAreas = [];
    private readonly Dictionary<DisplayId, DisplayKind> _displayKinds = [];

    // The main window of each host screen, with what it needs to go back to its place (ADR 0294 §2).
    private readonly Dictionary<WindowId, HostedPlacement> _hosted = [];
    private int _nextZOrder;

    /// <summary>Event raised whenever window state or active windows change.</summary>
    public event Action? StateChanged;

    /// <summary>
    /// Event raised with the ordered facts of every command that changed something, before
    /// <see cref="StateChanged"/>. Observers that need the transitions themselves (focus moving from
    /// one window to another, the end of a resize) listen here instead of diffing snapshots.
    /// </summary>
    public event Action<IReadOnlyList<WindowEvent>>? EventsApplied;

    /// <summary>Gets the current work area of screen 1 (<see cref="DisplayId.Primary"/>).</summary>
    public WindowBounds WorkArea => _workAreas[DisplayId.Primary];

    /// <summary>
    /// Gets every registered screen, screen 1 first, then by number (ADR 0178 §2), host screens
    /// included (ADR 0294 §2). Lists shown to the user read <see cref="UserDisplays"/> instead.
    /// </summary>
    public IReadOnlyList<DisplayId> Displays => [.. _workAreas.Keys.OrderBy(display => display.Number)];

    /// <summary>
    /// Gets the screens of the user (<see cref="DisplayKind.Screen"/>), screen 1 first, then by number:
    /// what « Autre écran », the screen shortcuts, the taskbars, Settings ▸ Screens and
    /// <c>KazoScreens</c> list. Host screens (ADR 0294 §2) are left out.
    /// </summary>
    public IReadOnlyList<DisplayId> UserDisplays =>
        [.. _displayKinds.Where(static pair => pair.Value == DisplayKind.Screen).Select(static pair => pair.Key).OrderBy(static display => display.Number)];

    /// <summary>
    /// Gets the screen a new screen of the user should take: the smallest free number (ADR 0178 §5).
    /// Host screens never take these numbers (<see cref="DisplayId.FirstHostNumber"/>).
    /// </summary>
    public DisplayId NextDisplayId => SmallestFreeFrom(1);

    /// <summary>
    /// Gets the identity a new host screen should take: the smallest free number from
    /// <see cref="DisplayId.FirstHostNumber"/> (ADR 0294 §2).
    /// </summary>
    public DisplayId NextHostDisplayId => SmallestFreeFrom(DisplayId.FirstHostNumber);

    /// <summary>Creates a runtime whose screen 1 has the supplied work area.</summary>
    public WindowRuntime(WindowBounds workArea)
    {
        _workAreas[DisplayId.Primary] = workArea;
        _displayKinds[DisplayId.Primary] = DisplayKind.Screen;
    }

    /// <summary>Gets what a registered screen is (ADR 0294 §2).</summary>
    /// <param name="displayId">The screen.</param>
    /// <exception cref="KeyNotFoundException">The screen is not registered.</exception>
    public DisplayKind GetDisplayKind(DisplayId displayId) => _displayKinds.TryGetValue(displayId, out DisplayKind kind)
        ? kind
        : throw new KeyNotFoundException($"Screen '{displayId}' is not registered.");

    /// <summary>
    /// Gets the main window a host screen shows (ADR 0294 §2), or <see langword="null"/> when the host
    /// screen is empty or <paramref name="displayId"/> is not a host screen.
    /// </summary>
    /// <param name="displayId">The host screen.</param>
    public WindowId? GetHostedWindow(DisplayId displayId)
    {
        foreach (WindowId id in _hosted.Keys)
        {
            if (_windows[id].DisplayId == displayId)
            {
                return id;
            }
        }

        return null;
    }

    /// <summary>Gets the work area of a registered screen.</summary>
    /// <param name="displayId">The screen.</param>
    /// <exception cref="KeyNotFoundException">The screen is not registered.</exception>
    public WindowBounds GetWorkArea(DisplayId displayId) => _workAreas.TryGetValue(displayId, out WindowBounds area)
        ? area
        : throw new KeyNotFoundException($"Screen '{displayId}' is not registered.");

    /// <summary>Gets stable snapshots ordered from back to front.</summary>
    public IReadOnlyList<WindowRuntimeState> Windows =>
        [.. _windows.Values.OrderBy(window => window.ZOrder).ThenBy(window => window.Id.Value)];

    /// <summary>Gets whether an owner is blocked by one of its active modal windows.</summary>
    public bool IsInteractionBlocked(WindowId id) => _windows.Values.Any(window =>
        window.Modality == WindowModality.OwnerModal
        && window.OwnerId == id
        && window.VisualState != WindowVisualState.Minimized);

    /// <summary>
    /// Gets the window that should take focus when the user activates <paramref name="id"/>: the
    /// window itself, or the last owner-modal window that blocks it (a dialog opened from a dialog
    /// comes last). A modal window has no taskbar button of its own (ADR 0234 §6), so clicking its
    /// owner's button brings the modal window forward, as on Windows.
    /// </summary>
    /// <param name="id">The window the user activates.</param>
    public WindowId ActivationTarget(WindowId id)
    {
        WindowId current = id;
        HashSet<WindowId> seen = [current];
        while (_windows.Values
            .Where(window => window.Modality == WindowModality.OwnerModal
                && window.OwnerId == current
                && window.VisualState != WindowVisualState.Minimized)
            .OrderByDescending(static window => window.ZOrder)
            .FirstOrDefault() is { } modal
            && seen.Add(modal.Id))
        {
            current = modal.Id;
        }

        return current;
    }

    /// <summary>Applies one command atomically and returns ordered facts describing the change.</summary>
    public IReadOnlyList<WindowEvent> Apply(WindowCommand command)
    {
        IReadOnlyList<WindowEvent> events = command switch
        {
            CreateWindowCommand create => Create(create.InitialState),
            FocusWindowCommand focus => Focus(focus.WindowId),
            MoveWindowCommand move => Move(move),
            ResizeWindowCommand resize => Resize(resize),
            CompleteWindowResizeCommand complete => CompleteResize(complete.WindowId),
            MinimizeWindowCommand minimize => ChangeVisualState(minimize.WindowId, WindowVisualState.Minimized),
            MaximizeWindowCommand maximize => ChangeVisualState(maximize.WindowId, WindowVisualState.Maximized),
            RestoreWindowCommand restore => ChangeVisualState(restore.WindowId, WindowVisualState.Normal),
            SnapWindowCommand snap => Snap(snap),
            RequestWindowCloseCommand close => RequestClose(close.WindowId),
            CancelWindowCloseCommand close => CancelClose(close.WindowId),
            ForceWindowCloseCommand close => ForceClose(close.WindowId),
            ChangeViewportCommand viewport => ChangeViewport(viewport.DisplayId, viewport.WorkArea),
            AddDisplayCommand add => AddDisplay(add.DisplayId, add.WorkArea, add.Kind),
            RemoveDisplayCommand remove => RemoveDisplay(remove.DisplayId),
            MoveWindowToDisplayCommand move => MoveToDisplay(move.WindowId, move.DisplayId),
            SetWindowTitleCommand title => ChangeTitle(title.WindowId, title.Title),
            SetWindowRespondingCommand responding => ChangeResponding(responding.WindowId, responding.IsResponding),
            SetWindowIconCommand icon => ChangeIcon(icon.WindowId, icon.IconAssetPath),
            SetWindowFrameCommand frame => ChangeFrame(frame.WindowId, frame.Frame, frame.Constraints),
            null => throw new ArgumentNullException(nameof(command)),
            _ => throw new ArgumentOutOfRangeException(nameof(command), command, "Unknown window command."),
        };

        if (events.Count > 0)
        {
            EventsApplied?.Invoke(events);
            StateChanged?.Invoke();
        }

        return events;
    }

    /// <summary>
    /// Replaces the displayed title of <paramref name="windowId"/> (ADR 0117 §3). The title is cleaned
    /// with <see cref="WindowTitles.Sanitize"/>; an unchanged title produces no event.
    /// </summary>
    /// <param name="windowId">The window to rename.</param>
    /// <param name="title">The new title; must not be empty once cleaned.</param>
    /// <returns>A <see cref="WindowTitleChangedEvent"/>, or nothing when the title did not change.</returns>
    public IReadOnlyList<WindowEvent> SetTitle(WindowId windowId, string title) =>
        Apply(new SetWindowTitleCommand(windowId, title));

    private IReadOnlyList<WindowEvent> Create(WindowRuntimeState initialState)
    {
        ArgumentNullException.ThrowIfNull(initialState);
        if (_windows.ContainsKey(initialState.Id))
        {
            throw new InvalidOperationException($"Window '{initialState.Id}' is already registered.");
        }

        if (initialState.OwnerId is WindowId ownerId && !_windows.ContainsKey(ownerId))
        {
            throw new InvalidOperationException($"Owner window '{ownerId}' is not registered.");
        }

        // A modal window shows on its owner's screen (ADR 0178 §2); a window that cannot change
        // screen on screen 1 (ADR 0263: its iframe would reload when the portal moves it); any other
        // window on the screen it names.
        // A host screen shows one main window (ADR 0294 §2): another window asked there opens on screen 1.
        // A main window asked on an empty host screen opens on screen 1 and enters the host screen at
        // once (ADR 0295 §4: an app restarted on the host desktop), so it comes back to screen 1.
        DisplayId displayId = initialState switch
        {
            { Modality: WindowModality.OwnerModal, OwnerId: WindowId modalOwner } => _windows[modalOwner].DisplayId,
            { Frame.CanChangeScreen: false } => DisplayId.Primary,
            _ when IsHostDisplay(initialState.DisplayId) => DisplayId.Primary,
            _ => initialState.DisplayId,
        };
        DisplayId? enterHost = initialState is { OwnerId: null, Frame.CanChangeScreen: true }
            && IsHostDisplay(initialState.DisplayId)
            && GetHostedWindow(initialState.DisplayId) is null
                ? initialState.DisplayId
                : null;
        WindowBounds area = GetWorkArea(displayId);

        WindowId? previousFocus = _windows.Values.SingleOrDefault(window => window.IsFocused)?.Id;
        ClearFocus();
        WindowRuntimeState created = Copy(
            initialState,
            bounds: Constrain(initialState.Bounds, initialState.Constraints, area),
            zOrder: NextZOrder(),
            isFocused: true,
            displayId: displayId);
        _windows.Add(created.Id, created);
        List<WindowEvent> events = [new WindowCreatedEvent(created), new WindowFocusedEvent(previousFocus, created.Id, created.ZOrder)];
        if (enterHost is DisplayId host)
        {
            events.AddRange(EnterHost(created, host));
        }

        return events;
    }

    private IReadOnlyList<WindowEvent> Focus(WindowId id)
    {
        WindowRuntimeState target = Get(id);
        if (IsInteractionBlocked(id))
        {
            throw new InvalidOperationException("A window blocked by an owner-modal child cannot receive focus.");
        }
        if (target.VisualState == WindowVisualState.Minimized)
        {
            throw new InvalidOperationException("A minimized window must be restored before it can receive focus.");
        }

        WindowId? previousFocus = _windows.Values.SingleOrDefault(window => window.IsFocused)?.Id;
        if (previousFocus == id)
        {
            return [];
        }

        ClearFocus();
        target = Copy(target, zOrder: NextZOrder(), isFocused: true);
        _windows[id] = target;
        return [new WindowFocusedEvent(previousFocus, id, target.ZOrder)];
    }

    private IReadOnlyList<WindowEvent> Move(MoveWindowCommand command)
    {
        if (IsHosted(command.WindowId))
        {
            return [];
        }

        WindowRuntimeState current = RequireNormal(command.WindowId);
        if (!current.Constraints.IsMovable)
        {
            throw new InvalidOperationException("This window is not movable.");
        }

        WindowBounds bounds = Constrain(
            new WindowBounds(command.X, command.Y, current.Bounds.Width, current.Bounds.Height),
            current.Constraints,
            AreaOf(current));
        // Moving a snapped window takes it off its tile (ADR 0177): it keeps its current size and
        // forgets the geometry from before the snap. A title-bar drag restores that geometry first.
        _windows[current.Id] = current.IsSnapped
            ? Copy(current, bounds: bounds, restoreBounds: null, replaceRestoreBounds: true, isSnapped: false)
            : Copy(current, bounds: bounds);
        return [new WindowMovedEvent(current.Id, current.Bounds, bounds)];
    }

    private IReadOnlyList<WindowEvent> Resize(ResizeWindowCommand command)
    {
        if (IsHosted(command.WindowId))
        {
            return [];
        }

        WindowRuntimeState current = RequireNormal(command.WindowId);
        if (!current.Constraints.IsResizable)
        {
            throw new InvalidOperationException("This window is not resizable.");
        }

        WindowBounds bounds = Constrain(command.Bounds, current.Constraints, AreaOf(current));
        _windows[current.Id] = Copy(current, bounds: bounds);
        return [new WindowResizedEvent(current.Id, current.Bounds, bounds)];
    }

    private IReadOnlyList<WindowEvent> CompleteResize(WindowId id)
    {
        WindowRuntimeState current = Get(id);
        return [new WindowResizeCompletedEvent(id, current.Bounds)];
    }

    /// <summary>
    /// Tiles a window and keeps its previous geometry to restore it later (ADR 0177). A maximized
    /// window keeps the geometry it had before it was maximized; a snapped one keeps the geometry from
    /// before its first snap.
    /// </summary>
    private IReadOnlyList<WindowEvent> Snap(SnapWindowCommand command)
    {
        WindowRuntimeState current = Get(command.WindowId);
        if (IsHosted(current.Id))
        {
            return [];
        }

        if (current.VisualState == WindowVisualState.Minimized)
        {
            throw new InvalidOperationException("A minimized window must be restored before it can be snapped.");
        }

        if (!current.Constraints.IsResizable)
        {
            throw new InvalidOperationException("This window is not resizable.");
        }

        WindowBounds previousGeometry = current.VisualState == WindowVisualState.Maximized || current.IsSnapped
            ? current.RestoreBounds ?? current.Bounds
            : current.Bounds;
        WindowBounds bounds = Constrain(command.Bounds, current.Constraints, AreaOf(current));
        _windows[current.Id] = Copy(
            current,
            bounds: bounds,
            restoreBounds: previousGeometry,
            replaceRestoreBounds: true,
            visualState: WindowVisualState.Normal,
            isSnapped: true);

        List<WindowEvent> events = [];
        if (current.VisualState == WindowVisualState.Maximized)
        {
            events.Add(new WindowVisualStateChangedEvent(current.Id, current.VisualState, WindowVisualState.Normal, bounds, previousGeometry));
        }

        events.Add(new WindowResizedEvent(current.Id, current.Bounds, bounds));
        events.Add(new WindowResizeCompletedEvent(current.Id, bounds));
        return events;
    }

    /// <summary>Gives a snapped window back the geometry it had before the snap (ADR 0177).</summary>
    private IReadOnlyList<WindowEvent> Unsnap(WindowRuntimeState current)
    {
        WindowBounds bounds = current.RestoreBounds is WindowBounds previous
            ? Constrain(previous, current.Constraints, AreaOf(current))
            : current.Bounds;
        _windows[current.Id] = Copy(current, bounds: bounds, restoreBounds: null, replaceRestoreBounds: true, isSnapped: false);
        return [new WindowResizedEvent(current.Id, current.Bounds, bounds), new WindowResizeCompletedEvent(current.Id, bounds)];
    }

    private IReadOnlyList<WindowEvent> ChangeVisualState(WindowId id, WindowVisualState requestedState)
    {
        WindowRuntimeState current = Get(id);

        // The browser and the computer size the window of a host screen (ADR 0294 §3).
        if (IsHosted(id))
        {
            return [];
        }

        if (current.VisualState == requestedState)
        {
            return requestedState == WindowVisualState.Normal && current.IsSnapped ? Unsnap(current) : [];
        }

        WindowBounds bounds = current.Bounds;
        WindowBounds? restoreBounds = current.RestoreBounds;
        bool isSnapped = current.IsSnapped;
        if (requestedState == WindowVisualState.Maximized)
        {
            // A snapped window keeps the geometry from before its snap, so restoring after the
            // maximize undoes the snap too (ADR 0177).
            restoreBounds = current.VisualState == WindowVisualState.Normal && !current.IsSnapped ? current.Bounds : restoreBounds;
            bounds = AreaOf(current);
            isSnapped = false;
        }
        // A snapped window that was minimized comes back on its tile, keeping its geometry from
        // before the snap.
        else if (requestedState == WindowVisualState.Normal && !current.IsSnapped && restoreBounds is not null)
        {
            bounds = restoreBounds.Value;
            restoreBounds = null;
        }

        bool retainFocus = requestedState != WindowVisualState.Minimized && current.IsFocused;
        WindowRuntimeState changed = Copy(
            current,
            bounds: bounds,
            restoreBounds: restoreBounds,
            replaceRestoreBounds: true,
            visualState: requestedState,
            isFocused: retainFocus,
            isSnapped: isSnapped);
        _windows[id] = changed;

        List<WindowEvent> events = [new WindowVisualStateChangedEvent(id, current.VisualState, requestedState, bounds, restoreBounds)];
        if (requestedState == WindowVisualState.Minimized && current.IsFocused)
        {
            events.AddRange(FocusTopVisible(id));
        }
        else if (requestedState != WindowVisualState.Minimized && !retainFocus)
        {
            // Minimizing a background window leaves the focus where it is.
            events.AddRange(Focus(id));
        }

        return events;
    }

    private IReadOnlyList<WindowEvent> RequestClose(WindowId id)
    {
        if (!_windows.ContainsKey(id))
        {
            return [];
        }

        return _pendingClose.Add(id) ? [new WindowCloseRequestedEvent(id)] : [];
    }

    private IReadOnlyList<WindowEvent> CancelClose(WindowId id)
    {
        if (!_windows.ContainsKey(id))
        {
            return [];
        }

        return _pendingClose.Remove(id) ? [new WindowCloseCancelledEvent(id)] : [];
    }

    private IReadOnlyList<WindowEvent> ForceClose(WindowId id)
    {
        if (!_windows.TryGetValue(id, out WindowRuntimeState? current))
        {
            return [];
        }

        _windows.Remove(id);
        _hosted.Remove(id);
        bool wasRequested = _pendingClose.Remove(id);
        List<WindowEvent> events = [new WindowClosedEvent(id, !wasRequested)];
        if (current.IsFocused && current.OwnerId is WindowId ownerId && _windows.ContainsKey(ownerId))
        {
            events.AddRange(Focus(ownerId));
        }
        else if (current.IsFocused)
        {
            events.AddRange(FocusTopVisible(id));
        }

        return events;
    }

    private IReadOnlyList<WindowEvent> ChangeViewport(DisplayId displayId, WindowBounds workArea)
    {
        _ = GetWorkArea(displayId);
        _workAreas[displayId] = workArea;
        foreach (WindowRuntimeState window in _windows.Values.Where(window => window.DisplayId == displayId).ToArray())
        {
            // The main window of a host screen follows the size of its browser window (ADR 0294 §2).
            WindowBounds bounds = window.VisualState == WindowVisualState.Maximized || _hosted.ContainsKey(window.Id)
                ? workArea
                : Constrain(window.Bounds, window.Constraints, workArea);
            WindowBounds? restoreBounds = window.RestoreBounds is WindowBounds restore
                ? Constrain(restore, window.Constraints, workArea)
                : null;
            _windows[window.Id] = Copy(
                window,
                bounds: bounds,
                restoreBounds: restoreBounds,
                replaceRestoreBounds: true);
        }

        return [new WindowViewportChangedEvent(workArea, Windows, displayId)];
    }

    private IReadOnlyList<WindowEvent> AddDisplay(DisplayId displayId, WindowBounds workArea, DisplayKind kind)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown screen kind.");
        }

        // Host screens keep their own numbers so they never take a number the user sees (ADR 0294 §2).
        if (displayId.IsHost != (kind != DisplayKind.Screen))
        {
            throw new ArgumentException(
                $"Screen '{displayId}' cannot be a {kind}: host screens take numbers from {DisplayId.FirstHostNumber}, screens of the user below it.",
                nameof(displayId));
        }

        if (!_workAreas.TryAdd(displayId, workArea))
        {
            throw new InvalidOperationException($"Screen '{displayId}' is already registered.");
        }

        _displayKinds[displayId] = kind;
        return [new DisplayAddedEvent(displayId, workArea, kind)];
    }

    /// <summary>
    /// Brings every window of a removed screen back to screen 1 in its current state (ADR 0178 §2),
    /// like the content of a closed display surface returning under its anchor. Focus and stacking
    /// order do not change.
    /// </summary>
    private IReadOnlyList<WindowEvent> RemoveDisplay(DisplayId displayId)
    {
        if (displayId.IsPrimary)
        {
            throw new InvalidOperationException("Screen 1 cannot be removed.");
        }

        if (!_workAreas.ContainsKey(displayId))
        {
            return [];
        }

        List<WindowEvent> events = [];
        foreach (WindowRuntimeState window in Windows.Where(window => window.DisplayId == displayId))
        {
            events.AddRange(Relocate(window, DisplayId.Primary));
        }

        _workAreas.Remove(displayId);
        _displayKinds.Remove(displayId);
        events.Add(new DisplayRemovedEvent(displayId));
        return events;
    }

    /// <summary>
    /// Moves a window and its owner-modal family to another screen (ADR 0178 §2): moving a modal
    /// window moves its owner, and moving an owner moves its modal windows. Focus and stacking order
    /// do not change.
    /// </summary>
    private IReadOnlyList<WindowEvent> MoveToDisplay(WindowId id, DisplayId displayId)
    {
        _ = Get(id);
        _ = GetWorkArea(displayId);
        if (!CanChangeScreen(id) || RestartsToChangeScreen(id))
        {
            // ADR 0263: the family stays on its screen; the shell tells the user why. ADR 0295: an
            // app that must restart is never moved into another document; the shell restarts it there.
            return [];
        }

        IReadOnlyList<WindowRuntimeState> family = ModalFamily(id);
        if (IsHostDisplay(displayId)
            && GetHostedWindow(displayId) is WindowId hosted
            && family.All(window => window.Id != hosted))
        {
            throw new InvalidOperationException($"Host screen '{displayId}' already shows a main window.");
        }

        List<WindowEvent> events = [];
        foreach (WindowRuntimeState window in family.Where(window => window.DisplayId != displayId))
        {
            events.AddRange(Relocate(window, displayId));
        }

        return events;
    }

    /// <summary>
    /// Places <paramref name="window"/> on <paramref name="target"/> in the same visual state. A
    /// window filling its screen (maximized, or minimized from maximized) fills the target; a normal
    /// window snapped to one half takes the same half; any other geometry keeps its position relative
    /// to the screen and is kept inside the target work area.
    /// </summary>
    private IReadOnlyList<WindowEvent> Relocate(WindowRuntimeState window, DisplayId target)
    {
        bool isRoot = window.Modality != WindowModality.OwnerModal || window.OwnerId is not WindowId owner || !_windows.ContainsKey(owner);
        if (isRoot && IsHostDisplay(target))
        {
            return EnterHost(window, target);
        }

        if (_hosted.Remove(window.Id, out HostedPlacement? placement))
        {
            return LeaveHost(window, placement, target);
        }

        return [Relocate(window, AreaOf(window), target)];
    }

    /// <summary>
    /// Shows the main window of a family on a host screen (ADR 0294 §2): it fills the host's work
    /// area in the normal state and keeps its place, size and state on the screen it left for its return.
    /// </summary>
    private IReadOnlyList<WindowEvent> EnterHost(WindowRuntimeState window, DisplayId target)
    {
        if (!_hosted.ContainsKey(window.Id))
        {
            _hosted[window.Id] = HostedPlacement.Of(window, AreaOf(window));
        }

        WindowBounds area = GetWorkArea(target);
        _windows[window.Id] = Copy(
            window,
            bounds: area,
            restoreBounds: null,
            replaceRestoreBounds: true,
            visualState: WindowVisualState.Normal,
            displayId: target,
            isSnapped: false);
        List<WindowEvent> events = [new WindowDisplayChangedEvent(window.Id, window.DisplayId, target, area, null)];
        if (window.VisualState != WindowVisualState.Normal)
        {
            events.Add(new WindowVisualStateChangedEvent(window.Id, window.VisualState, WindowVisualState.Normal, area, null));
        }

        return events;
    }

    /// <summary>
    /// Brings the main window of a host screen back (ADR 0294 §2): it takes the place, size and state
    /// it had before it left, on its old screen, or in proportion on <paramref name="target"/>.
    /// </summary>
    private IReadOnlyList<WindowEvent> LeaveHost(WindowRuntimeState window, HostedPlacement placement, DisplayId target)
    {
        WindowRuntimeState before = Copy(
            window,
            bounds: placement.Bounds,
            restoreBounds: placement.RestoreBounds,
            replaceRestoreBounds: true,
            visualState: placement.VisualState,
            isSnapped: placement.IsSnapped);
        WindowDisplayChangedEvent moved = Relocate(before, placement.Area, target) with { PreviousDisplayId = window.DisplayId };
        List<WindowEvent> events = [moved];
        if (placement.VisualState != WindowVisualState.Normal)
        {
            events.Add(new WindowVisualStateChangedEvent(window.Id, WindowVisualState.Normal, placement.VisualState, moved.Bounds, moved.RestoreBounds));
        }

        return events;
    }

    private WindowDisplayChangedEvent Relocate(WindowRuntimeState window, WindowBounds source, DisplayId target)
    {
        WindowBounds area = GetWorkArea(target);
        WindowBounds bounds;
        if (window.VisualState == WindowVisualState.Maximized || window.Bounds == source)
        {
            bounds = area;
        }
        else if ((SnappedSide(window.Bounds, source) ?? (window.IsSnapped ? IsLeftHalf(window.Bounds, source) : null)) is bool left)
        {
            bounds = Constrain(HalfOf(area, left), window.Constraints, area);
        }
        else
        {
            bounds = Constrain(MapRelative(window.Bounds, source, area), window.Constraints, area);
        }

        WindowBounds? restoreBounds = window.RestoreBounds is WindowBounds restore
            ? Constrain(MapRelative(restore, source, area), window.Constraints, area)
            : null;
        _windows[window.Id] = Copy(
            window,
            bounds: bounds,
            restoreBounds: restoreBounds,
            replaceRestoreBounds: true,
            displayId: target);
        return new WindowDisplayChangedEvent(window.Id, window.DisplayId, target, bounds, restoreBounds);
    }

    /// <summary>Gets the windows linked to <paramref name="id"/> by owner-modal relations, back to front.</summary>
    /// <summary>
    /// Gets whether the user may send <paramref name="id"/> to another screen (ADR 0263): every window
    /// of its owner-modal family, which changes screen together (ADR 0178 §2), allows it
    /// (<see cref="WindowFrame.CanChangeScreen"/>).
    /// </summary>
    /// <param name="id">The window.</param>
    /// <returns><see langword="false"/> when one window of the family must stay on its screen.</returns>
    public bool CanChangeScreen(WindowId id) => ModalFamily(id).All(static window => window.Frame.CanChangeScreen);

    /// <summary>
    /// Gets whether <paramref name="id"/> changes screen only by restarting its app (ADR 0295): its
    /// family may change screen (<see cref="CanChangeScreen"/>) and one of its windows declares
    /// <see cref="WindowFrame.RestartsToChangeScreen"/>. The runtime then refuses to move the family
    /// itself; the shell asks the user, closes the app and starts it again on the target screen.
    /// </summary>
    /// <param name="id">The window.</param>
    /// <returns><see langword="true"/> when changing screen means restarting the app.</returns>
    public bool RestartsToChangeScreen(WindowId id)
    {
        IReadOnlyList<WindowRuntimeState> family = ModalFamily(id);
        return family.All(static window => window.Frame.CanChangeScreen)
            && family.Any(static window => window.Frame.RestartsToChangeScreen);
    }

    private IReadOnlyList<WindowRuntimeState> ModalFamily(WindowId id)
    {
        WindowRuntimeState root = Get(id);
        while (root is { Modality: WindowModality.OwnerModal, OwnerId: WindowId ownerId }
               && _windows.TryGetValue(ownerId, out WindowRuntimeState? owner))
        {
            root = owner;
        }

        HashSet<WindowId> family = [root.Id];
        Queue<WindowId> pending = new([root.Id]);
        while (pending.TryDequeue(out WindowId current))
        {
            foreach (WindowRuntimeState child in _windows.Values.Where(window =>
                         window.Modality == WindowModality.OwnerModal && window.OwnerId == current))
            {
                if (family.Add(child.Id))
                {
                    pending.Enqueue(child.Id);
                }
            }
        }

        return [.. Windows.Where(window => family.Contains(window.Id))];
    }

    /// <summary>Keeps the offset from the screen's top-left corner in proportion to the screen size.</summary>
    private static WindowBounds MapRelative(WindowBounds bounds, WindowBounds source, WindowBounds target) => new(
        target.X + ((bounds.X - source.X) * target.Width / source.Width),
        target.Y + ((bounds.Y - source.Y) * target.Height / source.Height),
        bounds.Width,
        bounds.Height);

    /// <summary>The left or right half-tile of <paramref name="area"/>, as keyboard snapping draws it.</summary>
    private static WindowBounds HalfOf(WindowBounds area, bool left)
    {
        double width = Math.Floor(area.Width / 2);
        return new WindowBounds(left ? area.X : area.X + area.Width - width, area.Y, width, area.Height);
    }

    /// <summary>
    /// <see langword="true"/> for the left half-tile of <paramref name="area"/>, <see langword="false"/>
    /// for the right one, <see langword="null"/> for any other geometry.
    /// </summary>
    private static bool? SnappedSide(WindowBounds bounds, WindowBounds area) =>
        bounds == HalfOf(area, left: true) ? true
        : bounds == HalfOf(area, left: false) ? false
        : null;

    /// <summary>
    /// Which half a snapped window sits on when its size constraints kept it off the exact half-tile
    /// (ADR 0177): <see langword="true"/> when its centre is left of the screen's centre.
    /// </summary>
    private static bool? IsLeftHalf(WindowBounds bounds, WindowBounds area) =>
        bounds.X + (bounds.Width / 2) < area.X + (area.Width / 2);

    private IReadOnlyList<WindowEvent> ChangeTitle(WindowId id, string requestedTitle)
    {
        string title = WindowTitles.Sanitize(requestedTitle);
        if (title.Length == 0)
        {
            throw new ArgumentException("A window title cannot be empty.", nameof(requestedTitle));
        }

        WindowRuntimeState current = Get(id);
        if (string.Equals(current.Title, title, StringComparison.Ordinal))
        {
            return [];
        }

        _windows[id] = Copy(current, title: title);
        return [new WindowTitleChangedEvent(id, current.Title, title)];
    }

    private IReadOnlyList<WindowEvent> ChangeIcon(WindowId id, string? iconAssetPath)
    {
        WindowRuntimeState current = Get(id);
        string? icon = string.IsNullOrWhiteSpace(iconAssetPath) ? null : iconAssetPath;
        if (string.Equals(current.IconAssetPath, icon, StringComparison.Ordinal))
        {
            return [];
        }

        _windows[id] = Copy(current, iconAssetPath: icon, replaceIconAssetPath: true);
        return [new WindowIconChangedEvent(id, current.IconAssetPath, icon)];
    }

    /// <summary>
    /// Applies a new frame and, optionally, new constraints (ADR 0234 §4). A maximized window whose
    /// new frame or constraints no longer allow maximizing goes back to its restore geometry, as a
    /// WinForms form whose <c>MaximizeBox</c> turns off keeps its state but loses the button: here the
    /// window must stay reachable by the user, so it is restored.
    /// </summary>
    private IReadOnlyList<WindowEvent> ChangeFrame(WindowId id, WindowFrame frame, WindowConstraints? constraints)
    {
        ArgumentNullException.ThrowIfNull(frame);
        WindowRuntimeState current = Get(id);
        WindowConstraints nextConstraints = constraints ?? current.Constraints;
        if (current.Frame == frame && current.Constraints == nextConstraints)
        {
            return [];
        }

        List<WindowEvent> events = [];
        _windows[id] = Copy(current, constraints: nextConstraints) with { Frame = frame };
        events.Add(new WindowFrameChangedEvent(id, current.Frame, frame, nextConstraints));
        if (current.VisualState == WindowVisualState.Maximized && !nextConstraints.IsResizable)
        {
            events.AddRange(ChangeVisualState(id, WindowVisualState.Normal));
        }

        return events;
    }

    private IReadOnlyList<WindowEvent> ChangeResponding(WindowId id, bool isResponding)
    {
        WindowRuntimeState current = Get(id);
        if (current.IsResponding == isResponding)
        {
            return [];
        }

        // The flag is display state only (ADR 0127 §3): it never touches Title, so no
        // WindowTitleChangedEvent is raised for the "(Not responding)" suffix.
        _windows[id] = Copy(current) with { IsResponding = isResponding };
        return [new WindowRespondingChangedEvent(id, isResponding)];
    }

    private IReadOnlyList<WindowEvent> FocusTopVisible(WindowId excludedId)
    {
        WindowRuntimeState? next = _windows.Values
            .Where(window => window.Id != excludedId && window.VisualState != WindowVisualState.Minimized)
            .OrderByDescending(window => window.ZOrder)
            .FirstOrDefault();
        return next is null ? [] : Focus(next.Id);
    }

    private WindowRuntimeState RequireNormal(WindowId id)
    {
        WindowRuntimeState window = Get(id);
        return window.VisualState == WindowVisualState.Normal
            ? window
            : throw new InvalidOperationException("Move and resize commands require a normal window.");
    }

    private WindowBounds AreaOf(WindowRuntimeState window) => _workAreas[window.DisplayId];

    private bool IsHostDisplay(DisplayId displayId) =>
        _displayKinds.TryGetValue(displayId, out DisplayKind kind) && kind != DisplayKind.Screen;

    /// <summary>Whether <paramref name="id"/> is the main window of a host screen (ADR 0294 §2).</summary>
    private bool IsHosted(WindowId id) => _hosted.ContainsKey(id) && _windows.ContainsKey(id);

    private DisplayId SmallestFreeFrom(int first)
    {
        int number = first;
        while (_workAreas.ContainsKey(DisplayId.FromNumber(number)))
        {
            number++;
        }

        return DisplayId.FromNumber(number);
    }

    private WindowRuntimeState Get(WindowId id) => _windows.TryGetValue(id, out WindowRuntimeState? window)
        ? window
        : throw new KeyNotFoundException($"Window '{id}' is not registered.");

    private void ClearFocus()
    {
        foreach (WindowRuntimeState focused in _windows.Values.Where(window => window.IsFocused).ToArray())
        {
            _windows[focused.Id] = Copy(focused, isFocused: false);
        }
    }

    private int NextZOrder() => checked(++_nextZOrder);

    /// <summary>
    /// Keeps a normal window inside a work area. The declared minimum always wins (ADR 0095 §2):
    /// on a work area smaller than it, the window keeps its minimum size and overflows to the right
    /// and bottom, as on a small real screen, with its title bar kept reachable at the top-left.
    /// </summary>
    private static WindowBounds Constrain(WindowBounds requested, WindowConstraints constraints, WindowBounds workArea)
    {
        double minimumWidth = constraints.MinWidth;
        double minimumHeight = constraints.MinHeight;
        double maximumWidth = Math.Max(minimumWidth, Math.Min(constraints.MaxWidth ?? workArea.Width, workArea.Width));
        double maximumHeight = Math.Max(minimumHeight, Math.Min(constraints.MaxHeight ?? workArea.Height, workArea.Height));
        double width = Math.Clamp(requested.Width, minimumWidth, maximumWidth);
        double height = Math.Clamp(requested.Height, minimumHeight, maximumHeight);
        double x = Math.Max(workArea.X, Math.Min(requested.X, workArea.X + workArea.Width - width));
        double y = Math.Max(workArea.Y, Math.Min(requested.Y, workArea.Y + workArea.Height - height));
        return new WindowBounds(x, y, width, height);
    }

    private static WindowRuntimeState Copy(
        WindowRuntimeState state,
        WindowBounds? bounds = null,
        WindowBounds? restoreBounds = null,
        bool replaceRestoreBounds = false,
        int? zOrder = null,
        WindowVisualState? visualState = null,
        bool? isFocused = null,
        string? title = null,
        DisplayId? displayId = null,
        bool? isSnapped = null,
        string? iconAssetPath = null,
        bool replaceIconAssetPath = false,
        WindowConstraints? constraints = null) =>
        new(
            state.Id,
            state.AppId,
            state.OwnerInstanceId,
            title ?? state.Title,
            replaceIconAssetPath ? iconAssetPath : state.IconAssetPath,
            bounds ?? state.Bounds,
            replaceRestoreBounds ? restoreBounds : state.RestoreBounds,
            zOrder ?? state.ZOrder,
            visualState ?? state.VisualState,
            constraints ?? state.Constraints,
            state.Modality,
            state.OwnerId,
            isFocused ?? state.IsFocused,
            state.Content,
            state.OnRequestClose,
            state.SupportsBack)
        {
            IsResponding = state.IsResponding,
            DisplayId = displayId ?? state.DisplayId,
            IsSnapped = isSnapped ?? state.IsSnapped,
            Frame = state.Frame,
        };

    /// <summary>
    /// Where the main window of a host screen was before it left (ADR 0294 §2): its screen's work area,
    /// its geometry and its state. A minimized window shows on the host screen and comes back normal.
    /// </summary>
    private sealed record HostedPlacement(
        WindowBounds Area,
        WindowBounds Bounds,
        WindowBounds? RestoreBounds,
        WindowVisualState VisualState,
        bool IsSnapped)
    {
        public static HostedPlacement Of(WindowRuntimeState window, WindowBounds area) => window switch
        {
            { VisualState: WindowVisualState.Minimized, IsSnapped: false, RestoreBounds: WindowBounds restore } =>
                new(area, restore, null, WindowVisualState.Normal, false),
            { VisualState: WindowVisualState.Minimized } =>
                new(area, window.Bounds, window.RestoreBounds, WindowVisualState.Normal, window.IsSnapped),
            _ => new(area, window.Bounds, window.RestoreBounds, window.VisualState, window.IsSnapped),
        };
    }
}
