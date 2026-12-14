using Kazo.Os.App.Abstractions;
using Kazo.Os.AppSdk;
using Kazo.Os.AppSdk.Blazor.Files;
using Kazo.Os.AppSdk.Programs;
using Kazo.Os.Platform.Core.Programs;

namespace Kazo.Os.Platform.Blazor.Dialogs;

/// <summary>
/// Shows the OS's "Open with" window when several apps can run a program typed in a shell (ADR 0251
/// §2, ADR 0289 §3), modal to the window of the app that started the shell.
/// </summary>
/// <param name="dialogs">The windows of the session.</param>
public sealed class OpenWithProgramChooser(DialogCoordinator dialogs) : IProgramChooser
{
    private readonly DialogCoordinator _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));

    /// <inheritdoc />
    public async ValueTask<ProgramChoice> ChooseAsync(
        IAppExecutionContext app, ProgramLaunch program, IReadOnlyList<string> appIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(appIds);
        if (app.Manifest.Kind != AppKind.Window)
        {
            // Nothing to be modal to: the shell lists the apps instead.
            return new ProgramChoice(ProgramChoiceStatus.Unavailable);
        }

        OpenWithDialogResult result = await _dialogs
            .OpenWithAsync(
                app,
                new OpenWithDialogRequest(program.Path)
                {
                    CandidateAppIds = appIds,
                    Action = FileHandlerActions.Execute,
                    MediaType = program.MediaType,
                },
                cancellationToken)
            .ConfigureAwait(false);
        return result.Status switch
        {
            OpenWithDialogStatus.Selected => new ProgramChoice(ProgramChoiceStatus.Selected, result.AppId, result.AlwaysUse),
            OpenWithDialogStatus.Cancelled => new ProgramChoice(ProgramChoiceStatus.Cancelled),
            _ => new ProgramChoice(ProgramChoiceStatus.Unavailable)
        };
    }
}
