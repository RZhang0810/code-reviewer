using CodeReviewer.Checkout;
using CodeReviewer.Review.Wire;

namespace CodeReviewer.Review;

/// <summary>Checks one proposed finding against the schema, the pinned change and the text limits.</summary>
internal sealed class CandidateValidator(ChangedPathIndex paths, ModelTextCleaner text)
{
    private const int MaxTitleLength = 200;

    /// <summary>Returns the candidate with its local ID as provisional candidate ID, or null with the exact problem.</summary>
    public CandidateFinding? Validate(WireCandidate wire, out string problem)
    {
        FieldReader fields = new(text);
        if (!WireJson.TryReadName(wire.Priority, out FindingPriority priority))
        {
            fields.Fail("`priority` must be P0, P1, P2 or P3.");
        }

        string? category = FindingCategories.Find(wire.Category);
        if (category is null)
        {
            fields.Fail($"`category` must be one of: {string.Join(", ", FindingCategories.All)}.");
        }

        if (wire.Confidence is not (>= 0 and <= 1))
        {
            fields.Fail("`confidence` must be between 0 and 1.");
        }

        CodeLocation? location = ReadLocation(wire, fields);
        CandidateFinding candidate = new()
        {
            CandidateId = wire.LocalId.Trim(),
            Priority = priority,
            Category = category ?? string.Empty,
            Location = location ?? new CodeLocation(string.Empty, string.Empty, DiffSide.New, null, null),
            Symbol = fields.Optional("symbol", wire.Symbol, FieldReader.ShortText),
            Title = fields.Required("title", wire.Title, MaxTitleLength),
            RootCause = fields.Required("rootCause", wire.RootCause),
            Trigger = fields.Required("trigger", wire.Trigger),
            Expected = fields.Required("expectedBehavior", wire.ExpectedBehavior),
            Actual = fields.Required("actualBehavior", wire.ActualBehavior),
            Impact = fields.Required("impact", wire.Impact),
            Evidence = fields.Required("evidence", wire.Evidence),
            SuggestedFix = fields.Optional("suggestedFix", wire.SuggestedFix),
            Confidence = wire.Confidence,
            IntroducedByMergeRequest = wire.IntroducedByMergeRequest
        };

        problem = fields.Problem;
        return fields.IsValid ? candidate : null;
    }

    private CodeLocation? ReadLocation(WireCandidate wire, FieldReader fields)
    {
        if (!paths.TryFindChanged(wire.Path, out ChangedFile? file))
        {
            fields.Fail(
                $"`path` \"{text.Summarize(wire.Path)}\" is not a file changed by this merge request. "
                + "Point to the changed line that causes the problem.");
            return null;
        }

        if (!WireJson.TryReadName(wire.Side, out DiffSide side))
        {
            fields.Fail("`side` must be New or Old.");
            return null;
        }

        if (wire.StartLine is null)
        {
            // A finding about the whole file belongs to the only side on which the file still exists.
            side = file.Kind == ChangeKind.Deleted ? DiffSide.Old : DiffSide.New;
        }

        CodeLocation location = new(file.NewPath, file.OldPath, side, wire.StartLine, wire.EndLine ?? wire.StartLine);
        CheckLines(file, location, fields);
        return location;
    }

    private void CheckLines(ChangedFile file, CodeLocation location, FieldReader fields)
    {
        if (location.StartLine is not int start)
        {
            if (location.EndLine is not null)
            {
                fields.Fail("`startLine` is missing although `endLine` is set.");
            }

            return;
        }

        int end = location.EndLine ?? start;
        if (start < 1 || end < start)
        {
            fields.Fail($"Lines {start} to {end} are not a valid range.");
        }
        else if (location.Side == DiffSide.New && file.Kind == ChangeKind.Deleted)
        {
            fields.Fail("The file was deleted, so the finding must use side Old.");
        }
        else if (location.Side == DiffSide.New && !(paths.HasNewLine(file, start) && paths.HasNewLine(file, end)))
        {
            fields.Fail($"Lines {start} to {end} do not exist in the pinned version of the file.");
        }
        else if (location.Side == DiffSide.Old && !(paths.HasOldLine(file, start) && paths.HasOldLine(file, end)))
        {
            fields.Fail(
                $"Old lines {start} to {end} are not part of the complete merge request diff. "
                + "Use side New, or line numbers of the merge base file.");
        }
    }
}
