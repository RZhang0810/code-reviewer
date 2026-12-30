using CodeReviewer.GitLab;
using CodeReviewer.Persistence;

namespace CodeReviewer.Publication;

/// <summary>A note to deliver, with the way to send it and the way to find it again.</summary>
internal sealed record NoteDraft
{
    public required IGitLabClient Client { get; init; }
    public required MergeRequestKey MergeRequest { get; init; }

    /// <summary>Key of the publication intent, unique within the merge request.</summary>
    public required string Key { get; init; }

    public required PublicationKind Kind { get; init; }
    public required PublicationMarker Marker { get; init; }

    /// <summary>Markdown without the marker.</summary>
    public required string Body { get; init; }

    /// <summary>Sends the complete body once.</summary>
    public required Func<string, CancellationToken, Task<DeliveredNote>> SendAsync { get; init; }

    /// <summary>Finds this bot's note that ends with the given marker.</summary>
    public required Func<string, CancellationToken, Task<DeliveredNote?>> FindAsync { get; init; }
}
