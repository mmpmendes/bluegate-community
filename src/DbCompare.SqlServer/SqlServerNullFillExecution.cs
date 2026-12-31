using System.Collections.Immutable;
using System.Data;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Distinct application-only operation. No caller-supplied SQL, proof or row list
// is accepted. The ordinary existing-DEFAULT association must qualify in both
// readers and the actual writer; the existing no-DEFAULT path is untouched.
public sealed class SqlServerNullFillExecution
{
    const string Prefix="sql16-fill-int-v1:";
    readonly ComparisonReport comparison;
    readonly SelectionRequest selection;
    readonly SqlServerNullFillPreview.Candidate candidate;
    readonly ExistingDefaultReviewEvidence evidence;
    readonly ImmutableArray<int?> rows;
    readonly CatalogSnapshot expected;
    public ObjectKey Key=>candidate.Column;
    public ObjectKey Table=>new(ObjectKind.Table,Key.Schema,Key.Parent!);
    public int Affected=>rows.Count(x=>x is null);
    public string Effect=>$"Substituir apenas os NULL de {Key.DisplayName} pelo DEFAULT {candidate.Literal.ToString(System.Globalization.CultureInfo.InvariantCulture)} em {Affected} linhas do destino e impor NOT NULL. Os restantes valores serão preservados.";
    static string Q(string n)=>"["+n.Replace("]","]]",StringComparison.Ordinal)+"]";
    string TableName=>Q(Table.Schema)+"."+Q(Table.Name);
    public string Update=>$"UPDATE {TableName} SET {Q(Key.Name)} = DEFAULT WHERE {Q(Key.Name)} IS NULL;";
    public string Tighten=>$"ALTER TABLE {TableName} ALTER COLUMN {Q(Key.Name)} int NOT NULL;";
    public string Commands=>Update+"\n"+Tighten;
    public ImmutableArray<CatalogObject> Expected=>expected.Objects.Where(o=>o.Id==Key.Id||o.Id==Table.Id).ToImmutableArray();
    public static bool Marked(string? marker)=>marker?.StartsWith(Prefix,StringComparison.Ordinal)==true;
    static string Physical(DropObservation o)=>ModelJson.Hash(ModelJson.Serialize(new{o.Identity,o.DdlSafe,Objects=o.Objects.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value)}));
    static string Marker(ExistingDefaultReviewEvidence e)=>Prefix+ModelJson.Hash(ModelJson.Serialize(new{e.Fingerprint,Source=Physical(e.SourcePhysical),Target=Physical(e.TargetPhysical)}));
    string RowDigest=>ModelJson.Hash(ModelJson.Serialize(new{marker=Marker(evidence),before=rows,expected=expected.Fingerprint}));
    private SqlServerNullFillExecution(ComparisonReport report,SelectionRequest request,SqlServerNullFillPreview.Candidate c,
        ExistingDefaultReviewEvidence proof,ImmutableArray<int?> values)
    {
        comparison=report;selection=request;candidate=c;evidence=proof;rows=values;
        expected=CatalogSnapshot.Create(Engine.SqlServer,report.Target.Objects.Select(o=>o.Id==c.Column.Id||o.Id==Table.Id?
            o with {Definition=report.Source.Objects.Single(src=>src.Id==o.Id).Definition}:o),report.Target.CoverageLimits);
    }
    static async Task<ExistingDefaultReviewEvidence?> Observe(ComparisonReport report,SqlServerNullFillPreview.Candidate c,
        SqlTransaction left,SqlTransaction right,CancellationToken token)
    {
        if(left.Connection is not {} a||right.Connection is not {} b||a==b||
            left.IsolationLevel is not (IsolationLevel.Serializable or IsolationLevel.Snapshot)||right.IsolationLevel is not (IsolationLevel.Serializable or IsolationLevel.Snapshot))return null;
        var sa=await SqlServerAdapter.ObserveCatalogInTransaction(a,left,token,c.Constraint);
        var tb=await SqlServerAdapter.ObserveCatalogInTransaction(b,right,token,c.Constraint);
        if(sa.Snapshot.Fingerprint!=report.SourceFingerprint||tb.Snapshot.Fingerprint!=report.TargetFingerprint||
            sa.DefaultEvidence is not {} se||tb.DefaultEvidence is not {} te)return null;
        var proof=new ExistingDefaultReviewEvidence(sa.Snapshot.Fingerprint,tb.Snapshot.Fingerprint,sa.Drop,tb.Drop,se,te);
        if(!SqlServerExistingDefaultEvidence.Matches(proof,sa.Snapshot,tb.Snapshot,c.Constraint,c.Column,c.DefaultDefinition,c.DefaultDefinition))return null;
        // ExistingDefaultEvidence proves one named association and excludes explicit
        // object/schema ACLs. Preserve native visibility conditions as well; these
        // observations do not prove absolute permission completeness.
        _=await SqlServerAdapter.ObserveNullabilityPermissions(a,left,sa.Snapshot,token);
        _=await SqlServerAdapter.ObserveNullabilityPermissions(b,right,tb.Snapshot,token);
        return proof;
    }
    public static async Task<ComparisonReport> Qualify(ComparisonReport report,SelectionRequest request,
        SqlTransaction left,SqlTransaction right,CancellationToken token)
    {
        if(SqlServerNullFillPreview.Observe(report,request) is not {} c||request.ObjectIds is not [var id])return report;
        var original=report.Differences.Single(x=>x.Id==id);
        if(original.ExportSupported||original.SelectionGranularity is not null||!original.Dependencies.IsEmpty||original.Risks.Contains(Risk.PossibleDataLoss))return report;
        var proof=await Observe(report,c,left,right,token);
        return Classify(report,request,proof);
    }
    internal static ComparisonReport Classify(ComparisonReport report,SelectionRequest request,ExistingDefaultReviewEvidence? proof)
    {
        if(SqlServerNullFillPreview.Observe(report,request) is not {} c||proof is null||request.ObjectIds is not [var id]||
            !SqlServerExistingDefaultEvidence.Matches(proof,report.Source,report.Target,c.Constraint,c.Column,c.DefaultDefinition,c.DefaultDefinition))return report;
        var original=report.Differences.Single(x=>x.Id==id);
        if(original.ExportSupported||original.SelectionGranularity is not null||!original.Dependencies.IsEmpty||original.Risks.Contains(Risk.PossibleDataLoss))return report;
        var promoted=report with {Differences=report.Differences.Replace(original,original with {ExportSupported=true,UnsupportedReason=null,
            Risks=[Risk.Locking,Risk.Dependency,Risk.Security],SelectionGranularity=Marker(proof)})};
        return Planning.CloseSelection(promoted,request) is [_]?promoted:report;
    }
    public static async Task<SqlServerNullFillExecution?> Capture(ComparisonReport report,SelectionRequest request,
        SqlTransaction left,SqlTransaction right,CancellationToken token)
    {
        if(SqlServerNullFillPreview.Observe(report,request) is not {} c||request.ObjectIds is not [var id]||
            report.Differences.Single(x=>x.Id==id) is not {ExportSupported:true} delta||!Marked(delta.SelectionGranularity)||
            Planning.CloseSelection(report,request) is not [_])return null;
        var proof=await Observe(report,c,left,right,token);
        if(proof is null||delta.SelectionGranularity!=Marker(proof))return null;
        var values=await ReadRows(c.Column,right,false,token);
        if(values.IsDefaultOrEmpty||!values.Any(x=>x is null))return null;
        var after=await Observe(report,c,left,right,token);
        if(after is null||Marker(after)!=Marker(proof))return null;
        return FromEvidence(report,request,proof,values);
    }
    internal static SqlServerNullFillExecution? FromEvidence(ComparisonReport report,SelectionRequest request,ExistingDefaultReviewEvidence? proof,ImmutableArray<int?> values)
    {
        if(SqlServerNullFillPreview.Observe(report,request) is not {} c||proof is null||request.ObjectIds is not [var id]||
            report.Differences.Single(x=>x.Id==id) is not {ExportSupported:true} delta||delta.SelectionGranularity!=Marker(proof)||
            !SqlServerExistingDefaultEvidence.Matches(proof,report.Source,report.Target,c.Constraint,c.Column,c.DefaultDefinition,c.DefaultDefinition)||
            Planning.CloseSelection(report,request) is not [_]||Canonical(values) is not {IsDefaultOrEmpty:false} ordered||!ordered.Any(v=>v is null))return null;
        return new(report,request,c,proof,ordered);
    }
    public ExportPlan Plan()=>Planning.CreatePlan(comparison,selection,Planning.CloseSelection(comparison,selection),
        "-- Bluegate SQL Server NULL fill review only\n-- "+Commands.Replace("\n","\n-- ",StringComparison.Ordinal)+"\n",
        [Effect,"Revisão dos dados: "+RowDigest,"Confirma a alteração de dados e a manutenção exclusiva. Só aplicação transacional pelo Bluegate."]);
    public bool Accepts(ExportPlan plan,string? effect,bool confirmed)=>confirmed&&effect==Effect&&plan.PlanSha256==Plan().PlanSha256;
    internal static ImmutableArray<int?> Canonical(ImmutableArray<int?> values)=>values.IsDefault||values.Length>10000?default:values.Order().ToImmutableArray();
    internal static bool RowsMatch(ImmutableArray<int?> before,ImmutableArray<int?> after,int literal,int? updated)
    {
        if(before.IsDefaultOrEmpty||after.IsDefault||before.Length!=after.Length||before.Length>10000||!before.Any(v=>v is null))return false;
        var wanted=updated is null?before:before.Select(v=>(int?)(v??literal)).ToImmutableArray();
        return (updated is null||updated==before.Count(v=>v is null))&&Canonical(wanted).SequenceEqual(Canonical(after));
    }
    static async Task<ImmutableArray<int?>> ReadRows(ObjectKey key,SqlTransaction tx,bool locked,CancellationToken token)
    {
        if(tx.Connection is not {} db||locked&&tx.IsolationLevel!=IsolationLevel.Serializable)return default;
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;
        q.CommandText=$"SELECT TOP (10001) {Q(key.Name)} FROM {Q(key.Schema)}.{Q(key.Parent!)}"+(locked?" WITH (TABLOCKX,HOLDLOCK);":";");
        var values=ImmutableArray.CreateBuilder<int?>();await using var r=await q.ExecuteReaderAsync(token);
        while(await r.ReadAsync(token)) {if(values.Count==10000)return default;values.Add(r.IsDBNull(0)?null:r.GetInt32(0));}
        return Canonical(values.ToImmutable());
    }
    static bool AfterPhysical(DropObservation before,DropObservation after,ObjectKey table)=>before.Identity==after.Identity&&before.DdlSafe&&after.DdlSafe&&before.Objects.Count==after.Objects.Count&&
        before.Objects.All(x=>after.Objects.TryGetValue(x.Key,out var a)&&(x.Key==table.Id?a==x.Value with {Modified=a.Modified}:a==x.Value));

    async Task CheckWriter(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        if(tx.Connection!=db||tx.IsolationLevel!=IsolationLevel.Serializable)throw new PlanBlockedException("sql_fill_transaction","Active serializable writer required.");
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=10;
        q.CommandText="SELECT CASE WHEN ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")=1 AND XACT_STATE()=1 AND IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND OBJECT_ID(@table,'U')=@table_id AND HAS_PERMS_BY_NAME(@table,'OBJECT','ALTER')=1 AND HAS_PERMS_BY_NAME(@table,'OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME(@table,'OBJECT','UPDATE')=1 AND HAS_PERMS_BY_NAME('sys.security_predicates','OBJECT','SELECT')=1 AND NOT EXISTS(SELECT 1 FROM sys.security_predicates WHERE target_object_id=@table_id) THEN 1 ELSE 0 END;";
        q.Parameters.Add("@table",SqlDbType.NVarChar,517).Value=TableName;q.Parameters.Add("@table_id",SqlDbType.Int).Value=evidence.Target.TableId;
        if(await q.ExecuteScalarAsync(token) is not int allowed||allowed!=1)throw new PlanBlockedException("sql_fill_writer","Existing ordinary writer permissions and metadata proof required.");
    }
    // Native association, full catalog and physical evidence are checked before
    // mutation, and checked again before commit. Only the selected table's
    // modify_date is allowed to change; DEFAULT's own identity must not change.
    public async Task VerifyBoundary(SqlTransaction source,SqlTransaction writer,int? updated,CancellationToken token)
    {
        if(source.Connection is not {} a||writer.Connection is not {} b||a==b)
            throw new PlanBlockedException("sql_fill_identity","Distinct live source and writer required.");
        await CheckWriter(b,writer,token);
        var values=await ReadRows(Key,writer,true,token);
        if(!RowsMatch(rows,values,candidate.Literal,updated))throw new PlanBlockedException("sql_fill_rows","The locked destination rows differ from the reviewed effect.");
        var sa=await SqlServerAdapter.ObserveCatalogInTransaction(a,source,token,candidate.Constraint);
        var tb=await SqlServerAdapter.ObserveCatalogInTransaction(b,writer,token,candidate.Constraint);
        if(sa.DefaultEvidence is not {} se||tb.DefaultEvidence is not {} te||
            sa.Snapshot.Fingerprint!=comparison.SourceFingerprint||tb.Snapshot.Fingerprint!=(updated is null?comparison.TargetFingerprint:expected.Fingerprint))
            throw new PlanBlockedException("sql_fill_catalog","Selected or unselected catalog differs from the reviewed state.");
        var actual=new ExistingDefaultReviewEvidence(sa.Snapshot.Fingerprint,tb.Snapshot.Fingerprint,sa.Drop,tb.Drop,se,te);
        if(!SqlServerExistingDefaultEvidence.Matches(actual,sa.Snapshot,tb.Snapshot,candidate.Constraint,Key,candidate.DefaultDefinition,candidate.DefaultDefinition)||
            se!=evidence.Source||te!=evidence.Target||!SqlServerDropExport.SameObservation(evidence.SourcePhysical,actual.SourcePhysical)||
            (updated is null?!SqlServerDropExport.SameObservation(evidence.TargetPhysical,actual.TargetPhysical):!AfterPhysical(evidence.TargetPhysical,actual.TargetPhysical,Table)))
            throw new PlanBlockedException("sql_fill_association","Reviewed table or DEFAULT physical identity, association or dependency scope changed.");
        await CheckWriter(b,writer,token);
    }
}
