using CodeReviewer.Secrets;

namespace CodeReviewer.Diagnostics;

/// <summary>Bounds, orders and redacts the messages that leave this module.</summary>
internal static class DiagnosticMessageList
{
    public const int Maximum = 100;
    public const string Error = "error";
    public const string Warning = "warning";

    private const int MaxMessageLength = 500;

    /// <summary>Keeps errors before warnings, and new messages before unknown and old ones.</summary>
    public static IReadOnlyList<DiagnosticMessage> Create(
        IEnumerable<DiagnosticMessage> messages,
        ISecretRedactor redactor) =>
        messages
            .OrderBy(message => message.Severity == Error ? 0 : 1)
            .ThenBy(message => RankProvenance(message.Provenance))
            .ThenBy(message => message.Path, StringComparer.Ordinal)
            .ThenBy(message => message.Line)
            .Take(Maximum)
            .Select(message => message with
            {
                Path = message.Path is null ? null : redactor.Redact(message.Path),
                Message = redactor.Summarize(message.Message, MaxMessageLength)
            })
            .ToList();

    /// <summary>Describes a count, for example "1 error" or "3 errors".</summary>
    public static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

    private static int RankProvenance(DiagnosticProvenance provenance) => provenance switch
    {
        DiagnosticProvenance.Introduced => 0,
        DiagnosticProvenance.Unknown => 1,
        _ => 2
    };
}
