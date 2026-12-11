namespace Kazo.Os.App.Abstractions;

/// <summary>The actions of a file handler, and the files whose <c>execute</c> action stays the shell's.</summary>
public static class FileHandlerActions
{
    /// <summary>Opens the file: a double-click, "Open with", <c>xdg-open</c>.</summary>
    public const string Open = "open";

    /// <summary>Edits the file.</summary>
    public const string Edit = "edit";

    /// <summary>
    /// Runs the program whose path is typed in a shell, <c>./setup.exe</c> (ADR 0251 §1). It has no
    /// effect anywhere else. A window app may declare it, and a command whose handlers declare
    /// nothing else.
    /// </summary>
    public const string Execute = "execute";

    private static readonly HashSet<string> ShellScriptExtensions = new(StringComparer.OrdinalIgnoreCase) { ".sh", ".bash", ".hsh" };

    private static readonly HashSet<string> ShellScriptMediaTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "application/x-sh", "application/x-shellscript", "text/x-sh", "text/x-shellscript"
    };

    /// <summary>
    /// Gets whether files with <paramref name="extension"/> are shell scripts, which the shell always
    /// runs itself: no app may declare <see cref="Execute"/> for them (ADR 0289 §1).
    /// </summary>
    /// <param name="extension">The extension with its dot, or <see langword="null"/> for none.</param>
    public static bool IsShellScriptExtension(string? extension) => extension is not null && ShellScriptExtensions.Contains(extension);

    /// <summary>Gets whether <paramref name="mediaType"/> names a shell script, like <see cref="IsShellScriptExtension"/>.</summary>
    /// <param name="mediaType">The MIME type, or <see langword="null"/> when unknown.</param>
    public static bool IsShellScriptMediaType(string? mediaType) => mediaType is not null && ShellScriptMediaTypes.Contains(mediaType);
}
