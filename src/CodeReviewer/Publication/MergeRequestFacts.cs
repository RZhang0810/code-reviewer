using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.Publication;

/// <summary>A snapshot together with the GitLab records it was built from.</summary>
/// <param name="Settings">The project's merge settings, or null when they could not be read.</param>
/// <param name="DiscussionsResolvedByPeople">
/// IDs of threads fully resolved by a person where no finding reply from this reviewer still names the bot as
/// its resolver. Empty when discussions could not be read.
/// </param>
internal sealed record MergeRequestFacts(
    MergeRequestSnapshot Snapshot,
    GitLabMergeRequest MergeRequest,
    GitLabProject? Settings,
    IReadOnlySet<string> DiscussionsResolvedByPeople);
