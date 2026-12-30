using System.Globalization;

namespace CodeReviewer.Cli;

/// <summary>Asks for the settings of a new project. Each question repeats until the answer can be used.</summary>
internal static class ProjectQuestions
{
    private const string FirstInstanceKey = "main";

    /// <summary>Adds the instance to the settings when it is new.</summary>
    public static string AskInstance(IConsolePrompt prompt, ReviewerSettings settings)
    {
        string? suggestion = settings.Instances.Count == 0 ? FirstInstanceKey : settings.Instances.Keys.First();
        if (settings.Instances.Count > 0)
        {
            Console.WriteLine($"Configured GitLab instances: {string.Join(", ", settings.Instances.Keys)}");
        }

        while (true)
        {
            string key = prompt.ReadLine("Instance key", suggestion);
            if (!SafeName.IsValid(key))
            {
                Console.WriteLine(SafeName.Rule);
                continue;
            }

            if (settings.Instances.ContainsKey(key))
            {
                return key;
            }

            if (settings.Instances.Keys.Contains(key, StringComparer.OrdinalIgnoreCase))
            {
                Console.WriteLine("Use the exact spelling of the configured key or choose a different key.");
                continue;
            }

            settings.Instances.Add(key, new GitLabInstanceSettings { BaseUrl = AskBaseUrl(prompt) });
            return key;
        }
    }

    public static long AskProjectId(IConsolePrompt prompt)
    {
        while (true)
        {
            if (TryReadId(prompt.ReadLine("Numeric GitLab project ID"), out long id))
            {
                return id;
            }

            Console.WriteLine("Enter the number that GitLab shows as the project ID.");
        }
    }

    /// <summary>Returns null when the answer equals the defaults, so a later change of the defaults applies as well.</summary>
    public static List<long>? AskRequesters(IConsolePrompt prompt, ProjectDefaults defaults)
    {
        string? suggestion = defaults.AllowedRequesterIds.Count == 0
            ? null
            : string.Join(", ", defaults.AllowedRequesterIds);
        while (true)
        {
            string answer = prompt.ReadLine("GitLab user IDs that may use the bot, separated by commas", suggestion);
            if (TryReadIds(answer, out List<long> ids))
            {
                return ids.ToHashSet().SetEquals(defaults.AllowedRequesterIds) ? null : ids;
            }

            Console.WriteLine("Enter at least one numeric user ID. Nobody else can use the bot.");
        }
    }

    public static CiPolicy AskCiPolicy(IConsolePrompt prompt, ProjectDefaults defaults) =>
        prompt.Confirm("Require a successful pipeline before a review can say Ready?", defaults.Ci == CiPolicy.Required)
            ? CiPolicy.Required
            : CiPolicy.NotRequired;

    private static string AskBaseUrl(IConsolePrompt prompt)
    {
        while (true)
        {
            string answer = prompt.ReadLine("GitLab address, such as https://gitlab.example.com");
            if (Uri.TryCreate(answer, UriKind.Absolute, out Uri? url) && url.Scheme == Uri.UriSchemeHttps)
            {
                return answer;
            }

            Console.WriteLine("Enter the full https address with its port and installation subpath, if it has them.");
        }
    }

    private static bool TryReadIds(string answer, out List<long> ids)
    {
        ids = [];
        foreach (string part in answer.Split(
            [',', ' ', ';'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!TryReadId(part, out long id))
            {
                return false;
            }

            if (!ids.Contains(id))
            {
                ids.Add(id);
            }
        }

        return ids.Count > 0;
    }

    private static bool TryReadId(string text, out long id) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;
}
