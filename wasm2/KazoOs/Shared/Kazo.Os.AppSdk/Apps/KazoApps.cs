using Kazo.Os.App.Abstractions;
using Kazo.Os.AppSdk.IO;
using Kazo.Os.Simulation.Abstractions.FileSystem;
using Kazo.Os.Simulation.Abstractions.Gateways;

namespace Kazo.Os.AppSdk.Apps;

/// <summary>
/// The catalog of installed apps, and launching them (ADR 0056, section 2). Replaces
/// <c>AppCatalog</c> and <c>IAppEnablementRegistry</c>, which apps may no longer inject (ADR 0055).
/// </summary>
/// <remarks>
/// Reading the catalog needs no capability; the default handlers need <c>file-associations.read</c>
/// (and <c>filesystem.user-home.write</c> to change the user's own, ADR 0121); <see cref="LaunchAsync"/>, <see cref="OpenFileAsync"/>,
/// <see cref="EditFileAsync"/>, <see cref="RevealFileAsync"/>, <see cref="OpenUriAsync(Uri, string?, CancellationToken)"/>
/// and <see cref="SendIntentAsync"/> need <c>apps.launch</c>; <see cref="ShowSettingsAsync"/> needs none
/// (ADR 0096). Every member targets the app running the current code (ambient context of
/// ADR 0043).
/// </remarks>
public static class KazoApps
{
    /// <summary>
    /// Raised after an app was installed, uninstalled or reinstalled. Subscribing and unsubscribing
    /// both need the app's ambient scope; a component that unsubscribes in <c>Dispose</c> should use
    /// <c>AppContext.Catalog.Changed</c> instead.
    /// </summary>
    /// <exception cref="KazoExecutionContextMissingException">No app context is active.</exception>
    public static event EventHandler? Changed
    {
        add => Gateway.Changed += value;
        remove => Gateway.Changed -= value;
    }

