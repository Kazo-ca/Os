using Kazo.Os.AppSdk.Blazor;
using Kazo.Os.Windowing.Abstractions;
using Kazo.Os.Windowing.Core;

namespace Kazo.Os.Platform.Blazor.Windows;

/// <summary>
/// What the OS keeps for each running app instance so it can restart it at another place
/// (ADR 0295 §4-6): the state the app deposited, the file it announced, the last file the OS gave it,
/// and the routine it wants called before a restart. It also holds the <see cref="WindowRestartContext"/>
/// handed to each restarted instance.
/// </summary>
/// <remarks>
/// Everything lives in memory only, like the session data a real session manager keeps for its
/// clients: nothing is written to disk. An instance's data goes away when its last window closes
/// (a normal close, or the end of the session), so a state is only ever handed to the restarted
/// instance of the same app.
/// </remarks>
public sealed class WindowRestartRegistry : IDisposable
{
    private readonly WindowRuntime _runtime;
    private readonly Dictionary<Guid, InstanceRecord> _instances = [];
    private readonly Dictionary<Guid, WindowRestartContext> _contexts = [];
    private readonly HashSet<Guid> _shown = [];
    private readonly Lock _gate = new();
    private readonly Dialogs.FileDialogCoordinator? _fileDialogs;

    /// <summary>Creates the registry and starts forgetting the instances whose windows all closed.</summary>
    /// <param name="runtime">The desktop window runtime.</param>
    public WindowRestartRegistry(WindowRuntime runtime)
        : this(runtime, fileDialogs: null)
    {
    }

