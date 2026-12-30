namespace CodeReviewer.Persistence;

/// <summary>A leased event. Only a command already interpreted as a question has <see cref="HoldsOrder"/> false.</summary>
public sealed record InboxEntry(long Id, NewInboxEntry Data, int Attempts, DateTimeOffset ReceivedAt, bool HoldsOrder)
{
    public MergeRequestKey? MergeRequest => Data.MergeRequestIid is long iid
        ? new MergeRequestKey(Data.Project.InstanceKey, Data.Project.ProjectId, iid)
        : null;
}
