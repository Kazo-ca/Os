namespace Kazo.Os.AppSdk.Blazor;

/// <summary>
/// Why the OS restarts an app's window (ADR 0295 §6). An app that declares
/// <c>window.screenChange: "restart"</c> runs in an iframe, which the browser reloads in another
/// document: to change place, the OS closes it and starts it again.
/// </summary>
public enum WindowRestartReason
{
    /// <summary>The user sent the window to another screen (« Autre écran », a screen shortcut).</summary>
    ScreenChange,

    /// <summary>The user sent the window to the computer's desktop (ADR 0294).</summary>
    HostDesktop,

    /// <summary>The user brought the window back from the computer's desktop into Kazo OS (ADR 0294).</summary>
    ReturnToDesktop,

    /// <summary>
    /// The window's screen or browser window went away without going through the OS (screen closed,
    /// monitor unplugged): the OS restarted the app on screen 1 with the last state it deposited,
    /// without warning.
    /// </summary>
    ScreenClosed,
}

/// <summary>
/// What a restarted window receives from the instance it replaces (ADR 0295 §4, §6): read it through
/// <see cref="IAppWindowGateway.RestartContext"/> or <c>WindowAppBase.RestartContext</c>. It is
/// handed to the restarted instance of the same app only, and to no other.
/// </summary>
/// <param name="Reason">Why the OS restarted the app.</param>
/// <param name="Arguments">
/// The launch arguments of the new instance, without <c>argv[0]</c>: the old ones, with the last
/// opened file in place of the file they named, as an « Ouvrir avec ».
/// </param>
/// <param name="LastOpenedFile">
/// The file the app announced (<see cref="IAppWindowGateway.SetCurrentDocumentAsync"/>), otherwise the
/// last file the OS gave it (launch, Open or Save dialog), or <see langword="null"/>.
/// </param>
/// <param name="State">The last state the old instance deposited; empty when it deposited none.</param>
public sealed record WindowRestartContext(
    WindowRestartReason Reason,
    IReadOnlyList<string> Arguments,
    string? LastOpenedFile,
    ReadOnlyMemory<byte> State)
{
    /// <summary>
    /// Largest state an app may deposit (ADR 0295 §6), 16 MiB: the state lives in memory only, a
    /// bigger one is refused and the previous one stays.
    /// </summary>
    public const int MaxStateBytes = 16 * 1024 * 1024;

    /// <summary>Gets whether the old instance deposited a state.</summary>
    public bool HasState => !State.IsEmpty;
}
