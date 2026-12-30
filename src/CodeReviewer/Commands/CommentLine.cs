namespace CodeReviewer.Commands;

/// <summary>One line of a comment without its HTML comments.</summary>
internal sealed record CommentLine(CommentLineKind Kind, string Text)
{
    public bool HasText => Kind == CommentLineKind.Text && !string.IsNullOrWhiteSpace(Text);
}
