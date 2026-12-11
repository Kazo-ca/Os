using Kazo.Os.AppSdk.Programs;
using Kazo.Os.Platform.Core.Programs;

namespace Kazo.Os.Platform.Core.Tests.Programs;

/// <summary>ADR 0289 §4: until when an app may refuse its program.</summary>
public sealed class AppProgramGatewayTests
{
    private static readonly ProgramLaunch Launch = new("/home/alice/prog", "application/x-fixture", ProgramDetail.Elf, []);

    [Fact]
    public async Task The_first_reason_is_kept_and_the_window_closes_once()
    {
        int closed = 0;
        AppProgramGateway gateway = new(Launch) { Refused = () => closed++ };

        await gateway.RefuseAsync("first");
        await gateway.RefuseAsync("second");

        Assert.Equal(("first", 1), (gateway.RefusalReason, closed));
        Assert.Same(Launch, gateway.Launch);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task An_app_that_has_written_cannot_refuse_anymore(int overload)
    {
        StringWriter output = new() { NewLine = "\n" };
        AppProgramGateway gateway = new(Launch);
        TextWriter tracked = gateway.Track(output)!;

        await tracked.FlushAsync();
        await (overload switch
        {
            0 => tracked.WriteAsync('x'),
            1 => tracked.WriteLineAsync("x"),
            2 => tracked.WriteAsync("x".AsMemory()),
            _ => Task.Run(() => tracked.Write("x"))
        });

        Assert.Equal("x", output.ToString().TrimEnd());
        await Assert.ThrowsAsync<InvalidOperationException>(() => gateway.RefuseAsync("too late").AsTask());
        Assert.Null(gateway.RefusalReason);
    }

    [Fact]
    public async Task An_empty_write_is_no_output()
    {
        AppProgramGateway gateway = new(Launch);
        TextWriter tracked = gateway.Track(new StringWriter())!;

        await tracked.WriteAsync(string.Empty);
        tracked.Write((string?)null);
        await tracked.WriteAsync(ReadOnlyMemory<char>.Empty);
        await gateway.RefuseAsync("not for me");

        Assert.Equal("not for me", gateway.RefusalReason);
    }

    [Fact]
    public async Task After_thirty_seconds_it_is_too_late()
    {
        ManualTime time = new();
        AppProgramGateway gateway = new(Launch, time);

        time.Elapsed = AppProgramGateway.RefusalDelay + TimeSpan.FromSeconds(1);

        await Assert.ThrowsAsync<InvalidOperationException>(() => gateway.RefuseAsync("too late").AsTask());
    }

    [Fact]
    public void A_launch_without_streams_has_nothing_to_watch() => Assert.Null(new AppProgramGateway(Launch).Track(null));

    private sealed class ManualTime : TimeProvider
    {
        public TimeSpan Elapsed { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Elapsed.Ticks;
    }
}
