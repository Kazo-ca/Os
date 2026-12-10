using Kazo.Os.AppSdk.Blazor.ContextMenus;
using Kazo.Os.AppSdk.Icons;
using Kazo.Os.Platform.Core.Shell;
using Kazo.Os.Windowing.Abstractions;
using Kazo.Os.Windowing.Blazor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;

namespace Kazo.Os.Platform.Blazor.Windows;

/// <summary>
/// Builds the entries of a window menu (ADR 0179 §3-5): its commands, then « Autre écran ▸ ». The
/// title bar's menu and the taskbar button's menu (ADR 0194 §3) share them.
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

        KazoMenuItemDefinition otherScreen = definition.AddGroup().Add(WindowManagerOverlays.OtherScreenItemId, text["WindowMenu.OtherScreen"]);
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
}
