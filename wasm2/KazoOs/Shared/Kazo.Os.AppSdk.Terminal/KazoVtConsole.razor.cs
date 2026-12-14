using System.Text;
using Kazo.Os.AppSdk.Blazor;
using Kazo.Os.AppSdk.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;
using Microsoft.JSInterop;

namespace Kazo.Os.AppSdk.Terminal;

/// <summary>
/// A VT terminal screen without a shell (ADR 0290, answer 331 A). Write a program's output with
/// <see cref="WriteAsync"/>; what the keyboard sends arrives through <see cref="OnInput"/> as an
/// xterm sends it, Ctrl+C included (byte 3), as on a pseudo-terminal.
/// </summary>
/// <example>
/// <code>
/// &lt;KazoVtConsole @ref="_console" AppContext="AppContext"
///                OnInput="data =&gt; _guest.WriteAsync(data)"
///                OnViewportChanged="size =&gt; _guest.ResizeAsync(size)" /&gt;
/// …
/// await _console.WriteAsync(textFromTheGuest);
/// </code>
/// </example>
public partial class KazoVtConsole
{
    /// <summary>Most text kept while the screen is not mounted yet.</summary>
    private const int MaxPendingOutput = 1 << 20;

    private readonly TerminalEscapeChord _escapeChord = new();
    private readonly StringBuilder _pendingOutput = new();
    private ElementReference _surfaceRef;
    private IJSObjectReference? _module;
    private IJSObjectReference? _terminal;
    private DotNetObjectReference<KazoVtConsole>? _dotNetReference;
    private CancellationTokenSource? _chordTimer;
    private bool _disposed;

    [Inject]
    private IJSRuntime JavaScript { get; set; } = default!;

    /// <summary>Gets or sets the host app's execution context (accessibility preferences, language).</summary>
    [Parameter, EditorRequired]
    public IAppExecutionContext AppContext { get; set; } = default!;

    /// <summary>Gets or sets what receives the keyboard's bytes.</summary>
    [Parameter]
    public EventCallback<string> OnInput { get; set; }

    /// <summary>Gets or sets what receives the new size of the screen, in character cells.</summary>
    [Parameter]
    public EventCallback<TerminalViewport> OnViewportChanged { get; set; }

    /// <summary>Gets or sets what Ctrl+Pause raises: usually stopping the program.</summary>
    [Parameter]
    public EventCallback OnBreak { get; set; }

    /// <summary>
    /// Gets or sets whether the Escape chord turns Escape then a digit into F1 to F12 (ADR 0252 §3),
    /// for the F-keys Kazo keeps for itself. On by default.
    /// </summary>
    [Parameter]
    public bool EscapeChord { get; set; } = true;

    /// <summary>Gets or sets whether the screen takes the keyboard focus once it is mounted.</summary>
    [Parameter]
    public bool FocusOnStart { get; set; } = true;

    /// <summary>Gets the size of the screen; 80×24 until it is mounted.</summary>
    public TerminalViewport Viewport { get; private set; } = TerminalViewport.Create(80, 24);

    private IStringLocalizer<Strings> L => AppContext.GetLocalizer<Strings>();

    /// <summary>Writes text to the screen as it is, control sequences included.</summary>
    /// <param name="text">The program's output.</param>
    public async Task WriteAsync(string text)
    {
        if (_disposed || string.IsNullOrEmpty(text))
        {
            return;
        }

        if (_terminal is not { } terminal)
        {
            _pendingOutput.Append(text);
            if (_pendingOutput.Length > MaxPendingOutput)
            {
                _pendingOutput.Remove(0, _pendingOutput.Length - MaxPendingOutput);
            }

            return;
        }

        try
        {
            await terminal.InvokeVoidAsync("write", text);
        }
        catch (Exception exception) when (exception is JSException or JSDisconnectedException or ObjectDisposedException or TaskCanceledException)
        {
            // The screen is closing.
        }
    }

    /// <summary>Moves the keyboard focus to the screen.</summary>
    public async Task FocusAsync()
    {
        if (_terminal is null)
        {
            return;
        }

        try
        {
            await _terminal.InvokeVoidAsync("focus");
        }
        catch (Exception exception) when (exception is JSException or JSDisconnectedException or ObjectDisposedException)
        {
            // Not mounted any more.
        }
    }