    /// <summary>
    /// Creates the registry and also notes the files the OS file dialogs give each instance
    /// (ADR 0295 §4): an app restarted without announcing its file reopens the last one it was given.
    /// </summary>
    /// <param name="runtime">The desktop window runtime.</param>
    /// <param name="fileDialogs">The OS Open and Save dialogs, or <see langword="null"/>.</param>
    public WindowRestartRegistry(WindowRuntime runtime, Dialogs.FileDialogCoordinator? fileDialogs)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _runtime.EventsApplied += OnEventsApplied;
        _fileDialogs = fileDialogs;
        if (_fileDialogs is not null)
        {
            _fileDialogs.FileGiven += OnFileGiven;
        }
    }

    private void OnFileGiven(Guid instanceId, Kazo.Os.App.Abstractions.VirtualPath path) =>
        NoteFileGiven(instanceId, path.ToString());

    /// <summary>
    /// Deposits or replaces an instance's state (ADR 0295 §6). Empty clears it; a state larger than
    /// <see cref="WindowRestartContext.MaxStateBytes"/> is refused and the previous one stays.
    /// </summary>
    /// <param name="instanceId">The app instance.</param>
    /// <param name="state">The opaque state, copied.</param>
    /// <returns><see langword="true"/> when the state was kept or cleared.</returns>
    public bool SetState(Guid instanceId, ReadOnlyMemory<byte> state)
    {
        if (state.Length > WindowRestartContext.MaxStateBytes)
        {
            return false;
        }

        lock (_gate)
        {
            // A copy: the app may reuse its buffer after the call.
            Record(instanceId).State = state.IsEmpty ? ReadOnlyMemory<byte>.Empty : state.ToArray();
        }

        return true;
    }

    /// <summary>Gets the last state an instance deposited; empty when none.</summary>
    /// <param name="instanceId">The app instance.</param>
    public ReadOnlyMemory<byte> StateOf(Guid instanceId)
    {
        lock (_gate)
        {
            return _instances.TryGetValue(instanceId, out InstanceRecord? record) ? record.State : ReadOnlyMemory<byte>.Empty;
        }
    }

    /// <summary>
    /// Notes the file an instance announced (ADR 0295 §4). <see langword="null"/> means « no file »:
    /// it also hides the files the OS gave the app before.
    /// </summary>
    /// <param name="instanceId">The app instance.</param>
    /// <param name="path">An absolute virtual path, or <see langword="null"/>.</param>
    /// <returns><see langword="false"/> when <paramref name="path"/> is not an absolute path.</returns>
    public bool SetCurrentDocument(Guid instanceId, string? path)
    {
        if (path is not null && !IsAbsolute(path))
        {
            return false;
        }

        lock (_gate)
        {
            InstanceRecord record = Record(instanceId);
            record.Announced = true;
            record.CurrentDocument = path;
        }

        return true;
    }

    /// <summary>
    /// Notes a file the OS gave an instance: chosen in an Open or Save dialog of the OS
    /// (ADR 0295 §4). The file an app was launched with is already in its arguments. A file given
    /// after the app announced one replaces the announcement: it is the most recent fact.
    /// </summary>
    /// <param name="instanceId">The app instance.</param>
    /// <param name="path">The file's absolute virtual path.</param>
    public void NoteFileGiven(Guid instanceId, string path)
    {
        if (string.IsNullOrEmpty(path) || !IsAbsolute(path))
        {
            return;
        }

        lock (_gate)
        {
            InstanceRecord record = Record(instanceId);
            record.LastGivenFile = path;
            record.Announced = false;
        }
    }

    /// <summary>
    /// Gets an instance's last opened file (ADR 0295 §4): the file it announced, otherwise the last
    /// file the OS gave it, otherwise <see langword="null"/>.
    /// </summary>
    /// <param name="instanceId">The app instance.</param>
    public string? LastOpenedFileOf(Guid instanceId)
    {
        lock (_gate)
        {
            if (!_instances.TryGetValue(instanceId, out InstanceRecord? record))
            {
                return null;
            }

            return record.Announced ? record.CurrentDocument : record.LastGivenFile;
        }
    }

    /// <summary>Gets the routine an instance wants called before a restart, or <see langword="null"/>.</summary>
    /// <param name="instanceId">The app instance.</param>
    public Func<WindowRestartReason, CancellationToken, ValueTask>? HandlerOf(Guid instanceId)
    {
        lock (_gate)
        {
            return _instances.TryGetValue(instanceId, out InstanceRecord? record) ? record.Handler : null;
        }
    }

    /// <summary>Sets the routine an instance wants called before a restart; <see langword="null"/> removes it.</summary>
    /// <param name="instanceId">The app instance.</param>
    /// <param name="handler">The routine.</param>
    public void SetHandler(Guid instanceId, Func<WindowRestartReason, CancellationToken, ValueTask>? handler)
    {
        lock (_gate)
        {
            Record(instanceId).Handler = handler;
        }
    }

    /// <summary>
    /// Hands <paramref name="context"/> to a restarted instance before its window is first drawn
    /// (ADR 0295 §4): only that instance reads it.
    /// </summary>
    /// <param name="instanceId">The new app instance.</param>
    /// <param name="context">What the old instance left.</param>
    public void HandOver(Guid instanceId, WindowRestartContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        lock (_gate)
        {
            _contexts[instanceId] = context;
            // The new instance starts with the state and the file it received, so a forced restart
            // before it deposits its own still gives the user's work back.
            InstanceRecord record = Record(instanceId);
            record.State = context.State;
            record.LastGivenFile = context.LastOpenedFile;
        }
    }

    /// <summary>Gets the context handed to a restarted instance, or <see langword="null"/> for an ordinary launch.</summary>
    /// <param name="instanceId">The app instance.</param>
    public WindowRestartContext? ContextOf(Guid instanceId)
    {
        lock (_gate)
        {
            return _contexts.GetValueOrDefault(instanceId);
        }
    }

    /// <summary>Forgets everything kept for an instance: its state, its files, its routine and its context.</summary>
    /// <param name="instanceId">The app instance.</param>
    public void Forget(Guid instanceId)
    {
        lock (_gate)
        {
            _instances.Remove(instanceId);
            _contexts.Remove(instanceId);
            _shown.Remove(instanceId);
        }
    }

    /// <summary>Gets whether anything is kept for an instance.</summary>
    /// <param name="instanceId">The app instance.</param>
    public bool Knows(Guid instanceId)
    {
        lock (_gate)
        {
            return _instances.ContainsKey(instanceId) || _contexts.ContainsKey(instanceId);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _runtime.EventsApplied -= OnEventsApplied;
        if (_fileDialogs is not null)
        {
            _fileDialogs.FileGiven -= OnFileGiven;
        }

        lock (_gate)
        {
            _instances.Clear();
            _contexts.Clear();
            _shown.Clear();
        }
    }

    private static bool IsAbsolute(string path) => path.Length > 0 && path[0] == '/';

    private InstanceRecord Record(Guid instanceId)
    {
        if (!_instances.TryGetValue(instanceId, out InstanceRecord? record))
        {
            record = new InstanceRecord();
            _instances[instanceId] = record;
        }

        return record;
    }

    /// <summary>
    /// An instance whose last window closed goes away with its data (ADR 0295 §6). Only instances
    /// that showed a window are forgotten: a restarted instance receives its context before its
    /// window exists.
    /// </summary>
    private void OnEventsApplied(IReadOnlyList<WindowEvent> events)
    {
        bool closed = false;
        lock (_gate)
        {
            foreach (WindowEvent windowEvent in events)
            {
                if (windowEvent is WindowCreatedEvent created)
                {
                    _shown.Add(created.Window.OwnerInstanceId.Value);
                }
                else if (windowEvent is WindowClosedEvent)
                {
                    closed = true;
                }
            }

            if (!closed)
            {
                return;
            }

            HashSet<Guid> open = [.. _runtime.Windows.Select(static window => window.OwnerInstanceId.Value)];
            foreach (Guid gone in _shown.Where(id => !open.Contains(id)).ToList())
            {
                _instances.Remove(gone);
                _contexts.Remove(gone);
                _shown.Remove(gone);
            }
        }
    }

    private sealed class InstanceRecord
    {
        public ReadOnlyMemory<byte> State { get; set; } = ReadOnlyMemory<byte>.Empty;

        public bool Announced { get; set; }

        public string? CurrentDocument { get; set; }

        public string? LastGivenFile { get; set; }

        public Func<WindowRestartReason, CancellationToken, ValueTask>? Handler { get; set; }
    }
}
