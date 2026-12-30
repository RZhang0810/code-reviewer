namespace CodeReviewer.Checkout;

/// <summary>
/// Shared and exclusive use of one checkout in strict arrival order. A waiting refresh therefore blocks later readers
/// and cannot starve. One process owns all checkouts, so no lock across processes is needed.
/// </summary>
internal sealed class CheckoutGate
{
    private readonly Lock _sync = new();
    private readonly LinkedList<Waiter> _waiters = new();
    private int _sharedUsers;
    private bool _exclusiveUser;

    public async Task<CheckoutPass> EnterAsync(bool exclusive, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LinkedListNode<Waiter> node;
        lock (_sync)
        {
            if (_waiters.Count == 0 && CanAdmit(exclusive))
            {
                return Admit(exclusive);
            }

            node = _waiters.AddLast(new Waiter(exclusive));
        }

        await using CancellationTokenRegistration registration =
            cancellationToken.Register(() => Withdraw(node, cancellationToken));
        return await node.Value.Admission.Task;
    }

    /// <summary>Returns null when anyone uses the checkout or waits for it.</summary>
    public CheckoutPass? TryEnterExclusive()
    {
        lock (_sync)
        {
            return _waiters.Count == 0 && CanAdmit(exclusive: true) ? Admit(exclusive: true) : null;
        }
    }

    /// <summary>Turns the exclusive user into a shared one without letting another refresh in between.</summary>
    public void Downgrade()
    {
        lock (_sync)
        {
            _exclusiveUser = false;
            _sharedUsers++;
            AdmitWaiters();
        }
    }

    public void Release(bool exclusive)
    {
        lock (_sync)
        {
            if (exclusive)
            {
                _exclusiveUser = false;
            }
            else
            {
                _sharedUsers--;
            }

            AdmitWaiters();
        }
    }

    private void Withdraw(LinkedListNode<Waiter> node, CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            if (node.List is null)
            {
                // Already admitted. The caller receives the pass and disposes it.
                return;
            }

            _waiters.Remove(node);
            node.Value.Admission.TrySetCanceled(cancellationToken);

            // Readers behind a cancelled refresh may be able to continue now.
            AdmitWaiters();
        }
    }

    private void AdmitWaiters()
    {
        while (_waiters.First is { } next && CanAdmit(next.Value.Exclusive))
        {
            _waiters.RemoveFirst();
            next.Value.Admission.TrySetResult(Admit(next.Value.Exclusive));
        }
    }

    private bool CanAdmit(bool exclusive) => !_exclusiveUser && (!exclusive || _sharedUsers == 0);

    private CheckoutPass Admit(bool exclusive)
    {
        if (exclusive)
        {
            _exclusiveUser = true;
        }
        else
        {
            _sharedUsers++;
        }

        return new CheckoutPass(this, exclusive);
    }

    private sealed class Waiter(bool exclusive)
    {
        public bool Exclusive { get; } = exclusive;

        /// <summary>Continuations run elsewhere, never inside the lock.</summary>
        public TaskCompletionSource<CheckoutPass> Admission { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
