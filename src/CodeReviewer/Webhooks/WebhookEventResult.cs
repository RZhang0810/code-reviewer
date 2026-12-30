namespace CodeReviewer.Webhooks;

internal enum WebhookEventResult
{
    Store,

    /// <summary>Authentic, but nothing this application reacts to.</summary>
    Ignored,
    Malformed,

    /// <summary>The signed payload belongs to another project than the one that verified it.</summary>
    WrongProject
}
