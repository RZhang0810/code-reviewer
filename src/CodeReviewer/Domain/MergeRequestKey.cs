namespace CodeReviewer.Domain;

/// <summary>Stable identity of a merge request. <see cref="Iid"/> is the project-scoped MR number.</summary>
public readonly record struct MergeRequestKey(string InstanceKey, long ProjectId, long Iid)
{
    public ProjectKey Project => new(InstanceKey, ProjectId);

    public override string ToString() => $"{InstanceKey}/{ProjectId}!{Iid}";
}
