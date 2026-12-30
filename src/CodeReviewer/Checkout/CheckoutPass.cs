namespace CodeReviewer.Checkout;

/// <summary>Permission to use a checkout, owned by one caller. Disposing it more than once has no effect.</summary>
internal sealed class CheckoutPass(CheckoutGate gate, bool exclusive) : IDisposable
{
    private bool _exclusive = exclusive;
    private int _disposed;

    /// <summary>Keeps the checkout as one of its shared users.</summary>
    public void Downgrade()
    {
        gate.Downgrade();
        _exclusive = false;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            gate.Release(_exclusive);
        }
    }
}
