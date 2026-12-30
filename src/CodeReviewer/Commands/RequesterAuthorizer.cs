using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.Commands;

/// <summary>Checks the comment's author against the allowed user IDs and the current role on the project.</summary>
internal sealed class RequesterAuthorizer(TimeProvider time)
{
    private const string ActiveState = "active";

    /// <summary>
    /// Returns false only when GitLab clearly says that the author may not use the bot. Throws when GitLab fails or
    /// its answer is incomplete, because missing data must lead neither to an accepted command nor to a refusal.
    /// </summary>
    public async Task<bool> IsAllowedAsync(
        ProjectContext project,
        IGitLabClient client,
        GitLabUser author,
        CancellationToken cancellationToken)
    {
        if (!project.AllowedRequesterIds.Contains(author.Id))
        {
            return false;
        }

        GitLabMember? member = await client.GetMemberAsync(author.Id, cancellationToken);
        if (member is null)
        {
            return false;
        }

        if (member.Id != author.Id || string.IsNullOrEmpty(member.State))
        {
            throw new CommandNotReadyException("GitLab returned incomplete membership data for the requester.");
        }

        return string.Equals(member.State, ActiveState, StringComparison.OrdinalIgnoreCase)
            && !IsExpired(member)
            && member.AccessLevel >= project.MinimumAccessLevel;
    }

    /// <summary>GitLab ends a membership at the start of its expiry date, in UTC.</summary>
    private bool IsExpired(GitLabMember member) =>
        member.ExpiresAt is DateOnly expiry && expiry <= DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
}
