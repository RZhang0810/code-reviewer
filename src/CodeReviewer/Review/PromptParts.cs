using System.Globalization;
using System.Text.Json;

namespace CodeReviewer.Review;

/// <summary>Values and data blocks that the reviewer, verifier and recheck prompts share.</summary>
internal static class PromptParts
{
    private const int MaxDiagnosticMessages = 80;

    /// <summary>Trusted values for the templates. They come from the orchestrator and never from merge request text.</summary>
    public static Dictionary<string, string> CreateValues(ReviewContext context) => new(StringComparer.Ordinal)
    {
        ["iid"] = context.MergeRequest.Iid.ToString(CultureInfo.InvariantCulture),
        ["headSha"] = context.Revision.HeadSha,
        ["baseSha"] = context.Revision.BaseSha,
        ["startSha"] = context.Revision.StartSha,
        ["fromSha"] = context.Evidence.Scope.FromSha,
        ["scope"] = context.Scope.ToString(),
        ["launchDirectory"] = context.Checkout.Layout.LaunchDirectory,
        ["sourceDirectory"] = context.Checkout.Layout.SourceDirectory,
        ["evidenceDirectory"] = context.Evidence.Directory
    };

    public static void AddGroundRules(PromptComposer composer, Dictionary<string, string> values) =>
        values["groundRules"] = composer.Render("reviewer-ground-rules.md", values);

    public static void AddEvidence(PromptComposer composer, ReviewContext context)
    {
        composer.AddData("evidence-files", ToJson(context.Evidence.Files));
        if (context.Evidence.Gaps.Count > 0)
        {
            composer.AddData("evidence-gaps", ToJson(context.Evidence.Gaps));
        }

        if (context.CiFailures.Count > 0)
        {
            composer.AddData("ci-failures", ToJson(context.CiFailures));
        }
    }

    public static void AddFocus(PromptComposer composer, ReviewContext context)
    {
        if (context.Scope == ReviewScopeKind.Focused)
        {
            composer.AddData("requested-focus", context.Text.Clean(context.Job.Request.Scope.Focus));
        }
    }

    /// <summary>Adds build and syntax results. A null report means that they were not ready in time.</summary>
    public static void AddDiagnostics(PromptComposer composer, DiagnosticsReport? report)
    {
        if (report is null)
        {
            composer.AddData(
                "diagnostics",
                "The build and syntax diagnostics have not finished yet. Do not assume that the code compiles.");
            return;
        }

        if (report.Checks.Count > 0)
        {
            composer.AddData("diagnostics", ToJson(report.Checks.Select(Summarize)));
        }
    }

    public static string ToJson(object value) => JsonSerializer.Serialize(value, JsonDefaults.Indented);

    private static object Summarize(DiagnosticCheck check)
    {
        List<DiagnosticMessage> messages = check.Messages
            .OrderBy(message => message.Provenance switch
            {
                DiagnosticProvenance.Introduced => 0,
                DiagnosticProvenance.Unknown => 1,
                _ => 2
            })
            .Take(MaxDiagnosticMessages)
            .ToList();
        return new
        {
            check.Name,
            check.State,
            check.Summary,
            Messages = messages,
            OmittedMessages = check.Messages.Count - messages.Count
        };
    }
}
