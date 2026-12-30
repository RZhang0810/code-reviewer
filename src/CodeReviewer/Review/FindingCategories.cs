namespace CodeReviewer.Review;

/// <summary>Categories a finding can have. <c>BlockingP2Categories</c> in the project settings uses the same names.</summary>
public static class FindingCategories
{
    public static IReadOnlyList<string> All { get; } =
    [
        "correctness",
        "regression",
        "data-integrity",
        "error-handling",
        "concurrency",
        "performance",
        "security",
        "compatibility",
        "recovery",
        "transactions",
        "missing-coverage",
        "convention"
    ];

    /// <summary>Returns the canonical name, or null when the category is unknown.</summary>
    public static string? Find(string? category) =>
        All.FirstOrDefault(known => string.Equals(known, category?.Trim(), StringComparison.OrdinalIgnoreCase));
}
