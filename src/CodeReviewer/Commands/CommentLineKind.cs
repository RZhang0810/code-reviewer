namespace CodeReviewer.Commands;

internal enum CommentLineKind
{
    /// <summary>Text the author wrote as a normal paragraph or list. A blank line also has this kind.</summary>
    Text,
    Quote,
    Code
}
