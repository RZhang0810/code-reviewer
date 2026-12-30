namespace CodeReviewer.Models;

/// <summary>
/// Private files of one turn, deleted when it ends. A folder left by a crash is reclaimed by its <c>turn-</c> prefix.
/// </summary>
internal sealed class TurnDirectory : IDisposable
{
    private readonly ILogger _logger;
    private readonly string _path;

    public TurnDirectory(string temporaryDirectory, ILogger logger)
    {
        _logger = logger;
        _path = Path.Combine(temporaryDirectory, $"turn-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_path);
    }

    public string SchemaFile => Path.Combine(_path, "schema.json");
    public string LastMessageFile => Path.Combine(_path, "answer.json");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_path, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "Could not delete the temporary turn directory {Directory}.", _path);
        }
    }
}
