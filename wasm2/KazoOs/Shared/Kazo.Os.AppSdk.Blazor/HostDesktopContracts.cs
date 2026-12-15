namespace Kazo.Os.AppSdk.Blazor;

/// <summary>
/// What the host lets an app window do on the computer's desktop (ADR 0294 §7): the browser that
/// runs Kazo OS, the shell (the phone shell has no windows of its own) and the window itself
/// (a window that declares <c>canChangeScreen: false</c> stays in Kazo OS).
/// </summary>
[Flags]
public enum HostDesktopSupport
{
    /// <summary>The window cannot leave Kazo OS here.</summary>
    None = 0,

    /// <summary>The window can go into its own window of the browser (<see cref="HostDesktopMode.Window"/>).</summary>
    Window = 1,

    /// <summary>
    /// The window can go into an « always on top » window of the browser
    /// (<see cref="HostDesktopMode.AlwaysOnTop"/>, Document Picture-in-Picture).
    /// </summary>
    AlwaysOnTop = 2,
}

/// <summary>Which kind of window of the browser an app window goes into (ADR 0294 §1).</summary>
public enum HostDesktopMode
{
    /// <summary>A window of its own on the computer's desktop, which the user moves and resizes.</summary>
    Window,

    /// <summary>A small window that stays above the other windows of the computer (Document Picture-in-Picture).</summary>
    AlwaysOnTop,
}

/// <summary>Where an app window is (ADR 0294 §7).</summary>
public enum HostDesktopPlacement
{
    /// <summary>In Kazo OS, on one of the user's screens.</summary>
    Desktop,

    /// <summary>In its own window of the browser, on the computer's desktop.</summary>
    HostWindow,

    /// <summary>In the « always on top » window of the browser.</summary>
    AlwaysOnTop,
}

/// <summary>How a request to show a window on the computer's desktop ended (ADR 0294 §7).</summary>
public enum HostDesktopShowResult
{
    /// <summary>The window is on the computer's desktop (also when it already was, in that mode).</summary>
    Opened,

    /// <summary>
    /// The browser refused its window: no user gesture (call it from a click or a key press) or a
    /// pop-up blocker. The window stays where it was.
    /// </summary>
    Blocked,

    /// <summary>
    /// This host, this browser or this window cannot do it: see <see cref="HostDesktopSupport"/>.
    /// Nothing changed.
    /// </summary>
    Unavailable,

    /// <summary>
    /// The app restarts to change place (ADR 0295) and the user declined the warning that what is not
    /// saved will be lost. The window stays where it was.
    /// </summary>
    Cancelled,
}
