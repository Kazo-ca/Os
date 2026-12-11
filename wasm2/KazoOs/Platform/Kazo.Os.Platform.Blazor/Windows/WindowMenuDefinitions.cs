using Kazo.Os.AppSdk.Blazor.ContextMenus;
using Kazo.Os.AppSdk.Icons;
using Kazo.Os.Platform.Core.Shell;
using Kazo.Os.Windowing.Abstractions;
using Kazo.Os.Windowing.Blazor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;

namespace Kazo.Os.Platform.Blazor.Windows;

/// <summary>
/// Builds the entries of a window menu (ADR 0179 §3-5): its commands, then « Afficher sur le bureau
/// de l'ordinateur » or « Ramener dans Kazo OS » (ADR 0294 §6) and « Autre écran ▸ ». The title
/// bar's two menus and the taskbar button's menu (ADR 0194 §3) share them.
/// </summary>
internal static class WindowMenuDefinitions
{
    /// <summary>The icon of an entry that restarts the window's app (ADR 0295 §3).</summary>
    public static KazoSurfaceIcon RestartWarningIcon { get; } = KazoIcons.Vector(IconLibrary.Lucide, "triangle-alert");

    /// <summary>Adds the window's commands and the « Autre écran » submenu to <paramref name="definition"/>.</summary>
    /// <param name="definition">The menu to fill.</param>
    /// <param name="commands">The window manager's commands, which run the entries.</param>
    /// <param name="text">The platform's texts.</param>
    /// <param name="windowId">The window the menu acts on.</param>
    /// <param name="kind">The window menu, or the Maximize button's.</param>
    /// <param name="receiver">The object the entries' callbacks are created on.</param>
    public static void AddWindowEntries(
        KazoMenuDefinition definition,
        WindowKeyboardCommands commands,
        IStringLocalizer text,
        WindowId windowId,
        WindowMenuKind kind,
        object receiver)
    {
        KazoMenuGroupDefinition group = definition.AddGroup();
        foreach (WindowMenuItem item in commands.GetMenuItems(windowId, kind))
        {
            WindowKeyboardAction action = item.Action;
            KazoMenuItemDefinition entry = group.Add("window." + WindowKeyBindingsSettingsDocuments.KeyOf(action), item.Label);
            entry.Shortcut = item.Shortcut;
            entry.IsDisabled = !item.IsEnabled;
            entry.OnClick = EventCallback.Factory.Create<object?>(receiver, () => commands.ExecuteForWindowAsync(action, windowId));
        }

        KazoMenuGroupDefinition places = definition.AddGroup();
        AddHostDesktopEntry(places, commands, text, windowId, receiver);
        AddAlwaysOnTopEntry(places, commands, windowId, receiver);
        KazoMenuItemDefinition otherScreen = places.Add(WindowManagerOverlays.OtherScreenItemId, text["WindowMenu.OtherScreen"]);
        if (!commands.CanChangeScreen(windowId))
        {
            // ADR 0263: the window must stay on its screen; the submenu says why instead of listing screens.
            KazoMenuGroupDefinition unavailable = new();
            KazoMenuItemDefinition reason = unavailable.Add(WindowManagerOverlays.ScreenChangeUnavailableItemId, text["WindowMenu.ScreenChangeUnavailable"]);
            reason.IsDisabled = true;
            otherScreen.Children.Add(unavailable);
            return;
        }

        // ADR 0295 §3: an app that must restart to change screen may go, but every entry that
        // restarts it carries a warning icon, and choosing it asks first.
        KazoSurfaceIcon? warning = commands.RestartsToChangeScreen(windowId) ? RestartWarningIcon : null;
        KazoMenuGroupDefinition screens = new();
        foreach (WindowScreenMenuItem screen in commands.GetScreenMenuItems(windowId))
        {
            DisplayId display = screen.Display;
            KazoMenuItemDefinition entry = screens.Add(
                WindowManagerOverlays.ScreenItemIdPrefix + display.Number.ToString(System.Globalization.CultureInfo.InvariantCulture),
                screen.Label);
            entry.IsDisabled = !screen.IsEnabled;
            entry.Icon = screen.IsEnabled ? warning : null;
            entry.OnClick = EventCallback.Factory.Create<object?>(receiver, () => commands.MoveToScreenAsync(windowId, display));
        }

