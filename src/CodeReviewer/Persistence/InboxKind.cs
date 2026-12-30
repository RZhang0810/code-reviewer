namespace CodeReviewer.Persistence;

public enum InboxKind
{
    /// <summary>A new merge request comment that may contain a command.</summary>
    Command,

    /// <summary>A merge request, approval, discussion or pipeline change that may affect an existing summary.</summary>
    Refresh
}
