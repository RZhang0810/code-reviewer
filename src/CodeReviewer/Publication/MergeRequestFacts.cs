using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.Publication;

/// <summary>A snapshot together with the GitLab records it was built from.</summary>
/// <param name="Snapshot">Current facts used for the recommendation.</param>
/// <param name="MergeRequest">Merge request from GitLab.</param>
/// <param name="Settings">The project's merge settings, or null when they could not be read.</param>
/// <param name="DiscussionsResolvedByPeople">
/// IDs of threads fully resolved by a person where no finding reply from this reviewer still names the bot as
/// its resolver. Empty when discussions could not be read.
/// </param>
/// <param name="ApprovedByBot">Null when GitLab did not provide the full list of approvers.</param>
internal sealed record MergeRequestFacts(
    MergeRequestSnapshot Snapshot,
    GitLabMergeRequest MergeRequest,
    GitLabProject? Settings,
    IReadOnlySet<string> DiscussionsResolvedByPeople,
    bool? ApprovedByBot);
