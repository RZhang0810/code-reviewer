using CodeReviewer.Cli;

namespace CodeReviewer.Models;

public static class AgentServices
{
    public static IServiceCollection AddAgents(this IServiceCollection services)
    {
        services.AddSingleton<IAgentAdapter, AgyAdapter>();
        services.AddSingleton<IAgentAdapter, ClaudeAdapter>();
        services.AddSingleton<IAgentAdapter, CodexAdapter>();
        services.AddSingleton<AgentTurnExecutor>();
        services.AddSingleton<AgentActivity>();
        services.AddSingleton<IAgentRunner, AgentRunner>();
        services.AddSingleton<IAgentInspector, AgentInspector>();
        services.AddSingleton<ICliCommand, SessionsCommand>();
        return services;
    }
}
