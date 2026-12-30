namespace CodeReviewer.Diagnostics;

public static class DiagnosticsServices
{
    public static IServiceCollection AddDiagnostics(this IServiceCollection services)
    {
        services.AddSingleton<DockerEngine>();
        services.AddSingleton<BuildContainer>();
        services.AddSingleton<BuildBaselineCache>();
        services.AddSingleton<DotNetBuildCheck>();
        services.AddSingleton<PowerShellParser>();
        services.AddSingleton<PowerShellSyntaxCheck>();
        services.AddSingleton<IDiagnosticsRunner, DiagnosticsRunner>();
        return services;
    }
}
