namespace CodeReviewer.Checkout;

public static class CheckoutServices
{
    /// <summary>Registers pinned checkouts and read access to their source.</summary>
    public static IServiceCollection AddCheckout(this IServiceCollection services)
    {
        services.AddSingleton<GitRunner>();
        services.AddSingleton<SourceArchive>();
        services.AddSingleton<RevisionFetcher>();
        services.AddSingleton<WorkingTreeVerifier>();
        services.AddSingleton<InterruptedCheckout>();
        services.AddSingleton<CheckoutRecords>();
        services.AddSingleton<CheckoutRefresher>();
        services.AddSingleton<ICheckoutManager, CheckoutManager>();
        services.AddSingleton<ISourceInspector, SourceInspector>();
        return services;
    }
}
