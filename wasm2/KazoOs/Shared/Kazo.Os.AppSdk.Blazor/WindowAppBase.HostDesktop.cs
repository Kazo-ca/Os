namespace Kazo.Os.AppSdk.Blazor;

/// <summary>
/// The app's window on the computer's desktop (ADR 0294 §7): the window leaves Kazo OS for a window
/// of the browser, keeps its state, and comes back. These calls reach this app's own window only, so
/// no capability guards them (Q9). Without a window manager (tests, an older OS) the support is
/// <see cref="HostDesktopSupport.None"/>, the placement <see cref="HostDesktopPlacement.Desktop"/> and
/// a request answers <see cref="HostDesktopShowResult.Unavailable"/>.
/// </summary>
public abstract partial class WindowAppBase
{
    private Action<HostDesktopPlacement>? _placementHandler;

    /// <summary>
    /// Gets what the host lets this window do on the computer's desktop: show a « Window on the
    /// computer's desktop » button only when it holds <see cref="HostDesktopSupport.Window"/>.
    /// </summary>
    protected HostDesktopSupport HostDesktopSupport => WindowGateway?.HostDesktopSupport ?? HostDesktopSupport.None;

    /// <summary>Gets where this window is: in Kazo OS or on the computer's desktop.</summary>
    protected HostDesktopPlacement HostDesktopPlacement => WindowGateway?.HostDesktopPlacement ?? HostDesktopPlacement.Desktop;

    /// <summary>
    /// Shows this window on the computer's desktop. Call it from a click or a key press: the browser
    /// opens a window only during a user gesture, otherwise the answer is
    /// <see cref="HostDesktopShowResult.Blocked"/>. The app keeps running: nothing is recreated, except
    /// for an app that restarts to change place (ADR 0295), which the OS restarts there after the
    /// user accepted its warning.
    /// </summary>
    /// <param name="mode">The kind of browser window; <see cref="HostDesktopMode.Window"/> by default.</param>
    /// <param name="cancellationToken">Cancels the request before the browser window opens.</param>
    /// <returns>How the request ended.</returns>
    protected ValueTask<HostDesktopShowResult> ShowOnHostDesktopAsync(
        HostDesktopMode mode = HostDesktopMode.Window,
        CancellationToken cancellationToken = default) =>
        WindowGateway?.ShowOnHostDesktopAsync(mode, cancellationToken) ?? ValueTask.FromResult(HostDesktopShowResult.Unavailable);

    /// <summary>Brings this window back into Kazo OS, on the screen it left; its browser window closes.</summary>
    /// <param name="cancellationToken">Cancels the request before it is applied.</param>
    /// <returns><see langword="true"/> when the window is in Kazo OS afterwards.</returns>
    protected ValueTask<bool> ReturnToDesktopAsync(CancellationToken cancellationToken = default) =>
        WindowGateway?.ReturnToDesktopAsync(cancellationToken) ?? ValueTask.FromResult(false);

    /// <summary>
    /// Runs after the window went to the computer's desktop or came back, including when the user
    /// closed the browser window (ADR 0294 §8). The app is rendered again afterwards.
    /// </summary>
    /// <param name="placement">Where the window is now, also in <see cref="HostDesktopPlacement"/>.</param>
    protected virtual void OnHostDesktopPlacementChanged(HostDesktopPlacement placement)
    {
    }

    /// <summary>Asynchronous variant of <see cref="OnHostDesktopPlacementChanged"/>, called right after it.</summary>
    /// <param name="placement">Where the window is now.</param>
    protected virtual Task OnHostDesktopPlacementChangedAsync(HostDesktopPlacement placement) => Task.CompletedTask;

    private void AttachHostDesktopHandler()
    {
        if (WindowGateway is not { } gateway || _placementHandler is not null)
        {
            return;
        }

        // The gateway lives as long as the window, like this component: no detach needed.
        _placementHandler = placement => _ = RunWindowHookAsync(nameof(OnHostDesktopPlacementChanged), async () =>
        {
            OnHostDesktopPlacementChanged(placement);
            await OnHostDesktopPlacementChangedAsync(placement);
            StateHasChanged();
        });
        gateway.HostDesktopPlacementChanged += _placementHandler;
    }
}
