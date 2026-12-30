using CodeReviewer.Terminal;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace CodeReviewer.Dashboard;

/// <summary>Shows the dashboard and handles its keys until the host has stopped.</summary>
internal sealed class DashboardScreen(DashboardReader reader, ILogger<DashboardScreen> logger)
{
    private static readonly TimeSpan ReadInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan KeyInterval = TimeSpan.FromMilliseconds(50);

    private readonly LogPage _log = new();
    private DashboardSnapshot? _snapshot;
    private DashboardMode _mode = DashboardMode.Overview;
    private bool _readFailed;
    private string? _title;

    /// <param name="stopped">Completes when the host has stopped.</param>
    /// <param name="stopping">Signals that the host is stopping, also after Ctrl+C.</param>
    /// <param name="stop">Asks the host to stop.</param>
    public async Task ShowAsync(Task stopped, CancellationToken stopping, Action stop)
    {
        string title = Console.Title;
        try
        {
            await RefreshAsync();
            AnsiConsole.Clear();
            await AnsiConsole.Live(Render())
                .AutoClear(true)
                .Overflow(VerticalOverflow.Crop)
                .Cropping(VerticalOverflowCropping.Bottom)
                .StartAsync(context => RunAsync(context, stopped, stopping, stop));
        }
        finally
        {
            Console.Title = title;
        }
    }

    private async Task RunAsync(LiveDisplayContext context, Task stopped, CancellationToken stopping, Action stop)
    {
        context.Refresh();
        (int Width, int Height) size = GetSize();
        long lastRead = Environment.TickCount64;
        long lastFrame = lastRead;
        while (!stopped.IsCompleted)
        {
            bool changed = HandleKeys(stop);
            if (stopping.IsCancellationRequested && _mode != DashboardMode.Stopping)
            {
                _mode = DashboardMode.Stopping;
                changed = true;
            }

            if (Environment.TickCount64 - lastRead >= ReadInterval.TotalMilliseconds)
            {
                await RefreshAsync();
                lastRead = Environment.TickCount64;
                changed = true;
            }

            if (GetSize() != size)
            {
                // Old lines wrap differently after a resize and would stay behind.
                size = GetSize();
                AnsiConsole.Clear();
                changed = true;
            }

            // A spinner needs more frames than readings. Without one the screen rests.
            changed |= HasSpinner && Environment.TickCount64 - lastFrame >= Symbols.FrameMilliseconds;
            if (changed)
            {
                context.UpdateTarget(Render());
                lastFrame = Environment.TickCount64;
            }

            await Task.WhenAny(stopped, Task.Delay(KeyInterval, CancellationToken.None));
        }
    }

    private bool HasSpinner => _mode == DashboardMode.Stopping || (_mode != DashboardMode.Log && _snapshot?.IsMoving == true);

    private bool HandleKeys(Action stop)
    {
        bool handled = false;
        while (_mode != DashboardMode.Stopping && ConsoleKeys.TryRead(out ConsoleKeyInfo key))
        {
            _mode = Handle(key.Key, stop);
            handled = true;
        }

        return handled;
    }

    private DashboardMode Handle(ConsoleKey key, Action stop)
    {
        switch (_mode, key)
        {
            case (DashboardMode.Overview, ConsoleKey.L):
                _log.Reset();
                return DashboardMode.Log;
            case (DashboardMode.Overview, ConsoleKey.S):
                return DashboardMode.ConfirmStop;
            case (DashboardMode.ConfirmStop, ConsoleKey.S or ConsoleKey.Enter):
                stop();
                return DashboardMode.Stopping;
            case (DashboardMode.ConfirmStop, _):
            case (DashboardMode.Log, ConsoleKey.L or ConsoleKey.Escape):
                return DashboardMode.Overview;
            case (DashboardMode.Log, _):
                _log.Handle(key);
                return DashboardMode.Log;
            default:
                return _mode;
        }
    }

    private IRenderable Render()
    {
        if (_snapshot is null)
        {
            return Widgets.Muted("  Reading the current state...");
        }

        (int width, int height) = GetSize();
        return _mode == DashboardMode.Log
            ? _log.Render(_snapshot.Log, width, height)
            : DashboardView.Render(_snapshot, height, _mode);
    }

    /// <summary>A busy database only delays the picture. Reviews do not depend on it.</summary>
    private async Task RefreshAsync()
    {
        try
        {
            _snapshot = await reader.ReadAsync(CancellationToken.None);
            _readFailed = false;
            ShowTitle(DashboardView.DescribeState(_snapshot));
        }
        catch (Exception exception)
        {
            if (!_readFailed)
            {
                logger.LogWarning(exception, "The dashboard could not read the current state.");
            }

            _readFailed = true;
        }
    }

    /// <summary>The title stays visible in the taskbar while the window is behind others.</summary>
    private void ShowTitle(string state)
    {
        string title = $"{state} {Symbols.Dot} Code Reviewer";
        if (title != _title)
        {
            _title = title;
            Console.Title = title;
        }
    }

    private static (int Width, int Height) GetSize() => (Console.WindowWidth, Console.WindowHeight);
}
