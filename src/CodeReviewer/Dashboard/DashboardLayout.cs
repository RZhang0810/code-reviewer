namespace CodeReviewer.Dashboard;

/// <summary>
/// Decides what fits into the window. The live display cannot scroll, so a frame must never be taller than the window.
/// </summary>
/// <param name="Expanded">Running reviews that are shown with their steps. The others get one line.</param>
/// <param name="Reviews">How many reviews are shown. Another line tells when some are hidden.</param>
/// <param name="Projects">How many projects are listed. 0 leaves the box out.</param>
/// <param name="Recent">How many ended reviews are listed. 0 leaves the box out.</param>
/// <param name="Events">Lines of the activity box.</param>
internal sealed record DashboardLayout(
    IReadOnlySet<Guid> Expanded,
    int Reviews,
    int Commands,
    int Projects,
    int Recent,
    int Events)
{
    public const int MaxCommands = 3;

    private const int BannerLines = 4;
    private const int AddressLines = 1;
    private const int FooterLines = 2;
    private const int BoxLines = 2;
    private const int TableHeaderLines = 1;
    private const int MinEvents = 3;
    private const int MaxEvents = 15;

    public static DashboardLayout Create(DashboardSnapshot snapshot, int height)
    {
        // The last line stays free, because writing into it can scroll the window.
        int available = height - 1 - BannerLines - FooterLines - BoxLines - BoxLines - MinEvents;
        return snapshot.IsIdle
            ? CreateIdle(snapshot, available - AddressLines - 1)
            : CreateBusy(snapshot, available);
    }

    /// <summary>The box for reviews has one line, and the projects use the space.</summary>
    private static DashboardLayout CreateIdle(DashboardSnapshot snapshot, int left)
    {
        int recent = FitBox(snapshot.Recent.Count, left);
        left -= CountBox(recent);
        int projects = FitBox(snapshot.Projects.Count, left - TableHeaderLines);
        left -= projects == 0 ? 0 : CountBox(projects) + TableHeaderLines;
        return new DashboardLayout(new HashSet<Guid>(), 0, 0, projects, recent, CountEvents(left));
    }

    /// <summary>Every review gets one line first. Then running reviews are expanded as long as there is space.</summary>
    private static DashboardLayout CreateBusy(DashboardSnapshot snapshot, int left)
    {
        int commands = Math.Min(snapshot.Commands.Count, MaxCommands);
        int reviews = snapshot.Reviews.Count;
        left -= commands;
        if (reviews > left)
        {
            // One line tells how many are hidden.
            reviews = Math.Max(0, left - 1);
            return new DashboardLayout(new HashSet<Guid>(), reviews, commands, 0, 0, MinEvents);
        }

        left -= reviews;
        ReviewCard[] running = [.. snapshot.Reviews.Where(review => review.IsRunning)];
        int first = running.Length == 0 ? 0 : CountExtra(running[0], reviews);
        int recent = FitBox(snapshot.Recent.Count, left);

        // The steps of the first review are worth more than the second and third ended review.
        while (recent > 1 && CountBox(recent) + first > left)
        {
            recent--;
        }

        if (CountBox(recent) + first > left)
        {
            recent = FitBox(snapshot.Recent.Count, left);
        }

        left -= CountBox(recent);
        HashSet<Guid> expanded = [];
        foreach (ReviewCard review in running)
        {
            int extra = CountExtra(review, reviews);
            if (extra > left)
            {
                break;
            }

            expanded.Add(review.JobId);
            left -= extra;
        }

        return new DashboardLayout(expanded, reviews, commands, 0, recent, CountEvents(left));
    }

    /// <summary>Lines that the steps need in addition to the line of the review. A gap separates it from the next one.</summary>
    private static int CountExtra(ReviewCard review, int reviews) =>
        ReviewPanel.CountLines(review) - 1 + (reviews > 1 ? 1 : 0);

    private static int CountEvents(int left) => Math.Min(MaxEvents, MinEvents + Math.Max(0, left));

    /// <summary>How many of the rows fit together with their box.</summary>
    private static int FitBox(int rows, int left) => Math.Clamp(left - BoxLines, 0, rows);

    private static int CountBox(int rows) => rows == 0 ? 0 : rows + BoxLines;
}
