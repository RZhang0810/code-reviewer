using CodeReviewer.Persistence;

namespace CodeReviewer.Commands;

/// <summary>Authorizes and carries out one stored command. It runs off the HTTP request path.</summary>
public interface ICommandProcessor
{
    /// <summary>
    /// Re-reads the note and merge request, checks the requester, interprets the command, and answers it or schedules a
    /// review. Safe to repeat for the same entry. Returns a short local result, or null to defer a question without
    /// charging a failure. Throws for transient failures so that the caller can defer the entry with backoff.
    /// </summary>
    Task<string?> ProcessAsync(ProjectContext project, InboxEntry entry, CancellationToken cancellationToken);
}
