namespace CodeReviewer.Webhooks;

/// <param name="IsAuthentic">True only when the selected project's own credential verified the delivery.</param>
/// <param name="Key">Deduplication key. Null when an authentic legacy delivery carries no usable ID.</param>
internal readonly record struct DeliveryIdentity(bool IsAuthentic, string? Key)
{
    public static DeliveryIdentity Rejected => default;

    public static DeliveryIdentity Authentic(string? key) => new(true, key);
}
