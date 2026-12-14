using Kazo.Os.AppSdk.Blazor;
using Kazo.Os.AppSdk.Globalization;
using Kazo.Os.Simulation.Abstractions.Diagnostics;
using Microsoft.AspNetCore.Components;

namespace Kazo.Os.AppSdk.Terminal;

/// <summary>
/// One tab of <see cref="TerminalTabs"/> showing a console of its host app (ADR 0290, answer 335 A).
/// It opens the console once its screen has a size, relays both ways, and raises
/// <see cref="OnEnded"/> when the console ends.
/// </summary>
public partial class TerminalConsoleTab
{
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _inputOrder = new(1, 1);
    private KazoVtConsole? _console;
    private ITerminalConsoleStream? _stream;
    private bool _opening;
    private bool _disposed;

    /// <summary>Gets or sets the host app's execution context.</summary>
    [Parameter, EditorRequired]
    public IAppExecutionContext AppContext { get; set; } = default!;

    /// <summary>Gets or sets what opens the console.</summary>
    [Parameter, EditorRequired]
    public ITerminalTabProvider Provider { get; set; } = default!;

    /// <summary>Gets or sets the console to open.</summary>
    [Parameter, EditorRequired]
    public TerminalTabChoice Choice { get; set; } = default!;

    /// <summary>Gets or sets whether the console takes the focus once mounted.</summary>
    [Parameter]
    public bool FocusOnStart { get; set; } = true;

    /// <summary>Gets or sets what is raised when the console ended: the tab closes.</summary>
    [Parameter]
    public EventCallback OnEnded { get; set; }

    /// <summary>Moves the keyboard focus to the console.</summary>
    public Task FocusAsync() => _console?.FocusAsync() ?? Task.CompletedTask;

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender && _console is { } console)
        {
            // Opened after the first render so that the screen has measured itself when it can.
            await OpenAsync(console.Viewport);
        }
    }

    private async Task OpenAsync(TerminalViewport viewport)
    {
        if (_opening || _stream is not null || _disposed)
        {
            return;
        }

        _opening = true;
        try
        {
            _stream = await Provider.OpenAsync(Choice, viewport, _lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            AppContext.Logging.Log(DiagnosticSeverity.Warning, $"Console '{Choice.Id}' could not open: {exception.Message}");
            string message = AppContext.GetLocalizer<Strings>()["Tabs.ConsoleFailed", exception.Message];
            await (_console?.WriteAsync(TerminalAnsi.Error + message + TerminalAnsi.Reset + "\r\n") ?? Task.CompletedTask);
            return;
        }
        finally
        {
            _opening = false;
        }

        if (_disposed)
        {
            await _stream.DisposeAsync();
            return;
        }

        _ = PumpOutputAsync(_stream);
        _ = WaitForEndAsync(_stream);
        if (_console is { } console && console.Viewport != viewport)
        {
            // The screen measured itself while the console was opening: give it the real size.
            await ResizeAsync(console.Viewport);
        }
    }

    private async Task PumpOutputAsync(ITerminalConsoleStream stream)
    {
        try
        {
            await foreach (string text in stream.ReadOutputAsync(_lifetime.Token))
            {
                await InvokeAsync(() => _console?.WriteAsync(text) ?? Task.CompletedTask);
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // The tab closed.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            AppContext.Logging.Log(DiagnosticSeverity.Warning, $"Console '{Choice.Id}' output stopped: {exception.Message}");
        }
    }

    private async Task WaitForEndAsync(ITerminalConsoleStream stream)
    {
        try
        {
            await stream.Completion;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A console that fails (its VM stopped) ends like one that exits.
            AppContext.Logging.Log(DiagnosticSeverity.Warning, $"Console '{Choice.Id}' ended: {exception.Message}");
        }

        if (!_disposed)
        {
            await InvokeAsync(() => OnEnded.InvokeAsync());
        }
    }

    private async Task SendInputAsync(string data)
    {
        if (_stream is not { } stream)
        {
            return;
        }

        // One write at a time: two quick keys must reach the console in the order they were typed.
        await _inputOrder.WaitAsync();
        try
        {
            await stream.WriteInputAsync(data, _lifetime.Token);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The console is closing: what was typed is lost, as on a hung-up terminal.
            AppContext.Logging.Log(DiagnosticSeverity.Debug, $"Console '{Choice.Id}' input dropped: {exception.Message}");
        }
        finally
        {
            _inputOrder.Release();
        }
    }

    private async Task ResizeAsync(TerminalViewport viewport)
    {
        if (_stream is not { } stream)
        {
            return;
        }

        try
        {
            await stream.ResizeAsync(viewport, _lifetime.Token);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            AppContext.Logging.Log(DiagnosticSeverity.Debug, $"Console '{Choice.Id}' resize failed: {exception.Message}");
        }
    }

    /// <summary>Ctrl+Pause: the console ends at once, and the tab with it.</summary>
    private async Task StopAsync()
    {
        ITerminalConsoleStream? stream = _stream;
        _stream = null;
        if (stream is not null)
        {
            await stream.DisposeAsync();
        }

        await OnEnded.InvokeAsync();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _lifetime.Cancel();
        ITerminalConsoleStream? stream = _stream;
        _stream = null;
        if (stream is not null)
        {
            try
            {
                // Closing the tab ends what runs in the console (ADR 0290, 337).
                await stream.DisposeAsync();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                AppContext.Logging.Log(DiagnosticSeverity.Debug, $"Console '{Choice.Id}' close failed: {exception.Message}");
            }
        }

        _lifetime.Dispose();
        GC.SuppressFinalize(this);
    }
}
