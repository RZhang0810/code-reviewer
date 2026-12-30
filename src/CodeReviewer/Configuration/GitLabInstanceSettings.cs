namespace CodeReviewer.Configuration;

public sealed class GitLabInstanceSettings
{
    /// <summary>Full HTTPS origin, including any port and installation subpath.</summary>
    public string BaseUrl { get; set; } = string.Empty;
}
