using CodeReviewer.Cli;

namespace CodeReviewer.Tunnel;

public static class TunnelServices
{
    public static IServiceCollection AddTunnel(this IServiceCollection services)
    {
        services.AddSingleton<TunnelSupervisor>();
        services.AddSingleton<ITunnelStatus>(provider => provider.GetRequiredService<TunnelSupervisor>());
        services.AddHostedService(provider => provider.GetRequiredService<TunnelSupervisor>());
        services.AddSingleton<ICliCommand, TunnelCommand>();
        return services;
    }
}
