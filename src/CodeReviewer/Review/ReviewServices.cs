namespace CodeReviewer.Review;

public static class ReviewServices
{
    /// <summary>Registers the review pipeline and its stages. They keep no state between jobs.</summary>
    public static IServiceCollection AddReview(this IServiceCollection services)
    {
        services.AddSingleton<AgentTurns>();
        services.AddSingleton<CheckoutGuard>();
        services.AddSingleton<CiFailureReader>();
        services.AddSingleton<CurrentRevisionGuard>();
        services.AddSingleton<JobDiagnostics>();
        services.AddSingleton<JobProgress>();
        services.AddSingleton<OutcomeBuilder>();
        services.AddSingleton<RecheckStage>();
        services.AddSingleton<ResultPublisher>();
        services.AddSingleton<ReviewerStage>();
        services.AddSingleton<VerifierStage>();
        services.AddSingleton<IReviewPipeline, ReviewPipeline>();
        return services;
    }
}
