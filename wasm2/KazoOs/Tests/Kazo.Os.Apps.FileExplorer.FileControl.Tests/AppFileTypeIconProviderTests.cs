using Kazo.Os.App.Abstractions;
using Kazo.Os.AppSdk.Apps;
using Kazo.Os.Apps.FileExplorer.FileControl.Icons;
using Kazo.Os.Theming.Abstractions.IconPacks;

namespace Kazo.Os.Apps.FileExplorer.FileControl.Tests;

/// <summary>
/// ADR 0293 §2-4: a file takes the icon of the app a double-click opens (its document icon, else the
/// app's), between the pack's image of the extension and the pack's generic file image.
/// </summary>
public sealed class AppFileTypeIconProviderTests
{
    private static KazoAppInfo App(string id, string? iconUrl, params KazoAppFileHandler[] handlers) =>
        new(id, id, "Test", AppKind.Window, "office", null, "1.0.0", "org.test", false, false, handlers) { IconUrl = iconUrl };

    private static KazoAppFileHandler Opens(string extension, string? iconUrl = null, int priority = 0, string? mediaType = null) =>
        new(mediaType, [extension], ["open"]) { IconUrl = iconUrl, Priority = priority };

    private static FileViewIconRequest File(string extension, string? mediaType = null) =>
        new(VirtualPath.Parse("/home/a/file" + extension), false, extension, mediaType);

    private static IconPack Pack(params (string Path, string Url)[] images) =>
        new(
            new IconPackInfo("p", "P", null, null, null, "/usr/share/icons/p", IconPackOrigin.System),
            images.ToDictionary(image => image.Path, image => image.Url));

    [Fact]
    public void The_only_app_opening_a_type_gives_its_document_icon()
    {
        AppFileTypeIcons icons = new([App("word", "app:word", Opens(".docx", "doc:docx"))], []);

        Assert.Equal("doc:docx", icons.Find(".docx", null));
    }

    [Fact]
    public void Without_a_document_icon_the_app_icon_is_used()
    {
        AppFileTypeIcons icons = new([App("webamp", "app:webamp", Opens(".mp3"))], []);

        Assert.Equal("app:webamp", icons.Find(".mp3", null));
    }

    [Fact]
    public void The_configured_default_wins_over_the_priority()
    {
        AppFileTypeIcons icons = new(
            [App("photo", "app:photo", Opens(".svg", priority: 5)), App("vector", "app:vector", Opens(".svg"))],
            [new KazoFileAssociation(".svg", "open", "vector", KazoFileAssociationLayer.User)]);

        Assert.Equal("app:vector", icons.Find(".svg", null));
    }

    [Fact]
    public void Among_several_apps_the_highest_priority_wins_and_a_tie_gives_no_icon()
    {
        AppFileTypeIcons ranked = new([App("photo", "app:photo", Opens(".svg", priority: 5)), App("fig", "app:fig", Opens(".svg"))], []);
        AppFileTypeIcons tied = new([App("photo", "app:photo", Opens(".svg")), App("fig", "app:fig", Opens(".svg"))], []);

        Assert.Equal("app:photo", ranked.Find(".svg", null));
        Assert.Null(tied.Find(".svg", null));
    }

    [Fact]
    public void A_media_type_handler_matches_a_file_without_a_known_extension()
    {
        AppFileTypeIcons icons = new([App("viewer", "app:viewer", Opens(".x", mediaType: "image/x-test"))], []);

        Assert.Equal("app:viewer", icons.Find(".unknown", "image/x-test"));
        Assert.Null(icons.Find(".unknown", null));
    }

    [Fact]
    public void Edit_only_handlers_and_non_window_apps_give_no_icon()
    {
        KazoAppInfo service = new("svc", "svc", "Test", AppKind.Service, "system", null, "1.0.0", "org.test", false, false, [Opens(".log")]) { IconUrl = "app:svc" };
        KazoAppInfo editor = App("editor", "app:editor", new KazoAppFileHandler(null, [".ini"], ["edit"]));
        AppFileTypeIcons icons = new([service, editor], []);

        Assert.Null(icons.Find(".log", null));
        Assert.Null(icons.Find(".ini", null));
    }

    [Fact]
    public void The_pack_s_image_of_the_extension_comes_first_then_the_app_then_the_pack_s_generic_image()
    {
        AppFileTypeIcons icons = new([App("word", "app:word", Opens(".docx", "doc:docx")), App("pdf", "app:pdf", Opens(".pdf"))], []);
        AppFileTypeIconProvider provider = new(icons, Pack(("files/pdf.png", "data:pdf"), ("files/file.png", "data:file")));

        Assert.Equal(ShellIconDescriptor.Png("data:pdf"), provider.Resolve(File(".pdf")));
        Assert.Equal(ShellIconDescriptor.Png("doc:docx"), provider.Resolve(File(".docx")));
        Assert.Equal(ShellIconDescriptor.Png("data:file"), provider.Resolve(File(".zip")));
    }

    [Fact]
    public void Without_a_pack_files_no_app_opens_keep_the_built_in_icon()
    {
        AppFileTypeIconProvider provider = new(AppFileTypeIcons.Empty);

        Assert.Equal(new DefaultShellIconProvider().Resolve(File(".zip")), provider.Resolve(File(".zip")));
        Assert.Equal(
            new DefaultShellIconProvider().Resolve(new FileViewIconRequest(VirtualPath.Parse("/home/a"), true, null, null)),
            provider.Resolve(new FileViewIconRequest(VirtualPath.Parse("/home/a"), true, null, null)));
    }
}
