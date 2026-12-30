namespace CodeReviewer.Domain;

/// <summary>Stable identity of a GitLab project: the configured instance key plus the numeric project ID.</summary>
public readonly record struct ProjectKey(string InstanceKey, long ProjectId)
{
    public override string ToString() => $"{InstanceKey}/{ProjectId}";
}
