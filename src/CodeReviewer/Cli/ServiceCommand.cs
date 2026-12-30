using System.Security.Principal;
using CodeReviewer.Hosting;

namespace CodeReviewer.Cli;

/// <summary>Prints the commands that install the optional Windows service. It runs none of them.</summary>
internal sealed class ServiceCommand(AppPaths paths) : ICliCommand
{
    private const string ExecutableName = "CodeReviewer.exe";
    private const string DisplayName = "GitLab Code Reviewer";

    public string Name => "service";

    public IReadOnlyList<string> Usage { get; } =
        ["service instructions  Print the commands that install the reviewer as a Windows service."];

    public Task<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        if (arguments is not ["instructions"])
        {
            return Task.FromResult(CommandUsage.Reject(this));
        }

        Console.WriteLine(CreateInstructions());
        return Task.FromResult(ExitCodes.Ok);
    }

    private string CreateInstructions()
    {
        string name = Quote(HostLogging.EventSource);
        return $$"""
            Nothing was installed or started. Run these commands yourself in an elevated PowerShell window.

            Install. Windows asks for the password of your account:

              $credential = Get-Credential -UserName {{Quote(GetAccountName())}} -Message 'Password for the reviewer service'
              New-Service -Name {{name}} -DisplayName {{Quote(DisplayName)}} -StartupType Automatic -Credential $credential -BinaryPathName {{Quote(CreateCommandLine())}}
              if (-not [System.Diagnostics.EventLog]::SourceExists({{name}})) { [System.Diagnostics.EventLog]::CreateEventSource({{name}}, 'Application') }

            Start, stop and remove:

              Start-Service -Name {{name}}
              Stop-Service -Name {{name}}
              sc.exe delete {{name}}

            The account needs the right "Log on as a service". If the start fails with a logon error, open the service in
            services.msc, enter the account and password on the Log On tab and save. Windows then grants the right.

            The service must run under this account with its user profile loaded, because DPAPI protects the stored tokens
            for this account and the model CLIs keep their sign-in in this profile. Windows loads the profile by default
            for a service that logs on with a user account. PowerShell functions and changes to a console's PATH do not
            reach a service, so set 'executables' in settings.json when a tool is not found.

            Do not use 'run' in a console while the service runs. The service writes its log to:
              {{Path.Combine(paths.DataDirectory, HostLogging.LogDirectoryName)}}
            """;
    }

    /// <summary>The service needs its own data directory argument, because it does not see variables of this console.</summary>
    private string CreateCommandLine()
    {
        string executable = Path.Combine(AppContext.BaseDirectory, ExecutableName);
        return $"{QuoteArgument(executable)} {CommandLine.DataDirectoryOption} {QuoteArgument(paths.DataDirectory)} run";
    }

    private static string GetAccountName()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return identity.Name;
    }

    /// <summary>A backslash before the closing quote would escape it, for example after a drive root.</summary>
    private static string QuoteArgument(string path) => path.EndsWith('\\') ? $"\"{path}\\\"" : $"\"{path}\"";

    /// <summary>PowerShell also ends a single-quoted string at typographic quotes, so all of them are doubled.</summary>
    private static string Quote(string value) =>
        $"'{string.Concat(value.Select(character => IsSingleQuote(character) ? $"{character}{character}" : $"{character}"))}'";

    private static bool IsSingleQuote(char character) => character is '\'' or '\u2018' or '\u2019' or '\u201A' or '\u201B';
}
