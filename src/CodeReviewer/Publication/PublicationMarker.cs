namespace CodeReviewer.Publication;

/// <summary>
/// Hidden HTML comment that ends every note of this reviewer. Together with the bot's author ID it identifies the note
/// after an unclear response. Published untrusted text cannot forge one, because only the last line of a note counts
/// and the application always writes that line itself.
/// </summary>
internal sealed record PublicationMarker(string Text)
{
    private const string Prefix = "<!-- code-reviewer:v1:";
    private const string Suffix = " -->";
    private const string FindingReplyType = "finding-reply";
    private const string ResolvingReplyType = "finding-resolve";

    public static PublicationMarker Summary(MergeRequestKey mergeRequest) => Create("summary", mergeRequest);

    public static PublicationMarker Finding(MergeRequestKey mergeRequest, string issueId) =>
        Create("finding", mergeRequest, issueId);

    /// <summary>
    /// Marks a reply in a finding's thread. A reply that announces the resolution of the thread has its own type, so a
    /// thread that is open again afterwards can be recognized as reopened by a person.
    /// </summary>
    public static PublicationMarker FindingReply(MergeRequestKey mergeRequest, string issueId, Guid jobId, bool resolves) =>
        Create(resolves ? ResolvingReplyType : FindingReplyType, mergeRequest, issueId, jobId.ToString("N"));

    public static PublicationMarker CommandReply(MergeRequestKey mergeRequest, long noteId, string purpose) =>
        Create("reply", mergeRequest, noteId.ToString(), purpose);

    public static bool IsLast(string body, string marker) =>
        string.Equals(ReadLast(body), marker, StringComparison.Ordinal);

    /// <summary>Matches finding replies on this merge request except those announcing a resolution.</summary>
    public static bool IsFindingReply(string body, MergeRequestKey mergeRequest) =>
        ReadLast(body)?.StartsWith($"{Prefix}{Join(FindingReplyType, mergeRequest)}:", StringComparison.Ordinal) == true;

    /// <summary>True for a reply of any other job that announced the resolution of this finding's thread.</summary>
    public static bool IsEarlierResolution(string body, MergeRequestKey mergeRequest, string issueId, Guid jobId)
    {
        string? marker = ReadLast(body);
        string start = $"{Prefix}{Join(ResolvingReplyType, mergeRequest, issueId)}:";
        return marker is not null
            && marker.StartsWith(start, StringComparison.Ordinal)
            && !IsLast(body, FindingReply(mergeRequest, issueId, jobId, resolves: true).Text);
    }

    private static string? ReadLast(string body)
    {
        string trimmed = body.TrimEnd();
        string lastLine = trimmed[(trimmed.LastIndexOf('\n') + 1)..];
        return lastLine.StartsWith(Prefix, StringComparison.Ordinal) && lastLine.EndsWith(Suffix, StringComparison.Ordinal)
            ? lastLine
            : null;
    }

    private static PublicationMarker Create(string type, MergeRequestKey mergeRequest, params string[] key) =>
        new($"{Prefix}{Join(type, mergeRequest, key)}{Suffix}");

    private static string Join(string type, MergeRequestKey mergeRequest, params string[] key)
    {
        string[] parts =
        [
            type,
            mergeRequest.InstanceKey,
            mergeRequest.ProjectId.ToString(),
            mergeRequest.Iid.ToString(),
            .. key
        ];
        return string.Join(':', parts.Select(Escape));
    }

    /// <summary>Keeps separators unambiguous and never produces a double hyphen, which could end the comment early.</summary>
    private static string Escape(string part) =>
        Uri.EscapeDataString(part).Replace("--", "%2D%2D", StringComparison.Ordinal);
}
