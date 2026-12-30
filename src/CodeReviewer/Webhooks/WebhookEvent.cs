using CodeReviewer.Persistence;

namespace CodeReviewer.Webhooks;

/// <param name="Result">What to do with the event.</param>
/// <param name="Kind">Event name from a fixed list, safe to log.</param>
/// <param name="Entry">Set only for <see cref="WebhookEventResult.Store"/>.</param>
internal sealed record WebhookEvent(WebhookEventResult Result, string Kind, NewInboxEntry? Entry = null);
