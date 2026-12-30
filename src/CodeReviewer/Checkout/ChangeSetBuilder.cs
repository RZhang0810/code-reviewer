namespace CodeReviewer.Checkout;

/// <summary>Combines Git's list of changes with the patch and applies the review policy for excluded files.</summary>
internal static class ChangeSetBuilder
{
    public static ChangeSet Build(
        string fromSha,
        string toSha,
        IReadOnlyList<RawChange> changes,
        IReadOnlyList<PatchSection> sections,
        IReadOnlySet<string> markedGenerated)
    {
        List<string> gaps = [];
        List<ChangedFile> files = new(changes.Count);
        Dictionary<string, IReadOnlyList<DiffLine>> hunkLines = new(StringComparer.Ordinal);

        // A wrong assignment would put comments on the wrong lines, so none is used when the counts disagree.
        bool aligned = sections.Count == changes.Sum(change => change.PatchSections);
        if (!aligned)
        {
            gaps.Add("The changed lines could not be assigned to files, so inline positions are unavailable.");
        }

        int next = 0;
        foreach (RawChange change in changes)
        {
            PatchSection? section = aligned ? sections[next] : null;
            next += change.PatchSections;

            ChangedFile file = CreateFile(change, section, markedGenerated);
            files.Add(file);
            if (!change.ValidName)
            {
                gaps.Add($"The file name {file.Path} is not valid UTF-8, so the file cannot be reviewed reliably.");
            }

            if (file.Exclusion is null && section is not null)
            {
                AddHunkLines(file, section, hunkLines, gaps);
            }
        }

        return new ChangeSet(fromSha, toSha, files, hunkLines, gaps);
    }

    private static void AddHunkLines(
        ChangedFile file,
        PatchSection section,
        Dictionary<string, IReadOnlyList<DiffLine>> hunkLines,
        List<string> gaps)
    {
        if (section.AddedLines != file.AddedLines || section.RemovedLines != file.RemovedLines)
        {
            gaps.Add($"The changed lines of {file.Path} could not be read completely.");
            return;
        }

        hunkLines[file.Path] = section.Lines;
    }

    private static ChangedFile CreateFile(
        RawChange change,
        PatchSection? section,
        IReadOnlySet<string> markedGenerated)
    {
        string path = change.Kind == ChangeKind.Deleted ? change.OldPath : change.NewPath;
        return new ChangedFile(
            change.NewPath,
            change.OldPath,
            change.Kind,
            change.AddedLines ?? 0,
            change.RemovedLines ?? 0,
            change.IsBinary,
            markedGenerated.Contains(path) || GeneratedFileRules.IsGenerated(path),
            FindExclusion(change, section, path));
    }

    private static string? FindExclusion(RawChange change, PatchSection? section, string path)
    {
        if (!change.ValidName)
        {
            return "File name is not valid UTF-8.";
        }

        if (change.IsSubmodule)
        {
            return "Submodule reference. The submodule's content is not part of this project.";
        }

        if (change.IsSymbolicLink)
        {
            return "Symbolic link.";
        }

        if (change.Kind == ChangeKind.ModeChanged)
        {
            return "Only the file mode changed.";
        }

        if (change.IsBinary)
        {
            return "Binary file.";
        }

        if (section?.IsLfsPointer(oldSide: change.Kind == ChangeKind.Deleted) == true)
        {
            return "Git LFS pointer. The real content is not in the repository.";
        }

        return GeneratedFileRules.IsBundle(path) ? GeneratedFileRules.BundleReason : null;
    }
}
