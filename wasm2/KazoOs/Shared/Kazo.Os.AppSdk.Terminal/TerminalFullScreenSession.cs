using System.Threading.Channels;
using Kazo.Os.AppSdk;

namespace Kazo.Os.AppSdk.Terminal;

/// <summary>
/// Bridges renderer-independent full-screen commands to one Terminal window instance.
/// Each window owns its channel, viewport, and screen state; no input can leak between tabs
/// or command executions.
/// </summary>
/// <remarks>
/// Two modes (ADR 0252, ADR 0290): frames and decoded keys, as <c>nano</c> or <c>htop</c> use them;
/// or a stream (<see cref="TerminalSessionOptions.Stream"/>), where the command writes text the
/// terminal interprets and reads the keyboard's bytes, as a program on a pseudo-terminal.
/// </remarks>
public sealed class TerminalFullScreenSession : IFullScreenTerminalSession, IAsyncDisposable
{
    private readonly Channel<TerminalKeyEvent> _input = Channel.CreateUnbounded<TerminalKeyEvent>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private readonly Channel<string> _streamInput = Channel.CreateUnbounded<string>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private readonly Func<TerminalScreenFrame?, bool, Task> _screenChanged;
    private readonly Func<string, Task>? _streamWritten;
    private TerminalSessionOptions _options = TerminalSessionOptions.Default;
    private int _active;
    private int _disposed;

    /// <summary>Creates a session that reports screen changes to its owning renderer.</summary>
    public TerminalFullScreenSession(Func<TerminalScreenFrame?, bool, Task> screenChanged)
        : this(screenChanged, streamWritten: null)
    {
    }

    /// <summary>
    /// Creates a session that reports screen changes to its owning renderer, and that supports the
    /// stream mode (ADR 0290): <paramref name="streamWritten"/> receives the text written in it.
    /// </summary>
    /// <param name="screenChanged">Receives a frame, or <see langword="null"/> with the new state on enter and leave.</param>
    /// <param name="streamWritten">Receives the text of a stream; <see langword="null"/> when the renderer has no stream mode.</param>
    public TerminalFullScreenSession(Func<TerminalScreenFrame?, bool, Task> screenChanged, Func<string, Task>? streamWritten)
    {
        _screenChanged = screenChanged ?? throw new ArgumentNullException(nameof(screenChanged));
        _streamWritten = streamWritten;
    }

    /// <inheritdoc />
    public TerminalViewport Viewport { get; private set; } = TerminalViewport.Create(80, 24);

    /// <summary>Gets whether a command currently owns the alternate screen.</summary>
    public bool IsActive => Volatile.Read(ref _active) == 1;

    /// <summary>Gets whether the command set <see cref="Options"/>: it then reads <see cref="TerminalKey.Tab"/> (336 A).</summary>
    public bool HasOptions { get; private set; }

    /// <summary>Gets whether a command owns the screen in the stream mode.</summary>
    public bool IsStreaming => IsActive && _options.Stream;

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">Set while a command owns the screen.</exception>
    /// <exception cref="NotSupportedException">The stream mode is asked of a renderer without it.</exception>
    public TerminalSessionOptions Options
    {
        get => _options;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
            if (IsActive)
            {
                throw new InvalidOperationException("Set the options before entering the screen.");
            }

            if (value.Stream && _streamWritten is null)
            {
                throw new NotSupportedException("This terminal does not support the stream mode.");
            }

            _options = value;
            HasOptions = true;
        }
    }

    /// <inheritdoc />
    public event EventHandler? ViewportChanged;

    /// <inheritdoc />
    public async ValueTask EnterAlternateScreenAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.CompareExchange(ref _active, 1, 0) != 0)
            throw new InvalidOperationException("The terminal alternate screen is already active.");

        await _screenChanged(null, true);
    }

    /// <inheritdoc />
    public async ValueTask RenderAsync(
        TerminalScreenFrame frame,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(frame);
        cancellationToken.ThrowIfCancellationRequested();
        EnsureActive(stream: false);
        await _screenChanged(frame, true);
    }

    /// <inheritdoc />
    public async ValueTask<TerminalKeyEvent> ReadKeyAsync(CancellationToken cancellationToken = default)
    {
        EnsureActive(stream: false);
        return await _input.Reader.ReadAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask WriteAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();
        EnsureActive(stream: true);
        if (text.Length > 0)
        {
            await _streamWritten!(text);
        }
    }

    /// <inheritdoc />
    public async ValueTask<string> ReadInputAsync(CancellationToken cancellationToken = default)
    {
        EnsureActive(stream: true);
        return await _streamInput.Reader.ReadAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask LeaveAlternateScreenAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _active, 0) == 0)
            return;

        await _screenChanged(null, false);
    }

    /// <summary>
    /// Queues one renderer key event for the active command. A Tab arrives as
    /// <see cref="TerminalKey.Tab"/> when the command set <see cref="Options"/>, otherwise in its
    /// older form, <see cref="TerminalKey.Character"/> with <c>"\t"</c> (ADR 0290, answer 336 A).
    /// </summary>
    public bool TryPostKey(TerminalKeyEvent keyEvent)
    {
        ArgumentNullException.ThrowIfNull(keyEvent);
        if (!IsActive || _options.Stream)
        {
            return false;
        }

        if (HasOptions && keyEvent is { Key: TerminalKey.Character, Text: "\t" })
        {
            keyEvent = keyEvent with { Key = TerminalKey.Tab };
        }

        return _input.Writer.TryWrite(keyEvent);
    }

    /// <summary>Queues what the keyboard sent for a command in the stream mode.</summary>
    public bool TryPostInput(string data) =>
        IsStreaming && !string.IsNullOrEmpty(data) && _streamInput.Writer.TryWrite(data);

    /// <summary>
    /// Updates character-cell dimensions and queues a resize event when a command owns the screen.
    /// </summary>
    public void UpdateViewport(int columns, int rows)
    {
        TerminalViewport next = TerminalViewport.Create(columns, rows);
        if (next == Viewport)
            return;

        Viewport = next;
        if (IsActive && !_options.Stream)
            _input.Writer.TryWrite(new TerminalKeyEvent(TerminalKey.Resize));

        ViewportChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        await LeaveAlternateScreenAsync();
        _input.Writer.TryComplete();
        _streamInput.Writer.TryComplete();
    }

    private void EnsureActive(bool stream)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        if (!IsActive)
            throw new InvalidOperationException("No command owns the terminal alternate screen.");

        if (_options.Stream != stream)
        {
            throw new InvalidOperationException(stream
                ? "The session is not in the stream mode (TerminalSessionOptions.Stream)."
                : "The session is in the stream mode: use WriteAsync and ReadInputAsync.");
        }
    }
}
