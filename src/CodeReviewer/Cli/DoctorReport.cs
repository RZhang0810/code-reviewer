using CodeReviewer.Secrets;
using CodeReviewer.Terminal;
using Spectre.Console;

namespace CodeReviewer.Cli;

/// <summary>
/// Prints one line for each check and counts the problems. Every line passes the redactor. A person at the console also
/// gets headings and a list of the problems at the end.
/// </summary>
internal sealed class DoctorReport(ISecretRedactor redactor)
{
    private const int MaxSubjectLength = 120;
    private const int MaxDetailLength = 700;
    private const int StateWidth = 6;

    private readonly List<(string State, string Name, string Text)> _problems = [];
    private int _passed;
    private string? _group;

    public int Failures { get; private set; }

    public int Warnings { get; private set; }

    /// <summary>Starts a group of checks. Its heading appears with the first result.</summary>
    public void Begin(string group) => _group = group;

    public void Ok(string subject, string detail)
    {
        _passed++;
        Write("OK", subject, detail);
    }

    /// <summary>For something doctor cannot judge or did not check.</summary>
    public void Info(string subject, string detail) => Write("INFO", subject, detail);

    public void Warn(string subject, string detail)
    {
        Warnings++;
        Write("WARN", subject, detail);
    }

    public void Fail(string subject, string detail)
    {
        Failures++;
        Write("FAIL", subject, detail);
    }

    /// <summary>Repeats the problems, because the first ones may have scrolled away, and prints the totals.</summary>
    public void Finish()
    {
        if (!InteractiveTerminal.IsAvailable)
        {
            Console.WriteLine();
            Console.WriteLine($"{Failures} failed, {Warnings} warnings.");
            return;
        }

        if (_problems.Count > 0)
        {
            WriteHeading("Needs attention");
            foreach ((string state, string name, string text) in _problems.OrderBy(problem => problem.State == "FAIL" ? 0 : 1))
            {
                WriteStyled(state, name, text);
            }
        }

        Console.WriteLine();
        AnsiConsole.Write(Widgets.Parts(
            ($"  {Symbols.Done} {_passed} ok", Palette.Good),
            ($"     {Symbols.Caution} {Widgets.Count(Warnings, "warning")}", Warnings == 0 ? Palette.Muted : Palette.Caution),
            ($"     {Symbols.Failed} {Failures} failed", Failures == 0 ? Palette.Muted : Palette.Bad)));
        Console.WriteLine();
    }

    private void Write(string state, string subject, string detail)
    {
        string name = redactor.Summarize(subject, MaxSubjectLength);
        string text = redactor.Summarize(detail, MaxDetailLength);
        if (!InteractiveTerminal.IsAvailable)
        {
            Console.WriteLine($"{state,-4}  {name}: {text}");
            return;
        }

        if (_group is not null)
        {
            WriteHeading(_group);
            _group = null;
        }

        if (state is "WARN" or "FAIL")
        {
            _problems.Add((state, name, text));
        }

        WriteStyled(state, name, text);
    }

    private static void WriteHeading(string text)
    {
        Console.WriteLine();
        AnsiConsole.Write(Widgets.Line($"  {text}", Palette.Title));
        Console.WriteLine();
    }

    private static void WriteStyled(string state, string name, string text)
    {
        (string symbol, Color color) = GetStyle(state);
        Grid row = new();
        row.AddColumn(Widgets.Column(StateWidth, rightPadding: 2).PadLeft(2));
        row.AddColumn(new GridColumn().PadLeft(0).PadRight(0));
        row.AddRow(Widgets.Line($"{symbol} {state}", color), new Paragraph(name, Palette.Strong).Append($"  {text}"));
        AnsiConsole.Write(row);
    }

    private static (string Symbol, Color Color) GetStyle(string state) => state switch
    {
        "OK" => (Symbols.Done, Palette.Good),
        "WARN" => (Symbols.Caution, Palette.Caution),
        "FAIL" => (Symbols.Failed, Palette.Bad),
        _ => (Symbols.Dot, Palette.Muted)
    };
}
