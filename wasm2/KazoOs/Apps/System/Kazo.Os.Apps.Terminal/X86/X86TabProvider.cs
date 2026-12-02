using System.Globalization;
using Kazo.Os.AppSdk;
using Kazo.Os.AppSdk.Features;
using Kazo.Os.AppSdk.Terminal;
using OsX86.Interface;

namespace Kazo.Os.Apps.Terminal.X86;

/// <summary>
/// The Os-x86 sessions the Terminal's "+" menu offers (ADR 0252 §1, ADR 0290, answer 335 A): one
/// per virtual machine of the user, opened with <see cref="Ix86.OpenConsoleAsync"/> (a shell of
/// the guest through its agent, or the serial console). The tab shows the name of the VM and of
/// the Feature; closing it closes the console.
/// </summary>
public sealed class X86TabProvider : ITerminalTabProvider
{
    /// <summary>The name of the Feature shown with each VM (ADR 0252 §1).</summary>
    internal const string FeatureName = "Os-x86";

    private readonly Func<CancellationToken, ValueTask<Ix86?>> _resolve;

    /// <summary>Creates the provider of the Terminal: Os-x86 through the Feature registry.</summary>
    public X86TabProvider()
        : this(static cancellationToken => KazoFeatures.GetServiceAsync<Ix86>(cancellationToken))
    {
    }

    /// <summary>Creates a provider with its own way to reach Os-x86 (tests).</summary>
    internal X86TabProvider(Func<CancellationToken, ValueTask<Ix86?>> resolve) =>
        _resolve = resolve ?? throw new ArgumentNullException(nameof(resolve));

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<TerminalTabChoice>> GetChoicesAsync(CancellationToken cancellationToken)
    {
        if (await _resolve(cancellationToken).ConfigureAwait(false) is not { } x86)
        {
            return [];
        }

        IReadOnlyList<VmSummary> vms = await x86.GetVmsAsync(cancellationToken).ConfigureAwait(false);
        return
        [
            .. vms
                .OrderBy(static vm => vm.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(static vm => new TerminalTabChoice(
                    vm.Id.ToString("D", CultureInfo.InvariantCulture),
                    vm.Name,
                    $"{FeatureName} · {KindName(vm.Kind)}")),
        ];
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">Os-x86 is not available any more.</exception>
    public async ValueTask<ITerminalConsoleStream> OpenAsync(TerminalTabChoice choice, TerminalViewport viewport, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(choice);
        if (!Guid.TryParse(choice.Id, out Guid vmId))
        {
            throw new ArgumentException("Not a virtual machine of Os-x86.", nameof(choice));
        }

        Ix86 x86 = await _resolve(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"{FeatureName} is not available.");
        IVmConsole console = await x86.OpenConsoleAsync(
            vmId,
            new VmConsoleOptions
            {
                Columns = X86ConsoleStream.ClampCells(viewport.Columns),
                Rows = X86ConsoleStream.ClampCells(viewport.Rows),
            },
            cancellationToken).ConfigureAwait(false);
        return new X86ConsoleStream(console);
    }

    /// <summary>The kind of a VM as the menu shows it: names, not translated.</summary>
    internal static string KindName(VmKind kind) => kind switch
    {
        VmKind.Linux => "Linux",
        VmKind.Dos => "DOS",
        VmKind.WindowsPrograms => "Windows",
        _ => kind.ToString(),
    };
}