    /// <summary>Gets every app installed for the current user, sorted by name.</summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="KazoExecutionContextMissingException">No app context is active.</exception>
    public static async Task<IReadOnlyList<KazoAppInfo>> GetInstalledAsync(CancellationToken cancellationToken = default) =>
        await Gateway.GetInstalledAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>Gets the installed apps that can open <paramref name="path"/>, the configured default first.</summary>
    /// <param name="path">Absolute, relative or <c>~</c>-prefixed path; the file need not exist.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="ArgumentException">The path is empty or malformed.</exception>
    /// <exception cref="KazoExecutionContextMissingException">No app context is active.</exception>
    public static async Task<IReadOnlyList<KazoAppInfo>> GetHandlersAsync(string path, CancellationToken cancellationToken = default)
    {
        VirtualPath target = KazoPath.Resolve(path, nameof(path));
        return await Gateway.GetHandlersAsync(target, null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Gets the configured default handlers (ADR 0121): the user's own first, then the machine's.
    /// The first row of a target and action is the one the OS uses.
    /// </summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="KazoUnauthorizedAccessException">This app lacks <c>file-associations.read</c>.</exception>
    /// <exception cref="KazoExecutionContextMissingException">No app context is active.</exception>
    public static async Task<IReadOnlyList<KazoFileAssociation>> GetDefaultHandlersAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await Gateway.GetDefaultHandlersAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (AppGatewayAccessDeniedException exception)
        {
            throw KazoGatewayErrors.ToUnauthorized(exception);
        }
    }

    /// <summary>
    /// Makes <paramref name="appId"/> the user's default for a file type or URI scheme (ADR 0121),
    /// like <c>xdg-mime default</c>: written to <c>~/.config/kazoos/file-associations.json</c>,
    /// it comes before the machine's default for this user only.
    /// </summary>
    /// <param name="target">Extension with its dot (<c>.md</c>) or media type (<c>text/markdown</c>, <c>x-scheme-handler/https</c>).</param>
    /// <param name="appId">
    /// App that must declare the target and action in its manifest: a window app, or also a command
    /// for <c>execute</c>.
    /// </param>
    /// <param name="action"><c>open</c> (default), <c>edit</c>, or <c>execute</c> for the programs run by their path in a shell (ADR 0289 §5).</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns><see cref="KazoDefaultHandlerStatus.Changed"/>, or why nothing changed.</returns>
    /// <exception cref="KazoUnauthorizedAccessException">This app lacks <c>file-associations.read</c> or <c>filesystem.user-home.write</c>.</exception>
    /// <exception cref="KazoExecutionContextMissingException">No app context is active.</exception>
    public static Task<KazoDefaultHandlerStatus> SetDefaultHandlerAsync(
        string target, string appId, string action = "open", CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        return ChangeDefaultHandlerAsync(target, action, appId, cancellationToken);
    }

    /// <summary>
    /// Removes the user's own default for a file type or URI scheme (ADR 0121): the machine's
    /// default, or the chooser, applies again.
    /// </summary>
    /// <param name="target">Extension with its dot or media type, as given to <see cref="SetDefaultHandlerAsync"/>.</param>
    /// <param name="action"><c>open</c> (default), <c>edit</c> or <c>execute</c>.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <exception cref="KazoUnauthorizedAccessException">This app lacks <c>file-associations.read</c> or <c>filesystem.user-home.write</c>.</exception>
    /// <exception cref="KazoExecutionContextMissingException">No app context is active.</exception>
    public static Task<KazoDefaultHandlerStatus> ResetDefaultHandlerAsync(
        string target, string action = "open", CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        return ChangeDefaultHandlerAsync(target, action, null, cancellationToken);
    }

    /// <summary>
    /// Finds the MIME type of a file, as the shell does for a program (ADR 0289 §5): the format
    /// detectors of the installed features read its first bytes, then comes the type an installed app
    /// declares for its extension. Reads the file with the app's own rights.
    /// </summary>
    /// <param name="path">The file, absolute or relative to the working directory.</param>
    /// <param name="cancellationToken">Cancels the read and the detection.</param>
    /// <returns>The type, or <see langword="null"/> when it is unknown or the extension contradicts the content.</returns>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="NotSupportedException">The host predates ADR 0289.</exception>
    /// <exception cref="KazoUnauthorizedAccessException">This app may not read the file.</exception>
    /// <exception cref="KazoExecutionContextMissingException">No app context is active.</exception>
    public static async Task<string?> GetFileTypeAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        byte[] header = new byte[ProgramHeaderLength];
        int length;
        await using (Stream stream = await IO.KazoFile.OpenReadAsync(path, cancellationToken).ConfigureAwait(false))
        {
            length = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        }

        string extension = Path.GetExtension(path).ToLowerInvariant();
        return await Gateway
            .GetFileTypeAsync(header.AsMemory(0, length), extension.Length == 0 ? null : extension, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>What a format detector receives at most (ADR 0251 §1).</summary>
    private const int ProgramHeaderLength = 64;

    /// <summary>Starts an installed app with arguments, like running it from the launcher.</summary>
    /// <param name="appId">Exact app ID.</param>
    /// <param name="arguments">Arguments passed to the new process (file paths for a window app).</param>
    /// <param name="cancellationToken">Cancels the launch.</param>
    /// <exception cref="KazoAppLaunchException">The app is unknown, uninstalled, or failed to start.</exception>
    /// <exception cref="KazoUnauthorizedAccessException">This app lacks <c>apps.launch</c>.</exception>
    /// <exception cref="KazoExecutionContextMissingException">No app context is active.</exception>
    public static async Task LaunchAsync(
        string appId, IReadOnlyList<string>? arguments = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        IAppIntentGateway intents = KazoExecutionContext.Current.Intents;
        AppIntentLaunchResult result;
        try
        {
            result = await intents.LaunchAsync(appId, arguments ?? [], cancellationToken).ConfigureAwait(false);
        }
        catch (AppGatewayAccessDeniedException exception)
        {
            throw KazoGatewayErrors.ToUnauthorized(exception);
        }

        switch (result.Outcome)
        {
            case AppIntentLaunchOutcome.Launched:
                return;
            case AppIntentLaunchOutcome.NotFound:
                throw new KazoAppLaunchException($"No app '{appId}' is installed.", appId, result.ErrorCode);
            case AppIntentLaunchOutcome.Disabled:
                throw new KazoAppLaunchException($"The app '{appId}' is uninstalled.", appId, result.ErrorCode);
            default:
                throw new KazoAppLaunchException($"The app '{appId}' could not be started ({result.ErrorCode}).", appId, result.ErrorCode);
        }
    }

    /// <summary>
    /// Opens a file with its handler, like double-clicking it: the configured default, or the only
    /// app that can open it. When several can and none is the default, nothing starts and the
    /// result lists them so the caller can ask the user.
    /// </summary>
    /// <param name="path">Absolute, relative or <c>~</c>-prefixed path of the file.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="ArgumentException">The path is empty or malformed.</exception>
    /// <exception cref="KazoAppLaunchException">The handler failed to start.</exception>
    /// <exception cref="KazoUnauthorizedAccessException">This app lacks <c>apps.launch</c>.</exception>
    /// <exception cref="KazoExecutionContextMissingException">No app context is active.</exception>
    public static async Task<KazoOpenFileResult> OpenFileAsync(string path, CancellationToken cancellationToken = default)
    {
        VirtualPath target = KazoPath.Resolve(path, nameof(path));
        IAppIntentGateway intents = KazoExecutionContext.Current.Intents;
        AppIntentOpenFileResult result;
        try
        {
            result = await intents.OpenFileAsync(target, null, cancellationToken).ConfigureAwait(false);
        }
        catch (AppGatewayAccessDeniedException exception)
        {
            throw KazoGatewayErrors.ToUnauthorized(exception);
        }

        return result.Outcome switch
        {
            AppIntentOpenFileOutcome.Opened => new KazoOpenFileResult(KazoOpenFileStatus.Opened, []),
            AppIntentOpenFileOutcome.ChooserRequired => new KazoOpenFileResult(KazoOpenFileStatus.ChooserRequired, result.CandidateAppIds ?? []),
            AppIntentOpenFileOutcome.NoHandler => new KazoOpenFileResult(KazoOpenFileStatus.NoHandler, []) { SuggestedCatalogApps = ToPublic(result.SuggestedCatalogApps) },
            _ => throw new KazoAppLaunchException($"'{target.Value}' could not be opened ({result.ErrorCode}).", errorCode: result.ErrorCode)
        };
    }

    /// <summary>
    /// Edits a file (ADR 0096, section 2): with the app declaring <c>edit</c> for it, or, when none
    /// does, with the one that opens it (<see cref="KazoOpenFileResult.FellBackToOpen"/>).
    /// </summary>
    /// <param name="path">Absolute, relative or <c>~</c>-prefixed path of the file.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="ArgumentException">The path is empty or malformed.</exception>
    /// <exception cref="KazoAppLaunchException">The handler failed to start.</exception>
    /// <exception cref="KazoUnauthorizedAccessException">This app lacks <c>apps.launch</c>.</exception>
    /// <exception cref="KazoExecutionContextMissingException">No app context is active.</exception>
    public static async Task<KazoOpenFileResult> EditFileAsync(string path, CancellationToken cancellationToken = default)
    {
        VirtualPath target = KazoPath.Resolve(path, nameof(path));
        AppIntentOpenFileResult result = await Call(intents => intents.EditFileAsync(target, null, cancellationToken)).ConfigureAwait(false);
        return result.Outcome switch
        {
            AppIntentOpenFileOutcome.Opened => new KazoOpenFileResult(KazoOpenFileStatus.Opened, []) { FellBackToOpen = result.FellBackToOpen },
            AppIntentOpenFileOutcome.ChooserRequired => new KazoOpenFileResult(KazoOpenFileStatus.ChooserRequired, result.CandidateAppIds ?? []) { FellBackToOpen = result.FellBackToOpen },
            AppIntentOpenFileOutcome.NoHandler => new KazoOpenFileResult(KazoOpenFileStatus.NoHandler, []) { SuggestedCatalogApps = ToPublic(result.SuggestedCatalogApps) },
            _ => throw new KazoAppLaunchException($"'{target.Value}' could not be edited ({result.ErrorCode}).", errorCode: result.ErrorCode)
        };
    }

    /// <summary>
    /// Lists the apps of the Kazo OS Store catalogs, not installed yet, that open <paramref name="path"/>
    /// (ADR 0257 §4): what an "Open with" box shows under the installed apps, with a way to the Store
    /// (<see cref="StoreAppId"/> with <c>--app=&lt;AppId&gt;</c> and <c>--open-after-install=&lt;path&gt;</c>).
    /// Reads only the catalogs the OS already downloaded: never waits for the network, and is empty
    /// offline.
    /// </summary>
    /// <param name="path">Absolute, relative or <c>~</c>-prefixed path of the file.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="ArgumentException">The path is empty or malformed.</exception>
    /// <exception cref="KazoUnauthorizedAccessException">This app lacks <c>apps.launch</c>.</exception>
    /// <exception cref="KazoExecutionContextMissingException">No app context is active.</exception>
    public static async Task<IReadOnlyList<KazoSuggestedCatalogApp>> GetSuggestedCatalogAppsAsync(string path, CancellationToken cancellationToken = default)
    {
        VirtualPath target = KazoPath.Resolve(path, nameof(path));
        return ToPublic(await Call(intents => intents.SuggestCatalogAppsAsync(target, null, cancellationToken)).ConfigureAwait(false));
    }

    /// <summary>
    /// Asks the user to install a package this app can use, typically an optional dependency
    /// (ADR 0248 §2): opens the Kazo OS Store on its page (<see cref="StoreAppId"/> with
    /// <c>--app=&lt;appId&gt;</c>), where the user installs it with its own dependencies and one consent.
    /// Without a Store, nothing opens and <see cref="KazoInstallRequestResult.Message"/> tells the user
    /// to run <c>kazopkg install &lt;appId&gt;</c>. The app never installs anything itself.
    /// </summary>
    /// <param name="appId">The app or feature to propose, as its catalog lists it.</param>
    /// <param name="cancellationToken">Cancels the launch.</param>
    /// <exception cref="ArgumentException"><paramref name="appId"/> is empty.</exception>
    /// <exception cref="KazoAppLaunchException">The Store is installed but failed to start.</exception>
    /// <exception cref="KazoUnauthorizedAccessException">This app lacks <c>apps.launch</c>.</exception>
    /// <exception cref="KazoExecutionContextMissingException">No app context is active.</exception>
    public static async Task<KazoInstallRequestResult> RequestInstallAsync(string appId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        IAppIntentGateway intents = KazoExecutionContext.Current.Intents;
        AppIntentLaunchResult result;
        try
        {
            result = await intents.LaunchAsync(StoreAppId, [$"--app={appId}"], cancellationToken).ConfigureAwait(false);
        }
        catch (AppGatewayAccessDeniedException exception)
        {
            throw KazoGatewayErrors.ToUnauthorized(exception);
        }

        return result.Outcome switch
        {
            AppIntentLaunchOutcome.Launched => new KazoInstallRequestResult(appId, StoreOpened: true, Message: null),
            // No Store on this OS, or the user uninstalled it (ADR 0048): the terminal remains.
            AppIntentLaunchOutcome.NotFound or AppIntentLaunchOutcome.Disabled => new KazoInstallRequestResult(
                appId,
                StoreOpened: false,
                Globalization.KazoLocalization.GetLocalizer<Strings>()["Apps.RequestInstall.NoStore", appId]),
            _ => throw new KazoAppLaunchException($"The app '{StoreAppId}' could not be started ({result.ErrorCode}).", StoreAppId, result.ErrorCode),
        };
    }

    /// <summary>
    /// The id of the Kazo OS Store. Launch it with <c>--app=&lt;appId&gt;</c> to show an app's page, and
    /// add <c>--open-after-install=&lt;path&gt;</c> to open a file once the user installed it (ADR 0257 §5).
    /// </summary>
    public const string StoreAppId = "org.kazoos.store";

    /// <summary>Copies the catalog apps the OS proposes for a file (ADR 0257 §3) into the SDK's type.</summary>
    private static IReadOnlyList<KazoSuggestedCatalogApp> ToPublic(IReadOnlyList<AppIntentSuggestedCatalogApp>? apps) =>
        apps is null ? [] : [.. apps.Select(static app => new KazoSuggestedCatalogApp(app.AppId, app.Name, app.Catalog)
        {
            ShortDescriptions = app.ShortDescriptions,
            IconUri = app.IconUri,
        })];

    /// <summary>
    /// Shows a file in its folder, selected (ADR 0096, section 1), like "Show in folder": the default
    /// file manager opens the parent folder and selects the item.
    /// </summary>
    /// <param name="path">Absolute, relative or <c>~</c>-prefixed path of the file or folder.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="ArgumentException">The path is empty or malformed.</exception>
    /// <exception cref="KazoFileNotFoundException">Nothing exists at <paramref name="path"/>.</exception>
    /// <exception cref="KazoUnauthorizedAccessException">The user may not read the parent folder, or this app lacks <c>apps.launch</c>.</exception>
    /// <exception cref="KazoAppLaunchException">No file manager is installed, or it failed to start.</exception>
    /// <exception cref="KazoExecutionContextMissingException">No app context is active.</exception>
    public static async Task RevealFileAsync(string path, CancellationToken cancellationToken = default)
    {
        VirtualPath target = KazoPath.Resolve(path, nameof(path));
        AppIntentResult result = await Call(intents => intents.RevealFileAsync(target, cancellationToken)).ConfigureAwait(false);
        switch (result.Outcome)
        {
            case AppIntentOutcome.Dispatched:
                return;
            case AppIntentOutcome.NotFound:
                throw new KazoFileNotFoundException(target.Value);
            case AppIntentOutcome.AccessDenied:
                throw new KazoUnauthorizedAccessException(
                    $"Access to the folder of '{target.Value}' is denied.", FileSystemErrorCode.PermissionDenied, target.Value);
            default:
                throw new KazoAppLaunchException($"'{target.Value}' could not be shown ({result.ErrorCode}).", errorCode: result.ErrorCode);
        }
    }

    /// <summary>
    /// Opens a URI with the app that handles its scheme (ADR 0096, section 3), like <c>xdg-open</c>:
    /// the default web browser for <c>http</c>/<c>https</c>, the handler of the file for <c>file://</c>.
    /// Use <see cref="KazoBrowser.OpenAsync"/> to open precisely the Kazo OS browser.
    /// </summary>
    /// <param name="uri">Absolute URI.</param>
    /// <param name="appId">The app to use, when the user already chose one in a chooser.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="ArgumentException">The URI is not absolute.</exception>
    /// <exception cref="KazoAppLaunchException">The handler failed to start.</exception>
    /// <exception cref="KazoUnauthorizedAccessException">This app lacks <c>apps.launch</c>.</exception>
    /// <exception cref="KazoExecutionContextMissingException">No app context is active.</exception>
    public static async Task<KazoIntentResult> OpenUriAsync(Uri uri, string? appId = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsAbsoluteUri)
        {
            throw new ArgumentException("The URI must be absolute.", nameof(uri));
        }

        AppIntentResult result = await Call(intents => intents.OpenUriAsync(uri, appId, cancellationToken)).ConfigureAwait(false);
        return ToKazoResult(result, uri.OriginalString);
    }

    /// <summary>Opens a URI written as text; see <see cref="OpenUriAsync(Uri, string?, CancellationToken)"/>.</summary>
    /// <param name="uri">Absolute URI such as <c>https://example.hack/</c>.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="ArgumentException">The text is not an absolute URI.</exception>
    public static Task<KazoIntentResult> OpenUriAsync(string uri, CancellationToken cancellationToken = default) =>
        Uri.TryCreate(uri, UriKind.Absolute, out Uri? parsed)
            ? OpenUriAsync(parsed, null, cancellationToken)
            : throw new ArgumentException($"'{uri}' is not an absolute URI.", nameof(uri));

    /// <summary>
    /// Shows an app's settings (ADR 0096, section 4): its own settings page when it declares one,
    /// otherwise its page in Settings (capabilities, file types, service, uninstall). Needs no capability.
    /// </summary>
    /// <param name="appId">Exact app ID; the current app's own when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="KazoAppLaunchException">The app is unknown or uninstalled, or the settings surface failed to start.</exception>
    /// <exception cref="KazoExecutionContextMissingException">No app context is active.</exception>
    public static async Task ShowSettingsAsync(string? appId = null, CancellationToken cancellationToken = default)
    {
        string target = appId ?? KazoExecutionContext.Current.Manifest.Id;
        AppIntentResult result = await Call(intents => intents.ShowAppSettingsAsync(target, cancellationToken)).ConfigureAwait(false);
        if (result.Outcome != AppIntentOutcome.Dispatched)
        {
            throw new KazoAppLaunchException($"The settings of '{target}' could not be shown ({result.ErrorCode}).", target, result.ErrorCode);
        }
    }

    /// <summary>
    /// Opens Settings on a page a feature adds to Settings ▸ Features (ADR 0249 §4), for example
    /// <c>ca.kazo.x86.admin</c>: an app sends its user there instead of acting itself. When the user
    /// may not see the page (role, disabled feature), Settings opens on "Installed features" with a
    /// message. Needs <c>apps.launch</c>.
    /// </summary>
    /// <param name="pageId">The id of the page's entry point.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="ArgumentException"><paramref name="pageId"/> is empty.</exception>
    /// <exception cref="KazoAppLaunchException">The page is unknown, its feature is disabled, or Settings failed to start.</exception>
    /// <exception cref="KazoUnauthorizedAccessException">This app lacks <c>apps.launch</c>.</exception>
    /// <exception cref="KazoExecutionContextMissingException">No app context is active.</exception>
    public static async Task ShowSettingsPageAsync(string pageId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pageId);
        AppIntentResult result = await Call(intents => intents.ShowSettingsPageAsync(pageId, cancellationToken)).ConfigureAwait(false);
        if (result.Outcome != AppIntentOutcome.Dispatched)
        {
            throw new KazoAppLaunchException($"The settings page '{pageId}' could not be shown ({result.ErrorCode}).", pageId, result.ErrorCode);
        }
    }

