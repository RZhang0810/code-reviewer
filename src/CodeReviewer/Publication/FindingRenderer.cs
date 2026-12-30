using System.Text.RegularExpressions;

namespace CodeReviewer.Publication;

/// <summary>Renders confirmed findings and the replies in their threads. All finding text is model output and untrusted.</summary>
internal sealed partial class FindingRenderer(PublicText text)
{
    private const int DefaultFieldLength = 4000;

    /// <summary>Longer explanations are folded, so a thread stays short.</summary>
    private const int ShortTextLength = 400;

    /// <summary>Evidence can combine the original evidence, new evidence after a dismissal and the verifier's reason.</summary>
    private const int ReplyEvidenceLength = 16_000;

    /// <summary>Room for tabs, which are published as four spaces.</summary>
    private const int MaximumCodeLength = DefaultFieldLength * 4;

    /// <summary>
    /// Text of a finding's own thread, or of its entry in the summary when it has none. Set <paramref name="linkLocation"/>
    /// to false for a removed line whose original base commit is unknown.
    /// </summary>
    public string RenderFinding(
        Finding finding,
        RevisionIdentity revision,
        GitLabLinks links,
        int fieldLength = DefaultFieldLength,
        bool linkLocation = true)
    {
        MarkdownBuilder body = new();
        body.Block($"**[{finding.Priority}] {text.Inline(finding.Title)}** · {DescribeEffect(finding)}");
        body.Block(DescribeProblem(finding, fieldLength));
        AddFix(body, finding.SuggestedFix, fieldLength);
        body.Details("Details and evidence", details =>
        {
            AddField(details, "Scenario", finding.Scenario, fieldLength);
            AddField(details, "Expected", finding.Expected, fieldLength);
            AddField(details, "Cause", finding.RootCause, fieldLength);
            AddField(details, "Evidence", finding.Evidence, fieldLength);
        });

        string location = linkLocation
            ? FormatLocation(finding.Location, revision, links)
            : $"{DescribeLocation(finding.Location)} at {links.FormatCommit(revision.HeadSha)}";
        body.Block($"{location} · {DescribeOrigin(finding)}");
        return body.ToString();
    }

    /// <summary>Text for a finding that a later run confirmed again.</summary>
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
        body.Block(DescribeProblem(finding, DefaultFieldLength));
        body.Details("Details and evidence", details =>
        {
            AddField(details, "Scenario", finding.Scenario, DefaultFieldLength);
            AddField(details, "Evidence", finding.Evidence, ReplyEvidenceLength);
        });
        return body.ToString();
    }

    public string RenderRecheck(RecheckResult result, RevisionIdentity revision, GitLabLinks links, bool resolves)
    {
        MarkdownBuilder body = new();
        body.Block($"**{ReviewLabels.Verdict(result.Verdict)}** on {links.FormatCommit(revision.HeadSha)}");
        string evidence = text.Block(result.Evidence, DefaultFieldLength);
        if (result.Evidence.Length <= ShortTextLength)
        {
            body.Block(evidence);
        }
        else
        {
            body.Details("Evidence", details => details.Block(evidence));
        }

        if (result.Verdict == RecheckVerdict.Fixed)
        {
            body.Block(resolves
                ? "This thread will be resolved because the project allows it for verified fixes."
                : "Resolve this thread if you agree.");
        }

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

    /// <summary>What happens and why it matters, as one paragraph. This is what a developer reads first.</summary>
    private string DescribeProblem(Finding finding, int maxLength)
    {
        string actual = finding.Actual.Trim();
        string separator = actual.EndsWith('.') || actual.EndsWith('!') || actual.EndsWith('?') ? " " : ". ";
        return text.Block(actual + separator + finding.Impact.Trim(), maxLength);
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
            body.Block("**Suggested fix**");
            body.Block(content);
        }
        else
        {
            body.Block($"**Suggested fix** {content}");
        }
    }

    private void AddField(MarkdownBuilder body, string name, string value, int maxLength)
    {
        string content = text.Block(value, maxLength);
        if (content.Length > 0)
        {
            body.Block($"**{name}:** {content}");
        }
    }

    private string DescribeOrigin(Finding finding)
    {
        string contributors = finding.Contributors.Count > 0
            ? string.Join(", ", finding.Contributors.Select(name => text.Inline(name)))
            : "an unrecorded reviewer";
        return $"Found by {contributors} · verified by {text.Inline(finding.VerifiedBy)} · {text.Inline(finding.Category)} · "
            + GitLabMarkdown.InlineCode(finding.IssueId);
    }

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
