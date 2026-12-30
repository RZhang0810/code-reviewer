using System.Net;

namespace CodeReviewer.GitLab;

public static class GitLabServices
{
    private const string UserAgent = "CodeReviewer";
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ConnectionLifetime = TimeSpan.FromMinutes(10);

    public static IServiceCollection AddGitLab(this IServiceCollection services)
    {
        AddNamedClient(services, GitLabHttpClients.Api);
        AddNamedClient(services, GitLabHttpClients.Storage);
        services.AddSingleton<GitLabErrorMapper>();
        services.AddSingleton<JobLogReader>();
        services.AddSingleton<IGitLabClientFactory, GitLabClientFactory>();
        services.AddSingleton<IProjectActivator, ProjectActivator>();
        return services;
    }

    private static void AddNamedClient(IServiceCollection services, string name)
    {
        // The default loggers write full URLs and can write headers, so they are removed. GitLabConnection logs instead.
        services.AddHttpClient(name, ConfigureClient)
            .ConfigurePrimaryHttpMessageHandler(CreateHandler)
            .RemoveAllLoggers();
    }

    private static void ConfigureClient(HttpClient client)
    {
        // GitLabConnection applies a deadline that also covers reading the body, which this property would not.
        client.Timeout = Timeout.InfiniteTimeSpan;
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
    }

    private static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = ConnectTimeout,
        PooledConnectionLifetime = ConnectionLifetime
    };
}
