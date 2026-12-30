namespace CodeReviewer.Models;

public enum AgentTurnStatus
{
    Succeeded,

    /// <summary>The CLI finished, but its answer is missing or is not a JSON object.</summary>
    InvalidOutput,
    TimedOut,

    /// <summary>The CLI is missing, signed out or refused a requested setting.</summary>
    Unavailable,

    /// <summary>The provider reported a usage limit, overload or connection failure.</summary>
    ProviderFailure,

    /// <summary>The saved session could not be resumed, or the CLI returned no ID or a different one. Never start over.</summary>
    SessionFailure,
    Failed
}
