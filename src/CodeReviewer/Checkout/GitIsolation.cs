using System.Collections;

namespace CodeReviewer.Checkout;

/// <summary>
/// Keeps the account's and the machine's Git setup out of every command. Credential helpers, aliases, hooks, filters
/// and attributes from there do not apply, and settings given here override those in the checkout's configuration.
/// </summary>
internal sealed class GitIsolation(AppPaths paths)
{
    private readonly string _root = Path.Combine(paths.DataDirectory, "git");

    private string EmptyFile => Path.Combine(_root, "empty.config");
    private string HomeDirectory => Path.Combine(_root, "home");

    /// <summary>An empty directory used for hooks and for the repository template.</summary>
    public string EmptyDirectory => Path.Combine(_root, "empty");

    public void EnsureFiles()
    {
        PrivateStorage.CreateDirectory(_root);
        Directory.CreateDirectory(EmptyDirectory);
        Directory.CreateDirectory(HomeDirectory);
        if (!File.Exists(EmptyFile))
        {
            using FileStream stream = new(EmptyFile, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite);
        }
    }

    public IEnumerable<string> CreateConfigurationArguments(string safeDirectory)
    {
        string emptyFile = ToGitPath(EmptyFile);
        string[] settings =
        [
            $"safe.directory={ToGitPath(safeDirectory)}",
            $"core.hooksPath={ToGitPath(EmptyDirectory)}",
            $"core.attributesFile={emptyFile}",
            $"core.excludesFile={emptyFile}",
            "core.askPass=",
            "core.autocrlf=false",
            "core.eol=lf",
            "core.safecrlf=false",
            "core.fscache=true",
            "core.fsmonitor=false",
            "core.longpaths=true",
            "core.protectNTFS=true",
            "core.quotePath=false",
            "core.symlinks=false",
            "color.ui=false",
            "advice.detachedHead=false",
            "credential.helper=",
            "fetch.recurseSubmodules=false",
            // Keeps each fetch as one pack instead of up to a hundred loose files.
            "fetch.unpackLimit=1",
            "filter.lfs.clean=",
            "filter.lfs.process=",
            "filter.lfs.required=false",
            "filter.lfs.smudge=",
            // Several readers share a checkout, so no command may start maintenance in the background.
            "gc.auto=0",
            "maintenance.auto=false",
            // Schannel keeps certificates from the Windows store trusted.
            "http.sslBackend=schannel",
            "init.defaultRefFormat=files",
            "protocol.allow=never",
            "protocol.https.allow=always",
            "protocol.version=2",
            "submodule.recurse=false"
        ];
        return settings.SelectMany(setting => new[] { "-c", setting });
    }

    public Dictionary<string, string?> CreateEnvironment()
    {
        Dictionary<string, string?> environment = new(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry variable in Environment.GetEnvironmentVariables())
        {
            // An inherited GIT_DIR, GIT_TRACE or GIT_SSL_NO_VERIFY would redirect, leak or weaken a command.
            if (variable.Key is string name && name.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase))
            {
                environment[name] = null;
            }
        }

        environment["SSH_ASKPASS"] = null;
        environment["XDG_CONFIG_HOME"] = null;
        environment["LANGUAGE"] = null;

        // Error text is matched in English.
        environment["LC_ALL"] = "C.UTF-8";
        environment["HOME"] = HomeDirectory;
        environment["GCM_INTERACTIVE"] = "never";
        environment["GIT_ALLOW_PROTOCOL"] = "https";
        environment["GIT_ATTR_NOSYSTEM"] = "1";
        environment["GIT_CONFIG_GLOBAL"] = EmptyFile;
        environment["GIT_CONFIG_NOSYSTEM"] = "1";
        environment["GIT_LFS_SKIP_SMUDGE"] = "1";
        environment["GIT_LITERAL_PATHSPECS"] = "1";
        environment["GIT_NO_REPLACE_OBJECTS"] = "1";
        environment["GIT_OPTIONAL_LOCKS"] = "0";
        environment["GIT_TERMINAL_PROMPT"] = "0";
        return environment;
    }

    private static string ToGitPath(string path) => path.Replace('\\', '/');
}
