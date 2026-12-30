namespace CodeReviewer.Commands;

public static class CommandServices
{
    public static IServiceCollection AddCommands(this IServiceCollection services)
    {
        services.AddSingleton<RequesterAuthorizer>();
        services.AddSingleton<NoteEditGuard>();
        services.AddSingleton<LocalDetailFilter>();
        services.AddSingleton<DispatcherClient>();
        services.AddSingleton<CommandInterpreter>();
        services.AddSingleton<ReviewAdmission>();
        services.AddSingleton<ReviewAnnouncer>();
        services.AddSingleton<StatusHandler>();
        services.AddSingleton<CancelHandler>();
        services.AddSingleton<SourceAnswerer>();
        services.AddSingleton<QuestionHandler>();
        services.AddSingleton<ICommandProcessor, CommandProcessor>();
        services.AddHostedService<InboxWorker>();
        return services;
    }
}