    /// <summary>
    /// Sends an app-defined intent (ADR 0096, section 5) to the installed apps that declare it in
    /// their manifest: the only one, the one the user chose to "always use", or, when several can
    /// and none was chosen, nothing yet: the result lists them so the caller asks the user, then
    /// sends again with <paramref name="targetAppId"/> (a window app can use
    /// <c>WindowAppBase.SendIntentAsync</c>, which shows the chooser). The receiving app reads it as
    /// <c>AppContext.Intent</c> or, already open, in <c>OnIntentReceivedAsync</c>.
    /// </summary>
    /// <param name="intentId">Identifier <c>domain.reversed.name.vN</c>, e.g. <c>com.example.notes.share.v1</c>.</param>
    /// <param name="payloadJson">Optional JSON object of at most 64 KiB.</param>
    /// <param name="targetAppId">The app to deliver to, after the user chose one.</param>
    /// <param name="rememberChoice">With <paramref name="targetAppId"/>: always use it for this intent (<c>~/.config/kazoos/intents.config</c>).</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="ArgumentException">The identifier is malformed or reserved, the payload is not a JSON object or is too large, or the target does not declare the intent.</exception>
    /// <exception cref="KazoAppLaunchException">The handler failed to start.</exception>
    /// <exception cref="KazoUnauthorizedAccessException">This app lacks <c>apps.launch</c>.</exception>
    /// <exception cref="KazoExecutionContextMissingException">No app context is active.</exception>
    public static async Task<KazoIntentResult> SendIntentAsync(
        string intentId,
        string? payloadJson = null,
        string? targetAppId = null,
        bool rememberChoice = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(intentId);
        AppIntentResult result = await Call(intents =>
            intents.SendIntentAsync(intentId, payloadJson, targetAppId, rememberChoice, cancellationToken)).ConfigureAwait(false);
        if (result.Outcome == AppIntentOutcome.Invalid)
        {
            throw new ArgumentException($"The intent '{intentId}' was refused ({result.ErrorCode}).", nameof(intentId));
        }

        return ToKazoResult(result, intentId);
    }

