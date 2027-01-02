using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// A server-side capability constructed only from the typed reviewed plan.
// This type does not itself enable automatic application; the Web gate remains
// closed pending a disposable native SQL Server gate.
public sealed class SqlServerFiniteWideningExecution
{
    private readonly SqlServerWideningStatisticsReview.Review review;
    private SqlServerWideningStatisticsReview.Bound? writerBefore;
    private readonly SqlServerFiniteWideningApply.Scope scope;
    private readonly int originalVarcharCapacity;
    private SqlServerIntegerWideningRows.Snapshot? integerRows;
    private SqlServerNullableVarcharWideningRows.Snapshot? varcharRows;
    internal SqlServerFiniteWideningExecution(string sql,ObjectKey table,ImmutableArray<CatalogObject> expected,SqlServerWideningStatisticsReview.Review review,SqlServerFiniteWideningApply.Scope scope,int originalVarcharCapacity)
        =>(Sql,Table,Expected,this.review,this.scope,this.originalVarcharCapacity)=(sql,table,expected,review,scope,originalVarcharCapacity);
    public string Sql {get;}
    public ObjectKey Table {get;}
    public ImmutableArray<CatalogObject> Expected {get;}
    public string EvidenceSha256=>SqlServerWideningStatisticsReview.Digest(review);
    public bool MatchesFreshPlan(ExportPlan plan)=>SqlServerWideningStatisticsReview.SameReview(review,SqlServerWideningStatisticsReview.ForPlan(plan));
    public async Task CheckSource(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        var observed=await SqlServerWideningStatisticsReview.Capture(db,tx,Table,SqlServerAdapter.Kind,token);
        if(!SqlServerWideningStatisticsReview.SameBefore(review.Source,observed))throw new PlanBlockedException("widening_source_statistics","Source identity or empty statistics evidence changed");
    }
    public async Task CheckWriterBefore(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        writerBefore=null;integerRows=null;varcharRows=null;
        var observed=await SqlServerWideningStatisticsReview.Capture(db,tx,Table,SqlServerAdapter.Kind,token);
        if(!SqlServerWideningStatisticsReview.WriterBefore(review,observed))throw new PlanBlockedException("widening_statistics_precondition","Destination identity or empty statistics evidence changed");
        // Observe the actual writer's existing privileges under the locked
        // transaction. Never grant permissions or impersonate another role.
        static string Q(string name)=>"["+name.Replace("]","]]",StringComparison.Ordinal)+"]";
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=10;
        q.CommandText="SELECT CASE WHEN HAS_PERMS_BY_NAME(@qualified,N'OBJECT',N'SELECT')=1 AND HAS_PERMS_BY_NAME(@qualified,N'OBJECT',N'ALTER')=1 THEN 1 ELSE 0 END;";
        q.Parameters.Add(new SqlParameter("@qualified",System.Data.SqlDbType.NVarChar,520){Value=Q(Table.Schema)+"."+Q(Table.Name)});
        if(await q.ExecuteScalarAsync(token) is not int allowed||allowed!=1)throw new PlanBlockedException("widening_writer_permission","Widening requires an existing effective SELECT and ALTER permission on the reviewed table");
        if(scope==SqlServerFiniteWideningApply.Scope.SmallintToInt)
        {
            integerRows=await SqlServerIntegerWideningRows.Before(db,tx,Table,Expected[0].Key,EvidenceSha256,token);
            // Retain the same precondition after the bounded row read; if the
            // engine materialized statistics while reading, do not execute ALTER.
            observed=await SqlServerWideningStatisticsReview.Capture(db,tx,Table,SqlServerAdapter.Kind,token);
            if(!SqlServerWideningStatisticsReview.WriterBefore(review,observed))
                throw new PlanBlockedException("integer_widening_statistics","Destination identity or empty statistics evidence changed during value verification.");
        }
        if(scope is SqlServerFiniteWideningApply.Scope.NullableVarchar or SqlServerFiniteWideningApply.Scope.NullableVarcharGeneral)
        {
            varcharRows=await SqlServerNullableVarcharWideningRows.Before(db,tx,Table,Expected[0].Key,EvidenceSha256,originalVarcharCapacity,token);
            observed=await SqlServerWideningStatisticsReview.Capture(db,tx,Table,SqlServerAdapter.Kind,token);
            if(!SqlServerWideningStatisticsReview.WriterBefore(review,observed))
                throw new PlanBlockedException("varchar_widening_statistics","Destination identity or empty statistics evidence changed during value verification.");
        }
        writerBefore=observed;
    }
    public async Task CheckWriterAfter(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        if(scope==SqlServerFiniteWideningApply.Scope.SmallintToInt)
            await SqlServerIntegerWideningRows.VerifyAfter(db,tx,Table,Expected[0].Key,EvidenceSha256,integerRows,token);
        if(scope is SqlServerFiniteWideningApply.Scope.NullableVarchar or SqlServerFiniteWideningApply.Scope.NullableVarcharGeneral)
            await SqlServerNullableVarcharWideningRows.VerifyAfter(db,tx,Table,Expected[0].Key,EvidenceSha256,originalVarcharCapacity,varcharRows,token);
        var observed=await SqlServerWideningStatisticsReview.Capture(db,tx,Table,SqlServerAdapter.Kind,token);
        if(!SqlServerWideningStatisticsReview.WriterAfter(review,writerBefore,observed))throw new PlanBlockedException("widening_statistics_postcondition","Destination identity or empty statistics evidence changed");
    }
}

