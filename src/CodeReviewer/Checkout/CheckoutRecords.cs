using System.Text.Json;

namespace CodeReviewer.Checkout;

/// <summary>Reads and writes the small state files beside a checkout. They are never inside the source folder.</summary>
internal sealed class CheckoutRecords(TimeProvider clock)
{
    private const string PinFile = "checkout.json";
    private const string PendingFile = "checkout.pending.json";

    // Shared users of a checkout can read and update the pin at the same time. The files are tiny.
    private readonly Lock _sync = new();

    public RevisionIdentity? ReadPin(CheckoutLayout layout)
    {
        CheckoutPin? pin = Read<CheckoutPin>(layout, PinFile);
        return CommitId.IsValid(pin?.Revision?.HeadSha) ? pin?.Revision : null;
    }

    public void WritePin(CheckoutLayout layout, RevisionIdentity revision) =>
        Write(layout, PinFile, new CheckoutPin(revision, clock.GetUtcNow()));

    /// <summary>Returns the marker of an unfinished operation. A damaged one names no known commit, which is the strict case.</summary>
    public PendingCheckout? ReadPending(CheckoutLayout layout)
    {
        if (!File.Exists(Path.Combine(layout.LaunchDirectory, PendingFile)))
        {
            return null;
        }

        PendingCheckout? pending = Read<PendingCheckout>(layout, PendingFile);
        bool usable = pending?.KnownCommits is { } commits && commits.All(CommitId.IsValid);
        return usable ? pending : new PendingCheckout([], clock.GetUtcNow());
    }

    public void WritePending(CheckoutLayout layout, IReadOnlyList<string> knownCommits) =>
        Write(layout, PendingFile, new PendingCheckout(knownCommits, clock.GetUtcNow()));

    public void ClearPending(CheckoutLayout layout) => Delete(layout, PendingFile);

    public void Clear(CheckoutLayout layout)
    {
        Delete(layout, PinFile);
        Delete(layout, PendingFile);
    }

    private T? Read<T>(CheckoutLayout layout, string name)
        where T : class
    {
        string file = Path.Combine(layout.LaunchDirectory, name);
        lock (_sync)
        {
            if (!File.Exists(file))
            {
                return null;
            }

            try
            {
                return JsonSerializer.Deserialize<T>(File.ReadAllText(file), JsonDefaults.Indented);
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }

    private void Write<T>(CheckoutLayout layout, string name, T value)
    {
        string file = Path.Combine(layout.LaunchDirectory, name);
        string temporary = $"{file}.tmp";
        lock (_sync)
        {
            using (FileStream stream = new(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, value, JsonDefaults.Indented);

                // The marker must be on disk before the files that it explains.
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, file, overwrite: true);
        }
    }

    private void Delete(CheckoutLayout layout, string name)
    {
        lock (_sync)
        {
            File.Delete(Path.Combine(layout.LaunchDirectory, name));
        }
    }
}
