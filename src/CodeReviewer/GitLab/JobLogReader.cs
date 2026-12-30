using System.Net.Mime;

namespace CodeReviewer.GitLab;

/// <summary>Reads the end of a job log, from GitLab itself or from the object storage it redirects to.</summary>
internal sealed class JobLogReader(IHttpClientFactory httpClientFactory)
{
    private const int ChunkBytes = 81920;

    /// <summary>
    /// Returns the cleaned end of the log, or null when it is not available. Follows at most one redirect, over HTTPS
    /// only, with a client that never sends the project token.
    /// </summary>
    public async Task<string?> ReadAsync(
        HttpResponseMessage response,
        Uri gitLabBaseUrl,
        int maximumBytes,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return await ReadTailAsync(response.Content, maximumBytes, cancellationToken);
        }

        Uri? target = FindDownloadTarget(response, gitLabBaseUrl);
        if (target is null)
        {
            return null;
        }

        HttpClient client = httpClientFactory.CreateClient(GitLabHttpClients.Storage);
        using HttpResponseMessage download =
            await client.GetAsync(target, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        return download.IsSuccessStatusCode && !IsWebPage(download)
            ? await ReadTailAsync(download.Content, maximumBytes, cancellationToken)
            : null;
    }

    private static Uri? FindDownloadTarget(HttpResponseMessage response, Uri gitLabBaseUrl)
    {
        if (response.Headers.Location is not { IsAbsoluteUri: true } location)
        {
            return null;
        }

        // A redirect back to GitLab itself leads to a sign-in page, not to stored log data.
        bool isStorage = location.Scheme == Uri.UriSchemeHttps
            && location.UserInfo.Length == 0
            && !gitLabBaseUrl.IsBaseOf(location);
        return isStorage ? location : null;
    }

    private static bool IsWebPage(HttpResponseMessage response) => string.Equals(
        response.Content.Headers.ContentType?.MediaType,
        MediaTypeNames.Text.Html,
        StringComparison.OrdinalIgnoreCase);

    private static async Task<string> ReadTailAsync(
        HttpContent content,
        int maximumBytes,
        CancellationToken cancellationToken)
    {
        TailBuffer tail = new(maximumBytes);
        await using Stream stream = await content.ReadAsStreamAsync(cancellationToken);
        byte[] chunk = new byte[ChunkBytes];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            tail.Append(chunk.AsSpan(0, read));
        }

        return JobLogText.Clean(tail.ToArray(), tail.IsTruncated);
    }
}
