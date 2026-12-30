using Spectre.Console;

namespace CodeReviewer.Terminal;

/// <summary>
/// The colors of the console screens, one for each meaning. Ordinary text keeps the terminal's own color. A color never
/// carries a meaning alone: a symbol or word always says the same.
/// </summary>
internal static class Palette
{
    /// <summary>Headings and keys.</summary>
    public static readonly Color Heading = new(203, 166, 247);

    /// <summary>Work in progress.</summary>
    public static readonly Color Accent = new(137, 220, 235);
    public static readonly Color Good = new(166, 227, 161);

    /// <summary>Waiting in the queue.</summary>
    public static readonly Color Queued = new(249, 226, 175);
    public static readonly Color Caution = new(250, 179, 135);
    public static readonly Color Bad = new(243, 139, 168);
    public static readonly Color Project = new(137, 180, 250);
    public static readonly Color Muted = new(147, 153, 178);
    public static readonly Color Line = new(98, 104, 128);

    public static readonly Style Strong = new(decoration: Decoration.Bold);
    public static readonly Style Title = new(Heading, decoration: Decoration.Bold);
}
