using System.Net.NetworkInformation;
using CodeReviewer.Cli;
using CodeReviewer.Secrets;

namespace CodeReviewer.Tunnel;

/// <summary>Shows the tunnel settings and local state, or stores the ngrok domain and authtoken.</summary>
internal sealed class TunnelCommand(
    ISettingsStore settingsStore,
    ISecretStore secrets,
    IConsolePrompt prompt) : ICliCommand
{
    private const int Success = 0;
    private const int Failure = 1;
    private const int InvalidUsage = 2;
    private const int MinAuthtokenLength = 20;
    private const int MaxAuthtokenLength = 256;

    public string Name => "tunnel";

    public IReadOnlyList<string> Usage { get; } =
    [
        "tunnel [status]    Show the ngrok domain, webhook URL, port and local ngrok state.",
        "tunnel configure   Set the ngrok domain and store the authtoken from a hidden prompt."
    ];

    public Task<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string action = arguments.Count == 0 ? "status" : arguments[0].ToLowerInvariant();
        int exitCode = (action, arguments.Count) switch
        {
            ("status", <= 1) => ShowStatus(),
            ("configure", 1) => Configure(cancellationToken),
            _ => ShowUsage()
        };
        return Task.FromResult(exitCode);
    }

    private int ShowStatus()
    {
        ReviewerSettings settings = settingsStore.Load();
        string domain = TunnelDomain.Normalize(settings.Tunnel.Domain);
        bool isValid = TunnelDomain.IsValid(domain);
        IReadOnlyList<int> processes = NgrokProcesses.FindIds();

        WriteField("Supervision", settings.Tunnel.Enabled ? "enabled" : "disabled (Tunnel.Enabled)");
        WriteField("Domain", isValid ? domain : "missing or invalid (Tunnel.Domain)");
        WriteField("Webhook URL", isValid ? CreateWebhookUrl(settings, domain) : "unknown without a domain");
        WriteField(
            "Local port",
            $"{settings.Webhook.Port} ({(IsPortInUse(settings.Webhook.Port) ? "in use" : "free")})");
        WriteField("Authtoken", HasAuthtoken(settings) ? "stored" : "missing (Tunnel.AuthtokenRef)");
        WriteField(
            "ngrok process",
            processes.Count > 0 ? $"running ({string.Join(", ", processes)})" : "not running");
        return Success;
    }

    private int Configure(CancellationToken cancellationToken)
    {
        ReviewerSettings settings = settingsStore.Load();
        TunnelSettings tunnel = settings.Tunnel;
        if (string.IsNullOrWhiteSpace(tunnel.AuthtokenRef))
        {
            tunnel.AuthtokenRef = new TunnelSettings().AuthtokenRef;
        }

        string? currentDomain = string.IsNullOrWhiteSpace(tunnel.Domain) ? null : tunnel.Domain;
        tunnel.Domain = TunnelDomain.Normalize(prompt.ReadLine("ngrok domain", currentDomain));
        if (!TunnelDomain.IsValid(tunnel.Domain))
        {
            return Fail("The domain must be a host name such as reviewer.example.com, without a path. Nothing was saved.");
        }

        if (!tunnel.Enabled)
        {
            tunnel.Enabled = prompt.Confirm("The tunnel is disabled. Enable it?", defaultValue: true);
        }

        bool hasAuthtoken = HasAuthtoken(settings);
        string? authtoken = prompt.ReadSecret(
            hasAuthtoken ? "ngrok authtoken (empty keeps the stored one)" : "ngrok authtoken")?.Trim();
        if (!string.IsNullOrEmpty(authtoken) && !IsPlausibleAuthtoken(authtoken))
        {
            return Fail("The value does not look like an ngrok authtoken. Nothing was saved.");
        }

        List<SettingsProblem> problems = [.. settingsStore.Validate(settings).Where(IsDomainProblem)];
        if (problems.Count > 0)
        {
            return Fail(string.Join(Environment.NewLine, problems.Select(problem => $"{problem.Setting}: {problem.Message}")));
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (!string.IsNullOrEmpty(authtoken))
        {
            secrets.Write(tunnel.AuthtokenRef, authtoken);
            hasAuthtoken = true;
        }

        settingsStore.Save(settings);
        Console.WriteLine($"Saved. Webhook URL: {CreateWebhookUrl(settings, tunnel.Domain)}");
        Console.WriteLine(hasAuthtoken
            ? "Restart the reviewer if it is running."
            : "No authtoken is stored yet, so the tunnel cannot start.");
        return Success;
    }

    /// <summary>Other settings may still be incomplete at this point and must not block the tunnel setup.</summary>
    private static bool IsDomainProblem(SettingsProblem problem) =>
        problem.Project is null && problem.Setting.Equals("Tunnel.Domain", StringComparison.OrdinalIgnoreCase);

    private static bool IsPlausibleAuthtoken(string value) =>
        value.Length is >= MinAuthtokenLength and <= MaxAuthtokenLength
            && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-');

    private bool HasAuthtoken(ReviewerSettings settings) =>
        !string.IsNullOrWhiteSpace(settings.Tunnel.AuthtokenRef) && secrets.Exists(settings.Tunnel.AuthtokenRef);

    private static string CreateWebhookUrl(ReviewerSettings settings, string domain) =>
        $"https://{domain}{settings.Webhook.Path}";

    private static bool IsPortInUse(int port) =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(endpoint => endpoint.Port == port);

    private int ShowUsage()
    {
        foreach (string line in Usage)
        {
            Console.Error.WriteLine(line);
        }

        return InvalidUsage;
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return Failure;
    }

    private static void WriteField(string name, string value) => Console.WriteLine($"{name + ":",-16}{value}");
}
