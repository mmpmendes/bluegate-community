using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Dedicated bounded writer admission; not the legacy populated-schema path.
    // Must remain closed until independently proved actual writer and normal Web.
    public static bool ComposedSchemaNativeProductWriterQualified=>true;
    public bool OrdinarySchemaExecutionQualified=>ComposedSchemaNativeProductWriterQualified||RelatedSchemaNativeWriterQualified||ExistingComposedSchemaWriterQualified||PopulatedRelatedSchemaWriterQualified;
    internal static bool SchemaScopeWriterQualified(bool existing,bool related,bool newIndependent,bool newRelated,bool existingIndependent,bool existingRelated)
        =>existing?(related?existingRelated:existingIndependent):(related?newRelated:newIndependent);
    public bool CanReviewExecution(ComparisonReport report,OrdinarySchemaReviewedGroup review)=>
        review.CanReviewExecution&&review.RequiresTargetOwnerRead==(ExistingSchemaSelection(report,review.CatalogId)&&RelatedSelection(report,review.CatalogId))&&report.Engine==Engine.PostgreSql&&review.Engine==report.Engine&&
        review.SourceFingerprint==report.SourceFingerprint&&review.TargetFingerprint==report.TargetFingerprint&&
        report.Source.Objects.Any(o=>o.Id==review.CatalogId&&o.Key.Kind==ObjectKind.Schema)&&
        SchemaScopeWriterQualified(ExistingSchemaSelection(report,review.CatalogId),RelatedSelection(report,review.CatalogId),
            ComposedSchemaNativeReaderQualified&&ComposedSchemaNativeProductWriterQualified,RelatedSchemaNativeReaderQualified&&RelatedSchemaNativeWriterQualified,
            ExistingComposedSchemaReaderQualified&&ExistingComposedSchemaWriterQualified,PopulatedRelatedSchemaReaderQualified&&PopulatedRelatedSchemaWriterQualified);
    private sealed class ComposedSchemaProductHandle(ComposedSchemaExecutionReview actual,OrdinarySchemaProviderPreview preview)
        :OrdinarySchemaExecutionHandle(preview,actual.Hash,actual.Report.TargetEndpoint!.Database,actual.RestoreEndpoint.Database)
    {
        internal ComposedSchemaExecutionReview Actual {get;}=actual;
    }
    private sealed class RelatedSchemaProductHandle(RelatedSchemaExecutionReview actual,OrdinarySchemaProviderPreview preview)
        :OrdinarySchemaExecutionHandle(preview,actual.Hash,actual.Report.TargetEndpoint!.Database,actual.RestoreEndpoint.Database)
    {
        internal RelatedSchemaExecutionReview Actual {get;}=actual;
    }
    private sealed class ExistingComposedSchemaProductHandle(ExistingComposedSchemaExecutionReview actual,OrdinarySchemaProviderPreview preview)
        :OrdinarySchemaExecutionHandle(preview,actual.Hash,actual.Report.TargetEndpoint!.Database,actual.RestoreEndpoint.Database)
    {
        internal ExistingComposedSchemaExecutionReview Actual {get;}=actual;
    }
    private sealed class PopulatedRelatedSchemaProductHandle(PopulatedRelatedSchemaExecutionReview actual,OrdinarySchemaProviderPreview preview)
        :OrdinarySchemaExecutionHandle(preview,actual.Hash,actual.Report.TargetEndpoint!.Database,actual.RestoreEndpoint.Database)
    {
        internal PopulatedRelatedSchemaExecutionReview Actual {get;}=actual;
    }
    public async Task<OrdinarySchemaExecutionHandle> PrepareOrdinarySchemaExecutionReviewAsync(Endpoint source,Endpoint target,Endpoint restored,
        ComparisonReport report,OrdinarySchemaReviewedGroup readReview,CancellationToken ct)
    {
        if(ExistingSchemaSelection(report,readReview.CatalogId))
        {
            if(RelatedSelection(report,readReview.CatalogId))
                throw new PlanBlockedException("pg_populated_related_owner_read_required","This scope requires a separate target owner read connection during review.");
            if(!ExistingComposedSchemaWriterQualified)throw new PlanBlockedException("pg_existing_composed_schema_writer_pending","Native existing empty schema writer qualification pending.");
            var existing=await PrepareExistingComposedSchemaExecutionReviewAsync(source,target,restored,report,readReview.CatalogId,ct);
            var current=BuildExistingComposedSchemaPreview(existing.Draft,existing.Source,existing.Target);
            if(OrdinarySchemaReview.Bind(report,readReview.CatalogId,current).ReviewSha256!=readReview.ReviewSha256)
                throw new PlanBlockedException("pg_existing_composed_schema_stale_review","Recompare and review the exact current schema group.");
            return new ExistingComposedSchemaProductHandle(existing,current);
        }
        if(RelatedSelection(report,readReview.CatalogId))
        {
            if(!RelatedSchemaNativeWriterQualified)throw new PlanBlockedException("pg_related_schema_writer_pending","Native related schema writer qualification pending.");
            var native=await PrepareRelatedSchemaExecutionReviewAsync(source,target,restored,report,readReview.CatalogId,ct);
            var preview=BuildRelatedSchemaPreview(native.Draft,native.Source,native.Target);
            var bound=OrdinarySchemaReview.Bind(report,readReview.CatalogId,preview);
            if(bound.ReviewSha256!=readReview.ReviewSha256)throw new PlanBlockedException("pg_related_schema_stale_review","Recompare and review the exact current schema group.");
            return new RelatedSchemaProductHandle(native,preview);
        }
        if(!ComposedSchemaNativeProductWriterQualified)throw new PlanBlockedException("pg_composed_schema_writer_pending","Native multi-heap schema writer qualification pending.");
        var actual=await PrepareComposedSchemaExecutionReviewAsync(source,target,restored,report,readReview.CatalogId,ct);
        var reviewed=BuildComposedSchemaPreview(actual.Draft,actual.Source,actual.Target);
        var fresh=OrdinarySchemaReview.Bind(report,readReview.CatalogId,reviewed);
        if(fresh.ReviewSha256!=readReview.ReviewSha256)throw new PlanBlockedException("pg_composed_schema_stale_review","Recompare and review the exact current schema group.");
        return new ComposedSchemaProductHandle(actual,reviewed);
    }
    public async Task<OrdinarySchemaExecutionHandle> PrepareOrdinarySchemaOwnerReadReviewAsync(Endpoint source,Endpoint target,Endpoint restored,Endpoint targetOwnerRead,
        ComparisonReport report,OrdinarySchemaReviewedGroup readReview,CancellationToken ct)
    {
        if(!readReview.RequiresTargetOwnerRead||!ExistingSchemaSelection(report,readReview.CatalogId)||!RelatedSelection(report,readReview.CatalogId)||!CanReviewExecution(report,readReview))
            throw new PlanBlockedException("pg_populated_related_owner_read_scope","Target owner read is only admitted for the exact qualified populated scope.");
        var native=await PreparePopulatedRelatedSchemaExecutionReviewAsync(source,target,restored,targetOwnerRead,report,readReview.CatalogId,ct);
        var preview=BuildPopulatedRelatedSchemaPreview(native.Draft,native.Source,native.Target);
        if(OrdinarySchemaReview.Bind(report,readReview.CatalogId,preview).ReviewSha256!=readReview.ReviewSha256)
            throw new PlanBlockedException("pg_populated_related_stale_review","Recompare and review the exact current schema group.");
        return new PopulatedRelatedSchemaProductHandle(native,preview);
    }
    public async Task<OrdinarySchemaExecutionResult> ExecuteOrdinarySchemaAsync(OrdinarySchemaExecutionHandle handle,OrdinarySchemaExecutionApproval approval,
        Endpoint source,Endpoint target,Endpoint restored,Endpoint writer,CancellationToken ct)
    {
        if(handle is ExistingComposedSchemaProductHandle existing)
        {
            if(!ExistingComposedSchemaWriterQualified)return new("rejected","pg_existing_composed_schema_writer_pending");
            if(!existing.TryConsume()||approval.ExecutionSha256!=existing.ExecutionSha256||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed||!approval.WholeGroupConfirmed)
                return new("rejected","pg_existing_composed_schema_consumed_or_confirmation");
            var outcome=await ExecuteExistingComposedSchemaNativeAsync(existing.Actual,new ExistingComposedSchemaApproval(approval.ExecutionSha256,approval.Reviewed,approval.BackupConfirmed,approval.MaintenanceConfirmed),source,target,restored,writer,false,ct);
            return new(outcome.State,outcome.Code);
        }
        if(handle is PopulatedRelatedSchemaProductHandle populated)
        {
            if(!PopulatedRelatedSchemaWriterQualified)return new("rejected","pg_populated_related_writer_pending");
            if(!populated.TryConsume()||approval.ExecutionSha256!=populated.ExecutionSha256||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed||!approval.WholeGroupConfirmed)
                return new("rejected","pg_populated_related_consumed_or_confirmation");
            var outcome=await ExecutePopulatedRelatedSchemaNativeAsync(populated.Actual,new RelatedSchemaApproval(approval.ExecutionSha256,approval.Reviewed,approval.BackupConfirmed,approval.MaintenanceConfirmed),source,target,restored,writer,false,ct);
            return new(outcome.State,outcome.Code);
        }
        if(handle is RelatedSchemaProductHandle related)
        {
            if(!RelatedSchemaNativeWriterQualified)return new("rejected","pg_related_schema_writer_pending");
            if(!related.TryConsume()||approval.ExecutionSha256!=related.ExecutionSha256||!approval.Reviewed||!approval.BackupConfirmed||
                !approval.MaintenanceConfirmed||!approval.WholeGroupConfirmed)
                return new("rejected","pg_related_schema_consumed_or_confirmation");
            var outcome=await ExecuteRelatedSchemaNativeAsync(related.Actual,new RelatedSchemaApproval(approval.ExecutionSha256,approval.Reviewed,approval.BackupConfirmed,approval.MaintenanceConfirmed),
                source,target,restored,writer,false,ct);
            return new(outcome.State,outcome.Code);
        }
        if(!ComposedSchemaNativeProductWriterQualified)return new("rejected","pg_composed_schema_writer_pending");
        if(handle is not ComposedSchemaProductHandle native||!native.TryConsume()||approval.ExecutionSha256!=native.ExecutionSha256||
            !approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed||!approval.WholeGroupConfirmed)
            return new("rejected","pg_composed_schema_consumed_or_confirmation");
        var result=await ExecuteComposedSchemaNativeAsync(native.Actual,new ComposedSchemaApproval(approval.ExecutionSha256,approval.Reviewed,approval.BackupConfirmed,approval.MaintenanceConfirmed),
            source,target,restored,writer,false,ct);
        return new(result.State,result.Code);
    }
}
