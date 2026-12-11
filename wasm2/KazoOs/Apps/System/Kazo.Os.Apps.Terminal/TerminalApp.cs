using Kazo.Os.App.Abstractions;
using Kazo.Os.AppSdk.Components;

namespace Kazo.Os.Apps.Terminal;

/// <summary>
/// Manifest of "Terminal" (ADR 0047). The build generates <c>manifest.json</c> from this
/// class; it is never instantiated at runtime.
/// </summary>
[AppManifest]
public sealed class TerminalApp : AppDefinition
{
    /// <inheritdoc />
    public override IReadOnlyList<string> Icons => ["icons/app.svg"];

    /// <inheritdoc />
    public override IReadOnlyList<AssetManifest> Assets =>
        [new("icons/app.svg", AssetKind.Image, new string('0', 64), "app-icon")];
    /// <inheritdoc />
    public override string Id => "org.kazoos.terminal";

    /// <inheritdoc />
    public override string Name => "Terminal";

    /// <inheritdoc />
    public override AppKind Kind => AppKind.Window;

    /// <inheritdoc />
    public override Type EntryPoint => typeof(TerminalWindow);

    /// <inheritdoc />
    public override Type? MobileEntryPoint => typeof(TerminalWindow);

    /// <inheritdoc />
    public override string PublisherId => "pub.kazoos";

    /// <inheritdoc />
    public override string Description => "Command line interface and interactive shell for Kazo OS";

    /// <inheritdoc />
    public override IReadOnlyList<string> Capabilities =>
    [
        AppCapabilities.AppsLaunch,
        AppCapabilities.FileSystemUserHomeRead,
        AppCapabilities.FileSystemUserHomeWrite,
        AppCapabilities.FileSystemSystemRead,
        AppCapabilities.ProcessList,
        AppCapabilities.ProcessManage,
        AppCapabilities.NotificationsPost,
        AppCapabilities.ShellHost,
        // ADR 0252 §1 (ADR 0246): the permissions of Os-x86 the Terminal uses, declared as BoxedWine
        // does: running a console program in a tab, and opening a console in a VM of the user.
        X86ProgramsLaunch,
        X86VmUse,
    ];

    /// <summary>The Feature of Os-x86, an optional dependency of the Terminal (ADR 0252 §1).</summary>
    public const string X86FeatureId = "ca.kazo.x86";

    /// <summary>The lowest version of Os-x86 whose <c>Ix86</c> runs console programs.</summary>
    public const string X86MinimumVersion = "0.1.0";

    /// <summary>The permission of Os-x86 that <c>Ix86.RunProgramAsync</c> requires (normal).</summary>
    public const string X86ProgramsLaunch = "x86.programs.launch";

    /// <summary>The permission of Os-x86 that <c>Ix86.GetVmsAsync</c> and <c>OpenConsoleAsync</c> require (normal).</summary>
    public const string X86VmUse = "x86.vm.use";

    /// <inheritdoc />
    /// <remarks>
    /// ADR 0252 §1: the Terminal is the only system app of Kazo that uses a Feature. Optional: without
    /// Os-x86, it works as before (ADR 0262 §3).
    /// </remarks>
    public override IReadOnlyList<AppDependencyManifest> Dependencies =>
        [new(X86FeatureId, X86MinimumVersion, Optional: true)];

    /// <inheritdoc />
    public override bool SingleInstancePerUser => true;

    /// <summary>
    /// The terminal other apps embed (ADR 0063), e.g. the Code Editor's panel: the same panel as
    /// this window, controlled through <c>IKazoTerminal</c>.
    /// </summary>
    public override IReadOnlyList<AppComponent> Components =>
        [new(KazoComponentContracts.Terminal, typeof(TerminalEmbed))];

    /// <inheritdoc />
    public override AppResourceProfileManifest Resources => new(
        BaselineCpuWeight: 0.05,
        BurstCpuWeight: 0.3,
        BaselineMemoryWeight: 0.05,
        BurstMemoryWeight: 0.2,
        BaselineStorageIoWeight: 0.02,
        BurstStorageIoWeight: 0.1,
        BaselineNetworkIoWeight: 0.0,
        BurstNetworkIoWeight: 0.0);
}
