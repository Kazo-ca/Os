using Kazo.Os.Platform.Blazor.Display;
using Kazo.Os.Platform.Core.Shell;
using Kazo.Os.Windowing.Abstractions;
using Kazo.Os.Windowing.Core;

namespace Kazo.Os.Platform.Blazor.Windows;

/// <summary>
/// The entry of a window menu that shows the window on the computer's desktop, or brings it back
/// into Kazo OS (ADR 0294 §6).
/// </summary>
/// <param name="BringsBack">
/// <see langword="true"/> for « Ramener dans Kazo OS » (the window is on the computer's desktop),
/// <see langword="false"/> for « Afficher sur le bureau de l'ordinateur ».
/// </param>
/// <param name="Label">Text of the entry.</param>
/// <param name="Shortcut">Shortcut shown next to it, or <see langword="null"/>.</param>
/// <param name="IsEnabled">Whether the entry can run now.</param>
/// <param name="RestartsApp">
/// Whether running it restarts the window's app (ADR 0295): the entry then carries a warning icon,
/// and the user is asked first.
/// </param>
/// <param name="MustStayOnScreen">
/// Whether the window declares <c>canChangeScreen: false</c> (ADR 0263): the entry is greyed out
/// and the menu says why with the text of ADR 0263.
/// </param>
public sealed record WindowHostDesktopMenuItem(
    bool BringsBack,
    string Label,
    string? Shortcut,
    bool IsEnabled,
    bool RestartsApp,
    bool MustStayOnScreen);

/// <summary>
/// « Afficher sur le bureau de l'ordinateur » and « Ramener dans Kazo OS » (ADR 0294 §6): the
/// entries of the three window menus and the <see cref="WindowKeyboardAction.ToggleHostDesktop"/>
/// shortcut, over <see cref="HostDesktopWindowService"/>.
/// </summary>
public sealed partial class WindowKeyboardCommands
{
    /// <summary>
    /// Gets or sets the windows of the computer's desktop. The desktop shell sets it; without it (or
    /// before the shell starts the service, and on the phone) the menus have no such entry and the
    /// shortcut does nothing.
    /// </summary>
    public HostDesktopWindowService? HostDesktop { get; set; }

    /// <summary>
    /// Gets the entry « Afficher sur le bureau de l'ordinateur » or « Ramener dans Kazo OS » of a
    /// window's menus, or <see langword="null"/> when the window has none: a modal window, a
    /// dialog, a window without a taskbar button (ADR 0294 §6), or a host without the service.
    /// </summary>
    /// <param name="windowId">Window.</param>
    public WindowHostDesktopMenuItem? GetHostDesktopMenuItem(WindowId windowId)
    {
        if (HostDesktop is not { IsStarted: true } hosts || Find(windowId) is not { } window || !IsMainWindow(window))
        {
            return null;
        }

        string? shortcut = ShortcutOf(WindowKeyboardAction.ToggleHostDesktop);
        bool restarts = _runtime.RestartsToChangeScreen(windowId);
        if (hosts.Find(windowId) is not null)
        {
            return new WindowHostDesktopMenuItem(true, _text["WindowMenu.ReturnToDesktop"], shortcut, true, restarts, false);
        }

        bool mustStay = !_runtime.CanChangeScreen(windowId);
        bool enabled = !mustStay && hosts.CanShow(windowId) && !_runtime.IsInteractionBlocked(windowId);
        return new WindowHostDesktopMenuItem(false, _text["WindowMenu.ShowOnHostDesktop"], shortcut, enabled, restarts && !mustStay, mustStay);
    }

    /// <summary>
    /// Shows a window on the computer's desktop, or brings it back into Kazo OS when it is already
    /// there (ADR 0294 §6). Call it from a click or a key press: the browser opens a window only
    /// during a gesture. A refused browser window leaves the app where it is (the surfaces post
    /// the « fenêtre bloquée » notification); a window that must stay on its screen (ADR 0263) is
    /// refused with <see cref="ScreenChangeRefused"/>.
    /// </summary>
    /// <param name="windowId">Window.</param>
    /// <returns><see langword="true"/> when the window went out or came back.</returns>
    public async Task<bool> ToggleHostDesktopAsync(WindowId windowId)
    {
        CloseMenu();
        if (HostDesktop is not { IsStarted: true } hosts || Find(windowId) is not { } window || !IsMainWindow(window))
        {
            return false;
        }

        if (hosts.Find(windowId) is not null)
        {
            await hosts.ReturnAsync(windowId).ConfigureAwait(true);
            return hosts.Find(windowId) is null;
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

        HostDesktopOpenResult result = await hosts.ShowAsync(windowId).ConfigureAwait(true);
        return result.Status == HostDesktopOpenStatus.Opened;
    }

    /// <summary>Only a main window with a taskbar button leaves Kazo OS (ADR 0294 §6).</summary>
    private static bool IsMainWindow(WindowRuntimeState window) =>
        window.OwnerId is null
        && window.Modality != WindowModality.OwnerModal
        && window.Frame.ShowInTaskbar;
}
