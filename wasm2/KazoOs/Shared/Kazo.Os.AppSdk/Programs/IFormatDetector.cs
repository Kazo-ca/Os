namespace Kazo.Os.AppSdk.Programs;

/// <summary>
/// Recognizes program files for the shell (ADR 0251 §1). A feature declares its detectors in
/// <c>FeatureDefinition.FormatDetectors</c>; the OS asks them, in the installation order of their
/// features, when a program is run by its path (<c>./setup.exe</c>).
/// </summary>
/// <remarks>
/// The OS creates one instance per page with the public parameterless constructor and calls it
/// <b>outside any app context</b>: no façade of the SDK (<c>KazoFile</c>, <c>KazoApps</c>…) works
/// here. The answer depends only on what is passed. Two shells may call the same instance at once,
/// and a call that took too long may still be running, so keep no state. A detector that throws, takes more than two
/// seconds or answers a type it did not declare is ignored, and the next one is asked.
/// </remarks>
public interface IFormatDetector
{
    /// <summary>Recognizes one file.</summary>
    /// <param name="header">The first bytes of the file, 64 at most; fewer for a short file.</param>
    /// <param name="extension">The extension in lowercase with its dot (<c>.exe</c>), or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancelled when the command is interrupted or the time is up.</param>
    /// <returns>
    /// The format (<see cref="FormatDetection.Of"/>), a contradiction between the header and the
    /// extension, which the shell refuses (<see cref="FormatDetection.Mismatch"/>), or
    /// <see langword="null"/> when the file is not one of this detector's.
    /// </returns>
    ValueTask<FormatDetection?> DetectAsync(ReadOnlyMemory<byte> header, string? extension, CancellationToken cancellationToken);
}

/// <summary>What kind of program a file is, beyond its MIME type (ADR 0251 §1).</summary>
public enum ProgramDetail
{
    /// <summary>Nothing more is known than the MIME type.</summary>
    None = 0,

    /// <summary>A Windows console program (PE).</summary>
    PeConsole = 1,

    /// <summary>A Windows graphical program (PE).</summary>
    PeGraphical = 2,

    /// <summary>A 16-bit Windows program (NE).</summary>
    Ne = 3,

    /// <summary>A DOS program (MZ alone).</summary>
    Mz = 4,

    /// <summary>A Linux program (ELF).</summary>
    Elf = 5,

    /// <summary>A DOS batch file (<c>.bat</c>, <c>.cmd</c>).</summary>
    DosBatch = 6
}

/// <summary>The answer of an <see cref="IFormatDetector"/>.</summary>
public sealed record FormatDetection
{
    private FormatDetection()
    {
    }

    /// <summary>Gets the MIME type of the file; <see langword="null"/> for a <see cref="Mismatch"/>.</summary>
    public string? MediaType { get; private init; }

    /// <summary>Gets what kind of program the file is.</summary>
    public ProgramDetail Detail { get; private init; }

    /// <summary>
    /// Gets why the file is refused, when its extension contradicts its header (<c>photo.png</c> that
    /// starts like a Windows program); <see langword="null"/> otherwise.
    /// </summary>
    public string? MismatchReason { get; private init; }

    /// <summary>The file has this format.</summary>
    /// <param name="mediaType">A MIME type the detector declares.</param>
    /// <param name="detail">What kind of program it is.</param>
    public static FormatDetection Of(string mediaType, ProgramDetail detail = ProgramDetail.None)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaType);
        return new FormatDetection { MediaType = mediaType, Detail = detail };
    }

    /// <summary>The extension contradicts the header: the shell shows the reason and never runs the file.</summary>
    /// <param name="reason">The reason, shown to the user.</param>
    public static FormatDetection Mismatch(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new FormatDetection { MismatchReason = reason };
    }
}
