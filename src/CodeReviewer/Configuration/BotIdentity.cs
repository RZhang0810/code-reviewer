namespace CodeReviewer.Configuration;

/// <summary>The project bot as reported by <c>GET /api/v4/user</c>.</summary>
public sealed record BotIdentity(long UserId, string Username);
