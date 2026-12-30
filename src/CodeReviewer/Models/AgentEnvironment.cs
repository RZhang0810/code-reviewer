using System.Collections;

namespace CodeReviewer.Models;

/// <summary>
/// Environment changes shared by all CLIs. The service can be started from a terminal that belongs to another agent
/// session, and API keys or overrides in that environment would replace the signed-in profile, the model or the effort.
/// </summary>
internal static class AgentEnvironment
{
    private static readonly string[] RemovedPrefixes =
    [
        "CLAUDE",
        "ANTHROPIC_",
        "CODEX_",
        "OPENAI_",
        "GEMINI_",
        "GOOGLE_API_KEY",
        "GOOGLE_GEMINI_",
        "GOOGLE_GENAI_",
        "GOOGLE_APPLICATION_CREDENTIALS",
        "ANTIGRAVITY_",
        "AGY_ADC_AUTH",
        "MAX_THINKING_TOKENS",
        "GITLAB",
        "CI_JOB_",
        "NGROK_",
        "CODE_REVIEWER_"
    ];

    /// <summary>
    /// Machine, network and storage settings that change neither identity nor model behavior. The user's own shell has
    /// them too, so sessions stay in the place where a manual resume looks for them.
    /// </summary>
    private static readonly HashSet<string> Kept = new(StringComparer.OrdinalIgnoreCase)
    {
        "CLAUDE_CODE_CERT_STORE",
        "CLAUDE_CODE_CLIENT_CERT",
        "CLAUDE_CODE_CLIENT_KEY",
        "CLAUDE_CODE_CLIENT_KEY_PASSPHRASE",
        "CLAUDE_CODE_GIT_BASH_PATH",
        "CLAUDE_CODE_PROXY_RESOLVES_HOSTS",
        "CLAUDE_CODE_SHELL",
        "CLAUDE_CODE_USE_POWERSHELL_TOOL",
        "CODEX_CA_CERTIFICATE",
        "CODEX_SQLITE_HOME"
    };

    /// <summary>Returns the removals plus the given values. A null value removes a variable.</summary>
    public static Dictionary<string, string?> Create(params ReadOnlySpan<(string Name, string Value)> values)
    {
        Dictionary<string, string?> changes = new(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry variable in Environment.GetEnvironmentVariables())
        {
            string name = (string)variable.Key;
            if (IsRemoved(name))
            {
                changes[name] = null;
            }
        }

        foreach ((string name, string value) in values)
        {
            changes[name] = value;
        }

        return changes;
    }

    private static bool IsRemoved(string name) =>
        !Kept.Contains(name)
        && RemovedPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
}
