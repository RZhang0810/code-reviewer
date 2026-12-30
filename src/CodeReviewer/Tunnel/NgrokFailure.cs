namespace CodeReviewer.Tunnel;

/// <param name="Kind">Decides when the agent may be started again.</param>
/// <param name="Message">Sanitized explanation that names the setting to change.</param>
internal sealed record NgrokFailure(NgrokFailureKind Kind, string Message);
