namespace CodeReviewer.Webhooks;

public static class WebhookServices
{
    public static IServiceCollection AddWebhooks(this IServiceCollection services)
    {
        services.AddSingleton<DeliveryAuthenticator>();
        services.AddSingleton<GitLabEventParser>();
        services.AddSingleton<WebhookEndpoint>();
        return services;
    }

    /// <summary>Maps only the webhook routes. Nothing else may be reachable through the forwarded listener.</summary>
    public static IEndpointRouteBuilder MapGitLabWebhooks(this IEndpointRouteBuilder endpoints)
    {
        WebhookEndpoint endpoint = endpoints.ServiceProvider.GetRequiredService<WebhookEndpoint>();
        ReviewerSettings settings = endpoints.ServiceProvider.GetRequiredService<ReviewerSettings>();
        string path = settings.Webhook.Path.TrimEnd('/');
        RequestDelegate handler = endpoint.HandleAsync;

        // Routing answers other methods on these paths with 405 and every other path with 404.
        endpoints.MapPost(path, handler);
        endpoints.MapPost($"{path}/{{{WebhookEndpoint.RouteKeyParameter}}}", handler);
        return endpoints;
    }
}
