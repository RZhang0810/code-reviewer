namespace CodeReviewer.Diagnostics;

/// <summary>Whether builds can run, and the resources of the Docker host.</summary>
/// <param name="Problem">Why builds cannot run, without local paths or image names. Null when they can.</param>
internal sealed record DockerStatus(string? Problem, int Cpus, long MemoryMegabytes, string ImageId)
{
    public bool Usable => Problem is null;

    public static DockerStatus Unusable(string problem) => new(problem, 0, 0, string.Empty);
}
