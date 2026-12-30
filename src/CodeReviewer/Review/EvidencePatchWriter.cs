using CodeReviewer.Checkout;

namespace CodeReviewer.Review;

/// <summary>Writes the patch of selected files as evidence parts.</summary>
internal sealed class EvidencePatchWriter(ISourceInspector inspector)
{
    // Git receives the paths as arguments, and Windows limits a command line to about 32,000 characters.
    private const int MaxBatchFiles = 100;
    private const int MaxBatchCharacters = 12_000;

    public async Task WriteAsync(
        EvidenceWriter writer,
        ICheckoutLease lease,
        string name,
        string description,
        string fromSha,
        string toSha,
        IReadOnlyList<ChangedFile> files,
        CancellationToken cancellationToken)
    {
        EvidencePartSplitter splitter = new(patch: true);
        string temporary = Path.Combine(writer.Directory, $"{name}.tmp");
        try
        {
            foreach (List<string> paths in CreateBatches(files))
            {
                File.Delete(temporary);
                IReadOnlySet<string> timedOut =
                    await inspector.WritePatchAsync(lease, fromSha, toSha, paths, temporary, cancellationToken);
                writer.PatchTimeouts.UnionWith(timedOut);
                splitter.AddText(await File.ReadAllTextAsync(temporary, cancellationToken));
            }
        }
        finally
        {
            File.Delete(temporary);
        }

        await writer.WritePartsAsync(name, "patch", description, splitter, cancellationToken);
    }

    /// <summary>Keeps both paths of a renamed file in one batch, because Git shows a rename only when it sees both.</summary>
    private static IEnumerable<List<string>> CreateBatches(IReadOnlyList<ChangedFile> files)
    {
        List<string> batch = [];
        int characters = 0;
        int count = 0;
        foreach (ChangedFile file in files)
        {
            List<string> paths = file.Kind == ChangeKind.Renamed ? [file.OldPath, file.NewPath] : [file.Path];
            int size = paths.Sum(path => path.Length + 3);
            if (batch.Count > 0 && (count >= MaxBatchFiles || characters + size > MaxBatchCharacters))
            {
                yield return batch;
                batch = [];
                characters = 0;
                count = 0;
            }

            batch.AddRange(paths);
            characters += size;
            count++;
        }

        if (batch.Count > 0)
        {
            yield return batch;
        }
    }
}
