namespace DbCompare.Data;

// A preparation trial has no commit callback. A successful operation is only
// reported after confirmed rollback and independent cleanup verification.
internal static class RollbackOnlyTrial
{
    internal static async Task<ApplyOutcome> Run(Func<CancellationToken,Task> prepare,
        Func<CancellationToken,Task> rollback, Func<CancellationToken,Task> verifyCleanup,
        CancellationToken token)
    {
        bool prepared=false;
        try { token.ThrowIfCancellationRequested(); await prepare(token); token.ThrowIfCancellationRequested(); prepared=true; }
        catch { /* Never expose provider or connection details. Rollback is mandatory. */ }
        try { await rollback(CancellationToken.None); }
        catch { return new("unknown",0,"trial_rollback_unconfirmed","Preparation rollback acknowledgement unavailable. Inspect destination; do not retry."); }
        try
        {
            // Do not abandon confirmation because the operator cancelled the trial.
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(45));
            await verifyCleanup(deadline.Token);
        }
        catch { return new("unknown",0,"trial_cleanup_unconfirmed","Independent preparation cleanup could not be confirmed. Inspect destination; do not retry."); }
        return prepared
            ? new("rolled_back",0,"trial_preparation_verified","Preparation verified and rolled back; original table retained. Reconstruction is not authorized.")
            : new("rolled_back",0,"trial_preparation_failed","Preparation did not complete; rollback and cleanup confirmed. Recompare before another review.");
    }
}