public static class SqlServerFiniteWideningApply
{
    // Local isolated candidate, authorized solely for disposable native validation.
    // Fixed policy, never settable by request/configuration/test. All review,
    // physical evidence, locks, privileges, trigger and rollback guards remain.
    public static bool NativeGatePassed=>true;
    // Integer ALTER may rewrite the physical heap. Keep this new scope
    // independently closed until native execution and ordinary writer proofs.
    // No configuration/request may open it; the qualified string scope above
    // is unchanged.
    internal static bool IntegerNativeGatePassed=>false;
    // Native evidence: ordinary SQL Server 2022 varchar(10) NULL -> varchar(40)
    // NULL, exact SQL_Latin1_General_CP1_CI_AS; independent from other variants.
    internal static bool NullableVarcharNativeGatePassed=>true;
    // Native finite-width reference covers both limits and representative intermediate widths.
    internal static bool NullableVarcharGeneralNativeGatePassed=>true;
    internal enum Scope { Unsupported, FiniteString, SmallintToInt, NullableVarchar, NullableVarcharGeneral }
    private static bool Admitted(Scope scope)=>scope switch
    {
        Scope.FiniteString=>NativeGatePassed,
        Scope.NullableVarchar=>NativeGatePassed&&NullableVarcharNativeGatePassed,
        Scope.NullableVarcharGeneral=>NativeGatePassed&&NullableVarcharGeneralNativeGatePassed,
        Scope.SmallintToInt=>NativeGatePassed&&IntegerNativeGatePassed,
        _=>false
    };
    private static string? S(JsonNode? n,string key)=>n?[key]?.GetValue<string>();
    private static bool Boolean(JsonObject x,string key)=>x[key] is JsonValue v&&v.TryGetValue<bool>(out _);
    internal static bool Candidate(CatalogSnapshot a,CatalogSnapshot b,CatalogObject source,CatalogObject target,ObjectKey table)
        =>Admitted(Classify(a,b,source,target,table));
    // Pure typed classification: not authorization to construct a writer.
    internal static Scope Classify(CatalogSnapshot a,CatalogSnapshot b,CatalogObject source,CatalogObject target,ObjectKey table)
    {
        try
        {
            if(source.Key.Kind!=ObjectKind.Column||source.Key!=target.Key||source.Key.Parent!=table.Name||source.Key.Schema!=table.Schema||
                !source.Supported||!target.Supported||table.Kind!=ObjectKind.Table)return Scope.Unsupported;
            const string version="SQL Server catalog major version: 16";
            var evidence=SqlServerSimpleIndexApply.UniqueTableEvidence(table);
            if(!a.CoverageLimits.Contains(version)||!b.CoverageLimits.Contains(version)||!a.CoverageLimits.Contains(evidence)||!b.CoverageLimits.Contains(evidence))return Scope.Unsupported;
            var schema=new ObjectKey(ObjectKind.Schema,table.Schema,table.Schema);
            var sa=a.Objects.SingleOrDefault(x=>x.Id==schema.Id);var sb=b.Objects.SingleOrDefault(x=>x.Id==schema.Id);
            var pa=a.Objects.SingleOrDefault(x=>x.Id==table.Id);var pb=b.Objects.SingleOrDefault(x=>x.Id==table.Id);
            if(sa is null||sb is null||sa.Definition!=sb.Definition||!SqlServerNullabilityExport.DboSchema(sa)||!SqlServerNullabilityExport.DboSchema(sb)||pa is null||pb is null)return Scope.Unsupported;
            var p=JsonNode.Parse(pa.Definition)?.AsObject();var q=JsonNode.Parse(pb.Definition)?.AsObject();
            var c=JsonNode.Parse(source.Definition)?.AsObject();var d=JsonNode.Parse(target.Definition)?.AsObject();
            if(p is null||q is null||c is null||d is null||!SqlServerNullabilityExport.OrdinaryTable(pa,p)||!SqlServerNullabilityExport.OrdinaryTable(pb,q)||
                !SqlServerNullabilityExport.OrdinaryColumn(c)||!SqlServerNullabilityExport.OrdinaryColumn(d)||
                p["columns"] is not JsonArray {Count:1} pc||q["columns"] is not JsonArray {Count:1} qc||
                !JsonNode.DeepEquals(pc[0],c)||!JsonNode.DeepEquals(qc[0],d)||!Boolean(c,"is_nullable")||!Boolean(d,"is_nullable"))return Scope.Unsupported;
            var type=S(c,"typeName");var wide=c["max_length"]?.GetValue<int>()??0;var narrow=d["max_length"]?.GetValue<int>()??0;
            var nullable=c["is_nullable"]!.GetValue<bool>();
            if(SqlServerAdapter.SafeColumnDefinition(source,false) is null||SqlServerAdapter.SafeColumnDefinition(target,false) is null)return Scope.Unsupported;
            Scope scope;
            string[] changedFields;
            // Existing admitted native scope is unchanged: varchar NOT NULL or nvarchar NULL.
            if(type is "varchar" or "nvarchar")
            {
                if(c["is_ansi_padded"] is not JsonValue ansi||!ansi.TryGetValue<bool>(out var padded)||!padded||type=="nvarchar"&&!nullable||S(d,"typeName")!=type||S(c,"typeSchema")!="sys"||string.IsNullOrWhiteSpace(S(c,"collation_name"))||
                    narrow<=0||wide<=narrow||wide>8000||type=="nvarchar"&&(wide%2!=0||narrow%2!=0))return Scope.Unsupported;
                if(type=="varchar"&&nullable)
                {
                    // Keep the separately qualified original case available.
                    // General finite capacity uses its own native gate; the exact
                    // existing collation and ordinary metadata policy are unchanged.
                    if(S(c,"collation_name")!="SQL_Latin1_General_CP1_CI_AS")return Scope.Unsupported;
                    scope=narrow==10&&wide==40?Scope.NullableVarchar:Scope.NullableVarcharGeneral;
                }
                else scope=Scope.FiniteString;
                changedFields=["max_length"];
            }
            // First integer widening slice: exact built-in smallint NOT NULL -> int
            // NOT NULL, with identical remaining metadata, one ordinary heap and
            // no dependencies. No nullable/default/alias/other arbitrary type casts.
            else if(type=="int"&&S(d,"typeName")=="smallint")
            {
                if(nullable||d["is_nullable"]!.GetValue<bool>()||wide!=4||narrow!=2||
                    c["precision"]?.GetValue<int>()!=10||d["precision"]?.GetValue<int>()!=5||
                    c["scale"]?.GetValue<int>()!=0||d["scale"]?.GetValue<int>()!=0||
                    !c.ContainsKey("collation_name")||!d.ContainsKey("collation_name")||
                    c["collation_name"] is not null||d["collation_name"] is not null)return Scope.Unsupported;
                scope=Scope.SmallintToInt;
                changedFields=["typeName","max_length","precision"];
            }
            else return Scope.Unsupported;
            foreach(var field in changedFields)
            {
                c[field]=d[field]?.DeepClone();
                ((JsonObject)pc[0]!)[field]=d[field]?.DeepClone();
            }
            return JsonNode.DeepEquals(c,d)&&JsonNode.DeepEquals(p,q)&&SqlServerNullabilityExport.Independent(a,table)&&SqlServerNullabilityExport.Independent(b,table)
                ?scope:Scope.Unsupported;
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException or FormatException){return Scope.Unsupported;}
    }
    public static SqlServerFiniteWideningExecution? Prepare(ExportPlan plan,ComparisonReport report)
    {
        if(plan.Engine!=Engine.SqlServer||report.Engine!=Engine.SqlServer||plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||
            plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||plan.SourceEndpoint is null||plan.TargetEndpoint is null||
            plan.Changes.Length!=1||plan.Included.Length!=1||plan.Requested.Length!=1||plan.Included[0]!=plan.Requested[0]||!plan.AddedDependencies.IsEmpty||
            plan.Changes[0].Action!=ChangeAction.Change||plan.Changes[0].Key.Kind!=ObjectKind.Column||plan.Changes[0].Id!=plan.Included[0])return null;
        try
        {
            var key=plan.Changes[0].Key;var id=plan.Included[0];if(key.Parent is null||key.Id!=id||!plan.Changes[0].Dependencies.IsEmpty||plan.Changes[0].Risks.Contains(Risk.PossibleDataLoss))return null;
            var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent);
            var source=report.Source.Objects.SingleOrDefault(x=>x.Id==id);var target=report.Target.Objects.SingleOrDefault(x=>x.Id==id);
            var parent=report.Source.Objects.SingleOrDefault(x=>x.Id==table.Id);
            var difference=report.Differences.SingleOrDefault(x=>x.Id==id);
            var stats=SqlServerWideningStatisticsReview.For(report,table);
            var preview=SqlServerWideningStatisticsReview.ForPlan(plan);
            if(source is null||target is null||parent is null||difference is null||stats is null||!SqlServerWideningStatisticsReview.SameReview(stats,preview)||stats.Source.Table!=table||stats.Target.Table!=table||
                difference.Key!=key||difference.Action!=ChangeAction.Change||!difference.ExportSupported||!difference.Dependencies.IsEmpty||
                !difference.Risks.SequenceEqual(plan.Changes[0].Risks)||difference.SelectionGranularity!=plan.Changes[0].SelectionGranularity)return null;
            var scope=Classify(report.Source,report.Target,source,target,table);
            if(!Admitted(scope))return null;
            var exports=SqlServerWideningExport.Build(report.Source,report.Target);
            if(!exports.TryGetValue(id,out var export)||!export.Dependencies.IsEmpty||difference.SourceDefinition!=export.Sql||
                plan.Script!=SqlServerModuleExport.Script(plan.TargetEndpoint.Database,plan.Included,exports))return null;
            var guard=SqlServerDropExport.RelaxationGuard(report.Source,report.Target,stats.Source.Physical,stats.Target.Physical,table);
            if(string.IsNullOrWhiteSpace(guard))return null;
            // Every byte of the ALTER is regenerated from the typed source, and
            // the guarded physical batch is executed inside DdlApply's locks.
            string Literal(string value)=>"N'"+value.Replace("'","''",StringComparison.Ordinal)+"'";
            var sql="SET ANSI_NULLS ON;\nSET ANSI_PADDING ON;\nSET ANSI_WARNINGS ON;\nSET ARITHABORT ON;\nSET CONCAT_NULL_YIELDS_NULL ON;\nSET QUOTED_IDENTIFIER ON;\nSET NUMERIC_ROUNDABORT OFF;\nEXEC sys.sp_executesql "+Literal(guard+"\n"+export.Sql)+";";
            var capacity=scope is Scope.NullableVarchar or Scope.NullableVarcharGeneral?JsonNode.Parse(target.Definition)?["max_length"]?.GetValue<int>()??0:0;
            if((scope is Scope.NullableVarchar or Scope.NullableVarcharGeneral)&&capacity is <1 or >7999)return null;
            return new(sql,table,[source,parent],stats,scope,capacity);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException or FormatException){return null;}
    }
}
