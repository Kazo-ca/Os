namespace Kazo.Os.App.Abstractions;

/// <summary>
/// Where a launch or a delivered intent came from (ADR 0253 §1, adjusted by ADR 0291), like the
/// "who" of an audit record: always set by the OS from what it knows of the request, never supplied
/// by the caller, so an app cannot pass itself off as another.
/// </summary>
public enum KazoIntentSenderKind
{
    /// <summary>An app asked through the SDK (<c>Intents.LaunchAsync</c>, <c>OpenFileAsync</c>…).</summary>
    App,

    /// <summary>A shell started it: a command line typed in a terminal, or run by an app (ADR 0291, 344 A).</summary>
    Shell,

    /// <summary>
    /// The user, on a surface of the OS: a double-click in the file manager or on the desktop, a
    /// <c>.desktop</c> shortcut, the Start menu, the taskbar or the mobile home screen.
    /// </summary>
    Desktop,

    /// <summary>The action of a notification; the sender's app is the one that posted it.</summary>
    Notification,

    /// <summary>The OS itself: automatic start, a service, a web app woken by a request, a launch link.</summary>
    System,
}

/// <summary>
/// The sender the OS marks on a launch, a file opening or an intent (ADR 0253 §1). It is written to
/// the logs (<c>/var/log/syslog</c>, the user's event log) and never enters a permission decision
/// (ADR 0253 §2): an app that would use it to refuse something makes a rule of its own, outside the OS.
/// </summary>
/// <param name="AppId">
/// The app that asked: the caller of the SDK, the app hosting the shell, the surface app that held the
/// view, the app that posted the notification, or <see cref="ShellAppId"/> / <see cref="SystemAppId"/>
/// for the parts of the OS that are not apps.
/// </param>
/// <param name="UserId">The user the request ran for.</param>
/// <param name="Kind">How the request came.</param>
public sealed record KazoIntentSender(string AppId, string UserId, KazoIntentSenderKind Kind)
{
    /// <summary>
    /// The app id of the desktop shell's own surfaces, which are not apps: the Start menu, the taskbar,
    /// the mobile home screen and the start of the desktop (ADR 0291, 342 A).
    /// </summary>
    public const string ShellAppId = "org.kazoos.shell";

    /// <summary>The app id of the OS itself, for a <see cref="KazoIntentSenderKind.System"/> launch (ADR 0291, 342 A).</summary>
    public const string SystemAppId = "org.kazoos.system";

    /// <summary>Gets the kind as written in the logs: <c>app</c>, <c>shell</c>, <c>desktop</c>, <c>notification</c> or <c>system</c>.</summary>
    public string KindName => Kind switch
    {
        KazoIntentSenderKind.App => "app",
        KazoIntentSenderKind.Shell => "shell",
        KazoIntentSenderKind.Desktop => "desktop",
        KazoIntentSenderKind.Notification => "notification",
        _ => "system",
    };

    /// <summary>Gets <c>kind:appId</c>, as the OS writes it in <c>/var/log/syslog</c>.</summary>
    /// <returns>For example <c>shell:org.kazoos.terminal</c>.</returns>
    public override string ToString() => KindName + ":" + AppId;

    /// <summary>Reads a kind written by <see cref="KindName"/>.</summary>
    /// <param name="name">The name read back from a log.</param>
    /// <param name="kind">The kind, when the name is one.</param>
    /// <returns>Whether <paramref name="name"/> names a kind.</returns>
    public static bool TryParseKind(string? name, out KazoIntentSenderKind kind)
    {
        switch (name)
        {
            case "app": kind = KazoIntentSenderKind.App; return true;
            case "shell": kind = KazoIntentSenderKind.Shell; return true;
            case "desktop": kind = KazoIntentSenderKind.Desktop; return true;
            case "notification": kind = KazoIntentSenderKind.Notification; return true;
            case "system": kind = KazoIntentSenderKind.System; return true;
            default: kind = default; return false;
        }
    }
}
