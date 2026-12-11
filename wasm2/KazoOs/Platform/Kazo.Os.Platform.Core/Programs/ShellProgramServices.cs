using Kazo.Os.AppSdk;
using Kazo.Os.AppSdk.Programs;
using Kazo.Os.Platform.Core.Intents;
using Microsoft.Extensions.Logging;

namespace Kazo.Os.Platform.Core.Programs;

/// <summary>Whether the user picked an app in the window an <see cref="IProgramChooser"/> shows.</summary>
public enum ProgramChoiceStatus
{
    /// <summary>The user picked an app.</summary>
    Selected,

    /// <summary>The user closed the window.</summary>
    Cancelled,

    /// <summary>The window cannot be shown for this shell.</summary>
    Unavailable
}

/// <summary>The app picked to run a program (ADR 0289 §3).</summary>
/// <param name="Status">The outcome.</param>
/// <param name="AppId">The app, when <see cref="ProgramChoiceStatus.Selected"/>.</param>
/// <param name="AlwaysUse">Whether it becomes the user's default for the <c>execute</c> action.</param>
public sealed record ProgramChoice(ProgramChoiceStatus Status, string? AppId = null, bool AlwaysUse = false);

/// <summary>Shows "Open with" when several apps can run a program (ADR 0251 §2, step 5).</summary>
public interface IProgramChooser
{
    /// <summary>Asks the user which app runs the program. Never asks in the terminal.</summary>
    /// <param name="app">The app that started the shell: the window is modal to its own.</param>
    /// <param name="program">The program; « Always use this app » is saved for its type when it is known.</param>
    /// <param name="appIds">The apps to choose from, commands included.</param>
    /// <param name="cancellationToken">Closes the window: Ctrl+C.</param>
    ValueTask<ProgramChoice> ChooseAsync(
        IAppExecutionContext app, ProgramLaunch program, IReadOnlyList<string> appIds, CancellationToken cancellationToken);
}

/// <summary>What the shell needs to run a program by its path (ADR 0251 §2).</summary>
/// <param name="Formats">Finds the format of the file.</param>
/// <param name="Associations">Finds the apps that run it, and the user's default.</param>
/// <param name="Chooser">Shows "Open with"; <see langword="null"/> in a host without windows.</param>
/// <param name="Logger">The system log, source <c>shell</c>.</param>
public sealed record ShellProgramServices(
    ProgramFormatService Formats,
    FileAssociationResolver Associations,
    IProgramChooser? Chooser,
    ILogger Logger);
