namespace CodeReviewer.Merging;

public static class MergingServices
{
    public static IServiceCollection AddMerging(this IServiceCollection services)
    {
        services.AddSingleton<MergeQueue>();
        services.AddSingleton<MergeStatusBoard>();
        services.AddSingleton<FinalCheck>();
        services.AddSingleton<MergeCoordinator>();
        services.AddHostedService<MergeWorker>();
        return services;
    }
}
