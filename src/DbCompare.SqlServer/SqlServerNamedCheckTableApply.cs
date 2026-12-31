using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DbCompare.SqlServer;

// An independent named CHECK CREATE TABLE recut. Existing IDENTITY/DEFAULT,
// key and manual extended-table policies are untouched. Native validation of
// namespace, trusted CHECK, rollback and empty-table postconditions is pending.
public static class SqlServerNamedCheckTableApply
{
    public static bool NativeGatePassed=>false;
    internal sealed record Candidate(ObjectKey Table,ObjectKey Column,ObjectKey Check,string Predicate,int Literal,string Collation,string Filegroup,int Compatibility,string Sql,ImmutableArray<CatalogObject> Expected,CatalogSnapshot ExpectedTarget);
    private static string? S(JsonNode? n,string key)=>n?[key]?.GetValue<string>();
    private static bool Flag(JsonNode? n,string key,bool b)=>n?[key] is JsonValue v&&v.TryGetValue<bool>(out var x)&&x==b;
    private static bool Int(JsonNode? n,string key,int i)=>n?[key] is JsonValue v&&v.TryGetValue<int>(out var x)&&x==i;
    private static bool Empty(JsonObject n,string key)=>n.ContainsKey(key)&&(n[key] is null||n[key] is JsonArray {Count:0});
    private static bool Child(CatalogObject o,ObjectKey t)=>o.Key.Schema==t.Schema&&o.Key.Parent==t.Name;
    private static int? LiteralPredicate(string definition,string column)
    {
        using var text=new StringReader("SELECT 1 WHERE "+definition+";");
        var parsed=new TSql160Parser(true).Parse(text,out var errors);
        if(errors.Count!=0||parsed is not TSqlScript {Batches.Count:1} script||script.Batches[0].Statements.Count!=1||
            script.Batches[0].Statements[0] is not SelectStatement {QueryExpression:QuerySpecification spec}||spec.WhereClause?.SearchCondition is not { } predicate)return null;
        while(predicate is BooleanParenthesisExpression p)predicate=p.Expression;
        if(predicate is not BooleanComparisonExpression {ComparisonType:BooleanComparisonType.GreaterThanOrEqualTo} compare)return null;
        ScalarExpression left=compare.FirstExpression,right=compare.SecondExpression;
        while(left is ParenthesisExpression lp)left=lp.Expression;
        while(right is ParenthesisExpression rp)right=rp.Expression;
        return left is ColumnReferenceExpression {ColumnType:ColumnType.Regular,MultiPartIdentifier.Identifiers.Count:1} col&&col.MultiPartIdentifier.Identifiers[0].Value==column&&
            right is IntegerLiteral literal&&int.TryParse(literal.Value,NumberStyles.None,CultureInfo.InvariantCulture,out var n)&&n>=0&&n.ToString(CultureInfo.InvariantCulture)==literal.Value?n:null;
    }
    internal static Candidate? Analyze(CatalogSnapshot source,CatalogSnapshot target,ObjectKey table)
    {
        try
        {
            if(source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||table.Kind!=ObjectKind.Table||table.Schema!="dbo"||table.Parent is not null)return null;
            const string version="SQL Server catalog major version: 16";
            var evidence=SqlServerSimpleIndexApply.UniqueTableEvidence(table);
            if(!source.CoverageLimits.Contains(version)||!target.CoverageLimits.Contains(version)||!source.CoverageLimits.Contains(evidence)||target.CoverageLimits.Contains(evidence))return null;
            var schema=new ObjectKey(ObjectKind.Schema,table.Schema,table.Schema);
            CatalogObject? Get(CatalogSnapshot c,ObjectKey k)=>c.Objects.SingleOrDefault(x=>x.Id==k.Id);
            var parent=Get(source,table);var sa=Get(source,schema);var sb=Get(target,schema);
            if(parent is not {Supported:true}||sa is null||sb is null||sa.Definition!=sb.Definition||!SqlServerNullabilityExport.DboSchema(sa)||!SqlServerNullabilityExport.DboSchema(sb)||Get(target,table) is not null||target.Objects.Any(x=>Child(x,table)))return null;
            var context=source.CoverageLimits.SingleOrDefault(x=>x.StartsWith(SqlServerExtendedTableExport.ContextPrefix,StringComparison.Ordinal));
            var targetContext=target.CoverageLimits.SingleOrDefault(x=>x.StartsWith(SqlServerExtendedTableExport.ContextPrefix,StringComparison.Ordinal));
            if(context is null||context!=targetContext||JsonNode.Parse(context[SqlServerExtendedTableExport.ContextPrefix.Length..]) is not JsonObject ctx||
                !Int(ctx,"compatibilityLevel",160)||!Int(ctx,"serverDefaultFillFactor",0)||S(ctx,"defaultTableFilegroup")!="PRIMARY"||S(ctx,"databaseCollation") is not {Length:>0} collation)return null;
            if(JsonNode.Parse(parent.Definition) is not JsonObject root||root["columns"] is not JsonArray {Count:1} cols||cols[0] is not JsonObject col||
                root["children"] is not JsonArray {Count:1} children||children[0] is not JsonObject ck||!Empty(root,"indexes")||
                !SqlServerNullabilityExport.OrdinaryColumn(col)||S(col,"typeName")!="int"||!Flag(col,"is_nullable",false)||!Int(col,"ordinal",1)||!Int(col,"max_length",4)||!Int(col,"precision",10)||!Int(col,"scale",0)||
                !col.ContainsKey("collation_name")||col["collation_name"] is not null||S(col,"name") is not {Length:>0} name||
                S(ck,"type_desc")!="CHECK_CONSTRAINT"||S(ck,"name") is not {Length:>0} ckName||ckName.StartsWith("<system-generated:",StringComparison.Ordinal)||
                S(ck,"constraintColumn")!=name||!Flag(ck,"check_disabled",false)||!Flag(ck,"check_not_trusted",false)||!Flag(ck,"check_not_for_replication",false)||
                ck["check_uses_database_collation"] is not JsonValue coll||!coll.TryGetValue<bool>(out _)||S(ck,"definition") is not {Length:>0} expression||LiteralPredicate(expression,name) is not { } literal)return null;
            var column=new ObjectKey(ObjectKind.Column,"dbo",name,table.Name);var check=new ObjectKey(ObjectKind.Constraint,"dbo",ckName,table.Name);
            var sc=Get(source,column);var cc=Get(source,check);
            if(sc is not {Supported:true}||cc is not {Supported:true}||!JsonNode.DeepEquals(JsonNode.Parse(sc.Definition),col)||!JsonNode.DeepEquals(JsonNode.Parse(cc.Definition),ck)||
                !sc.Dependencies.SequenceEqual([table.Id])||!cc.Dependencies.SequenceEqual([table.Id])||!source.Objects.Where(x=>Child(x,table)).Select(x=>x.Id).ToHashSet(StringComparer.Ordinal).SetEquals([column.Id,check.Id])||
                target.Objects.Any(x=>x.Key.Schema.Equals("dbo",StringComparison.OrdinalIgnoreCase)&&(x.Key.Name.Equals(table.Name,StringComparison.OrdinalIgnoreCase)||x.Key.Name.Equals(check.Name,StringComparison.OrdinalIgnoreCase))&&x.Key.Kind is not (ObjectKind.Schema or ObjectKind.Column or ObjectKind.Index or ObjectKind.Permission or ObjectKind.Principal)))return null;
            root["children"]=null;
            if(!SqlServerNullabilityExport.OrdinaryTable(parent,root))return null;
            var stripped=CatalogSnapshot.Create(source.Engine,source.Objects.Where(x=>x.Id!=check.Id).Select(x=>x.Id==table.Id?x with {Definition=root.ToJsonString()}:x),source.CoverageLimits);
            if(!SqlServerNullabilityExport.Independent(stripped,table)||!SqlServerNullabilityExport.Independent(target,table))return null;
            // Existing extended-table parser generates the exact trusted named
            // CHECK DDL and guards; no new general SQL/predicate path is introduced.
            var exports=SqlServerExtendedTableExport.Build(source,target,new HashSet<string>(StringComparer.Ordinal));
            if(!exports.TryGetValue(table.Id,out var export)||!export.Dependencies.IsEmpty||export.AutoConstraintTable is not null)return null;
            var expected=CatalogSnapshot.Create(target.Engine,target.Objects.Concat([parent,sc,cc]),target.CoverageLimits.Append(evidence));
            return new(table,column,check,expression,literal,collation,"PRIMARY",160,export.Sql,[parent,sc,cc],expected);
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException or FormatException or OverflowException){return null;}
    }
    internal sealed record Namespace(int SchemaId,string OwnerSid,int FilegroupId,string Collation,int Compatibility);
    internal sealed record NativeObject(int TableId,string Created,int ColumnId,int CheckId,string CheckCreated,bool UsesDatabaseCollation,string Predicate);
    internal sealed record Bound(string Catalog,DropObservation Physical,Namespace Namespace,NativeObject? Object,bool? Empty);
    internal sealed record Review(Candidate Candidate,Bound Source,Bound Target);
    private static readonly ConditionalWeakTable<ComparisonReport,Review> Reviews=new();
    private static readonly ConditionalWeakTable<ExportPlan,Review> Plans=new();
    internal static Review? For(ComparisonReport r)=>Reviews.TryGetValue(r,out var v)?v:null;
    internal static void Remember(ComparisonReport r,Review v)=>Reviews.Add(r,v);
    internal static void RememberPlan(ExportPlan p,Review v)=>Plans.Add(p,v);
    internal static string Digest(Review r)
    {
        object Side(Bound b)=>new{b.Catalog,b.Physical.Identity,b.Physical.DdlSafe,Objects=b.Physical.Objects.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value).ToArray(),b.Namespace,b.Object,b.Empty};
        return ModelJson.Hash(ModelJson.Serialize(new{Source=Side(r.Source),Target=Side(r.Target),r.Candidate.Table,r.Candidate.Check,r.Candidate.Predicate,r.Candidate.Sql,Expected=r.Candidate.ExpectedTarget.Fingerprint}));
    }
    internal static bool SameReview(Review? a,Review? b)=>a is not null&&b is not null&&Digest(a)==Digest(b);
    internal static bool Valid(Candidate c,Bound b,bool present,bool after=false)
    {
        var ns=b.Namespace;var schema=new ObjectKey(ObjectKind.Schema,"dbo","dbo");
        if(!b.Physical.DdlSafe||b.Physical.Identity is null||!b.Physical.Objects.TryGetValue(schema.Id,out var s)||s.Type!="SCHEMA"||s.SchemaId!=ns.SchemaId||ns.SchemaId<=0||ns.FilegroupId<=0||string.IsNullOrWhiteSpace(ns.OwnerSid)||ns.Collation!=c.Collation||ns.Compatibility!=c.Compatibility)return false;
        if(!present)return b.Object is null&&b.Empty is null&&!b.Physical.Objects.ContainsKey(c.Table.Id);
        if(b.Object is not { } o||o.TableId<=0||o.CheckId<=0||o.CheckId==o.TableId||o.ColumnId!=1||string.IsNullOrWhiteSpace(o.Created)||string.IsNullOrWhiteSpace(o.CheckCreated)||o.Predicate!=c.Predicate||b.Empty!=(after?true:null)||
            !b.Physical.Objects.TryGetValue(c.Table.Id,out var t)||t.Type!="U"||t.ObjectId!=o.TableId||t.SchemaId!=ns.SchemaId||string.IsNullOrWhiteSpace(t.Modified))return false;
        var check=JsonNode.Parse(c.Expected.Single(x=>x.Id==c.Check.Id).Definition);return Flag(check,"check_uses_database_collation",o.UsesDatabaseCollation);
    }
    internal static bool SameBefore(Candidate c,Bound a,Bound? b,bool present)=>b is not null&&Valid(c,a,present)&&Valid(c,b,present)&&a.Catalog==b.Catalog&&a.Namespace==b.Namespace&&a.Object==b.Object&&SqlServerDropExport.SameObservation(a.Physical,b.Physical);
    internal static bool MatchesAfter(Review r,Bound? b)
    {
        var c=r.Candidate;var before=r.Target;
        return b is not null&&Valid(c,b,true,true)&&b.Catalog==c.ExpectedTarget.Fingerprint&&b.Namespace==before.Namespace&&b.Physical.Identity==before.Physical.Identity&&
            b.Physical.Objects.Count==before.Physical.Objects.Count+1&&before.Physical.Objects.All(x=>b.Physical.Objects.TryGetValue(x.Key,out var observed)&&observed==x.Value)&&
            b.Object is { } o&&!before.Physical.Objects.Values.Any(x=>x.ObjectId==o.TableId||x.ObjectId==o.CheckId);
    }
    private static SqlCommand Query(SqlConnection db,SqlTransaction tx,string sql){var cmd=db.CreateCommand();cmd.Transaction=tx;cmd.CommandTimeout=30;cmd.CommandText=sql;return cmd;}
    private static void Names(SqlCommand cmd,Candidate c)
    {
        foreach(var (name,value) in new[]{("@table",c.Table.Name),("@column",c.Column.Name),("@check",c.Check.Name),("@collation",c.Collation),("@filegroup",c.Filegroup)})cmd.Parameters.Add(new SqlParameter(name,System.Data.SqlDbType.NVarChar,128){Value=value});
    }
    internal static async Task<Bound?> Read(SqlConnection db,SqlTransaction tx,Candidate c,bool present,bool after,CancellationToken token)
    {
        if(tx.Connection!=db||after&&!present)return null;
        var obs=await SqlServerAdapter.ObserveCatalogInTransaction(db,tx,token);Namespace ns;
        await using(var cmd=Query(db,tx,"""
SELECT s.schema_id,CONVERT(varchar(170),p.sid,2),f.data_space_id,d.collation_name,CONVERT(int,d.compatibility_level)
FROM sys.schemas s JOIN sys.database_principals p ON p.principal_id=s.principal_id JOIN sys.databases d ON d.database_id=DB_ID() AND d.owner_sid=p.sid
CROSS JOIN sys.filegroups f
WHERE CONVERT(varbinary(256),s.name)=CONVERT(varbinary(256),N'dbo') AND p.principal_id=1 AND p.name=N'dbo' AND p.type='S' AND p.is_fixed_role=0
 AND CONVERT(int,SERVERPROPERTY('ProductMajorVersion'))=16 AND CONVERT(int,SERVERPROPERTY('EngineEdition')) IN(2,3,4) AND d.compatibility_level=160
 AND CONVERT(varbinary(256),d.collation_name)=CONVERT(varbinary(256),@collation) AND f.name=@filegroup AND f.is_default=1 AND f.type='FG'
 AND EXISTS(SELECT 1 FROM sys.configurations WHERE name=N'fill factor (%)' AND CONVERT(int,value_in_use)=0)
 AND HAS_PERMS_BY_NAME('sys.sql_expression_dependencies','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.synonyms','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.database_permissions','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.objects','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.types','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.extended_properties','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.check_constraints','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.columns','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.indexes','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.stats','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.partitions','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.xml_schema_collections','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.foreign_keys','OBJECT','SELECT')=1
 AND NOT EXISTS(SELECT 1 FROM sys.database_permissions WHERE class=3 AND major_id=s.schema_id)
 AND NOT EXISTS(SELECT 1 FROM sys.extended_properties WHERE class=3 AND major_id=s.schema_id);
"""))
        {
            Names(cmd,c);await using var r=await cmd.ExecuteReaderAsync(token);if(!await r.ReadAsync(token))return null;
            ns=new(r.GetInt32(0),r.GetString(1),r.GetInt32(2),r.GetString(3),r.GetInt32(4));if(await r.ReadAsync(token))return null;
        }
        NativeObject? obj=null;
        if(present)
        {
            await using var cmd=Query(db,tx,"""
SELECT t.object_id,CONVERT(nvarchar(30),t.create_date,126),c.column_id,k.object_id,CONVERT(nvarchar(30),k.create_date,126),k.uses_database_collation,k.definition
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.columns c ON c.object_id=t.object_id
JOIN sys.check_constraints k ON k.parent_object_id=t.object_id AND k.parent_column_id=c.column_id
JOIN sys.indexes i ON i.object_id=t.object_id AND i.index_id=0 AND i.type=0 JOIN sys.filegroups f ON f.data_space_id=i.data_space_id
WHERE CONVERT(varbinary(256),s.name)=CONVERT(varbinary(256),N'dbo') AND CONVERT(varbinary(256),t.name)=CONVERT(varbinary(256),@table)
 AND CONVERT(varbinary(256),c.name)=CONVERT(varbinary(256),@column) AND CONVERT(varbinary(256),k.name)=CONVERT(varbinary(256),@check)
 AND t.principal_id IS NULL AND k.principal_id IS NULL AND f.name=@filegroup AND f.is_default=1 AND f.type='FG'
 AND c.column_id=1 AND c.user_type_id=c.system_type_id AND c.system_type_id=56 AND c.max_length=4 AND c.precision=10 AND c.scale=0 AND c.is_nullable=0
 AND c.is_identity=0 AND c.is_computed=0 AND c.default_object_id=0 AND c.rule_object_id=0
 AND k.is_system_named=0 AND k.is_disabled=0 AND k.is_not_trusted=0 AND k.is_not_for_replication=0
 AND (SELECT COUNT(*) FROM sys.columns WHERE object_id=t.object_id)=1 AND (SELECT COUNT(*) FROM sys.objects WHERE parent_object_id=t.object_id)=1
 AND (SELECT COUNT(*) FROM sys.indexes WHERE object_id=t.object_id)=1 AND (SELECT COUNT(*) FROM sys.partitions WHERE object_id=t.object_id AND index_id=0)=1
 AND NOT EXISTS(SELECT 1 FROM sys.partitions WHERE object_id=t.object_id AND data_compression<>0)
 AND NOT EXISTS(SELECT 1 FROM sys.stats WHERE object_id=t.object_id)
 AND NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=t.object_id OR referenced_object_id=t.object_id)
 AND NOT EXISTS(SELECT 1 FROM sys.database_permissions WHERE class=1 AND major_id IN(t.object_id,k.object_id));
""");Names(cmd,c);await using var r=await cmd.ExecuteReaderAsync(token);if(!await r.ReadAsync(token)||r.IsDBNull(6))return null;
            obj=new(r.GetInt32(0),r.GetString(1),r.GetInt32(2),r.GetInt32(3),r.GetString(4),r.GetBoolean(5),r.GetString(6));if(await r.ReadAsync(token))return null;
        }
        // A complete namespace observation and named-dependency census is
        // required, not just OBJECT_ID(NULL). Never reserve a name via DDL here.
        await using(var cmd=Query(db,tx,"""
SELECT CASE WHEN
 (SELECT COUNT_BIG(*) FROM sys.objects WHERE schema_id=@schemaid AND (name=@table OR name=@check))=CASE WHEN @present=1 THEN 2 ELSE 0 END
 AND NOT EXISTS(SELECT 1 FROM sys.types WHERE schema_id=@schemaid AND (name=@table OR name=@check))
 AND NOT EXISTS(SELECT 1 FROM sys.xml_schema_collections WHERE schema_id=@schemaid AND (name=@table OR name=@check))
 AND NOT EXISTS(SELECT 1 FROM sys.synonyms WHERE PARSENAME(base_object_name,1) IS NULL OR (PARSENAME(base_object_name,1) IN(@table,@check) AND (PARSENAME(base_object_name,2) IS NULL OR PARSENAME(base_object_name,2)=N'dbo')))
 AND NOT EXISTS(SELECT 1 FROM sys.sql_expression_dependencies x
  WHERE (x.referencing_id=@tableid OR x.referencing_id=@checkid OR x.referenced_id=@tableid OR x.referenced_id=@checkid OR
   (x.referenced_id IS NULL AND (x.referenced_entity_name IS NULL OR x.referenced_entity_name IN(@table,@check)) AND (x.referenced_schema_name IS NULL OR x.referenced_schema_name=N'dbo')))
  AND NOT(x.referencing_id=@checkid AND x.referenced_id IS NOT NULL AND x.referenced_id=@tableid)) THEN 1 ELSE 0 END;
"""))
        {
            Names(cmd,c);cmd.Parameters.Add(new SqlParameter("@schemaid",System.Data.SqlDbType.Int){Value=ns.SchemaId});cmd.Parameters.Add(new SqlParameter("@present",System.Data.SqlDbType.Bit){Value=present});
            cmd.Parameters.Add(new SqlParameter("@tableid",System.Data.SqlDbType.Int){Value=obj?.TableId??-1});cmd.Parameters.Add(new SqlParameter("@checkid",System.Data.SqlDbType.Int){Value=obj?.CheckId??-1});
            if(await cmd.ExecuteScalarAsync(token) is not int okay||okay!=1)return null;
        }
        bool? empty=null;
        if(after)
        {
            static string Q(string s)=>"["+s.Replace("]","]]",StringComparison.Ordinal)+"]";
            await using var cmd=Query(db,tx,"SELECT COUNT_BIG(*) FROM "+Q(c.Table.Schema)+"."+Q(c.Table.Name)+";");
            if(await cmd.ExecuteScalarAsync(token) is not long count||count!=0)return null;empty=true;
        }
        var bound=new Bound(obs.Snapshot.Fingerprint,obs.Drop,ns,obj,empty);return Valid(c,bound,present,after)?bound:null;
    }
    internal static async Task<Review?> Capture(string a,string b,ComparisonReport report,DropObservation? sourceExpected,DropObservation? targetExpected,CancellationToken token)
    {
        if(sourceExpected is null||targetExpected is null)return null;
        var candidates=report.Differences.Where(x=>x.Key.Kind==ObjectKind.Table&&x.Action==ChangeAction.Add).Select(x=>Analyze(report.Source,report.Target,x.Key)).OfType<Candidate>().Take(2).ToArray();
        if(candidates.Length!=1)return null;var c=candidates[0];
        async Task<Bound?> Side(string connection,bool present)
        {
            await using var db=new SqlConnection(connection);await db.OpenAsync(token);await using var tx=(SqlTransaction)await db.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,token);
            var result=await Read(db,tx,c,present,false,token);await tx.CommitAsync(token);return result;
        }
        try
        {
            var s=await Side(a,true);var t=await Side(b,false);
            return s is not null&&t is not null&&s.Catalog==report.SourceFingerprint&&t.Catalog==report.TargetFingerprint&&SqlServerDropExport.Distinct(s.Physical.Identity,t.Physical.Identity)&&
                SqlServerDropExport.SameObservation(s.Physical,sourceExpected)&&SqlServerDropExport.SameObservation(t.Physical,targetExpected)?new(c,s,t):null;
        }
        catch(SqlException){return null;}catch(PlanBlockedException){return null;}catch(InvalidOperationException){return null;}
    }
    public static SqlServerNamedCheckTableExecution? Prepare(ExportPlan plan,ComparisonReport report)=>NativeGatePassed?PrepareDraft(plan,report):null;
    internal static SqlServerNamedCheckTableExecution? PrepareDraft(ExportPlan plan,ComparisonReport report)
    {
        if(plan.Engine!=Engine.SqlServer||report.Engine!=Engine.SqlServer||plan.SourceEndpoint is null||plan.TargetEndpoint is null||plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||
            plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||plan.Changes.Length!=1||plan.Requested.Length!=1||plan.Included.Length!=1||plan.Requested[0]!=plan.Included[0]||!plan.AddedDependencies.IsEmpty||
            plan.Changes[0].Key.Kind!=ObjectKind.Table||plan.Changes[0].Action!=ChangeAction.Add||plan.Changes[0].Key.Id!=plan.Included[0]||plan.Changes[0].Id!=plan.Included[0]||plan.Changes[0].Risks.Contains(Risk.PossibleDataLoss))return null;
        var review=For(report);if(review is null||!Plans.TryGetValue(plan,out var preview)||!SameReview(review,preview)||review.Candidate.Table!=plan.Changes[0].Key||review.Source.Catalog!=report.SourceFingerprint||review.Target.Catalog!=report.TargetFingerprint)return null;
        var c=Analyze(report.Source,report.Target,review.Candidate.Table);
        if(c is null||c.Sql!=review.Candidate.Sql||c.ExpectedTarget.Fingerprint!=review.Candidate.ExpectedTarget.Fingerprint||!Valid(c,review.Source,true)||!Valid(c,review.Target,false)||!SqlServerDropExport.Distinct(review.Source.Physical.Identity,review.Target.Physical.Identity))return null;
        var exports=SqlServerExtendedTableExport.Build(report.Source,report.Target,new HashSet<string>(StringComparer.Ordinal));var diff=report.Differences.SingleOrDefault(x=>x.Id==c.Table.Id);
        if(diff is not {ExportSupported:true}||diff.SourceDefinition!=c.Sql||!diff.Dependencies.IsEmpty||!diff.Risks.SequenceEqual(plan.Changes[0].Risks)||diff.SelectionGranularity!=plan.Changes[0].SelectionGranularity||
            plan.Script!=SqlServerModuleExport.Script(plan.TargetEndpoint.Database,plan.Included,exports))return null;
        static string L(string s)=>"N'"+s.Replace("'","''",StringComparison.Ordinal)+"'";
        var sql="SET ANSI_NULLS ON;\nSET ANSI_PADDING ON;\nSET ANSI_WARNINGS ON;\nSET ARITHABORT ON;\nSET CONCAT_NULL_YIELDS_NULL ON;\nSET QUOTED_IDENTIFIER ON;\nSET NUMERIC_ROUNDABORT OFF;\nEXEC sys.sp_executesql "+L(c.Sql)+";";
        return new(sql,review,plan);
    }
    internal static bool Fresh(Review review,ExportPlan plan)=>Plans.TryGetValue(plan,out var fresh)&&SameReview(review,fresh);
}

