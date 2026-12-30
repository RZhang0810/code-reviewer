using System.Globalization;
using System.Text.RegularExpressions;

namespace CodeReviewer.GitLab;

/// <summary>
/// One REST request or GraphQL query under the configured installation path. Route values are escaped here.
/// </summary>
internal sealed partial record GitLabRequest
{
    private string ApiRoot { get; init; } = "api/v4/";

    private GitLabRequest(HttpMethod method, FormattableString route, object? body)
    {
        Method = method;
        Body = body;
        Operation = $"{method.Method} /{PlaceholderPattern().Replace(route.Format, ":id")}";
        Path = string.Format(
            CultureInfo.InvariantCulture,
            route.Format,
            [.. route.GetArguments().Select(EscapeSegment)]);
    }

    public HttpMethod Method { get; }

    /// <summary>Method and route with placeholders, without values or query. Safe for logs and error messages.</summary>
    public string Operation { get; }

    public string Path { get; }

    /// <summary>Sent as JSON when set.</summary>
    public object? Body { get; }

    public IReadOnlyList<KeyValuePair<string, string>> Query { get; private init; } = [];

    /// <summary>Lets the response reader handle a redirect instead of failing. Used only for job logs.</summary>
    public bool AllowsRedirect { get; init; }

    public bool IsRead => Method == HttpMethod.Get;

    public static GitLabRequest Get(FormattableString route) => new(HttpMethod.Get, route, body: null);

    public static GitLabRequest GraphQL(string query) => new(HttpMethod.Get, $"graphql", body: null)
    {
        ApiRoot = "api/",
        Query = [new("query", query)]
    };

    public static GitLabRequest Post(FormattableString route, object body) => new(HttpMethod.Post, route, body);

    public static GitLabRequest Put(FormattableString route, object body) => new(HttpMethod.Put, route, body);

    public static GitLabRequest Delete(FormattableString route) => new(HttpMethod.Delete, route, body: null);

    /// <summary>Returns a copy with one query value set or replaced.</summary>
    public GitLabRequest WithQuery(string name, string value) =>
        this with { Query = [.. Query.Where(pair => pair.Key != name), new(name, value)] };

    public string? FindQuery(string name) => Query.FirstOrDefault(pair => pair.Key == name).Value;

    public Uri ToUri(Uri baseUrl)
    {
        string query = string.Join('&', Query.Select(pair => $"{pair.Key}={Uri.EscapeDataString(pair.Value)}"));
        return new Uri(baseUrl, ApiRoot + Path + (query.Length == 0 ? string.Empty : "?" + query));
    }

    private static object EscapeSegment(object? value)
    {
        string text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;

        // Escaping leaves dots alone, and "." or ".." would move the request to another endpoint.
        if (text.All(character => character == '.'))
        {
            throw new ArgumentException("A GitLab route value is empty or a relative path segment.", nameof(value));
        }

        return Uri.EscapeDataString(text);
    }

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex PlaceholderPattern();
}
