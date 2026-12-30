using System.Text.RegularExpressions;
using CodeReviewer.Review;

namespace CodeReviewer.Publication;

/// <summary>Renders confirmed findings and the replies in their threads. All finding text is model output and untrusted.</summary>
internal sealed partial class FindingRenderer(PublicText text)
{
    private const int DefaultFieldLength = 4000;

    /// <summary>Room for tabs, which are published as four spaces.</summary>
    private const int MaximumCodeLength = DefaultFieldLength * 4;

    /// <summary>
    /// Title, problem, fix and the models that listed the finding. The position of the thread shows the location. The
    /// other fields of a finding are kept in the database only.
    /// </summary>
    public string RenderFinding(Finding finding, int fieldLength = DefaultFieldLength)
    {
        MarkdownBuilder body = new();
        body.Block($"**[{finding.Priority}] {text.Inline(finding.Title)}** · {DescribeEffect(finding)}");
        body.Block(text.Block(finding.Actual.Trim(), fieldLength));
        AddFix(body, finding.SuggestedFix, fieldLength);
        body.Block($"<sub>Listed by: {DescribeContributors(finding)}</sub>");
        return body.ToString();
    }

    /// <summary>
    /// The same text below its location, for a finding without a position in the diff. Set <paramref name="linkLocation"/>
    /// to false for a removed line whose original base commit is unknown.
    /// </summary>
    public string RenderWithLocation(
        Finding finding,
        RevisionIdentity revision,
        GitLabLinks links,
        int fieldLength = DefaultFieldLength,
        bool linkLocation = true)
    {
        string location = linkLocation
            ? FormatLocation(finding.Location, revision, links)
            : $"{DescribeLocation(finding.Location)} at {links.FormatCommit(revision.HeadSha)}";
        return $"{location}\n\n{RenderFinding(finding, fieldLength)}";
    }

    /// <summary>Text for a finding that a later run confirmed again. The thread already describes the problem.</summary>
    public string RenderStillPresent(
        Finding finding,
        RevisionIdentity revision,
        GitLabLinks links,
        ThreadResolution resolution)
    {
        MarkdownBuilder body = new();
        string location = FormatLocation(finding.Location, revision, links);
        string history = resolution switch
        {
            ThreadResolution.ByPerson => " This review confirmed the issue again after a person resolved this thread.",
            ThreadResolution.ByReviewer => " This thread was resolved after an earlier check reported a fix.",
            ThreadResolution.Unattributed => " This review confirmed the issue again after the thread was resolved.",
            _ => string.Empty
        };
        body.Block($"**Still present** on {links.FormatCommit(revision.HeadSha)}: {location}.{history}");
        if (finding.Evidence.StartsWith(VerdictReader.NewEvidencePrefix, StringComparison.Ordinal))
        {
            // A person dismissed the issue, so the reply has to say what changed since then.
            body.Block(text.Block(finding.Evidence.Split("\n\n", 2)[0], DefaultFieldLength));
        }

        return body.ToString();
    }

    public string RenderRecheck(RecheckResult result, RevisionIdentity revision, GitLabLinks links, bool resolves)
    {
        string next = (result.Verdict, resolves) switch
        {
            (RecheckVerdict.Fixed, true) => ". This thread will be resolved because the project allows it for verified fixes.",
            (RecheckVerdict.Fixed, false) => ". Resolve this thread if you agree.",
            _ => string.Empty
        };
        MarkdownBuilder body = new();
        body.Block($"**{ReviewLabels.Verdict(result.Verdict)}** on {links.FormatCommit(revision.HeadSha)}{next}");
        body.Block(text.Block(result.Evidence, DefaultFieldLength));
        return body.ToString();
    }

    public string FormatLocation(CodeLocation location, RevisionIdentity revision, GitLabLinks links) =>
        GitLabLinks.Format(DescribeLocation(location), links.Location(location, revision));

