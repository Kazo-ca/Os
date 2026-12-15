namespace Kazo.Os.Windowing.Abstractions;

/// <summary>
/// What a screen of <c>WindowRuntime</c> is (ADR 0294 §2): a screen of the user's extended desktop,
/// or a host screen that shows one app window outside Kazo OS, on the computer's desktop.
/// </summary>
public enum DisplayKind
{
    /// <summary>
    /// A screen of the user: screen 1 (the main tab) or a display surface numbered 2 to 9 (ADR 0178),
    /// with its desktop, taskbar and Start menu.
    /// </summary>
    Screen,

    /// <summary>
    /// A browser window of its own on the computer's desktop (<c>window.open</c>, ADR 0294 §1) that
    /// shows one main window and its modal family.
    /// </summary>
    HostWindow,

    /// <summary>
    /// A Document Picture-in-Picture window that stays above the computer's other windows
    /// (ADR 0294 §1) and shows one main window and its modal family.
    /// </summary>
    PictureInPicture,
}
