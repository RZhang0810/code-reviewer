namespace CodeReviewer.Checkout;

/// <summary>
/// The project's repository URL and its credential for one network command. This is a class and not a record, so the
/// header cannot end up in a log through a generated <c>ToString</c>.
/// </summary>
internal sealed class GitRemote(Uri url, string authorizationHeader)
{
    public string Url { get; } = url.AbsoluteUri;

    /// <summary>
    /// Settings for the child environment. They are scoped to the exact repository URL: Git sends the header nowhere
    /// else, and the most specific URL wins over anything written into the checkout's own configuration.
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, string>> Configuration =>
    [
        new($"http.{Url}.extraHeader", authorizationHeader),
        new($"http.{Url}.sslVerify", "true"),
        new($"http.{Url}.followRedirects", "false")
    ];
}