        otherScreen.Children.Add(screens);
        KazoMenuGroupDefinition create = new();
        KazoMenuItemDefinition newScreen = create.Add(WindowManagerOverlays.NewScreenItemId, text["WindowMenu.NewScreen"]);
        newScreen.IsDisabled = !commands.CanOpenScreen;
        newScreen.Icon = warning;
        newScreen.OnClick = EventCallback.Factory.Create<object?>(receiver, () => commands.MoveToNewScreenAsync(windowId));
        otherScreen.Children.Add(create);
    }

    /// <summary>
    /// Adds « Afficher sur le bureau de l'ordinateur » or « Ramener dans Kazo OS » (ADR 0294 §6)
    /// when the window has the entry: with the warning icon when it restarts the app (ADR 0295),
    /// greyed out with the text of ADR 0263 below it when the window must stay on its screen.
    /// </summary>
    private static void AddHostDesktopEntry(
        KazoMenuGroupDefinition group,
        WindowKeyboardCommands commands,
        IStringLocalizer text,
        WindowId windowId,
        object receiver)
    {
        if (commands.GetHostDesktopMenuItem(windowId) is not { } item)
        {
            return;
        }

        KazoMenuItemDefinition entry = group.Add(
            item.BringsBack ? WindowManagerOverlays.ReturnToDesktopItemId : WindowManagerOverlays.ShowOnHostDesktopItemId,
            item.Label);
        entry.Shortcut = item.Shortcut;
        entry.IsDisabled = !item.IsEnabled;
        entry.Icon = item.RestartsApp && item.IsEnabled ? RestartWarningIcon : null;
        entry.OnClick = EventCallback.Factory.Create<object?>(receiver, () => commands.ToggleHostDesktopAsync(windowId));
        if (item.MustStayOnScreen)
        {
            // A disabled entry opens no submenu: the reason of ADR 0263 goes on its own greyed line.
            KazoMenuItemDefinition reason = group.Add(WindowManagerOverlays.HostDesktopUnavailableItemId, text["WindowMenu.ScreenChangeUnavailable"]);
            reason.IsDisabled = true;
        }
    }

    /// <summary>
    /// Adds « Toujours au-dessus » (ADR 0294 §6) when the browser has Document Picture-in-Picture,
    /// or « Afficher sur le bureau de l'ordinateur » for a window that is already always on top.
    /// Same rules as <see cref="AddHostDesktopEntry"/>: warning icon when it restarts the app,
    /// greyed out when the window must stay on its screen (the line under the entry above already
    /// gives the reason).
    /// </summary>
    private static void AddAlwaysOnTopEntry(
        KazoMenuGroupDefinition group,
        WindowKeyboardCommands commands,
        WindowId windowId,
        object receiver)
    {
        if (commands.GetAlwaysOnTopMenuItem(windowId) is not { } item)
        {
            return;
        }

        KazoMenuItemDefinition entry = group.Add(
            item.LeavesAlwaysOnTop ? WindowManagerOverlays.LeaveAlwaysOnTopItemId : WindowManagerOverlays.AlwaysOnTopItemId,
            item.Label);
        entry.Shortcut = item.Shortcut;
        entry.IsDisabled = !item.IsEnabled;
        entry.Icon = item.RestartsApp && item.IsEnabled ? RestartWarningIcon : null;
        entry.OnClick = EventCallback.Factory.Create<object?>(receiver, () => commands.SwitchAlwaysOnTopAsync(windowId));
    }
}
