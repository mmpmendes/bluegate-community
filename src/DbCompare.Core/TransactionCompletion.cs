namespace DbCompare.Core;

// One instance is owned by a single transaction executor. It records that
// COMMIT was dispatched *before* awaiting a provider response. An exception
// or failed post-commit observation cannot prove rollback. Recovery must not
// issue another commit, rollback after commit dispatch, or resend mutations.
internal enum FailedTransactionDisposition { CommitUnconfirmed, RollbackUnconfirmed, RollbackConfirmed }
internal sealed class TransactionCompletion
{
    private bool commitStarted;
    private Task<FailedTransactionDisposition>? failure;
    internal async Task Commit(Func<CancellationToken,Task> commit)
    {
        if(commitStarted||failure is not null)throw new InvalidOperationException("Transaction completion already attempted.");
        commitStarted=true;
        await commit(CancellationToken.None);
    }
    internal Task<FailedTransactionDisposition> OnFailure(Func<CancellationToken,Task> rollback)
    {
        if(commitStarted)return Task.FromResult(FailedTransactionDisposition.CommitUnconfirmed);
        return failure??=RollbackOnce(rollback);
    }
    private static async Task<FailedTransactionDisposition> RollbackOnce(Func<CancellationToken,Task> rollback)
    {
        try{await rollback(CancellationToken.None);return FailedTransactionDisposition.RollbackConfirmed;}
        catch{return FailedTransactionDisposition.RollbackUnconfirmed;}
    }
}
