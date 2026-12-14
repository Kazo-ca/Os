using Kazo.Os.App.Abstractions;
using Kazo.Os.AppSdk;
using Kazo.Os.AppSdk.Programs;
using Kazo.Os.Platform.Core.Lifecycle;
using Kazo.Os.Platform.Core.Programs;

namespace Kazo.Os.Platform.Core.Tests.Programs;

/// <summary>ADR 0289 §2: the format detectors, their order and their isolation.</summary>
public sealed class ProgramFormatServiceTests
{
    private const string Type = "application/x-fixture";

    [Fact]
    public async Task Detectors_are_asked_in_the_installation_order_of_their_features()
    {
        RecordingDetector.Asked.Value = [];
        string config = "[installed]\norg.a.late=2026-11-30T14:05:01Z\norg.z.early=2026-11-30T14:05:00Z\n"
            + "org.m.broken=yesterday\norg.k.host=2020-01-01T00:00:00Z\norg.b.same=2026-11-30T14:05:01Z\n";
        ProgramFormatService service = Create(
            config,
            static id => id == "org.k.host",
            Feature<LateDetector>("org.a.late"), Feature<EarlyDetector>("org.z.early"), Feature<BrokenDateDetector>("org.m.broken"),
            Feature<UndatedDetector>("org.n.undated"), Feature<HostDetector>("org.k.host"), Feature<SameDateDetector>("org.b.same"));

        ProgramFormat format = await service.ResolveAsync(new byte[] { 1 }, ".bin");

        // The host's, then those without a readable date, then by date; IDs break the ties.
        Assert.Equal(
            [nameof(HostDetector), nameof(BrokenDateDetector), nameof(UndatedDetector), nameof(EarlyDetector), nameof(LateDetector), nameof(SameDateDetector)],
            RecordingDetector.Asked.Value);
        Assert.Equal((null, null, false), (format.MediaType, format.DetectedBy, format.IsDetected));
    }

    [Fact]
    public async Task The_first_answer_decides_and_a_disabled_feature_is_not_asked()
    {
        AppManifest first = Feature<AnsweringDetector>("org.a.first");
        AppManifest second = Feature<AnsweringDetector>("org.b.second");
        AppCatalog catalog = AppCatalog.Build([first, second]).Catalog!;
        AppEnablementRegistry enablement = new(catalog);
        ProgramFormatService service = Create(null, static _ => false, catalog, enablement);

        ProgramFormat before = await service.ResolveAsync(new byte[] { 1 }, null);
        enablement.MarkDisabled([first.Id]);
        ProgramFormat after = await service.ResolveAsync(new byte[] { 1 }, null);

        Assert.Equal((Type, "org.a.first", true), (before.MediaType, before.DetectedBy, before.IsDetected));
        Assert.Equal("org.b.second", after.DetectedBy);
    }

    [Theory]
    [InlineData(typeof(ThrowingDetector))]
    [InlineData(typeof(SlowDetector))]
    [InlineData(typeof(UndeclaredTypeDetector))]
    [InlineData(typeof(NotADetector))]
    [InlineData(typeof(FailingConstructorDetector))]
    public async Task A_detector_that_fails_is_skipped(Type detector)
    {
        ProgramFormatService service = Create(
            null, static _ => false, Feature(detector, "org.a.bad"), Feature<AnsweringDetector>("org.b.good"));

        ProgramFormat format = await service.ResolveAsync(new byte[] { 1 }, null);

        Assert.Equal("org.b.good", format.DetectedBy);
    }

    [Fact]
    public async Task A_detector_runs_outside_any_app_context_with_its_own_copy_of_64_bytes()
    {
        ProgramFormatService service = Create(
            null, static _ => false, Feature<IsolationDetector>("org.a.isolated"), Feature<HeaderDetector>("org.b.header"));
        using IDisposable scope = KazoExecutionContext.Enter(System.Reflection.DispatchProxy.Create<IAppExecutionContext, EmptyContext>());

        ProgramFormat format = await service.ResolveAsync(Enumerable.Repeat((byte)7, 200).ToArray(), ".EXE");

        Assert.Equal("org.b.header", format.DetectedBy);
        Assert.NotNull(KazoExecutionContext.CurrentOrNull);
    }