public sealed class SqlServerNamedCheckTableExecution
{
    private readonly SqlServerNamedCheckTableApply.Review review;
    private readonly ExportPlan? reviewedPlan;
    private readonly string? reviewedPlanSha256;
    internal SqlServerNamedCheckTableExecution(string sql,SqlServerNamedCheckTableApply.Review r,ExportPlan? plan=null)
    {
        Sql=sql;review=r;reviewedPlan=plan;reviewedPlanSha256=plan?.PlanSha256;
    }
    public string Sql{get;}
    public ObjectKey Table=>review.Candidate.Table;
    public ImmutableArray<CatalogObject> Expected=>review.Candidate.Expected;
    public ImmutableArray<string> ExpectedCoverage=>[SqlServerSimpleIndexApply.UniqueTableEvidence(Table)];
    public string EvidenceSha256=>ModelJson.Hash(ModelJson.Serialize(new{Plan=reviewedPlanSha256,SqlHash=ModelJson.Hash(Sql),Evidence=SqlServerNamedCheckTableApply.Digest(review)}));
    public bool MatchesFreshPlan(ExportPlan plan)=>reviewedPlan is not null&&plan.PlanSha256==reviewedPlanSha256&&
        plan.Script==reviewedPlan.Script&&SqlServerNamedCheckTableApply.Fresh(review,plan);
    public sealed class Witness
    {
        internal readonly SqlServerNamedCheckTableExecution Execution;
        internal readonly SqlServerNamedCheckTableApply.Bound Source,Before;
        internal readonly SqlConnection Writer;
        internal readonly SqlTransaction WriterTx;
        internal Witness(SqlServerNamedCheckTableExecution execution,SqlServerNamedCheckTableApply.Bound source,
            SqlServerNamedCheckTableApply.Bound before,SqlConnection writer,SqlTransaction writerTx)
        {Execution=execution;Source=source;Before=before;Writer=writer;WriterTx=writerTx;}
    }
    private static void WriterTransaction(SqlConnection db,SqlTransaction tx)
    {
        if(!ReferenceEquals(tx.Connection,db)||tx.IsolationLevel!=System.Data.IsolationLevel.Serializable)throw new PlanBlockedException("create_check_transaction","Active serializable writer transaction required");
    }
    private static void SourceTransaction(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer)
    {
        if(!ReferenceEquals(sourceTx.Connection,source)||ReferenceEquals(source,writer))throw new PlanBlockedException("create_check_transaction","Distinct active source and writer transactions required");
    }
    private async Task<SqlServerNamedCheckTableApply.Bound> ReadSource(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        var fresh=await SqlServerNamedCheckTableApply.Read(db,tx,review.Candidate,true,false,token);
        if(fresh is null||!SqlServerNamedCheckTableApply.SameBefore(review.Candidate,review.Source,fresh,true))throw new PlanBlockedException("create_check_source","Reviewed source table, CHECK or namespace changed");
        return fresh;
    }
    public async Task CheckSource(SqlConnection db,SqlTransaction tx,CancellationToken token)=>await ReadSource(db,tx,token);
    private static async Task CheckWriter(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        WriterTransaction(db,tx);await using(var q=db.CreateCommand())
        {
            q.Transaction=tx;q.CommandTimeout=10;q.CommandText="SELECT CASE WHEN ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")=1 AND XACT_STATE()=1 AND IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE TABLE')=1 AND HAS_PERMS_BY_NAME(N'dbo','SCHEMA','ALTER')=1 THEN 1 ELSE 0 END;";
            if(await q.ExecuteScalarAsync(token) is not int allowed||allowed!=1)throw new PlanBlockedException("create_check_writer","Complete metadata and existing ordinary CREATE TABLE and ALTER schema permissions required; no rights granted");
        }
    }
    private async Task<SqlServerNamedCheckTableApply.Bound> ReadWriterBefore(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        await CheckWriter(db,tx,token);
        var current=await SqlServerNamedCheckTableApply.Read(db,tx,review.Candidate,false,false,token);
        if(current is null||!SqlServerNamedCheckTableApply.SameBefore(review.Candidate,review.Target,current,false))throw new PlanBlockedException("create_check_namespace","Reviewed target namespace or absence changed");
        return current;
    }
    public async Task CheckWriterBefore(SqlConnection db,SqlTransaction tx,CancellationToken token)=>await ReadWriterBefore(db,tx,token);
    private async Task<SqlServerNamedCheckTableApply.Bound?> ReadWriterAfter(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        await CheckWriter(db,tx,token);
        var current=await SqlServerNamedCheckTableApply.Read(db,tx,review.Candidate,true,true,token);
        if(!SqlServerNamedCheckTableApply.MatchesAfter(review,current))throw new PlanBlockedException("create_check_post","Created table must be empty with trusted named CHECK and exact unchanged unselected catalog/namespace");
        return current;
    }
    public async Task CheckWriterAfter(SqlConnection db,SqlTransaction tx,CancellationToken token)=>await ReadWriterAfter(db,tx,token);
    // The ordinary product route requires an exact approved-plan-backed
    // precondition and postcondition in the same active writer transaction.
    // Native test-only observations above cannot construct this witness.
    public async Task<Witness> VerifyBefore(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)
    {
        if(reviewedPlanSha256 is null)throw new PlanBlockedException("create_check_review","Approved CREATE plan evidence required");
        SourceTransaction(source,sourceTx,writer);
        var left=await ReadSource(source,sourceTx,token);
        var before=await ReadWriterBefore(writer,writerTx,token);
        return new(this,left,before,writer,writerTx);
    }
    internal bool MatchesWitness(Witness? witness,SqlConnection writer,SqlTransaction writerTx)=>
        reviewedPlanSha256 is not null&&witness is not null&&ReferenceEquals(witness.Execution,this)&&
        ReferenceEquals(witness.Writer,writer)&&ReferenceEquals(witness.WriterTx,writerTx)&&
        SqlServerNamedCheckTableApply.SameBefore(review.Candidate,review.Source,witness.Source,true)&&
        SqlServerNamedCheckTableApply.SameBefore(review.Candidate,review.Target,witness.Before,false);
    public async Task VerifyAfter(Witness witness,SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)
    {
        SourceTransaction(source,sourceTx,writer);WriterTransaction(writer,writerTx);
        if(!MatchesWitness(witness,writer,writerTx))throw new PlanBlockedException("create_check_precondition","CREATE precondition witness must match the same approved plan and active writer transaction");
        var after=await ReadWriterAfter(writer,writerTx,token);
        var left=await ReadSource(source,sourceTx,token);
        if(!SqlServerNamedCheckTableApply.SameBefore(review.Candidate,witness.Source,left,true)||
            !SqlServerNamedCheckTableApply.MatchesAfter(new(review.Candidate,witness.Source,witness.Before),after))
            throw new PlanBlockedException("create_check_post","Source or created object differs from the exact transaction witness");
    }
}
