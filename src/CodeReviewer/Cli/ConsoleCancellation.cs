using Microsoft.Extensions.Hosting.WindowsServices;

namespace CodeReviewer.Cli;

/// <summary>Turns the first Ctrl+C into a cancellation. A second one ends the process at once.</summary>
internal sealed class ConsoleCancellation : IDisposable
{
    private readonly CancellationTokenSource _source = new();
    private readonly bool _hasConsole = !WindowsServiceHelpers.IsWindowsService();

    public ConsoleCancellation()
    {
        if (_hasConsole)
        {
            Console.CancelKeyPress += Cancel;
        }
    }

    public CancellationToken Token => _source.Token;

    public void Dispose()
    {
        if (_hasConsole)
        {
            Console.CancelKeyPress -= Cancel;
        }

        _source.Dispose();
    }

    private void Cancel(object? sender, ConsoleCancelEventArgs arguments)
    {
        if (!_source.IsCancellationRequested)
        {
            arguments.Cancel = true;
            _source.Cancel();
        }
    }
}