    [Fact]
    public async Task Cancelling_the_command_stops_the_detection()
    {
        ProgramFormatService service = Create(null, static _ => false, Feature<SlowDetector>("org.a.slow"));
        using CancellationTokenSource cancellation = new();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ResolveAsync(new byte[] { 1 }, null, cancellation.Token).AsTask());
    }

    [Fact]
    public async Task Without_an_answer_the_type_comes_from_the_apps_that_declare_the_extension()
    {
        AppManifest command = Command("org.a.run", "application/x-second", ".bin");
        AppManifest other = Command("org.b.run", "application/x-first", ".bin");
        ProgramFormatService service = Create(null, static _ => false, command, other);

        ProgramFormat known = await service.ResolveAsync(new byte[] { 1 }, ".BIN");
        ProgramFormat unknown = await service.ResolveAsync(new byte[] { 1 }, ".other");

        Assert.Equal(("application/x-first", false), (known.MediaType, known.IsDetected));
        Assert.Null(unknown.MediaType);
    }

    private static ProgramFormatService Create(string? config, Func<string, bool> isBuiltIn, params AppManifest[] manifests)
    {
        AppCatalogBuildResult built = AppCatalog.Build(manifests);
        Assert.True(built.IsSuccess, string.Join("; ", built.Errors));
        return Create(config, isBuiltIn, built.Catalog!, new AppEnablementRegistry(built.Catalog!));
    }

    private static ProgramFormatService Create(string? config, Func<string, bool> isBuiltIn, AppCatalog catalog, AppEnablementRegistry enablement) =>
        new(
            catalog,
            enablement,
            static (_, _) => ValueTask.FromResult<System.Reflection.Assembly?>(typeof(ProgramFormatServiceTests).Assembly),
            _ => ValueTask.FromResult(config),
            isBuiltIn)
        {
            DetectorTimeout = TimeSpan.FromMilliseconds(250),
        };

    private static AppManifest Feature<TDetector>(string id) => Feature(typeof(TDetector), id);

    private static AppManifest Feature(Type detector, string id) => Command(id, null) with
    {
        Kind = AppKind.Feature,
        EntryPoint = null,
        Terminal = null,
        Execution = AppExecutionHost.MainThread,
        FormatDetectors = [new AppFormatDetectorManifest(AppProvidedServiceManifest.NameOf(detector), [Type])],
    };

    private static AppManifest Command(string id, string? mediaType, params string[] extensions) => new()
    {
        Id = id,
        Name = id,
        Version = "1.0.0",
        PublisherId = "org.test",
        Description = id,
        Kind = AppKind.Terminal,
        EntryPoint = new AppEntryPointManifest("Kazo.Os.Platform.Core.Tests", "None"),
        SdkCompatibility = new AppSdkCompatibilityManifest(KazoOsSdk.Version),
        Presentation = new PresentationManifest("test", AppLaunchVisibility.Hidden, []),
        Resources = AppResourceProfileManifest.None,
        Terminal = new TerminalCommandManifest(id.Replace('.', '-'), [], id),
        FileHandlers = extensions.Length == 0 ? [] : [new FileHandlerManifest(mediaType, extensions, ["execute"], 0)],
    };

    /// <summary>An app context that only has to be there.</summary>
    public class EmptyContext : System.Reflection.DispatchProxy
    {
        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args) => null;
    }

    /// <summary>Notes that it was asked and never answers.</summary>
    public abstract class RecordingDetector : IFormatDetector
    {
        /// <summary>The detectors asked, in order.</summary>
        public static StrongBox Asked { get; } = new();

        /// <inheritdoc />
        public ValueTask<FormatDetection?> DetectAsync(ReadOnlyMemory<byte> header, string? extension, CancellationToken cancellationToken)
        {
            Asked.Value.Add(GetType().Name);
            return ValueTask.FromResult<FormatDetection?>(null);
        }

        /// <summary>A list shared with the tasks that run without the test's context.</summary>
        public sealed class StrongBox
        {
            /// <summary>Gets or sets the list.</summary>
            public List<string> Value { get; set; } = [];
        }
    }

    public sealed class LateDetector : RecordingDetector;

    public sealed class EarlyDetector : RecordingDetector;

    public sealed class BrokenDateDetector : RecordingDetector;

    public sealed class UndatedDetector : RecordingDetector;

    public sealed class HostDetector : RecordingDetector;

    public sealed class SameDateDetector : RecordingDetector;

    public sealed class NotADetector;

    public sealed class AnsweringDetector : IFormatDetector
    {
        public ValueTask<FormatDetection?> DetectAsync(ReadOnlyMemory<byte> header, string? extension, CancellationToken cancellationToken) =>
            ValueTask.FromResult<FormatDetection?>(FormatDetection.Of(Type));
    }

    public sealed class ThrowingDetector : IFormatDetector
    {
        public ValueTask<FormatDetection?> DetectAsync(ReadOnlyMemory<byte> header, string? extension, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("broken");
    }

    public sealed class FailingConstructorDetector : IFormatDetector
    {
        public FailingConstructorDetector() => throw new InvalidOperationException("broken");

        public ValueTask<FormatDetection?> DetectAsync(ReadOnlyMemory<byte> header, string? extension, CancellationToken cancellationToken) =>
            ValueTask.FromResult<FormatDetection?>(null);
    }

    public sealed class SlowDetector : IFormatDetector
    {
        public async ValueTask<FormatDetection?> DetectAsync(ReadOnlyMemory<byte> header, string? extension, CancellationToken cancellationToken)
        {
            // Ignores its token on purpose: the OS does not wait for it.
            await Task.Delay(TimeSpan.FromSeconds(30), CancellationToken.None);
            return FormatDetection.Of(Type);
        }
    }

    public sealed class UndeclaredTypeDetector : IFormatDetector
    {
        public ValueTask<FormatDetection?> DetectAsync(ReadOnlyMemory<byte> header, string? extension, CancellationToken cancellationToken) =>
            ValueTask.FromResult<FormatDetection?>(FormatDetection.Of("application/x-other"));
    }

    /// <summary>Answers only if it can reach an app; otherwise spoils its copy of the header.</summary>
    public sealed class IsolationDetector : IFormatDetector
    {
        private readonly bool _createdInAnApp = KazoExecutionContext.CurrentOrNull is not null;

        public ValueTask<FormatDetection?> DetectAsync(ReadOnlyMemory<byte> header, string? extension, CancellationToken cancellationToken)
        {
            if (_createdInAnApp || KazoExecutionContext.CurrentOrNull is not null)
            {
                return ValueTask.FromResult<FormatDetection?>(FormatDetection.Of(Type));
            }

            System.Runtime.InteropServices.MemoryMarshal.AsMemory(header).Span.Clear();
            return ValueTask.FromResult<FormatDetection?>(null);
        }
    }

    /// <summary>Answers when it gets exactly the first 64 bytes, untouched, and a lowercase extension.</summary>
    public sealed class HeaderDetector : IFormatDetector
    {
        public ValueTask<FormatDetection?> DetectAsync(ReadOnlyMemory<byte> header, string? extension, CancellationToken cancellationToken) =>
            ValueTask.FromResult(
                header.Length == 64 && !header.Span.ContainsAnyExcept((byte)7) && extension == ".exe" ? FormatDetection.Of(Type) : null);
    }
}
