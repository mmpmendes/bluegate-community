using System.Collections.Immutable;
using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // The independent native oracle passed for ordinary literal CREATE.
    // Explicitly admitted for the exact ordinary isolated normal-flow trial.
    public static bool LiteralTableApplyValidated=>true;
    // Combined DEFAULT/CHECK admission is independent of literal-only native proof.
    public static bool CombinedLiteralCheckTableApplyValidated=>true;

    public static bool IsLiteralTableScope(ExportPlan plan,ComparisonReport report)
    {
        if(plan.Engine!=Engine.PostgreSql||report.Engine!=Engine.PostgreSql)return false;
        var tables=plan.Changes.Where(c=>c.Key.Kind==ObjectKind.Table&&c.Action==ChangeAction.Add)
            .Select(c=>(c.Key.Schema,c.Key.Name)).ToHashSet();
        if(tables.Count==0)return false;
        foreach(var column in report.Source.Objects.Where(o=>o.Key.Kind==ObjectKind.Column&&o.Key.Parent is not null&&tables.Contains((o.Key.Schema,o.Key.Parent))))
        {
            // Ordinary and unsupported new-table defaults must not accidentally
            // enter the generic table/column writer.
            try{if(Parse<ColumnDef>(column.Definition).Default is not null)return true;}
            catch(JsonException){return true;}
        }
        return false;
    }

    internal static PostgreSqlLiteralTableExecution? BindLiteralTableDraft(ExportPlan plan,ComparisonReport report,bool withCheck=false)
    {
        if(plan.SourceEndpoint is null||plan.TargetEndpoint is null||plan.SourceEndpoint==plan.TargetEndpoint||
            plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||
            plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||
            !IsLiteralTableScope(plan,report)||DescribeLiteralTableDraft(plan,report,withCheck) is not { } draft)return null;
        return new(plan,draft,report.Target);
    }

    public static PostgreSqlLiteralTableExecution? PrepareLiteralTableApply(ExportPlan plan,ComparisonReport report)
        => (LiteralTableApplyValidated?BindLiteralTableDraft(plan,report):null)
           ?? (CombinedLiteralCheckTableApplyValidated?BindLiteralTableDraft(plan,report,true):null);
}

public sealed class PostgreSqlLiteralTableExecution
{
    private readonly ExportPlan plan;
    private readonly PostgreSqlAdapter.LiteralTableDraft draft;
    private readonly CatalogSnapshot initialTarget;

    internal PostgreSqlLiteralTableExecution(ExportPlan plan,PostgreSqlAdapter.LiteralTableDraft draft,CatalogSnapshot initialTarget)
    {
        this.plan=plan;this.draft=draft;this.initialTarget=initialTarget;
        var before=initialTarget.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
        ExpectedChanges=draft.Expected.Objects.Where(o=>!before.TryGetValue(o.Id,out var old)||
            ModelJson.Serialize(o)!=ModelJson.Serialize(old)).ToImmutableArray();
        EvidenceSha256=ModelJson.Hash(ModelJson.Serialize(new{Version=1,Plan=plan.PlanSha256,Sql=SqlSha256,Table=draft.Table,Owner=draft.Owner,
            Initial=initialTarget.Fingerprint,Expected=draft.Expected.Fingerprint}));
    }
    [JsonIgnore] public string Sql=>draft.Sql;
    [JsonIgnore] public ObjectKey Table=>draft.Table;
    [JsonIgnore] public string RequiredOwner=>draft.Owner;
    [JsonIgnore] public ImmutableArray<CatalogObject> ExpectedChanges{get;}
    [JsonIgnore] public bool AdmissionValidated=>draft.WithCheck?PostgreSqlAdapter.CombinedLiteralCheckTableApplyValidated:PostgreSqlAdapter.LiteralTableApplyValidated;
    public string SqlSha256=>ModelJson.Hash(Sql);
    public string EvidenceSha256{get;}

    public bool MatchesPlan(ExportPlan other)=>other.Engine==Engine.PostgreSql&&other.PlanSha256==plan.PlanSha256;
    internal bool MatchesBefore(CatalogSnapshot source,CatalogSnapshot target)=>source.Fingerprint==plan.SourceFingerprint&&target.Fingerprint==initialTarget.Fingerprint;
    internal bool MatchesAfter(CatalogSnapshot source,CatalogSnapshot target)=>source.Fingerprint==plan.SourceFingerprint&&target.Fingerprint==draft.Expected.Fingerprint;

    private void RequireActive(NpgsqlConnection source,NpgsqlTransaction sourceTx,NpgsqlConnection writer,NpgsqlTransaction writerTx)
    {
        if(!AdmissionValidated)
            throw new PlanBlockedException("pg_literal_table_gate","Ordinary literal table creation awaits complete product qualification.");
        if(ReferenceEquals(source,writer)||!ReferenceEquals(sourceTx.Connection,source)||
           !ReferenceEquals(writerTx.Connection,writer)||writerTx.IsolationLevel!=IsolationLevel.Serializable)
            throw new PlanBlockedException("pg_literal_table_transaction","Distinct source and serializable destination writer observations are required.");
    }
    private async Task RequireOwner(NpgsqlConnection writer,NpgsqlTransaction tx,CancellationToken token)
    {
        await using var q=new NpgsqlCommand("SELECT session_user=current_user AND current_user=@owner AND has_schema_privilege(@schema,'CREATE') AND has_schema_privilege(@schema,'USAGE')",writer,tx){CommandTimeout=15};
        q.Parameters.AddWithValue("owner",RequiredOwner);q.Parameters.AddWithValue("schema",Table.Schema);
        if(await q.ExecuteScalarAsync(token) is not true)
            throw new PlanBlockedException("pg_literal_table_owner","The reviewed ordinary schema owner is required with existing CREATE and USAGE.");
    }
    public async Task VerifyBefore(NpgsqlConnection source,NpgsqlTransaction sourceTx,NpgsqlConnection writer,NpgsqlTransaction writerTx,CatalogSnapshot sourceCatalog,CatalogSnapshot targetCatalog,CancellationToken token)
    {
        RequireActive(source,sourceTx,writer,writerTx);
        if(!MatchesBefore(sourceCatalog,targetCatalog))throw new PlanBlockedException("pg_literal_table_catalog","Actual source or destination catalog differs from review.");
        await RequireOwner(writer,writerTx,token);
    }

    public async Task VerifyAfter(NpgsqlConnection source,NpgsqlTransaction sourceTx,NpgsqlConnection writer,NpgsqlTransaction writerTx,CatalogSnapshot sourceCatalog,CatalogSnapshot targetCatalog,CancellationToken token)
    {
        RequireActive(source,sourceTx,writer,writerTx);
        if(!MatchesAfter(sourceCatalog,targetCatalog))
            throw new PlanBlockedException("pg_literal_table_catalog","Actual complete source and target catalogs do not match the reviewed postcondition.");
        await RequireOwner(writer,writerTx,token);
        // No data is read from the source. The exact created ordinary heap
        // must be empty, not a copied table populated from source values.
        static string Q(string n)=>"\""+n.Replace("\"","\"\"",StringComparison.Ordinal)+"\"";
        await using var q=new NpgsqlCommand("SELECT NOT EXISTS(SELECT 1 FROM "+Q(Table.Schema)+"."+Q(Table.Name)+");",writer,writerTx){CommandTimeout=15};
        if(await q.ExecuteScalarAsync(token) is not true)
            throw new PlanBlockedException("pg_literal_table_rows","The new destination table is not empty.");
    }
}
