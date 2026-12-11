using Kazo.Os.AppSdk.Blazor;
using Kazo.Os.Platform.Blazor.Display;
using Kazo.Os.Platform.Core.Shell;
using Kazo.Os.Windowing.Abstractions;
using Kazo.Os.Windowing.Core;

namespace Kazo.Os.Platform.Blazor.Windows;

/// <summary>
/// The entry of a window menu that keeps the window always on top (ADR 0294 §6), or, for a window
/// that is already always on top, shows it in a window of its own on the computer's desktop.
/// </summary>
/// <param name="LeavesAlwaysOnTop">
/// <see langword="true"/> for « Afficher sur le bureau de l'ordinateur » (the window is always on
/// top and goes to a window of its own), <see langword="false"/> for « Toujours au-dessus ».
/// </param>
/// <param name="Label">Text of the entry.</param>
/// <param name="Shortcut">Shortcut shown next to it, or <see langword="null"/>.</param>
/// <param name="IsEnabled">Whether the entry can run now.</param>
/// <param name="RestartsApp">
/// Whether running it restarts the window's app (ADR 0295): the entry then carries a warning icon,
/// and the user is asked first.
/// </param>
/// <param name="MustStayOnScreen">
/// Whether the window declares <c>canChangeScreen: false</c> (ADR 0263): the entry is greyed out.
/// </param>
public sealed record WindowAlwaysOnTopMenuItem(
    bool LeavesAlwaysOnTop,
    string Label,
    string? Shortcut,
    bool IsEnabled,
    bool RestartsApp,
    bool MustStayOnScreen);

/// <summary>
/// « Toujours au-dessus » (ADR 0294 §1 and §6): the entry of the three window menus and the
/// <see cref="WindowKeyboardAction.ToggleAlwaysOnTop"/> shortcut, over
/// <see cref="HostDesktopWindowService"/> and the browser's Document Picture-in-Picture.
/// </summary>
public sealed partial class WindowKeyboardCommands
{
    /// <summary>
    /// Gets the entry « Toujours au-dessus » of a window's menus, « Afficher sur le bureau de
    /// l'ordinateur » when the window is already always on top, or <see langword="null"/> when the
    /// window has none: a window that is not a main window, a host without the service, or a
    /// browser without Document Picture-in-Picture (ADR 0294 §6).
    /// </summary>
    /// <param name="windowId">Window.</param>
    public WindowAlwaysOnTopMenuItem? GetAlwaysOnTopMenuItem(WindowId windowId)
    {
        if (HostDesktop is not { IsStarted: true } hosts || Find(windowId) is not { } window || !IsMainWindow(window))
        {
            return null;
        }

        bool restarts = _runtime.RestartsToChangeScreen(windowId);
        if (hosts.Find(windowId) is { Mode: HostDesktopMode.AlwaysOnTop })
        {
            bool canLeave = hosts.CanShow(windowId, HostDesktopMode.Window);
            return new WindowAlwaysOnTopMenuItem(true, _text["WindowMenu.ShowOnHostDesktop"], null, canLeave, restarts, false);
        }

        if (!hosts.IsAlwaysOnTopSupported)
        {
            return null;
        }

        string? shortcut = ShortcutOf(WindowKeyboardAction.ToggleAlwaysOnTop);
        bool mustStay = !_runtime.CanChangeScreen(windowId);
        bool enabled = !mustStay
            && hosts.CanShow(windowId, HostDesktopMode.AlwaysOnTop)
            && !_runtime.IsInteractionBlocked(windowId);
        return new WindowAlwaysOnTopMenuItem(false, _text["WindowMenu.AlwaysOnTop"], shortcut, enabled, restarts && !mustStay, mustStay);
    }

    /// <summary>
    /// Runs the entry of <see cref="GetAlwaysOnTopMenuItem"/>: keeps the window always on top, or,
    /// when it already is, shows it in a window of its own on the computer's desktop. Call it from
    /// a click: the browser opens a window only during a gesture.
    /// </summary>
    /// <param name="windowId">Window.</param>
    /// <returns><see langword="true"/> when the window changed place.</returns>
    public Task<bool> SwitchAlwaysOnTopAsync(WindowId windowId) =>
        HostDesktop?.Find(windowId) is { Mode: HostDesktopMode.AlwaysOnTop }
            ? ShowOnHostDesktopInAsync(windowId, HostDesktopMode.Window)
            : ShowOnHostDesktopInAsync(windowId, HostDesktopMode.AlwaysOnTop);

    /// <summary>
    /// Keeps a window always on top, or brings it back into Kazo OS when it already is (ADR 0294
    /// §6, the <see cref="WindowKeyboardAction.ToggleAlwaysOnTop"/> shortcut). A window on the
    /// computer's desktop in a window of its own goes always on top. A browser without Document
    /// Picture-in-Picture does nothing; a window that must stay on its screen (ADR 0263) is refused
    /// with <see cref="ScreenChangeRefused"/>.
    /// </summary>
    /// <param name="windowId">Window.</param>
    /// <returns><see langword="true"/> when the window went always on top or came back.</returns>
    public async Task<bool> ToggleAlwaysOnTopAsync(WindowId windowId)
    {
        if (HostDesktop?.Find(windowId) is { Mode: HostDesktopMode.AlwaysOnTop } && Find(windowId) is { } window && IsMainWindow(window))
        {
            CloseMenu();
            await HostDesktop.ReturnAsync(windowId).ConfigureAwait(true);
            return HostDesktop.Find(windowId) is null;
        }

        return await ShowOnHostDesktopInAsync(windowId, HostDesktopMode.AlwaysOnTop).ConfigureAwait(true);
    }

    /// <summary>Sends a main window to the computer's desktop in the given mode, after the checks of the menus.</summary>
    private async Task<bool> ShowOnHostDesktopInAsync(WindowId windowId, HostDesktopMode mode)
    {
        CloseMenu();
        if (HostDesktop is not { IsStarted: true } hosts || Find(windowId) is not { } window || !IsMainWindow(window))
        {
            return false;
        }

        if (hosts.Find(windowId) is { } current && current.Mode == mode)
        {
            return false;
        }

        if (_runtime.IsInteractionBlocked(windowId))
        {
            return false;
        }

        if (!_runtime.CanChangeScreen(windowId))
        {
            ReportScreenChangeRefused(windowId);
            return false;
        }

        HostDesktopOpenResult result = await hosts.ShowAsync(windowId, mode).ConfigureAwait(true);
        return result.Status == HostDesktopOpenStatus.Opened;
    }
}