    /// <summary>
    /// Escaped path with its line numbers. It is not inline code, because a path in a table may contain a pipe. Use
    /// <paramref name="nameOnly"/> only for the text of a link, which still leads to the full path.
    /// </summary>
    public string DescribeLocation(CodeLocation location, bool nameOnly = false)
    {
        string path = nameOnly ? location.Path[(location.Path.LastIndexOf('/') + 1)..] : location.Path;
        string lines = (location.StartLine, location.EndLine) switch
        {
            (null, _) => string.Empty,
            (int start, int end) when end > start => $":{start}-{end}",
            (int start, _) => $":{start}"
        };
        string side = location.Side == DiffSide.Old ? " (before the change)" : string.Empty;
        return text.Inline(path, 400) + text.Inline(lines) + side;
    }

    private string DescribeEffect(Finding finding)
    {
        if (finding.Priority <= FindingPriority.P1)
        {
            return "blocking";
        }

        if (!finding.Blocking)
        {
            return "non-blocking";
        }

        return string.IsNullOrWhiteSpace(finding.BlockingPolicyReason)
            ? "blocking by project policy"
            : $"blocking by project policy ({text.Inline(finding.BlockingPolicyReason)})";
    }

    private void AddFix(MarkdownBuilder body, string? fix, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(fix))
        {
            return;
        }

        string content = RenderFix(fix, maxLength);

        // A code block must start on its own line.
        if (content.StartsWith("```", StringComparison.Ordinal))
        {
            body.Block("**Fix:**");
            body.Block(content);
        }
        else
        {
            body.Block($"**Fix:** {content}");
        }
    }

    /// <summary>For example "GPT-6.3 Astra (xhigh), Gemini Neon (high)".</summary>
    private string DescribeContributors(Finding finding) => finding.Contributors.Count == 0
        ? "an unrecorded reviewer"
        : string.Join(", ", finding.Contributors.Select(name =>
            finding.ContributorEfforts.TryGetValue(name, out string? effort)
                ? $"{text.Inline(name)} ({text.Inline(effort)})"
                : text.Inline(name)));

    /// <summary>Keeps code readable: fenced parts and text that is mostly code become code blocks, the rest is escaped.</summary>
    private string RenderFix(string fix, int maxLength)
    {
        string clean = text.Clean(fix);
        string bounded = clean.Length > maxLength ? clean[..maxLength] + "…" : clean;
        string[] lines = bounded.ReplaceLineEndings("\n").Split('\n');
        if (!lines.Any(IsFence))
        {
            return LooksLikeCode(lines) ? text.Code(bounded, maxLength: MaximumCodeLength) : text.Block(bounded);
        }

        MarkdownBuilder result = new();
        List<string> part = [];
        string? language = null;
        foreach (string line in lines)
        {
            if (!IsFence(line))
            {
                part.Add(line);
                continue;
            }

            AddPart(result, part, language);
            part.Clear();
            language = language is null ? line.Trim().TrimStart('`').Trim() : null;
        }

        AddPart(result, part, language);
        return result.ToString();
    }

    private void AddPart(MarkdownBuilder result, List<string> lines, string? language)
    {
        string content = string.Join('\n', lines);
        if (!string.IsNullOrWhiteSpace(content))
        {
            result.Block(language is null ? text.Block(content) : text.Code(content, language, MaximumCodeLength));
        }
    }

    private static bool IsFence(string line) => line.TrimStart().StartsWith("```", StringComparison.Ordinal);

    private static bool LooksLikeCode(string[] lines)
    {
        string[] content = [.. lines.Where(line => !string.IsNullOrWhiteSpace(line))];
        return content.Count(line => CodeLine().IsMatch(line)) * 2 > content.Length;
    }

    [GeneratedRegex(@"[;{}]\s*$|=>\s*$|^\s*(?://|/\*|</?\w|\$\w+\s*=)", RegexOptions.CultureInvariant)]
    private static partial Regex CodeLine();
}
