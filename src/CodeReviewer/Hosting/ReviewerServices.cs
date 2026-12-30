using CodeReviewer.Checkout;
using CodeReviewer.Cli;
using CodeReviewer.Commands;
using CodeReviewer.Dashboard;
using CodeReviewer.Diagnostics;
using CodeReviewer.GitLab;
using CodeReviewer.Menu;
using CodeReviewer.Merging;
using CodeReviewer.Models;
using CodeReviewer.Persistence;
using CodeReviewer.Publication;
using CodeReviewer.Recovery;
using CodeReviewer.Review;
using CodeReviewer.Tunnel;
using CodeReviewer.Webhooks;

namespace CodeReviewer.Hosting;

internal static class ReviewerServices
{
    /// <summary>Registers every module. The host and the console commands use the same registrations.</summary>
    public static IServiceCollection AddReviewer(
        this IServiceCollection services,
        AppPaths paths,
        ReviewerSettings settings)
    {
        services.AddFoundation(paths, settings);
        services.AddPersistence();
        services.AddGitLab();
        services.AddWebhooks();
        services.AddTunnel();
        services.AddCommands();
        services.AddCheckout();
        services.AddDiagnostics();
        services.AddAgents();
        services.AddPreparation();
        services.AddReview();
        services.AddPublication();
        services.AddRecovery();
        services.AddMerging();
        AddConsole(services);
        return services;
    }

    /// <summary>Builds the container of a console command. Hosted services are registered but never started.</summary>
    public static ServiceProvider CreateForCommands(AppPaths paths, ReviewerSettings settings)
    {
        ServiceCollection services = new();
        services.AddReviewer(paths, settings);
        services.AddCommandLogging(paths);
        return services.BuildServiceProvider();
    }

    private static void AddConsole(IServiceCollection services)
    {
        services.AddSingleton<IConsolePrompt, ConsolePrompt>();
        services.AddSingleton<CommandRouter>();
        services.AddSingleton<ProjectSetup>();
        services.AddSingleton<ProjectVerifier>();
        services.AddSingleton<SetupChecks>();
        services.AddSingleton<ToolChecks>();
        services.AddSingleton<GitLabChecks>();
        services.AddSingleton<ICliCommand, RunCommand>();
        services.AddSingleton<ICliCommand, DoctorCommand>();
        services.AddSingleton<ICliCommand, ProjectsCommand>();
        services.AddSingleton<ICliCommand, ServiceCommand>();
        services.AddSingleton<ICliCommand, HelpCommand>();
        services.AddSingleton<ICliCommand, MenuCommand>();
        services.AddSingleton<SetupOverviewReader>();
        services.AddSingleton<LogBuffer>();
        services.AddSingleton<LogNames>();
        services.AddSingleton<ActivityFeed>();
        services.AddSingleton<DashboardReader>();
        services.AddSingleton<DashboardScreen>();
    }
}
