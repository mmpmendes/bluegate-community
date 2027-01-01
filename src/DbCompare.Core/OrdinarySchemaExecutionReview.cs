namespace DbCompare.Core;

// An opaque server-held review, not a DTO accepted from a client. Its concrete
// provider subtype retains the native typed draft and restored backup evidence.
// Only the qualified provider checks its ordinary native writer and executes.
public abstract class OrdinarySchemaExecutionHandle
{
    private int consumed;
    protected OrdinarySchemaExecutionHandle(OrdinarySchemaProviderPreview providerPreview,string executionSha256,string targetDatabase,string restoredDatabase)
    {
        ProviderPreview=providerPreview;ExecutionSha256=executionSha256;TargetDatabase=targetDatabase;RestoredDatabase=restoredDatabase;
    }
    public OrdinarySchemaProviderPreview ProviderPreview {get;}
    public string ExecutionSha256 {get;}
    public string TargetDatabase {get;}
    public string RestoredDatabase {get;}
    // The provider calls this before any dispatch, even for a refused attempt.
    // The Web workspace also clears its own revision before starting the worker.
    public bool TryConsume()=>Interlocked.Exchange(ref consumed,1)==0;
    public sealed override string ToString()=>"Ordinary schema group execution review (redacted)";
}
public sealed record OrdinarySchemaExecutionApproval(string ExecutionSha256,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed,bool WholeGroupConfirmed);
public sealed record OrdinarySchemaExecutionResult(string State,string Code);
public interface IOrdinarySchemaExecutionProvider : IOrdinarySchemaReviewProvider
{
    // Independently qualified actual typed transaction + rollback/readback gate.
    // A reader capability alone can never expose the execution routes.
    bool OrdinarySchemaExecutionQualified {get;}
    // Re-evaluate the exact reviewed scope; global capability alone is not admission.
    bool CanReviewExecution(ComparisonReport report,OrdinarySchemaReviewedGroup review);
    Task<OrdinarySchemaExecutionHandle> PrepareOrdinarySchemaExecutionReviewAsync(Endpoint source,Endpoint target,Endpoint restored,
        ComparisonReport report,OrdinarySchemaReviewedGroup readReview,CancellationToken ct);
    Task<OrdinarySchemaExecutionResult> ExecuteOrdinarySchemaAsync(OrdinarySchemaExecutionHandle handle,OrdinarySchemaExecutionApproval approval,
        Endpoint source,Endpoint target,Endpoint restored,Endpoint writer,CancellationToken ct);
}

// Optional additional read-only owner input for one provider-scoped review.
// The endpoint must not be stored in a handle or used for dispatch.
public interface IOrdinarySchemaOwnerReadReviewProvider
{
    Task<OrdinarySchemaExecutionHandle> PrepareOrdinarySchemaOwnerReadReviewAsync(Endpoint source,Endpoint target,Endpoint restored,Endpoint targetOwnerRead,
        ComparisonReport report,OrdinarySchemaReviewedGroup readReview,CancellationToken ct);
}
