using DbCompare.Core;

// Pure deterministic test doubles. No database provider or network is opened.
// Both possible realities behind a missing acknowledgement are modeled.
internal static class TransactionCompletionTests
{
    internal static async Task Run(Action<bool,string> check)
    {
        foreach(var applied in new[]{false,true})
        foreach(var synchronous in new[]{false,true})
        {
            var boundary=new TransactionCompletion();var commits=0;var rollbacks=0;var durableRows=0;
            Task Commit(CancellationToken ct)
            {
                check(!ct.IsCancellationRequested,"Commit independent of request cancellation");
                commits++;if(applied)durableRows++;
                if(synchronous)throw new IOException("Synthetic absent acknowledgement");
                return Task.FromException(new IOException("Synthetic absent acknowledgement"));
            }
            Task Rollback(CancellationToken ct){rollbacks++;return Task.CompletedTask;}
            try{await boundary.Commit(Commit);throw new Exception("Synthetic commit falsely acknowledged");}
            catch(IOException){}
            check(await boundary.OnFailure(Rollback)==FailedTransactionDisposition.CommitUnconfirmed,"Missing COMMIT acknowledgement classified unknown");
            check(await boundary.OnFailure(Rollback)==FailedTransactionDisposition.CommitUnconfirmed,"Read of failure disposition remains unknown");
            try{await boundary.Commit(Commit);throw new Exception("Duplicate commit allowed");}
            catch(InvalidOperationException){}
            check(commits==1&&rollbacks==0&&durableRows==(applied?1:0),"No duplicate commit, no rollback after an attempted commit");
        }
        foreach(var rollbackFails in new[]{false,true})
        {
            var boundary=new TransactionCompletion();var rollbacks=0;var commits=0;
            Task Rollback(CancellationToken ct)
            {
                check(!ct.IsCancellationRequested,"Rollback independent of request cancellation");
                rollbacks++;return rollbackFails?Task.FromException(new OperationCanceledException("Synthetic absent acknowledgement")):Task.CompletedTask;
            }
            var expected=rollbackFails?FailedTransactionDisposition.RollbackUnconfirmed:FailedTransactionDisposition.RollbackConfirmed;
            check(await boundary.OnFailure(Rollback)==expected,"Rollback disposition matches acknowledgement");
            check(await boundary.OnFailure(Rollback)==expected&&rollbacks==1,"Rollback is never resent");
            try{await boundary.Commit(_=>{commits++;return Task.CompletedTask;});throw new Exception("Commit after failed transaction allowed");}
            catch(InvalidOperationException){}
            check(commits==0,"Commit unavailable after rollback attempt");
        }
        {
            var boundary=new TransactionCompletion();var commits=0;var rollbacks=0;
            await boundary.Commit(_=>{commits++;return Task.CompletedTask;});
            check(commits==1,"Ordinary commit acknowledgement returned");
            check(await boundary.OnFailure(_=>{rollbacks++;return Task.CompletedTask;})==FailedTransactionDisposition.CommitUnconfirmed&&rollbacks==0,
                "Failed independent post-commit verification remains unknown, no rollback");
        }
    }
}
