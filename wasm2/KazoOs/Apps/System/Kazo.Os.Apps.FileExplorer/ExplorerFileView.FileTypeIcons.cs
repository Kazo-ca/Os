using Kazo.Os.App.Abstractions;
using Kazo.Os.AppSdk;
using Kazo.Os.AppSdk.Apps;
using Kazo.Os.Apps.FileExplorer.FileControl.Icons;
using Kazo.Os.Simulation.Abstractions.Events;
using Kazo.Os.Simulation.Abstractions.FileSystem;
using Kazo.Os.Simulation.Abstractions.Gateways;

namespace Kazo.Os.Apps.FileExplorer;

/// <summary>
/// The apps' file-type icons (ADR 0293): the control reads the installed apps and the default handlers,
/// and reads them again when an app is installed or removed, when the user's
/// <c>~/.config/kazoos/file-associations.json</c> changes (Settings) and after "Always use this app".
/// </summary>
public sealed partial class ExplorerFileView
{
    /// <summary>The folder of the user's associations file (ADR 0121 §1).</summary>
    private const string UserConfigFolder = "/.config/kazoos";

    private AppFileTypeIcons _appFileTypes = AppFileTypeIcons.Empty;
    private bool _catalogSubscribed;
    private int _appFileTypesGeneration;
    private CancellationTokenSource? _associationsWatchCts;
    private ITopicChannelSubscription<FileSystemChangeEvent>? _associationsWatch;

    /// <summary>Reads the apps' icons and follows the catalog and the user's associations. Never fails the control.</summary>
    private async Task StartAppFileTypeIconsAsync()
    {
        await LoadAppFileTypeIconsAsync();
        try
        {
            HostContext.Catalog.Changed += OnCatalogChanged;
            _catalogSubscribed = true;
        }
        catch (NotSupportedException)
        {
            // A host without a catalog (a test context): the icons read at start stay.
        }

        try
        {
            string folder = KazoUser.Describe(HostContext).HomeDirectory + UserConfigFolder;
            _associationsWatch = await HostContext.Watch.WatchAsync(VirtualPath.Parse(folder), FileSystemWatchScope.ImmediateChildren, HostContext.CancellationToken);
            _associationsWatchCts = new CancellationTokenSource();
            _ = WatchAssociationsAsync(_associationsWatch, _associationsWatchCts.Token);
        }
        catch (Exception exception) when (exception is AppGatewayAccessDeniedException or NotSupportedException or InvalidOperationException or ArgumentException or FormatException)
        {
            // No watch (no config folder yet, or a host without one): a change made in Settings shows
            // at the next catalog change, and this control's own choices reload at once.
        }
    }

    private void OnCatalogChanged(object? sender, EventArgs args) => _ = InvokeAsync(ReloadAppFileTypeIconsAsync);

    private async Task WatchAssociationsAsync(ITopicChannelSubscription<FileSystemChangeEvent> subscription, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (TopicMessage<FileSystemChangeEvent> _ in subscription.Reader.ReadAllAsync(cancellationToken))
            {
                await InvokeAsync(ReloadAppFileTypeIconsAsync);
            }
        }
        catch (OperationCanceledException)
        {
            // The control is gone.
        }
    }

    /// <summary>Reads the icons again and redraws the listed files with them.</summary>
    private async Task ReloadAppFileTypeIconsAsync()
    {
        await LoadAppFileTypeIconsAsync();
        if (_view is not null)
        {
            await _view.RefreshAsync();
        }

        StateHasChanged();
    }

    /// <summary>Builds <see cref="_appFileTypes"/>; an unreadable catalog or associations file gives fewer icons, never an error.</summary>
    private async Task LoadAppFileTypeIconsAsync()
    {
        // A newer reload may start while this one reads: only the last one is applied.
        int generation = ++_appFileTypesGeneration;
        IReadOnlyList<KazoAppInfo> apps;
        try
        {
            apps = await HostContext.Catalog.GetInstalledAsync(HostContext.CancellationToken);
        }
        catch (Exception exception) when (exception is AppGatewayAccessDeniedException or NotSupportedException)
        {
            apps = [];
        }

        IReadOnlyList<KazoFileAssociation> defaults;
        try
        {
            defaults = await HostContext.Catalog.GetDefaultHandlersAsync(HostContext.CancellationToken);
        }
        catch (Exception exception) when (exception is AppGatewayAccessDeniedException or NotSupportedException or IOException)
        {
            defaults = [];
        }

        if (generation != _appFileTypesGeneration)
        {
            return;
        }

        _appFileTypes = new AppFileTypeIcons(apps, defaults);
        _iconProvider = null;
    }

    private async Task StopAppFileTypeIconsAsync()
    {
        if (_catalogSubscribed)
        {
            HostContext.Catalog.Changed -= OnCatalogChanged;
            _catalogSubscribed = false;
        }

        _associationsWatchCts?.Cancel();
        _associationsWatchCts?.Dispose();
        _associationsWatchCts = null;
        if (_associationsWatch is not null)
        {
            await _associationsWatch.DisposeAsync();
            _associationsWatch = null;
        }
    }
}
