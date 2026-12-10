using Kazo.Os.App.Abstractions;
using Kazo.Os.AppSdk;
using Kazo.Os.AppSdk.Blazor;
using Kazo.Os.Platform.Core.Lifecycle;
using Kazo.Os.Simulation.Abstractions.Processes;
using Kazo.Os.Windowing.Abstractions;
using Kazo.Os.Windowing.Core;
using Microsoft.Extensions.Localization;

namespace Kazo.Os.Platform.Blazor.Windows;

/// <summary>
/// The desktop shell's side of a restart (ADR 0295 §3-4): the warning is the OS message box of the
/// app's window, the arguments come from the running instance, the close skips the app's own
/// question (the user already accepted), and the launch goes through the shell's usual launch.
/// </summary>
internal sealed class DesktopWindowRestartHost : IWindowRestartHost
{
    private readonly WindowRuntime _runtime;
    private readonly AppLifecycleOrchestrator _orchestrator;
    private readonly WindowCloseCoordinator _close;
    private readonly IDialogService _dialogs;
    private readonly Func<WindowId, string?> _appName;
    private readonly IStringLocalizer _text;
    private readonly Func<WindowRelaunchRequest, Task<bool>> _launch;

    /// <summary>Creates the shell's side of a restart.</summary>
    /// <param name="runtime">The desktop window runtime.</param>
    /// <param name="orchestrator">Gives the running instance of a window.</param>
    /// <param name="close">Stops the instance and closes its window.</param>
    /// <param name="dialogs">Shows the OS message box.</param>
    /// <param name="appName">The localized name of a window's app.</param>
    /// <param name="text">The platform's texts.</param>
    /// <param name="launch">The shell's launch on a given screen.</param>
    public DesktopWindowRestartHost(
        WindowRuntime runtime,
        AppLifecycleOrchestrator orchestrator,
        WindowCloseCoordinator close,
        IDialogService dialogs,
        Func<WindowId, string?> appName,
        IStringLocalizer text,
        Func<WindowRelaunchRequest, Task<bool>> launch)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _orchestrator = orchestrator ?? throw new ArgumentNullException(nameof(orchestrator));
        _close = close ?? throw new ArgumentNullException(nameof(close));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _appName = appName ?? throw new ArgumentNullException(nameof(appName));
        _text = text ?? throw new ArgumentNullException(nameof(text));
        _launch = launch ?? throw new ArgumentNullException(nameof(launch));
    }

    /// <inheritdoc />
    public async ValueTask<bool> ConfirmAsync(WindowId windowId, CancellationToken cancellationToken)
    {
        if (ContextOf(windowId) is not { } context)
        {
            return false;
        }

        string name = _appName(windowId) ?? context.Manifest.Name;
        MessageBoxDialogResult answer = await _dialogs.MessageBoxAsync(
            context,
            new MessageBoxDialogRequest
            {
                Title = name,
                Content = _text["WindowRestart.Confirm", name],
                DialogType = MessageBoxType.OkCancel,
                Icon = MessageBoxIcon.Warning,
            },
            cancellationToken).ConfigureAwait(true);
        return answer.Result == MessageBoxResult.Ok;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> ArgumentsOf(Guid instanceId)
    {
        if (!_orchestrator.TryGetRunningInstance(AppInstanceId.FromGuid(instanceId), out _, out IAppExecutionContext? context))
        {
            return [];
        }

        // argv[0] is the app id (WindowAppBase.LaunchArguments).
        IReadOnlyList<string> argv = context.Environment.GetCommandLineArgs();
        return argv.Count > 1 ? [.. argv.Skip(1)] : [];
    }

    /// <inheritdoc />
    public async Task CloseAsync(WindowId windowId) =>
        // No confirmation: the user accepted to lose what is not saved.
        await _close.CloseAsync(windowId).ConfigureAwait(true);

    /// <inheritdoc />
    public Task<bool> RelaunchAsync(WindowRelaunchRequest request) => _launch(request);

    private IAppExecutionContext? ContextOf(WindowId windowId)
    {
        WindowRuntimeState? window = _runtime.Windows.FirstOrDefault(candidate => candidate.Id == windowId);
        return window is not null
            && _orchestrator.TryGetRunningInstance(AppInstanceId.FromGuid(window.OwnerInstanceId.Value), out _, out IAppExecutionContext? context)
                ? context
                : null;
    }
}
