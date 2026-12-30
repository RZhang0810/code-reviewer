using Spectre.Console;

namespace CodeReviewer.Terminal;

/// <summary>Status symbols with plain replacements for consoles that cannot show Unicode.</summary>
internal static class Symbols
{
    /// <summary>How long one picture of <see cref="Working"/> stays.</summary>
    public const int FrameMilliseconds = 120;

    private const string UnicodeFrames = "⠋⠙⠹⠸⠼⠴⠦⠧⠇⠏";
    private const string PlainFrames = "|/-\\";

    private static bool Unicode => AnsiConsole.Profile.Capabilities.Unicode;

    public static string Done => Unicode ? "✓" : "+";
    public static string Active => Unicode ? "●" : "*";
    public static string Waiting => Unicode ? "○" : "-";
    public static string Caution => Unicode ? "▲" : "!";
    public static string Failed => Unicode ? "✗" : "x";
    public static string Pointer => Unicode ? "❯" : ">";
    public static string Event => Unicode ? "›" : ">";
    public static string Dot => Unicode ? "·" : "-";
    public static string Divider => Unicode ? "│" : "|";
    public static string Arrow => Unicode ? "→" : "->";
    public static string Logo => Unicode ? "◆" : "#";
    public static string Arrows => Unicode ? "↑ ↓" : "Up/Down";
    public static string BarDone => Unicode ? "█" : "#";
    public static string BarLeft => Unicode ? "░" : ".";

    /// <summary>A spinner that turns with the clock, so the screen has to be drawn again to move it.</summary>
    public static string Working
    {
        get
        {
            string frames = Unicode ? UnicodeFrames : PlainFrames;
            return frames[(int)(Environment.TickCount64 / FrameMilliseconds % frames.Length)].ToString();
        }
    }
}
