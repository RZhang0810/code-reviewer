namespace CodeReviewer.Models;

/// <summary>Maps the wording and codes of CLI failures to a status. The first matching rule wins.</summary>
internal static class AgentFailureClassifier
{
    private static readonly (AgentFailure Failure, string[] Phrases)[] Rules =
    [
        (new(AgentTurnStatus.SessionFailure, "The saved session could not be resumed. Use fresh to start new sessions."),
        [
            "no conversation found", "conversation not found", "session not found", "thread not found",
            "no rollout found", "this session was started with", "this session can't continue on your current sign-in",
            "session_held_by_background", "worktree_resume_refused"
        ]),
        (new(AgentTurnStatus.Unavailable, "The CLI refused the requested model."),
        [
            "model_not_found", "modelnotfound", "issue with the selected model", "invalid model selection",
            "not recognized as a known model", "model is not supported", "unknown model", "model does not exist",
            "do not have access to the model"
        ]),
        (new(AgentTurnStatus.Unavailable, "The CLI refused the requested effort."),
        [
            "invalid effort", "unknown --effort", "unsupported --effort", "effort level", "\" effort (available",
            "reasoning.effort", "reasoning_effort"
        ]),
        (new(AgentTurnStatus.Failed, "The provider refused the JSON Schema."),
        [
            "invalid_json_schema", "not a valid json schema", "invalid schema", "invalid json schema",
            "text.format.schema", "response_format"
        ]),
        (new(AgentTurnStatus.InvalidOutput, "The model did not produce an answer that follows the JSON Schema."),
        [
            "error_max_structured_output_retries", "structured_output_retry_exhausted"
        ]),
        (new(AgentTurnStatus.Failed, "The conversation no longer fits into the model's context window."),
        [
            "prompt is too long", "prompt_too_long", "contextwindowexceeded", "context_length_exceeded",
            "context window", "exceeds the maximum length"
        ]),
        (new(AgentTurnStatus.Unavailable, "The CLI is signed out or its sign-in is no longer valid."),
        [
            "not logged in", "not signed in", "run /login", "login expired", "login reached its time limit",
            "failed to authenticate", "authentication required", "authentication_failed", "authentication_error",
            "invalid api key", "oauth_org_not_allowed", "account_on_hold", "unauthorized", "http 401", "status 401",
            "error: 401", "refresh token", "sign in again"
        ]),
        (new(AgentTurnStatus.ProviderFailure, "The provider is overloaded or temporarily unavailable."),
        [
            "overloaded", "high load", "high demand", "at capacity", "server_error", "internalservererror",
            "internal server error", "service unavailable", "temporarily", "http 500", "http 502", "http 503",
            "http 504", "http 529", "status 500", "status 502", "status 503", "status 504", "error: 5"
        ]),
        (new(AgentTurnStatus.ProviderFailure, "The provider reported a usage limit."),
        [
            "usage limit", "usagelimitexceeded", "spend limit", "spendlimitexceeded", "you've hit your",
            "rate_limit", "rate limit", "ratelimitexceeded", "too many requests", "billing_error", "quota",
            "resource_exhausted", "resource exhausted", "http 429", "status 429", "error: 429", "usage credits"
        ]),
        (new(AgentTurnStatus.ProviderFailure, "The connection to the provider failed."),
        [
            "unable to connect", "connection", "disconnected", "error sending request", "econnre", "enotfound",
            "etimedout", "timed out", "network", "dns", "certificate", "no such host"
        ])
    ];

    /// <summary>Returns null when the text matches no known failure.</summary>
    public static AgentFailure? Classify(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return Rules
            .Where(rule => rule.Phrases.Any(phrase => text.Contains(phrase, StringComparison.OrdinalIgnoreCase)))
            .Select(rule => rule.Failure)
            .FirstOrDefault();
    }
}
