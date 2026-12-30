using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text;

namespace CodeReviewer.Processes;

/// <summary>
/// One running child process with its job object, streams and timeout. All reasons to stop go through one signal, and
/// <see cref="Completion"/> finishes only after the whole tree has ended and the streams are drained or given up.
/// </summary>
internal sealed class ManagedProcess : IRunningProcess
{
    private const int UnknownExitCode = -1;

    /// <summary>Time for remaining output after the process ended, before and again after its tree is terminated.</summary>
    private static readonly TimeSpan StreamGrace = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan TerminationGrace = TimeSpan.FromSeconds(30);

    /// <summary>Longest delay that a timer accepts. A longer timeout means none.</summary>
    private static readonly TimeSpan MaximumTimer = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    private readonly Process _process;
    private readonly JobObject _job;
    private readonly TimeProvider _timeProvider;
    private readonly Action<string>? _onOutputLine;
    private readonly OutputPump _output;
    private readonly OutputPump _error;
    private readonly Task _outputDrained;
    private readonly Task _inputWritten;
    private readonly long _startedAt;
    private readonly CancellationTokenSource _timeout;
    private readonly TaskCompletionSource<StopReason> _stop = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile ExceptionDispatchInfo? _callbackFailure;
    private volatile bool _streamsAbandoned;
    private bool _timedOut;
    private TimeSpan _duration;
    private int _disposed;

    private ManagedProcess(Process process, JobObject job, ProcessRequest request, TimeProvider timeProvider)
    {
        _process = process;
        _job = job;
        _timeProvider = timeProvider;
        _onOutputLine = request.OnOutputLine;
        _startedAt = timeProvider.GetTimestamp();
        ProcessId = process.Id;

        _output = new OutputPump(
            process.StandardOutput.BaseStream,
            request.MaxOutputBytes,
            request.CaptureOutput,
            request.OnOutputLine is null ? null : DeliverLine);
        _error = new OutputPump(process.StandardError.BaseStream, request.MaxOutputBytes, request.CaptureError, onLine: null);
        _outputDrained = Task.WhenAll(RunOnThread(_output.Run), RunOnThread(_error.Run));
        _inputWritten = StartInput(process.StandardInput.BaseStream, request.StandardInput);

        _timeout = new CancellationTokenSource(ToTimerDelay(request.Timeout), timeProvider);
        _timeout.Token.Register(() => _stop.TrySetResult(StopReason.TimedOut));
        Completion = MonitorAsync();
    }

    private enum StopReason
    {
        TimedOut,
        Canceled,
        CallbackFailed,
        Disposed
    }

    public int ProcessId { get; }

    public Task<int> Completion { get; }

    /// <summary>
    /// Starts the process and puts it into its own job object at once. <see cref="Process.Start()"/> cannot create a
    /// suspended process, so a child started in the short gap before the assignment would not be in the job. A forced
    /// stop therefore also walks the process tree. Native process creation could close the gap completely, but it would
    /// replace the framework's argument quoting and pipe handling with code of our own.
    /// </summary>
    public static ManagedProcess Start(ProcessStartInfo startInfo, ProcessRequest request, TimeProvider timeProvider)
    {
        JobObject job = JobObject.Create();
        Process process = new() { StartInfo = startInfo };
        try
        {
            process.Start();
            AssignToJob(process, job);
            return new ManagedProcess(process, job, request, timeProvider);
        }
        catch
        {
            // Closing the job ends the process when it was already assigned.
            job.Dispose();
            process.Dispose();
            throw;
        }
    }

