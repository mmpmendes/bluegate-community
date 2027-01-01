using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Dedicated bounded writer admission; not the legacy populated-schema path.
    // Must remain closed until independently proved actual writer and normal Web.
    public static bool ComposedSchemaNativeProductWriterQualified=>false;
    public bool OrdinarySchemaExecutionQualified=>ComposedSchemaNativeProductWriterQualified;
    private sealed class ComposedSchemaProductHandle(ComposedSchemaExecutionReview actual,OrdinarySchemaProviderPreview preview)
        :OrdinarySchemaExecutionHandle(preview,actual.Hash,actual.Report.TargetEndpoint!.Database,actual.RestoreEndpoint.Database)
    {
        internal ComposedSchemaExecutionReview Actual {get;}=actual;
    }
    public async Task<OrdinarySchemaExecutionHandle> PrepareOrdinarySchemaExecutionReviewAsync(Endpoint source,Endpoint target,Endpoint restored,
        ComparisonReport report,OrdinarySchemaReviewedGroup readReview,CancellationToken ct)
    {
        if(!ComposedSchemaNativeProductWriterQualified)throw new PlanBlockedException("pg_composed_schema_writer_pending","Native multi-heap schema writer qualification pending.");
        var actual=await PrepareComposedSchemaExecutionReviewAsync(source,target,restored,report,readReview.CatalogId,ct);
        var reviewed=BuildComposedSchemaPreview(actual.Draft,actual.Source,actual.Target);
        var fresh=OrdinarySchemaReview.Bind(report,readReview.CatalogId,reviewed);
        if(fresh.ReviewSha256!=readReview.ReviewSha256)throw new PlanBlockedException("pg_composed_schema_stale_review","Recompare and review the exact current schema group.");
        return new ComposedSchemaProductHandle(actual,reviewed);
    }
    public async Task<OrdinarySchemaExecutionResult> ExecuteOrdinarySchemaAsync(OrdinarySchemaExecutionHandle handle,OrdinarySchemaExecutionApproval approval,
        Endpoint source,Endpoint target,Endpoint restored,Endpoint writer,CancellationToken ct)
    {
        if(!ComposedSchemaNativeProductWriterQualified)return new("rejected","pg_composed_schema_writer_pending");
        if(handle is not ComposedSchemaProductHandle native||!native.TryConsume()||approval.ExecutionSha256!=native.ExecutionSha256||
            !approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed||!approval.WholeGroupConfirmed)
            return new("rejected","pg_composed_schema_consumed_or_confirmation");
        var result=await ExecuteComposedSchemaNativeAsync(native.Actual,new ComposedSchemaApproval(approval.ExecutionSha256,approval.Reviewed,approval.BackupConfirmed,approval.MaintenanceConfirmed),
            source,target,restored,writer,false,ct);
        return new(result.State,result.Code);
    }
}
