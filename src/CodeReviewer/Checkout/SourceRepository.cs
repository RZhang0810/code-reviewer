namespace CodeReviewer.Checkout;

/// <summary>The self-contained Git repository of one merge request.</summary>
/// <param name="Directory">The working tree. The repository itself is its <c>.git</c> directory.</param>
/// <param name="CommitIdLength">Length of a commit ID, which tells SHA-1 and SHA-256 repositories apart.</param>
internal sealed record SourceRepository(string Directory, int CommitIdLength)
{
    public const string GitDirectoryName = ".git";

    private const string EmptySha1Tree = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";
    private const string EmptySha256Tree = "6ef19b41225c5369f1c104d45d8d85efa9b057b53b14b4b9b939dd74decc5321";

    public string GitDirectory => Path.Combine(Directory, GitDirectoryName);

    public string ObjectFormat => UsesSha256 ? "sha256" : "sha1";

    /// <summary>The ID of a tree without files, which Git knows without storing it.</summary>
    public string EmptyTree => UsesSha256 ? EmptySha256Tree : EmptySha1Tree;

    public bool UsesSha256 => CommitIdLength == CommitId.Sha256Length;

    public static bool Exists(string sourceDirectory) =>
        System.IO.Directory.Exists(Path.Combine(sourceDirectory, GitDirectoryName));

    /// <summary>Reads a detached HEAD without Git. Returns null on a branch or when there is no commit yet.</summary>
    public static string? ReadDetachedHead(string sourceDirectory)
    {
        string file = Path.Combine(sourceDirectory, GitDirectoryName, "HEAD");
        if (!File.Exists(file))
        {
            return null;
        }

        string head = File.ReadAllText(file).Trim();
        return CommitId.IsValid(head) ? head : null;
    }
}
