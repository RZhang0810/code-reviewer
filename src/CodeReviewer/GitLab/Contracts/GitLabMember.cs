namespace CodeReviewer.GitLab.Contracts;

/// <summary>An effective project membership, including inherited ones.</summary>
public sealed record GitLabMember(long Id, string Username, string? State, int AccessLevel, DateOnly? ExpiresAt);
