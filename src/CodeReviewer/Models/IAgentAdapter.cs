using CodeReviewer.Processes;

namespace CodeReviewer.Models;

/// <summary>Everything that is specific to one CLI: its arguments, environment, input, events and readiness checks.</summary>
internal interface IAgentAdapter
{
    AgentCli Cli { get; }

    /// <summary>Name for <see cref="IToolLocator"/>.</summary>
    string ToolName { get; }

    /// <summary>The CLI's own name for unattended full access.</summary>
    string AccessMode { get; }

    /// <summary>Returns why this CLI cannot run with the profile, or null.</summary>
    string? FindProfileProblem(string profileDirectory);

    /// <summary>Returns why this CLI cannot run the invocation, or null.</summary>
    AgentFailure? FindProblem(AgentInvocation invocation);

    IReadOnlyList<string> CreateArguments(AgentInvocation invocation);

    string CreateInput(string prompt);

    IReadOnlyDictionary<string, string?> CreateEnvironment(string profileDirectory);

    AgentEventReader CreateReader();

    /// <summary>Arguments of a command that shows the sign-in state without a model call.</summary>
    IReadOnlyList<string> SignInArguments { get; }

    bool IsSignedIn(ProcessResult result);

    /// <summary>Arguments of a command that lists the models without a model call, or null when there is none.</summary>
    IReadOnlyList<string>? ModelListArguments { get; }

    /// <summary>Reads the output of <see cref="ModelListArguments"/>. Returns null when it has an unknown format.</summary>
    IReadOnlyList<AgentModelInfo>? ReadModels(string output);
}
