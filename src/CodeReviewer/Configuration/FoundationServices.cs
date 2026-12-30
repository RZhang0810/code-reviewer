using CodeReviewer.Processes;
using CodeReviewer.Secrets;

namespace CodeReviewer.Configuration;

public static class FoundationServices
{
    /// <summary>Registers settings, paths, secrets, processes, signals, the clock and the host identity.</summary>
    public static IServiceCollection AddFoundation(
        this IServiceCollection services,
        AppPaths paths,
        ReviewerSettings settings)
    {
        services.AddSingleton(paths);
        services.AddSingleton(settings);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<HostIdentity>();
        services.AddSingleton<InboxSignal>();
        services.AddSingleton<JobSignal>();

        services.AddSingleton<ISettingsStore, SettingsStore>();
        services.AddSingleton<IProjectRegistry, ProjectRegistry>();

        services.AddSingleton<KnownSecrets>();
        services.AddSingleton<ISecretRedactor, SecretRedactor>();
        services.AddSingleton<ISecretStore, DpapiSecretStore>();

        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton<IToolLocator, ToolLocator>();
        return services;
    }
}