    /// <summary>Receives the keyboard's bytes from xterm.js.</summary>
    [JSInvokable]
    public async Task OnTerminalData(string data)
    {
        if (_disposed || string.IsNullOrEmpty(data))
        {
            return;
        }

        if (!EscapeChord)
        {
            await OnInput.InvokeAsync(data);
            return;
        }

        if (_escapeChord.IsPending)
        {
            StopChordTimer();
            foreach (string part in _escapeChord.ResolveInput(data))
            {
                await OnInput.InvokeAsync(part);
            }

            return;
        }

        if (TerminalEscapeChord.IsChordStart(data))
        {
            StartChord();
            return;
        }

        await OnInput.InvokeAsync(data);
    }

    /// <summary>Receives the grid size from xterm.js.</summary>
    [JSInvokable]
    public async Task UpdateTerminalViewport(int columns, int rows)
    {
        if (columns < 1 || rows < 1)
        {
            return;
        }

        TerminalViewport next = TerminalViewport.Create(columns, rows);
        if (next == Viewport)
        {
            return;
        }

        Viewport = next;
        await OnViewportChanged.InvokeAsync(next);
    }

    /// <summary>Receives Ctrl+Pause from xterm.js (the same name <see cref="TerminalPanel"/> answers to).</summary>
    [JSInvokable("OnBreak")]
    public Task HandleBreakAsync() => _disposed ? Task.CompletedTask : OnBreak.InvokeAsync();

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            return;
        }

        try
        {
            Accessibility.KazoAccessibilityPreferences accessibility =
                await AppContext.Accessibility.GetPreferencesAsync(AppContext.CancellationToken);
            _dotNetReference = DotNetObjectReference.Create(this);
            _module = await JavaScript.InvokeAsync<IJSObjectReference>(
                "import", "./_content/Kazo.Os.AppSdk.Terminal/TerminalPanel.razor.js");
            _terminal = await _module.InvokeAsync<IJSObjectReference>(
                "mountTerminal",
                _surfaceRef,
                _dotNetReference,
                new
                {
                    ariaLabel = L["Console.InputLabel"].Value,
                    highContrast = accessibility.HighContrast,
                    reducedMotion = accessibility.ReducedMotion,
                    // A program owns the keyboard from the start: Ctrl+C always reaches it.
                    programInput = true,
                });
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Headless test DOM, or the terminal assets could not load: the text stays pending.
            AppContext.Logging.Log(
                Kazo.Os.Simulation.Abstractions.Diagnostics.DiagnosticSeverity.Warning,
                $"VT console could not mount: {exception.Message}");
            return;
        }

        if (_disposed)
        {
            return;
        }

        if (_pendingOutput.Length > 0)
        {
            string pending = _pendingOutput.ToString();
            _pendingOutput.Clear();
            await WriteAsync(pending);
        }

        if (FocusOnStart)
        {
            await FocusAsync();
        }
    }

    private void StartChord()
    {
        StopChordTimer();
        _escapeChord.Begin();
        CancellationTokenSource timer = new();
        _chordTimer = timer;
        _ = ExpireChordAsync(timer.Token);
        _ = InvokeAsync(StateHasChanged);
    }

    private async Task ExpireChordAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TerminalEscapeChord.Delay, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await InvokeAsync(async () =>
        {
            if (cancellationToken.IsCancellationRequested || !_escapeChord.IsPending || _disposed)
            {
                return;
            }

            await OnInput.InvokeAsync(_escapeChord.ExpireInput());
            StateHasChanged();
        });
    }

    private void StopChordTimer()
    {
        _chordTimer?.Cancel();
        _chordTimer?.Dispose();
        _chordTimer = null;
        _ = InvokeAsync(StateHasChanged);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _chordTimer?.Cancel();
        _chordTimer?.Dispose();
        _chordTimer = null;
        IJSObjectReference? terminal = _terminal;
        _terminal = null;
        try
        {
            if (terminal is not null)
            {
                await terminal.InvokeVoidAsync("dispose");
                await terminal.DisposeAsync();
            }

            if (_module is not null)
            {
                await _module.DisposeAsync();
            }
        }
        catch (Exception exception) when (exception is JSException or JSDisconnectedException or ObjectDisposedException or TaskCanceledException)
        {
            // The element is already gone with its terminal.
        }

        _dotNetReference?.Dispose();
        GC.SuppressFinalize(this);
    }
}
