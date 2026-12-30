namespace CodeReviewer.Persistence;

internal enum ApprovalState
{
    Approving,
    Approved,
    Withdrawing,
    Withdrawn,
    ApprovalFailed,
    WithdrawalFailed
}