    private static KazoIntentResult ToKazoResult(AppIntentResult result, string what) => result.Outcome switch
    {
        AppIntentOutcome.Dispatched => new KazoIntentResult(KazoIntentStatus.Delivered, []),
        AppIntentOutcome.ChooserRequired => new KazoIntentResult(KazoIntentStatus.ChooserRequired, result.CandidateAppIds ?? []),
        AppIntentOutcome.NoHandler => new KazoIntentResult(KazoIntentStatus.NoHandler, []),
        AppIntentOutcome.Invalid => throw new ArgumentException($"'{what}' was refused ({result.ErrorCode})."),
        _ => throw new KazoAppLaunchException($"'{what}' could not be opened ({result.ErrorCode}).", errorCode: result.ErrorCode)
    };

    /// <summary>Calls the intents gateway of the current app, turning a missing <c>apps.launch</c> into the SDK's exception.</summary>
    private static async Task<T> Call<T>(Func<IAppIntentGateway, ValueTask<T>> call)
    {
        IAppIntentGateway intents = KazoExecutionContext.Current.Intents;
        try
        {
            return await call(intents).ConfigureAwait(false);
        }
        catch (AppGatewayAccessDeniedException exception)
        {
            throw KazoGatewayErrors.ToUnauthorized(exception);
        }
    }

    private static async Task<KazoDefaultHandlerStatus> ChangeDefaultHandlerAsync(
        string target, string action, string? appId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        try
        {
            return await Gateway.SetUserDefaultHandlerAsync(target, action, appId, cancellationToken).ConfigureAwait(false);
        }
        catch (AppGatewayAccessDeniedException exception)
        {
            throw KazoGatewayErrors.ToUnauthorized(exception);
        }
    }

    private static IAppCatalogGateway Gateway => KazoExecutionContext.Current.Catalog;
}
