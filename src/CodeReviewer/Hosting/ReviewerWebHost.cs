using System.Net;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace CodeReviewer.Hosting;

/// <summary>
/// Builds the web host that receives webhooks. The empty builder reads no environment variables and no configuration
/// files, so variables such as ASPNETCORE_URLS cannot open another address, and it adds no developer pages.
/// </summary>
internal static class ReviewerWebHost
{
    /// <summary>Long enough for workers to end their child processes and put running jobs back into the queue.</summary>
    public static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(30);

    private const int MaxConnections = 100;
    private const int MaxHeaderBytes = 16 * 1024;
    private const int MaxHeaderCount = 64;
    private const int MaxRequestLineBytes = 4 * 1024;
    private static readonly TimeSpan HeadersTimeout = TimeSpan.FromSeconds(15);

    // Longer than the idle limit of common clients, so a reused connection is not closed just as a delivery arrives.
    private static readonly TimeSpan KeepAliveTimeout = TimeSpan.FromMinutes(2);

    public static WebApplication Create(AppPaths paths, ReviewerSettings settings, HostDisplay display)
    {
        WebApplicationBuilder builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions
        {
            // A service starts in the Windows system directory, so nothing may depend on the working directory.
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = Environments.Production
        });
        builder.WebHost
            .UseKestrelCore()
            .ConfigureKestrel(options => ConfigureKestrel(options, settings.Webhook));

        // Host names are not filtered. Every delivery is authenticated, nothing here serves a browser, and a tunnel
        // that rewrites the Host header would otherwise lose deliveries.
        builder.Services.AddRouting();
        builder.Services.AddWindowsService(options => options.ServiceName = HostLogging.EventSource);
        builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = ShutdownTimeout);
        builder.Services.Configure<ConsoleLifetimeOptions>(options => options.SuppressStatusMessages = true);
        builder.Services.AddReviewer(paths, settings);

        // Last, because it replaces the event log provider that the Windows service support adds.
        builder.Services.AddHostLogging(paths, display);
        return builder.Build();
    }

    private static void ConfigureKestrel(KestrelServerOptions options, WebhookSettings webhook)
    {
        options.AddServerHeader = false;
        options.Listen(IPAddress.Loopback, webhook.Port, listener => listener.Protocols = HttpProtocols.Http1);
        options.Limits.MaxRequestBodySize = webhook.MaxBodyBytes;
        options.Limits.MaxConcurrentConnections = MaxConnections;
        options.Limits.MaxConcurrentUpgradedConnections = 0;
        options.Limits.MaxRequestHeadersTotalSize = MaxHeaderBytes;
        options.Limits.MaxRequestHeaderCount = MaxHeaderCount;
        options.Limits.MaxRequestLineSize = MaxRequestLineBytes;
        options.Limits.RequestHeadersTimeout = HeadersTimeout;
        options.Limits.KeepAliveTimeout = KeepAliveTimeout;
    }
}