    /// <summary>Waits for the end. Cancellation ends the tree first and then throws.</summary>
    public async Task<ProcessResult> WaitForResultAsync(CancellationToken cancellationToken)
    {
        using CancellationTokenRegistration registration = cancellationToken.Register(
            () => _stop.TrySetResult(StopReason.Canceled));
        int exitCode;
        try
        {
            exitCode = await Completion;
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new ProcessResult(
            exitCode,
            _output.GetText(),
            _error.GetText(),
            _timedOut,
            _output.Truncated || _error.Truncated || _streamsAbandoned,
            _duration);
    }

    public async ValueTask DisposeAsync()
    {
        _stop.TrySetResult(StopReason.Disposed);
        try
        {
            await Completion;
        }
        catch (Exception)
        {
            // The owner sees this failure through Completion. Disposal only has to release the resources.
        }

        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _job.Dispose();
            _process.Dispose();
        }
    }

    private async Task<int> MonitorAsync()
    {
        try
        {
            Task exited = _process.WaitForExitAsync(CancellationToken.None);
            if (await Task.WhenAny(exited, _stop.Task) == exited)
            {
                // A grandchild may still be writing the end of the output.
                await CompletesAsync(Task.WhenAny(_outputDrained, _stop.Task), StreamGrace);
            }
            else
            {
                _timedOut = await _stop.Task == StopReason.TimedOut;
                _output.MarkInterrupted();
                TerminateTree();
                await CompletesAsync(exited, TerminationGrace);
            }
        }
        finally
        {
            // Also ends grandchildren that outlived the process, which closes the stream handles they hold.
            _job.Terminate();
            _timeout.Dispose();
        }

        _streamsAbandoned = !await CompletesAsync(Task.WhenAll(_outputDrained, _inputWritten), StreamGrace);
        _duration = _timeProvider.GetElapsedTime(_startedAt);
        _callbackFailure?.Throw();
        return _process.HasExited ? _process.ExitCode : UnknownExitCode;
    }

    private async Task<bool> CompletesAsync(Task task, TimeSpan limit)
    {
        try
        {
            await task.WaitAsync(limit, _timeProvider);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    /// <summary>The first exception stops the process and is rethrown by <see cref="Completion"/>.</summary>
    private void DeliverLine(string line)
    {
        if (_callbackFailure is not null || _streamsAbandoned)
        {
            return;
        }

        try
        {
            _onOutputLine?.Invoke(line);
        }
        catch (Exception exception)
        {
            _callbackFailure = ExceptionDispatchInfo.Capture(exception);
            _stop.TrySetResult(StopReason.CallbackFailed);
        }
    }

    private void TerminateTree()
    {
        KillTree(_process);
        _job.Terminate();
    }

    private static void AssignToJob(Process process, JobObject job)
    {
        if (job.TryAssign(process.SafeHandle))
        {
            return;
        }

        // Windows also refuses a process that is just ending. Any other process must not run outside a job.
        if (!process.WaitForExit(TimeSpan.FromSeconds(1)))
        {
            KillTree(process);
            throw new InvalidOperationException("The process could not be placed in a job object.");
        }
    }

    private static void KillTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException
            or Win32Exception
            or AggregateException
            or NotSupportedException)
        {
            // Part of the tree has already ended. The job object ends the rest.
        }
    }

    private static Task StartInput(Stream input, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            WriteInput(input, []);
            return Task.CompletedTask;
        }

        // The child may write output before it reads its input, so this must not block the readers.
        return RunOnThread(() => WriteInput(input, Encoding.UTF8.GetBytes(text)));
    }

    private static void WriteInput(Stream input, byte[] content)
    {
        try
        {
            using (input)
            {
                input.Write(content);
            }
        }
        catch (IOException)
        {
            // The child ended or closed its input without reading everything. Its exit code tells whether that matters.
        }
    }

    private static Task RunOnThread(Action action) =>
        Task.Factory.StartNew(
            action,
            CancellationToken.None,
            TaskCreationOptions.LongRunning | TaskCreationOptions.DenyChildAttach,
            TaskScheduler.Default);

    private static TimeSpan ToTimerDelay(TimeSpan timeout) =>
        timeout > MaximumTimer ? Timeout.InfiniteTimeSpan : timeout;
}
