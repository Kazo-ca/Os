using Kazo.Os.App.Abstractions;
using Kazo.Os.AppSdk.Apps;

namespace Kazo.Os.Apps.FileExplorer.FileControl.Icons;

/// <summary>
/// Which image the installed apps give a file type (ADR 0293 §2-3): the app a double-click opens (the
/// configured default, else the only app declaring the type, else the highest <c>priority</c>), and
/// its document icon for that type, else its own icon. Built once from the catalog and the default
/// handlers; the lookups only read memory.
/// </summary>
internal sealed class AppFileTypeIcons
{
    private const string OpenAction = "open";

    private readonly IReadOnlyList<KazoAppInfo> _apps;
    private readonly Dictionary<string, string> _defaults = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> _cache = new(StringComparer.Ordinal);

    /// <summary>No app gives any file type an image.</summary>
    public static AppFileTypeIcons Empty { get; } = new([], []);

    /// <summary>Builds the lookup from the installed apps and the configured default handlers.</summary>
    /// <param name="apps">The installed apps (<see cref="KazoApps.GetInstalledAsync"/>).</param>
    /// <param name="defaults">
    /// The default handlers (<see cref="KazoApps.GetDefaultHandlersAsync"/>), the user's first: the first
    /// row of a target is the one used, as when the file opens.
    /// </param>
    public AppFileTypeIcons(IReadOnlyList<KazoAppInfo> apps, IReadOnlyList<KazoFileAssociation> defaults)
    {
        ArgumentNullException.ThrowIfNull(apps);
        ArgumentNullException.ThrowIfNull(defaults);
        _apps = [.. apps.Where(static app => app.Kind == AppKind.Window)];
        foreach (KazoFileAssociation association in defaults)
        {
            if (string.Equals(association.Action, OpenAction, StringComparison.OrdinalIgnoreCase))
            {
                _defaults.TryAdd(association.Target, association.AppId);
            }
        }
    }

    /// <summary>
    /// Gets the image the apps give a file, or <see langword="null"/> when no app gives one (no app
    /// opens it, or several do with the same priority and none is the default).
    /// </summary>
    /// <param name="extension">The file's lowercase extension with its dot, when it has one.</param>
    /// <param name="mediaType">The file's media type, when known.</param>
    /// <returns>A page-relative URL such as <c>_content/Kazo.Word/icons/docx.svg</c>.</returns>
    public string? Find(string? extension, string? mediaType)
    {
        if (string.IsNullOrEmpty(extension) && string.IsNullOrEmpty(mediaType))
        {
            return null;
        }

        string key = (extension ?? string.Empty) + "|" + (mediaType ?? string.Empty);
        if (!_cache.TryGetValue(key, out string? url))
        {
            url = Resolve(extension, mediaType);
            _cache[key] = url;
        }

        return url;
    }

    private string? Resolve(string? extension, string? mediaType)
    {
        // 1. The configured default: the extension's first, then the media type's (ADR 0121).
        foreach (string? target in new[] { extension, mediaType })
        {
            if (!string.IsNullOrEmpty(target)
                && _defaults.TryGetValue(target, out string? appId)
                && _apps.FirstOrDefault(app => string.Equals(app.Id, appId, StringComparison.Ordinal)) is { } chosen
                && Handler(chosen, extension, mediaType) is { } handler)
            {
                return handler.IconUrl ?? chosen.IconUrl;
            }
        }

        // 2-3. The only app declaring the type, else the one with the highest priority.
        List<(KazoAppInfo App, KazoAppFileHandler Handler)> candidates = [];
        foreach (KazoAppInfo app in _apps)
        {
            if (Handler(app, extension, mediaType) is { } handler)
            {
                candidates.Add((app, handler));
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        int best = candidates.Max(static candidate => candidate.Handler.Priority);
        List<(KazoAppInfo App, KazoAppFileHandler Handler)> top = [.. candidates.Where(candidate => candidate.Handler.Priority == best)];
        return top.Count == 1 ? top[0].Handler.IconUrl ?? top[0].App.IconUrl : null;
    }

    /// <summary>The app's <c>open</c> handler of the type: by extension first, then by media type.</summary>
    private static KazoAppFileHandler? Handler(KazoAppInfo app, string? extension, string? mediaType)
    {
        IEnumerable<KazoAppFileHandler> open = app.FileHandlers
            .Where(static handler => handler.Actions.Contains(OpenAction, StringComparer.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(extension)
            && open.FirstOrDefault(handler => handler.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase)) is { } byExtension)
        {
            return byExtension;
        }

        return string.IsNullOrEmpty(mediaType)
            ? null
            : open.FirstOrDefault(handler => string.Equals(handler.MediaType, mediaType, StringComparison.OrdinalIgnoreCase));
    }
}
