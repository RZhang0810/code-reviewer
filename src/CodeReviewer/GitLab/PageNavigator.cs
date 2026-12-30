using System.Globalization;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;

namespace CodeReviewer.GitLab;

/// <summary>Finds the next page of a list. Only a page number or cursor is taken from the response, never a URL.</summary>
internal static partial class PageNavigator
{
    public const int PageSize = 100;

    private const string PageQuery = "page";
    private const string CursorQuery = "cursor";
    private const string NextPageHeader = "X-Next-Page";
    private const string LinkHeader = "Link";

    public static GitLabRequest? FindNext(GitLabRequest current, HttpResponseHeaders headers, int itemCount)
    {
        string nextPage = ReadHeader(headers, NextPageHeader);
        if (nextPage.Length > 0)
        {
            return MoveToPage(current, nextPage);
        }

        Match link = NextLinkPattern().Match(ReadHeader(headers, LinkHeader));
        if (link.Success)
        {
            return FollowLink(current, link.Groups["query"].Value);
        }

        // A proxy may remove both headers. Ending there after a full page would silently drop the rest of the list.
        bool hasNavigation = headers.Contains(NextPageHeader) || headers.Contains(LinkHeader);
        return hasNavigation || itemCount < PageSize
            ? null
            : MoveToPage(current, (CurrentPage(current) + 1).ToString(CultureInfo.InvariantCulture));
    }

    private static GitLabRequest FollowLink(GitLabRequest current, string queryText)
    {
        Dictionary<string, StringValues> query = QueryHelpers.ParseQuery(queryText);
        if (query.TryGetValue(CursorQuery, out StringValues cursors) && cursors.ToString() is { Length: > 0 } cursor)
        {
            return cursor == current.FindQuery(CursorQuery)
                ? throw DoesNotAdvance(current)
                : current.WithQuery("pagination", "keyset").WithQuery(CursorQuery, cursor);
        }

        return MoveToPage(current, query.GetValueOrDefault(PageQuery).ToString());
    }

    private static GitLabRequest MoveToPage(GitLabRequest current, string page)
    {
        if (!int.TryParse(page, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
            || number <= CurrentPage(current))
        {
            throw DoesNotAdvance(current);
        }

        return current.WithQuery(PageQuery, number.ToString(CultureInfo.InvariantCulture));
    }

    private static int CurrentPage(GitLabRequest request) =>
        request.FindQuery(PageQuery) is { } page ? int.Parse(page, CultureInfo.InvariantCulture) : 1;

    private static GitLabException DoesNotAdvance(GitLabRequest request) =>
        new(GitLabFailure.Unexpected, $"{request.Operation} returned an unusable next page.");

    private static string ReadHeader(HttpResponseHeaders headers, string name) =>
        headers.TryGetValues(name, out IEnumerable<string>? values) ? string.Join(',', values).Trim() : string.Empty;

    [GeneratedRegex("""<[^<>?]*(?<query>\?[^<>]*)>\s*;[^<]*\brel="?next\b""", RegexOptions.IgnoreCase)]
    private static partial Regex NextLinkPattern();
}
