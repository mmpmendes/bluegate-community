using System.Runtime.CompilerServices;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    private static bool VarcharCandidate(ObjectKey key,CatalogObject? source,CatalogObject? target)
    {
        if(key.Kind!=ObjectKind.Column||source is not {Supported:true}||target is not {Supported:true})return false;
        var a=Parse<ColumnDef>(source.Definition);
        var b=Parse<ColumnDef>(target.Definition);
        return VarcharLengths(a,b,out _,out _);
    }

    private static bool RequestsVarchar(ComparisonReport report,SelectionRequest selection)=>
        report.Differences.Any(d=>d.Action==ChangeAction.Change&&d.Key.Kind==ObjectKind.Column&&selection.ObjectIds.Contains(d.Id)&&
            VarcharCandidate(d.Key,report.Source.Objects.Single(x=>x.Id==d.Id),report.Target.Objects.Single(x=>x.Id==d.Id)));

    private sealed record VarcharReview(ComparisonReport Report,SelectionRequest Selection,VarcharWideningDraft Draft);
    private static readonly ConditionalWeakTable<ExportPlan,VarcharReview> VarcharReviews=new();
    private static PlanBlockedException VarcharBlocked()=>new("pg_varchar_review","Exact native VARCHAR review required.");

    private static async Task<ExportPlan> ExportVarchar(ComparisonReport report,SelectionRequest selection,
        Endpoint source,Endpoint target,CancellationToken token)
    {
        if(!VarcharWideningValidated||!VarcharSelection(report,selection,out var key)||
           !Planning.CloseSelection(report,selection).SequenceEqual([key.Id]))throw VarcharBlocked();
        await using var a=new NpgsqlConnection(SecretConnection(source));
        await using var b=new NpgsqlConnection(SecretConnection(target));
        await a.OpenAsync(token);
        await b.OpenAsync(token);
        var draft=await ReviewVarcharAsync(report,selection,a,b,token)??throw VarcharBlocked();
        var plan=VarcharPreview(report,selection,draft)??throw VarcharBlocked();
        VarcharReviews.Add(plan,new(report,selection,draft));
        return plan;
    }

    private const string VarcharPrefix="Review only. PostgreSQL VARCHAR evidence ";
    public static bool IsVarcharReview(ExportPlan plan)=>plan.Engine==Engine.PostgreSql&&
        !plan.Warnings.IsDefault&&plan.Warnings.Any(x=>x.StartsWith(VarcharPrefix,StringComparison.Ordinal));

    public sealed class VarcharExecution
    {
        private readonly VarcharTransaction transaction;
        private VarcharExecution(VarcharTransaction value,CatalogObject expected)=>(transaction,Expected)=(value,expected);
        public CatalogObject Expected {get;}
        public ObjectKey Table=>transaction.Table;
        public string Owner=>transaction.RequiredOwner;
        public string Sql=>transaction.Sql;

        public static VarcharExecution Bind(ExportPlan plan,ComparisonReport? report=null)
        {
            if(!VarcharWideningValidated||!IsVarcharReview(plan)||!VarcharReviews.TryGetValue(plan,out var review)||
               VarcharTransaction.Prepare(report??review.Report,review.Selection,review.Draft,plan,plan.PlanSha256) is not { } tx)
                throw VarcharBlocked();
            return new(tx,review.Draft.ExpectedTarget.Objects.Single(x=>x.Id==review.Draft.Column.Id));
        }

        public async Task Verify(bool after,Endpoint source,Endpoint target,NpgsqlConnection writer,NpgsqlTransaction tx,CancellationToken token)
        {
            if(!VarcharWideningValidated)throw VarcharBlocked();
            await using var a=new NpgsqlConnection(SecretConnection(source));
            await using var b=new NpgsqlConnection(SecretConnection(target));
            await a.OpenAsync(token);
            await b.OpenAsync(token);
            await transaction.Verify(after,a,b,writer,tx,token);
        }
    }
}
