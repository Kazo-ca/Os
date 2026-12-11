using System.Text.Json;
using Kazo.Os.AppSdk.Programs;
using Kazo.Os.Platform.WorkerHost.Protocol;

namespace Kazo.Os.Platform.WorkerHost.Tests;

/// <summary>The program of a process crosses the worker boundary unchanged (ADR 0289 §4).</summary>
public sealed class ProgramLaunchCodecTests
{
    [Theory]
    [InlineData("application/x-executable", ProgramDetail.Elf)]
    [InlineData(null, ProgramDetail.None)]
    public void Every_field_crosses_the_worker_boundary(string? mediaType, ProgramDetail detail)
    {
        ProgramLaunch program = new("/home/alice/a.out", mediaType, detail, ["one", "two words"]);
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream))
        {
            writer.WriteStartObject();
            WireCodec.WriteProgramLaunch(writer, "pg", program);
            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(stream.ToArray());
        ProgramLaunch read = WireCodec.ReadProgramLaunch(document.RootElement.GetProperty("pg"));

        Assert.Equal((program.Path, program.MediaType, program.Detail), (read.Path, read.MediaType, read.Detail));
        Assert.Equal(program.Arguments, read.Arguments);
    }
}
