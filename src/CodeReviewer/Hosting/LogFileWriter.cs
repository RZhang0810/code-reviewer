using System.Globalization;
using System.Text;

namespace CodeReviewer.Hosting;

/// <summary>Appends lines to daily files, starts another file when one is full and keeps only the newest files.</summary>
internal sealed class LogFileWriter(string dataDirectory, TimeProvider timeProvider) : IDisposable
{
    private const string FilePattern = "reviewer-*.log";
    private const long MaxFileBytes = 5 * 1024 * 1024;
    private const int MaxFiles = 14;

    private readonly string _directory = Path.Combine(dataDirectory, HostLogging.LogDirectoryName);
    private readonly Lock _gate = new();
    private StreamWriter? _writer;
    private DateOnly _day;
    private bool _disposed;

    public void WriteLine(string line)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                GetWriter().WriteLine(line);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A full disk or a locked file must not stop a review. The next line opens the file again.
                Close();
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Close();
        }
    }

    private StreamWriter GetWriter()
    {
        DateOnly today = DateOnly.FromDateTime(timeProvider.GetLocalNow().DateTime);
        if (_writer is not null && _day == today && _writer.BaseStream.Length < MaxFileBytes)
        {
            return _writer;
        }

        Close();
        // A service can log a startup error before the host acquires its lock.
        PrivateStorage.CreateDirectory(dataDirectory);
        PrivateStorage.CreateDirectory(_directory);
        FileStream stream = new(FindFile(today), FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
        _day = today;
        DeleteOldFiles();
        return _writer;
    }

    private string FindFile(DateOnly day)
    {
        string date = day.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        for (int part = 1; ; part++)
        {
            FileInfo file = new(Path.Combine(_directory, $"reviewer-{date}-{part}.log"));
            if (!file.Exists || file.Length < MaxFileBytes)
            {
                return file.FullName;
            }
        }
    }

    private void DeleteOldFiles()
    {
        IEnumerable<FileInfo> old = new DirectoryInfo(_directory)
            .EnumerateFiles(FilePattern)
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .Skip(MaxFiles)
            .ToList();
        foreach (FileInfo file in old)
        {
            try
            {
                file.Delete();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Another program has the file open. It is deleted when the next file starts.
            }
        }
    }

    private void Close()
    {
        try
        {
            _writer?.Dispose();
        }
        catch (IOException)
        {
            // The rest of the buffer could not be written, for example because the disk is full.
        }

        _writer = null;
    }
}
