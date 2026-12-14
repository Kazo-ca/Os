using Kazo.Os.Theming.Abstractions.IconPacks;

namespace Kazo.Os.Apps.FileExplorer.FileControl.Icons;

/// <summary>
/// <see cref="IShellIconProvider"/> of the file control with the apps' file-type icons (ADR 0293 §4): for
/// a file, the selected pack's image of its extension, else the image of the app that opens it, else
/// the pack's generic file image, else the built-in icon. A folder keeps the pack's image or the
/// built-in one.
/// </summary>
internal sealed class AppFileTypeIconProvider : IShellIconProvider
{
    private static readonly IShellIconProvider BuiltIn = new DefaultShellIconProvider();

    /// <summary>Creates the provider.</summary>
    /// <param name="apps">The images the installed apps give file types.</param>
    /// <param name="pack">The selected icon pack, or <see langword="null"/> for the built-in icons.</param>
    public AppFileTypeIconProvider(AppFileTypeIcons apps, IconPack? pack = null)
    {
        Apps = apps ?? throw new ArgumentNullException(nameof(apps));
        Pack = pack;
    }

    /// <summary>Gets the images the installed apps give file types.</summary>
    public AppFileTypeIcons Apps { get; }

    /// <summary>Gets the selected icon pack, or <see langword="null"/>.</summary>
    public IconPack? Pack { get; }

    /// <inheritdoc />
    public ShellIconDescriptor Resolve(FileViewIconRequest request)
    {
        if (request.IsDirectory)
        {
            return Pack?.FindFile(isDirectory: true, extension: null) is { } folder
                ? ShellIconDescriptor.Png(folder)
                : BuiltIn.Resolve(request);
        }

        string? url = Pack?.FindExtension(request.Extension)
            ?? Apps.Find(request.Extension, request.MediaType)
            ?? Pack?.FindFile(isDirectory: false, extension: null);
        return url is null ? BuiltIn.Resolve(request) : ShellIconDescriptor.Png(url);
    }
}
