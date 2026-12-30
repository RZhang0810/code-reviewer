namespace CodeReviewer.Checkout;

/// <summary>One Git command against a checkout. Arguments never contain a secret.</summary>
/// <param name="Repository">The checkout, always addressed explicitly so that Git never searches parent folders.</param>
/// <param name="Arguments">The subcommand and its arguments.</param>
internal sealed record GitCommand(SourceRepository Repository, IReadOnlyList<string> Arguments)
{
    public string Name => Arguments[0];

    /// <summary>
    /// Commit whose <c>.gitattributes</c> apply. By default none do, so the reviewed repository cannot start filters,
    /// convert content or hide a file from a diff.
    /// </summary>
    public string? AttributeSource { get; init; }

    /// <summary>Another directory to write files to. Defaults to the checkout.</summary>
    public string? WorkTree { get; init; }

    /// <summary>A private index, so that an export does not touch the checkout's index.</summary>
    public string? IndexFile { get; init; }

    public string? StandardInput { get; init; }

    /// <summary>Set only for commands that need the network.</summary>
    public GitRemote? Remote { get; init; }

    /// <summary>Exit codes that are an answer and not a failure.</summary>
    public IReadOnlyList<int> ExpectedExitCodes { get; init; } = [0];
}
