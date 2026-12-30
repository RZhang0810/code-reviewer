using System.Runtime.CompilerServices;
using System.Text.Json;

namespace CodeReviewer.GitLab;

/// <summary>Reads JSON responses and pages through lists on top of a project connection.</summary>
internal sealed class GitLabJsonApi(GitLabConnection connection)
{
    private const int MaximumResponseBytes = 50 * 1024 * 1024;
    private const int MaximumPages = 500;

    public Task<T> SendAsync<T>(GitLabRequest request, CancellationToken cancellationToken)
        where T : class =>
        connection.SendAsync(
            request,
            (response, token) => ReadJsonAsync<T>(response.Content, token),
            cancellationToken);

    /// <summary>Sends a write whose response body is not needed.</summary>
    public Task ExecuteAsync(GitLabRequest request, CancellationToken cancellationToken) =>
        connection.SendAsync(request, (_, _) => Task.FromResult(true), cancellationToken);

    /// <summary>Reads one item, or returns null when GitLab reports that it does not exist.</summary>
    public async Task<T?> FindAsync<T>(GitLabRequest request, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            return await SendAsync<T>(request, cancellationToken);
        }
        catch (GitLabException exception) when (exception.Failure == GitLabFailure.NotFound)
        {
            return null;
        }
    }

    public async Task<List<T>> ListAsync<T>(GitLabRequest request, CancellationToken cancellationToken)
    {
        List<T> items = [];
        await foreach (IReadOnlyList<T> page in PagesAsync<T>(request, cancellationToken))
        {
            items.AddRange(page);
        }

        return items;
    }

    /// <summary>Returns every page in order. Throws when a list is too long, because a cut list would look complete.</summary>
    public async IAsyncEnumerable<IReadOnlyList<T>> PagesAsync<T>(
        GitLabRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        GitLabRequest? next = request.WithQuery("per_page", PageNavigator.PageSize.ToString());
        for (int count = 0; next is not null; count++)
        {
            if (count == MaximumPages)
            {
                throw new GitLabException(
                    GitLabFailure.Unexpected,
                    $"{request.Operation} returned more than {MaximumPages} pages, which is over the safety limit.");
            }

            GitLabRequest current = next;
            GitLabPage<T> page = await connection.SendAsync(
                current,
                (response, token) => ReadPageAsync<T>(current, response, token),
                cancellationToken);
            yield return page.Items;
            next = page.Next;
        }
    }

    private static async Task<GitLabPage<T>> ReadPageAsync<T>(
        GitLabRequest request,
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        List<T> items = await ReadJsonAsync<List<T>>(response.Content, cancellationToken);
        return new GitLabPage<T>(items, PageNavigator.FindNext(request, response.Headers, items.Count));
    }

    private static async Task<T> ReadJsonAsync<T>(HttpContent content, CancellationToken cancellationToken)
        where T : class
    {
        ReadOnlyMemory<byte> body = await BoundedContent.ReadAsync(content, MaximumResponseBytes, cancellationToken);
        return JsonSerializer.Deserialize<T>(body.Span, GitLabJson.Options)
            ?? throw new JsonException("The response is null.");
    }
}
