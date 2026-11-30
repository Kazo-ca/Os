using Kazo.Os.App.Abstractions;
using Kazo.Os.AppSdk;
using Kazo.Os.AppSdk.IO;
using Kazo.Os.AppSdk.Programs;
using Kazo.Os.AppSdk.Shell;
using Kazo.Os.Platform.Core.Intents;
using Kazo.Os.Platform.Core.Programs;
using Microsoft.Extensions.Logging;

namespace Kazo.Os.Platform.Core.Shell;

/// <summary>
/// Programs run by their path (ADR 0251 §2, ADR 0289 §3): <c>./setup.exe</c> goes to the app that
/// started the shell, else to the app that declares <c>execute</c> for its type. Neither needs the
/// execute bit, and the file is not read as text. Shell scripts never take this route.
/// </summary>
public sealed partial class ShellInterpreter
{
    /// <summary>A file the route may run.</summary>
    private sealed record ProgramFile(string Path, byte[] Header, string? Extension);

    /// <summary>
    /// Runs the file as a program, or returns <see langword="null"/> when it must be handled as before:
    /// a script, a folder, a missing or unreadable file, or a format nothing recognizes.
    /// </summary>
    private async Task<int?> TryRunProgramAsync(
        Exec exec, string path, IReadOnlyList<string> arguments, IReadOnlyList<(string Name, string Value)> assignments)
    {
        if (await ReadProgramAsync(exec, path).ConfigureAwait(false) is not { } file)
        {
            return null;
        }

        ShellProgramServices? services = Programs?.Invoke();
        if (await AskProgramHostAsync(exec, file, path, arguments, services?.Logger).ConfigureAwait(false) is { } hostExitCode)
        {
            return hostExitCode;
        }

        if (services is null)
        {
            return null;
        }

        ProgramFormat format = await services.Formats.ResolveAsync(file.Header, file.Extension, exec.Token).ConfigureAwait(false);
        if (format.MismatchReason is { } mismatch)
        {
            services.Logger.LogWarning("exec route=refused reason=header-extension-mismatch detector={Feature} path={Path}", format.DetectedBy, file.Path);
            return await FailProgramAsync(exec, exec.Text["Shell.Error", path, ToLine(mismatch)]).ConfigureAwait(false);
        }

        FileHandlerCandidates handlers = await services.Associations
            .GetProgramHandlersAsync(format.MediaType, file.Extension, exec.Session.Principal, exec.Token)
            .ConfigureAwait(false);
        ProgramLaunch program = new(file.Path, format.MediaType, format.Detail, [.. arguments]);
        // ADR 0247 §2: like `help`, the route leaves out an app that requires a role the user does not hold.
        List<string> candidates = [.. handlers.AppIds.Where(id => OpensTo(_catalog.Manifests[id], exec.Session.Principal))];
        if (candidates.Count == 0 && handlers.AppIds.Count > 0)
        {
            services.Logger.LogInformation("exec route=refused reason=role-required path={Path}", program.Path);
            return await FailProgramAsync(exec, exec.Text["Shell.RoleRequired", path]).ConfigureAwait(false);
        }

        string? preferred = handlers.DefaultAppId is { } defaultAppId && candidates.Contains(defaultAppId) ? defaultAppId : null;
        string? refusal = null;
        while (candidates.Count > 0)
        {
            (string? appId, int exitCode) = await ChooseProgramAppAsync(exec, services, path, program, file.Extension, candidates, preferred).ConfigureAwait(false);
            if (appId is null || !_catalog.Manifests.TryGetValue(appId, out AppManifest? manifest))
            {
                return exitCode;
            }

            services.Logger.LogInformation(
                "exec route=execute app={App} type={Type} detail={Detail} path={Path}",
                appId, program.MediaType ?? file.Extension, program.Detail, program.Path);
            (int appExitCode, refusal) = await LaunchProgramAsync(exec, manifest, program, assignments).ConfigureAwait(false);
            if (refusal is null)
            {
                return appExitCode;
            }

            services.Logger.LogInformation(
                "exec route=refused reason=refused-by-app app={App} path={Path}: {Refusal}", appId, program.Path, ToLine(refusal));
            candidates.Remove(appId);
            preferred = null;
        }

        if (refusal is not null)
        {
            return await FailProgramAsync(exec, exec.Text["Shell.Error", path, ToLine(refusal)]).ConfigureAwait(false);
        }

        if (!format.IsDetected)
        {
            return null;
        }

        // ADR 0289 §3 (316 A): a known format without an app is never read as a script.
        services.Logger.LogInformation("exec route=refused reason=no-handler type={Type} path={Path}", format.MediaType, program.Path);
        return await FailProgramAsync(exec, exec.Text["Shell.BinaryFile", path]).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads what the route needs, with the shell's rights. <see langword="null"/> for a shell script
    /// (<c>#!</c>, <c>.sh</c>, <c>.bash</c>, <c>.hsh</c>: ADR 0289 §3) and for a file that cannot be
    /// read; the caller then reports the error as it always did.
    /// </summary>
    private static async Task<ProgramFile?> ReadProgramAsync(Exec exec, string path)
    {
        ShellSession session = exec.Session;
        try
        {
            using (KazoExecutionContext.Enter(session.Host!, session.CurrentDirectory))
            {
                string fullPath = KazoPath.GetFullPath(path);
                string? extension = GetLowercaseExtension(fullPath);
                if (!await KazoFile.ExistsAsync(fullPath, exec.Token).ConfigureAwait(false)
                    || await IsNamedLikeAShellScriptAsync(fullPath, exec.Token).ConfigureAwait(false))
                {
                    return null;
                }

                byte[] header = new byte[ProgramFormatService.HeaderLength];
                int length;
                await using (Stream stream = await KazoFile.OpenReadAsync(fullPath, exec.Token).ConfigureAwait(false))
                {
                    length = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, exec.Token).ConfigureAwait(false);
                }

                return IsShebang(header.AsSpan(0, length)) ? null : new ProgramFile(fullPath, header[..length], extension);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or FormatException)
        {
            return null;
        }
    }

    /// <summary>The shell reads a script as text, so a UTF-8 byte order mark may come before its <c>#!</c>.</summary>
    private static bool IsShebang(ReadOnlySpan<byte> header)
    {
        ReadOnlySpan<byte> byteOrderMark = [0xEF, 0xBB, 0xBF];
        return (header.StartsWith(byteOrderMark) ? header[byteOrderMark.Length..] : header).StartsWith("#!"u8);
    }

    /// <summary>Whether the file, or a file its symbolic links lead to, has the extension of a shell script.</summary>
    private static async Task<bool> IsNamedLikeAShellScriptAsync(string path, CancellationToken cancellationToken)
    {
        string current = path;
        for (int link = 0; link <= MaximumLinks; link++)
        {
            if (FileHandlerActions.IsShellScriptExtension(GetLowercaseExtension(current)))
            {
                return true;
            }

            if ((await KazoFileInfo.GetAsync(current, cancellationToken).ConfigureAwait(false)).LinkTarget is not { Length: > 0 } target)
            {
                return false;
            }

            current = KazoPath.GetFullPath(target, KazoPath.GetDirectoryName(current) ?? "/");
        }

        return false;
    }

    /// <summary>The depth at which the file system gives up on a chain of links (<c>ELOOP</c>).</summary>
    private const int MaximumLinks = 40;

    private static string? GetLowercaseExtension(string path) =>
        FileAssociationResolver.GetExtension(VirtualPath.Parse(path))?.ToLowerInvariant();

    /// <summary>Step 2: the app that started the shell runs the program itself, or leaves it (<see langword="null"/>).</summary>
    private static async Task<int?> AskProgramHostAsync(
        Exec exec, ProgramFile file, string path, IReadOnlyList<string> arguments, ILogger? logger)
    {
        ShellSession session = exec.Session;
        if (session is not { ProgramHost: { } host, HostApp: { } app })
        {
            return null;
        }

        int? exitCode;
        try
        {
            using (KazoExecutionContext.Enter(app, session.CurrentDirectory))
            {
                exitCode = await host.TryRunAsync(
                    new KazoShellProgram
                    {
                        Path = file.Path,
                        Header = file.Header.ToArray(),
                        Arguments = [.. arguments],
                        StandardInput = exec.In,
                        StandardOutput = exec.Out,
                        StandardError = exec.Err,
                        // As for a command: the alternate screen only when it writes to the terminal itself.
                        FullScreen = ReferenceEquals(exec.Out, exec.Options.StandardOutput) ? exec.Options.FullScreen : null,
                    },
                    exec.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (exec.Token.IsCancellationRequested)
        {
            exec.Line.LastFailure = ShellFailure.None;
            return InterruptedExitCode;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The app may have started the program: another app must not run it a second time.
            logger?.LogWarning(exception, "exec route=host app={App} path={Path} failed", app.Manifest.Id, file.Path);
            await exec.Err.WriteLineAsync(ErrorPrefix(exec) + exec.Text["Shell.Error", path, ToLine(exception.Message)]).ConfigureAwait(false);
            exec.Line.LastFailure = ShellFailure.Fault;
            return 1;
        }

        if (exitCode is not null)
        {
            logger?.LogInformation("exec route=host app={App} path={Path}", app.Manifest.Id, file.Path);
            exec.Line.LastFailure = ShellFailure.None;
        }

        return exitCode;
    }

    /// <summary>
    /// Step 5: the default app, else the only one, else the one picked in "Open with", never a question
    /// in the terminal. Without an app, the exit code of the command (315 A).
    /// </summary>
    private static async Task<(string? AppId, int ExitCode)> ChooseProgramAppAsync(
        Exec exec,
        ShellProgramServices services,
        string path,
        ProgramLaunch program,
        string? extension,
        IReadOnlyList<string> candidates,
        string? preferred)
    {
        if (preferred is not null || candidates.Count == 1)
        {
            return (preferred ?? candidates[0], 0);
        }

        ShellSession session = exec.Session;
        ProgramChoice choice = session.HostApp is { } app && services.Chooser is { } chooser
            ? await chooser.ChooseAsync(app, program, candidates, exec.Token).ConfigureAwait(false)
            : new ProgramChoice(ProgramChoiceStatus.Unavailable);
        exec.Token.ThrowIfCancellationRequested();
        string? target = program.MediaType ?? extension;
        switch (choice.Status)
        {
            case ProgramChoiceStatus.Selected when choice.AppId is { } appId && candidates.Contains(appId, StringComparer.Ordinal):
                if (choice.AlwaysUse && target is not null)
                {
                    UserDefaultHandlerChangeStatus saved = await services.Associations
                        .SetUserDefaultAsync(session.Principal, target, FileHandlerActions.Execute, appId, exec.Token)
                        .ConfigureAwait(false);
                    if (saved != UserDefaultHandlerChangeStatus.Changed)
                    {
                        services.Logger.LogWarning("exec: {App} was not saved as the default for {Target}: {Status}", appId, target, saved);
                    }
                }

                return (appId, 0);
            case ProgramChoiceStatus.Unavailable:
                services.Logger.LogInformation("exec route=refused reason=no-choice path={Path}", program.Path);
                return (null, await FailProgramAsync(
                    exec,
                    exec.Text["Shell.SeveralProgramApps", path, string.Join(", ", candidates)],
                    exec.Text["Shell.SeveralProgramAppsHint", target ?? string.Empty]).ConfigureAwait(false));
            default:
                exec.Line.LastFailure = ShellFailure.Fault;
                return (null, NotExecutableExitCode);
        }
    }

    /// <summary>
    /// Step 6: launches the app as a child of the shell. Like an interpreter, it receives the path of
    /// the program, then its arguments, besides its <see cref="KazoProgram.Current"/>.
    /// </summary>
    private async Task<(int ExitCode, string? Refusal)> LaunchProgramAsync(
        Exec exec, AppManifest manifest, ProgramLaunch program, IReadOnlyList<(string Name, string Value)> assignments)
    {
        IReadOnlyList<string> arguments = [program.Path, .. program.Arguments];
        if (manifest.Terminal is not { } terminal)
        {
            string name = manifest.Id[(manifest.Id.LastIndexOf('.') + 1)..];
            return await RunApplicationAsync(exec, manifest, name, arguments, assignments, program).ConfigureAwait(false);
        }

        StageOutcome outcome = await RunCommandAsync(
            exec,
            new ShellCommandResolution(manifest.Id, manifest, terminal.Name, arguments) { Program = program },
            assignments).ConfigureAwait(false);
        return (outcome.ExitCode, outcome.Refusal);
    }

    /// <summary>
    /// Text written by a feature or an app, as one plain line of the terminal: a control character
    /// could move the cursor, change the colors or fake a prompt.
    /// </summary>
    private static string ToLine(string text)
    {
        string line = string.Concat(text.Select(static c => char.IsControl(c) ? ' ' : c)).Trim();
        return line.Length <= MaximumReasonLength ? line : line[..MaximumReasonLength] + "…";
    }

    private const int MaximumReasonLength = 300;

    private static async Task<int> FailProgramAsync(Exec exec, params string[] lines)
    {
        foreach (string line in lines)
        {
            await exec.Err.WriteLineAsync(ErrorPrefix(exec) + line).ConfigureAwait(false);
        }

        exec.Line.LastFailure = ShellFailure.Fault;
        return NotExecutableExitCode;
    }
}
