using System.Text;
using Kazo.Os.AppSdk.Programs;

namespace Kazo.Os.Platform.Core.Programs;

/// <summary>
/// The program one app instance was launched to run, and its refusal (ADR 0289 §4). The app may refuse
/// it until its first output on the shell's streams, and for <see cref="RefusalDelay"/> at most.
/// </summary>
internal sealed class AppProgramGateway(ProgramLaunch launch, TimeProvider? time = null) : IAppProgramGateway
{
    /// <summary>How long after its launch an app may still refuse its program.</summary>
    internal static readonly TimeSpan RefusalDelay = TimeSpan.FromSeconds(30);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly long _started = (time ?? TimeProvider.System).GetTimestamp();
    private readonly Lock _gate = new();
    private bool _hasWritten;

    /// <inheritdoc />
    public ProgramLaunch? Launch => launch;

    /// <summary>Gets why the app refused its program, or <see langword="null"/> when it did not.</summary>
    public string? RefusalReason { get; private set; }

    /// <summary>Gets or sets what closes the window of an app that refuses; a command ends by itself.</summary>
    public Action? Refused { get; set; }

    /// <inheritdoc />
    public ValueTask RefuseAsync(string reason, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (RefusalReason is not null)
            {
                return ValueTask.CompletedTask;
            }

            if (_hasWritten)
            {
                throw new InvalidOperationException("It is too late to refuse the program: the app has already written to the shell.");
            }

            if (_time.GetElapsedTime(_started) > RefusalDelay)
            {
                throw new InvalidOperationException(
                    $"It is too late to refuse the program: the app was launched more than {RefusalDelay.TotalSeconds:0} seconds ago.");
            }

            RefusalReason = reason;
        }

        Refused?.Invoke();
        return ValueTask.CompletedTask;
    }

    /// <summary>Wraps one of the shell's streams to notice the first output.</summary>
    /// <param name="writer">The stream, or <see langword="null"/> when the launch has none.</param>
    public TextWriter? Track(TextWriter? writer) => writer is null ? null : new TrackingWriter(writer, OnWrite);

    private void OnWrite()
    {
        lock (_gate)
        {
            _hasWritten = true;
        }
    }

    /// <summary>
    /// Passes everything on. Every asynchronous overload is forwarded: the base class would turn them
    /// into blocking calls, which the streams of a pipe do not support on a single thread.
    /// </summary>
    private sealed class TrackingWriter(TextWriter inner, Action onWrite) : TextWriter(inner.FormatProvider)
    {
        public override Encoding Encoding => inner.Encoding;

        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string NewLine
        {
            get => inner.NewLine;
            set => inner.NewLine = value;
        }

        public override void Write(char value) => Forward().Write(value);

        public override void Write(char[] buffer, int index, int count) => Forward(count).Write(buffer, index, count);

        public override void Write(ReadOnlySpan<char> buffer) => Forward(buffer.Length).Write(buffer);

        public override void Write(string? value) => Forward(value?.Length ?? 0).Write(value);

        public override void WriteLine() => Forward().WriteLine();

        public override void WriteLine(string? value) => Forward().WriteLine(value);

        public override Task WriteAsync(char value) => Forward().WriteAsync(value);

        public override Task WriteAsync(string? value) => Forward(value?.Length ?? 0).WriteAsync(value);

        public override Task WriteAsync(char[] buffer, int index, int count) => Forward(count).WriteAsync(buffer, index, count);

        public override Task WriteAsync(ReadOnlyMemory<char> buffer, CancellationToken cancellationToken = default) =>
            Forward(buffer.Length).WriteAsync(buffer, cancellationToken);

        public override Task WriteLineAsync() => Forward().WriteLineAsync();

        public override Task WriteLineAsync(char value) => Forward().WriteLineAsync(value);

        public override Task WriteLineAsync(string? value) => Forward().WriteLineAsync(value);

        public override Task WriteLineAsync(char[] buffer, int index, int count) => Forward().WriteLineAsync(buffer, index, count);

        public override Task WriteLineAsync(ReadOnlyMemory<char> buffer, CancellationToken cancellationToken = default) =>
            Forward().WriteLineAsync(buffer, cancellationToken);

        public override void Flush() => inner.Flush();

        public override Task FlushAsync() => inner.FlushAsync();

        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

        /// <summary>Notes the output, unless nothing is written.</summary>
        private TextWriter Forward(int length = 1)
        {
            if (length > 0)
            {
                onWrite();
            }

            return inner;
        }
    }
}
