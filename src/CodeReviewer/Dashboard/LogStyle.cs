using CodeReviewer.Terminal;
using Spectre.Console;

namespace CodeReviewer.Dashboard;

internal static class LogStyle
{
    /// <summary>Null keeps the terminal's own text color.</summary>
    public static Style? Get(LogLevel level) => level switch
    {
        LogLevel.Warning => new Style(Palette.Caution),
        LogLevel.Error or LogLevel.Critical => new Style(Palette.Bad),
        _ => (Style?)null
    };

    /// <summary>Empty for ordinary entries, so problems stand out also without colors.</summary>
    public static string GetSymbol(LogLevel level) => level switch
    {
        LogLevel.Warning => Symbols.Caution,
        LogLevel.Error or LogLevel.Critical => Symbols.Failed,
        _ => string.Empty
    };
}
