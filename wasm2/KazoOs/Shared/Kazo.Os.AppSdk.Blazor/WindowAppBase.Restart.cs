using Kazo.Os.App.Abstractions;

namespace Kazo.Os.AppSdk.Blazor;

/// <summary>
/// Restarting to change place (ADR 0295 §6): an app that declares
/// <c>window.screenChange: "restart"</c> runs in an iframe, which the browser reloads in another
/// document. The OS then closes it and starts it again at its new place with its arguments, its last
/// file and the last state it deposited here.
/// </summary>
/// <remarks>
/// These calls reach this app instance's window only, so no capability guards them (ADR 0295 §6).
/// Without a window manager (tests, an older OS) the requests return <see langword="false"/> and
/// <see cref="RestartContext"/> is <see langword="null"/>.
/// </remarks>
public abstract partial class WindowAppBase
{
    private Func<WindowRestartReason, CancellationToken, ValueTask>? _restartHandler;

    /// <summary>
    /// Gets what the instance this window replaces left for it: <see langword="null"/> for an
    /// ordinary launch. After a restart, <see cref="WindowRestartContext.State"/> holds the last state
    /// the old instance deposited and <see cref="LaunchFile"/> the last file it had open.
    /// </summary>
    protected WindowRestartContext? RestartContext => WindowGateway?.RestartContext;

    /// <summary>
    /// Deposits or replaces the state the restarted instance receives, at any time (ADR 0295 §5-6):
    /// an app that restarts deposits its state whenever it changes, since a screen that closes
    /// restarts it without warning. Empty clears it; more than
    /// <see cref="WindowRestartContext.MaxStateBytes"/> is refused.
    /// </summary>
    /// <param name="state">Opaque bytes; empty clears the state.</param>
    /// <param name="cancellationToken">Cancels the request before it is applied.</param>
    /// <returns><see langword="true"/> when the state was kept.</returns>
    protected ValueTask<bool> SetRestartStateAsync(ReadOnlyMemory<byte> state, CancellationToken cancellationToken = default) =>
        WindowGateway?.SetRestartStateAsync(state, cancellationToken) ?? ValueTask.FromResult(false);

    /// <summary>
    /// Announces the file this window shows (ADR 0295 §4): a restarted instance is launched with it
    /// in place of the file it was first launched with. <see langword="null"/>: no file.
    /// </summary>
    /// <param name="path">The file, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the request before it is applied.</param>
    /// <returns><see langword="true"/> when the OS noted it.</returns>
    protected ValueTask<bool> SetCurrentDocumentAsync(VirtualPath? path, CancellationToken cancellationToken = default) =>
        WindowGateway?.SetCurrentDocumentAsync(path?.ToString(), cancellationToken) ?? ValueTask.FromResult(false);

    /// <summary>
    /// Runs before the OS restarts the app to change its place, once the user accepted (ADR 0295 §4):
    /// deposit the state here with <see cref="SetRestartStateAsync"/>. The OS waits up to 3 seconds.
    /// </summary>
    /// <param name="reason">Why the app restarts.</param>
    /// <param name="cancellationToken">Signalled when the OS stops waiting.</param>
    protected virtual Task OnRestartRequestedAsync(WindowRestartReason reason, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    private void AttachRestartHandler()
    {
        if (WindowGateway is not { } gateway || _restartHandler is not null)
        {
            return;
        }

        _restartHandler = (reason, cancellationToken) => new ValueTask(InvokeAsync(async () =>
        {
            using IDisposable? scope = AmbientComponentDispatch.Enter(AppContext);
            await OnRestartRequestedAsync(reason, cancellationToken);
        }));
        gateway.RestartRequested = _restartHandler;
    }
}
