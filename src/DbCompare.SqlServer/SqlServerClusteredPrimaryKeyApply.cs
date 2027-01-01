using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Separate from nonclustered keys: a heap-to-clustered conversion rewrites
// physical storage. Build the exact reviewed typed path, but keep it closed
// pending native SQL Server 2022 validation of heap/index/rollback semantics.
public static class SqlServerClusteredPrimaryKeyApply
{
    // Independent compile-time gates: validation of PK cannot enable UNIQUE.
    public static bool NativeGatePassed=>true;
    public static bool NativeUniqueGatePassed=>true;
    // Independent native evidence for named single-column descending keys.
    internal static bool NativePrimaryKeyDescGatePassed=>true;
    internal static bool NativeUniqueDescGatePassed=>true;
    // Native proof independently covers precisely two ordinal int keys ASC, DESC.
    internal static bool NativeCompositePkGatePassed=>true;
    // Separate native qualification: both ordinal permutations and all
    // four direction pairs for each named two-int NOT NULL constraint kind.
    internal static bool NativeCompositePkFamilyGatePassed=>true;
    internal static bool NativeCompositeUniqueFamilyGatePassed=>true;
    internal enum ConstraintKind { PrimaryKey, Unique }
    internal static bool Gate(ConstraintKind kind,bool descending=false)=>kind switch
    {
        ConstraintKind.PrimaryKey=>NativeGatePassed&&(!descending||NativePrimaryKeyDescGatePassed),
        ConstraintKind.Unique=>NativeUniqueGatePassed&&(!descending||NativeUniqueDescGatePassed),
        _=>false
    };
    internal sealed record Candidate(ObjectKey Table,ObjectKey Column,ObjectKey Constraint,ObjectKey Index,string Filegroup,string Sql,ImmutableArray<CatalogObject> Expected,CatalogSnapshot ExpectedTarget,ConstraintKind Kind,bool Descending=false,ObjectKey? SecondColumn=null,bool SecondDescending=true,int FirstOrdinal=1,int SecondOrdinal=2);
    internal static bool Gate(Candidate c)=>c.SecondColumn is null?Gate(c.Kind,c.Descending):
        c.FirstOrdinal is 1 or 2&&c.SecondOrdinal==3-c.FirstOrdinal&&
        (c.Kind switch
        {
            ConstraintKind.PrimaryKey=>NativeCompositePkFamilyGatePassed||(!c.Descending&&c.SecondDescending&&c.FirstOrdinal==1&&NativeCompositePkGatePassed),
            ConstraintKind.Unique=>NativeCompositeUniqueFamilyGatePassed,
            _=>false
        });
    private static string? S(JsonNode? n,string key)=>n?[key]?.GetValue<string>();
    private static bool Flag(JsonNode? n,string key,bool b)=>n?[key] is JsonValue v&&v.TryGetValue<bool>(out var x)&&x==b;
    private static bool Int(JsonNode? n,string key,int i)=>n?[key] is JsonValue v&&v.TryGetValue<int>(out var x)&&x==i;
    private static bool Empty(JsonObject n,string key)=>n.ContainsKey(key)&&(n[key] is null||n[key] is JsonArray {Count:0});
    private static bool Child(CatalogObject o,ObjectKey t)=>o.Key.Schema==t.Schema&&o.Key.Parent==t.Name;
    // Preserve the original PK-only entry point and add an explicitly typed
    // UNIQUE-only entry point. Neither infers the other constraint kind.
    internal static Candidate? Analyze(CatalogSnapshot source,CatalogSnapshot target,ObjectKey key)=>AnalyzeCore(source,target,key,ConstraintKind.PrimaryKey);
    internal static Candidate? AnalyzeUnique(CatalogSnapshot source,CatalogSnapshot target,ObjectKey key)=>AnalyzeCore(source,target,key,ConstraintKind.Unique);
    private static Candidate? AnalyzeCore(CatalogSnapshot source,CatalogSnapshot target,ObjectKey key,ConstraintKind kind)
    {
        var pk=kind==ConstraintKind.PrimaryKey;
        try
        {
            if(source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||key.Kind!=ObjectKind.Constraint||key.Parent is null||key.Name.StartsWith("<system-generated:",StringComparison.Ordinal))return null;
            const string version="SQL Server catalog major version: 16";
            var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent);var index=new ObjectKey(ObjectKind.Index,key.Schema,key.Name,key.Parent);
            var evidence=SqlServerSimpleIndexApply.UniqueTableEvidence(table);
            if(!source.CoverageLimits.Contains(version)||!target.CoverageLimits.Contains(version)||!source.CoverageLimits.Contains(evidence)||!target.CoverageLimits.Contains(evidence))return null;
            var schema=new ObjectKey(ObjectKind.Schema,key.Schema,key.Schema);
            CatalogObject? Get(CatalogSnapshot c,ObjectKey k)=>c.Objects.SingleOrDefault(x=>x.Id==k.Id);
            var a=Get(source,table);var b=Get(target,table);var c=Get(source,key);var ix=Get(source,index);var sa=Get(source,schema);var sb=Get(target,schema);
            if(a is not {Supported:true}||b is not {Supported:true}||c is not {Supported:true}||ix is not {Supported:true}||sa is null||sb is null||
                sa.Definition!=sb.Definition||!SqlServerNullabilityExport.DboSchema(sa)||!SqlServerNullabilityExport.DboSchema(sb)||Get(target,key) is not null||Get(target,index) is not null)return null;
            if(JsonNode.Parse(a.Definition) is not JsonObject p||JsonNode.Parse(b.Definition) is not JsonObject q||
                p["columns"] is not JsonArray ac||ac.Count is <1 or >2||q["columns"] is not JsonArray bc||ac.Count!=bc.Count||ac[0] is not JsonObject col||
                !JsonNode.DeepEquals(ac,bc)||!SqlServerNullabilityExport.OrdinaryTable(b,q)||!SqlServerNullabilityExport.OrdinaryColumn(col)||
                S(col,"typeName")!="int"||!Flag(col,"is_nullable",false)||!Int(col,"ordinal",1)||!Int(col,"max_length",4)||!Int(col,"precision",10)||!Int(col,"scale",0)||
                !col.ContainsKey("collation_name")||col["collation_name"] is not null||S(col,"name") is not {Length:>0} name||
                p["children"] is not JsonArray {Count:1} children||p["indexes"] is not JsonArray {Count:1} indexes||
                JsonNode.Parse(c.Definition) is not JsonObject constraint||JsonNode.Parse(ix.Definition) is not JsonObject i||
                !JsonNode.DeepEquals(children[0],constraint)||!JsonNode.DeepEquals(indexes[0],i)||S(constraint,"type_desc")!=(pk?"PRIMARY_KEY_CONSTRAINT":"UNIQUE_CONSTRAINT")||
                S(constraint,"name")!=key.Name||S(i,"name")!=index.Name||S(i,"type_desc")!="CLUSTERED"||!Flag(i,"is_primary_key",pk)||!Flag(i,"is_unique",true)||
                !Flag(i,"is_unique_constraint",!pk)||!Flag(i,"is_disabled",false)||!Flag(i,"has_filter",false)||!i.ContainsKey("filter_definition")||i["filter_definition"] is not null||
                i["columns"] is not JsonArray rawKeys||rawKeys.Count!=ac.Count||rawKeys.Any(k=>k is not JsonObject node||node["key_ordinal"] is not JsonValue v||!v.TryGetValue<int>(out _))||
                !Int(i,"serverDefaultFillFactor",0)||!Int(q,"serverDefaultFillFactor",0)||S(i,"defaultFilegroup") is not {Length:>0} fg||fg!=S(q,"defaultTableFilegroup"))return null;
            // Raw catalog array uses index_column_id, not key_ordinal. Keep
            // raw definitions intact and independently use exact key ordinals.
            var keys=rawKeys.OrderBy(k=>k!["key_ordinal"]!.GetValue<int>()).ToArray();
            if(ac.Count==1&&S(keys[0],"name")!=name||!Int(keys[0],"key_ordinal",1)||!Int(keys[0],"partition_ordinal",0)||!(Flag(keys[0],"is_descending_key",false)||Flag(keys[0],"is_descending_key",true))||!Flag(keys[0],"is_included_column",false))return null;
            ObjectKey? secondColumn=null;bool secondDescending=true;var firstOrdinal=1;var secondOrdinal=2;
            if(ac.Count==2)
            {
                // Both native int columns must be the entire key; only their
                // permutation and two explicit direction flags can vary.
                if(ac[1] is not JsonObject other||
                   !SqlServerNullabilityExport.OrdinaryColumn(other)||S(other,"typeName")!="int"||!Flag(other,"is_nullable",false)||
                   !Int(other,"ordinal",2)||!Int(other,"max_length",4)||!Int(other,"precision",10)||!Int(other,"scale",0)||
                   !other.ContainsKey("collation_name")||other["collation_name"] is not null||S(other,"name") is not {Length:>0} name2||name2==name||
                   !((S(keys[0],"name")==name&&S(keys[1],"name")==name2)||(S(keys[0],"name")==name2&&S(keys[1],"name")==name))||!Int(keys[1],"key_ordinal",2)||!Int(keys[1],"partition_ordinal",0)||
                   !(Flag(keys[1],"is_descending_key",false)||Flag(keys[1],"is_descending_key",true))||!Flag(keys[1],"is_included_column",false))return null;
                secondDescending=Flag(keys[1],"is_descending_key",true);
                secondColumn=new(ObjectKind.Column,table.Schema,name2,table.Name);
                var secondSource=Get(source,secondColumn);var secondTarget=Get(target,secondColumn);
                if(secondSource is not {Supported:true}||secondTarget is not {Supported:true}||
                   !JsonNode.DeepEquals(JsonNode.Parse(secondSource.Definition),other)||!JsonNode.DeepEquals(JsonNode.Parse(secondTarget.Definition),other)||
                   !secondSource.Dependencies.SequenceEqual([table.Id])||!secondTarget.Dependencies.SequenceEqual([table.Id]))return null;
            }
            using(var j=JsonDocument.Parse(ix.Definition))if(!SqlServerIndexExport.DefaultOptions(j.RootElement))return null;
            var column=new ObjectKey(ObjectKind.Column,table.Schema,name,table.Name);var sc=Get(source,column);var tc=Get(target,column);
            if(sc is not {Supported:true}||tc is not {Supported:true}||!JsonNode.DeepEquals(JsonNode.Parse(sc.Definition),col)||!JsonNode.DeepEquals(JsonNode.Parse(tc.Definition),col)||
                new[]{c,ix,sc,tc}.Any(x=>!x.Dependencies.SequenceEqual([table.Id]))||!a.Dependencies.SequenceEqual(b.Dependencies)||
                !source.Objects.Where(x=>Child(x,table)).Select(x=>x.Id).ToHashSet(StringComparer.Ordinal).SetEquals(secondColumn is null?[key.Id,index.Id,column.Id]:[key.Id,index.Id,column.Id,secondColumn.Id])||
                !target.Objects.Where(x=>Child(x,table)).Select(x=>x.Id).ToHashSet(StringComparer.Ordinal).SetEquals(secondColumn is null?[column.Id]:[column.Id,secondColumn.Id]))return null;
            // Only remove the exact proposed key/index when assessing the source's
            // otherwise ordinary heap metadata and absence of dependencies.
            p["children"]=q["children"]?.DeepClone();p["indexes"]=q["indexes"]?.DeepClone();
            if(!Empty(p,"children")||!Empty(p,"indexes")||!SqlServerNullabilityExport.OrdinaryTable(a,p)||!JsonNode.DeepEquals(p,q))return null;
            var baseSource=CatalogSnapshot.Create(source.Engine,source.Objects.Where(x=>x.Id!=key.Id&&x.Id!=index.Id).Select(x=>x.Id==table.Id?x with{Definition=p.ToJsonString()}:x),source.CoverageLimits);
            if(!SqlServerNullabilityExport.Independent(baseSource,table)||!SqlServerNullabilityExport.Independent(target,table))return null;
            var exports=SqlServerConstraintExport.Build(source,target);
            if(!exports.TryGetValue(key.Id,out var export)||export.AutoConstraintTable is not null||!export.Dependencies.IsEmpty)return null;
            var expected=CatalogSnapshot.Create(target.Engine,target.Objects.Select(x=>x.Id==table.Id?a:x).Concat([c,ix]),target.CoverageLimits);
            if(secondColumn is not null&&S(keys[0],"name")==secondColumn.Name)
            {
                (column,secondColumn)=(secondColumn,column);firstOrdinal=2;secondOrdinal=1;
            }
            return new(table,column,key,index,fg,export.Sql,[a,c,ix],expected,kind,Flag(keys[0],"is_descending_key",true),secondColumn,secondDescending,firstOrdinal,secondOrdinal);
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException or FormatException or OverflowException){return null;}
    }

    internal sealed record Layout(int TableId,int SchemaId,string Created,int IndexId,int IndexType,string? IndexName,string Filegroup,int? ConstraintId,string? ConstraintCreated,int ColumnId,string? ConstraintType,bool IsPrimaryKey,bool IsUniqueConstraint,[property:System.Text.Json.Serialization.JsonIgnore] bool Descending=false);
    internal sealed record Bound(string Catalog,DropObservation Physical,SqlServerWideningStatistics.Observation Statistics,Layout Layout,[property:System.Text.Json.Serialization.JsonIgnore] Layout? SecondLayout=null);
    internal sealed record Review(Candidate Candidate,Bound Source,Bound Target);
    private static readonly ConditionalWeakTable<ComparisonReport,Review> Reviews=new();
    private static readonly ConditionalWeakTable<ExportPlan,Review> Plans=new();
    internal static Review? For(ComparisonReport r)=>Reviews.TryGetValue(r,out var v)?v:null;
    internal static void Remember(ComparisonReport r,Review v)=>Reviews.Add(r,v);
    internal static void RememberPlan(ExportPlan p,Review v)=>Plans.Add(p,v);
    internal static string Digest(Review r)
    {
        object Side(Bound b)=>new{b.Catalog,b.Physical.Identity,b.Physical.DdlSafe,Objects=b.Physical.Objects.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value).ToArray(),b.Statistics,b.Layout};
        if(r.Candidate.SecondColumn is not null)
            return ModelJson.Hash(ModelJson.Serialize(new{Version=4,Source=Side(r.Source),Target=Side(r.Target),SourceDirection=r.Source.Layout.Descending,TargetDirection=r.Target.Layout.Descending,SourceSecond=r.Source.SecondLayout,TargetSecond=r.Target.SecondLayout,SourceSecondDirection=r.Source.SecondLayout?.Descending,TargetSecondDirection=r.Target.SecondLayout?.Descending,r.Candidate.Constraint,r.Candidate.Kind,r.Candidate.Column,r.Candidate.SecondColumn,r.Candidate.FirstOrdinal,r.Candidate.SecondOrdinal,r.Candidate.Descending,r.Candidate.SecondDescending,r.Candidate.Sql,Expected=r.Candidate.ExpectedTarget.Fingerprint}));
        return r.Candidate.Descending
            ?ModelJson.Hash(ModelJson.Serialize(new{Version=2,Source=Side(r.Source),Target=Side(r.Target),SourceDirection=r.Source.Layout.Descending,TargetDirection=r.Target.Layout.Descending,r.Candidate.Constraint,r.Candidate.Kind,r.Candidate.Descending,r.Candidate.Sql,Expected=r.Candidate.ExpectedTarget.Fingerprint}))
            :ModelJson.Hash(ModelJson.Serialize(new{Source=Side(r.Source),Target=Side(r.Target),r.Candidate.Constraint,r.Candidate.Kind,r.Candidate.Sql,Expected=r.Candidate.ExpectedTarget.Fingerprint}));
    }
    internal static bool SameReview(Review? a,Review? b)=>a is not null&&b is not null&&Digest(a)==Digest(b);
    internal static bool ValidShape(Candidate c,Bound b,bool clustered)
    {
        var l=b.Layout;var stats=b.Statistics;
        if(!b.Physical.DdlSafe||b.Physical.Identity is null||!b.Physical.Objects.TryGetValue(c.Table.Id,out var o)||o.Type!="U"||o.ObjectId!=l.TableId||o.SchemaId!=l.SchemaId||string.IsNullOrWhiteSpace(l.Created)||
            string.IsNullOrWhiteSpace(o.Modified)||stats.ObjectId!=l.TableId||stats.Schema!=c.Table.Schema||stats.Table!=c.Table.Name||l.ColumnId!=c.FirstOrdinal||l.Filegroup!=c.Filegroup)return false;
        if(c.SecondColumn is null ? b.SecondLayout is not null : b.SecondLayout!=l with{ColumnId=c.SecondOrdinal,Descending=clustered&&c.SecondDescending})return false;
        if(!clustered)return l.IndexId==0&&l.IndexType==0&&l.IndexName is null&&l.ConstraintId is null&&l.ConstraintCreated is null&&l.ConstraintType is null&&!l.IsPrimaryKey&&!l.IsUniqueConstraint&&!l.Descending&&SqlServerWideningStatistics.Empty(stats,c.Table);
        var pk=c.Kind==ConstraintKind.PrimaryKey;
        return l.IndexId==1&&l.IndexType==1&&l.IndexName==c.Index.Name&&l.ConstraintId is >0&&!string.IsNullOrWhiteSpace(l.ConstraintCreated)&&
            l.ConstraintType==(pk?"PK":"UQ")&&l.IsPrimaryKey==pk&&l.IsUniqueConstraint==!pk&&l.Descending==c.Descending&&!stats.Rows.IsDefault&&stats.Rows.Length==(c.SecondColumn is null?1:2)&&
            // Statistics column ordinals remain in physical table order even
            // when the clustered key order is reversed (native SQL2022).
            stats.Rows[0] is {StatisticsId:1,AutoCreated:false,UserCreated:false,StatisticsColumnId:1,ColumnId:1} row&&row.StatisticsName==c.Index.Name&&row.ColumnName==(c.FirstOrdinal==1?c.Column.Name:c.SecondColumn?.Name)&&
            (c.SecondColumn is null||stats.Rows[1] is {StatisticsId:1,AutoCreated:false,UserCreated:false,StatisticsColumnId:2,ColumnId:2} second&&second.StatisticsName==c.Index.Name&&second.ColumnName==(c.FirstOrdinal==2?c.Column.Name:c.SecondColumn.Name));
    }
    internal static bool SameBefore(Candidate c,Bound a,Bound? b,bool clustered)=>b is not null&&ValidShape(c,a,clustered)&&ValidShape(c,b,clustered)&&a.Catalog==b.Catalog&&a.Layout==b.Layout&&a.SecondLayout==b.SecondLayout&&a.Statistics.Rows.SequenceEqual(b.Statistics.Rows)&&SqlServerDropExport.SameObservation(a.Physical,b.Physical);
    internal static bool MatchesAfter(Review r,Bound? after)
    {
        var prior=r.Target;var c=r.Candidate;
        return after is not null&&ValidShape(c,after,true)&&after.Catalog==c.ExpectedTarget.Fingerprint&&after.Physical.Identity==prior.Physical.Identity&&
            after.Layout.TableId==prior.Layout.TableId&&after.Layout.SchemaId==prior.Layout.SchemaId&&after.Layout.Created==prior.Layout.Created&&after.Layout.ColumnId==prior.Layout.ColumnId&&
            after.Physical.Objects.Count==prior.Physical.Objects.Count&&prior.Physical.Objects.All(x=>after.Physical.Objects.TryGetValue(x.Key,out var observed)&&
                (x.Key==c.Table.Id?!string.IsNullOrWhiteSpace(observed.Modified)&&observed==x.Value with{Modified=observed.Modified}:observed==x.Value));
    }
    internal static async Task<Bound?> Read(SqlConnection db,SqlTransaction tx,Candidate c,bool clustered,CancellationToken token)
    {
        if(tx.Connection!=db)return null;
        var obs=await SqlServerAdapter.ObserveCatalogInTransaction(db,tx,token);
        var stats=await SqlServerWideningStatistics.Read(db,tx,c.Table,token);if(stats is null)return null;
        await using var cmd=db.CreateCommand();cmd.Transaction=tx;cmd.CommandTimeout=30;
        cmd.CommandText="""
SELECT t.object_id,s.schema_id,CONVERT(nvarchar(30),t.create_date,126),i.index_id,CONVERT(int,i.type),i.name,f.name,k.object_id,CONVERT(nvarchar(30),k.create_date,126),c.column_id,RTRIM(k.type),i.is_primary_key,i.is_unique_constraint,CONVERT(bit,COALESCE(ic.is_descending_key,0))
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id
JOIN sys.indexes i ON i.object_id=t.object_id JOIN sys.filegroups f ON f.data_space_id=i.data_space_id
JOIN sys.columns c ON c.object_id=t.object_id AND CONVERT(varbinary(512),c.name)=CONVERT(varbinary(512),@column)
LEFT JOIN sys.key_constraints k ON k.parent_object_id=t.object_id AND k.unique_index_id=i.index_id
LEFT JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id AND i.index_id>0 AND ic.key_ordinal=@keyOrdinal AND ic.column_id=c.column_id AND ic.is_included_column=0
WHERE CONVERT(int,SERVERPROPERTY('ProductMajorVersion'))=16 AND USER_NAME(s.principal_id)=N'dbo' AND t.principal_id IS NULL AND f.is_default=1
 AND CONVERT(varbinary(512),s.name)=CONVERT(varbinary(512),@schema) AND CONVERT(varbinary(512),t.name)=CONVERT(varbinary(512),@table)
 AND (SELECT COUNT(*) FROM sys.indexes ix WHERE ix.object_id=t.object_id)=1
 AND (SELECT COUNT(*) FROM sys.columns cc WHERE cc.object_id=t.object_id)=@columnCount
 AND (SELECT COUNT(*) FROM sys.partitions p WHERE p.object_id=t.object_id AND p.index_id=i.index_id)=1
 AND NOT EXISTS(SELECT 1 FROM sys.partitions p WHERE p.object_id=t.object_id AND p.data_compression<>0)
 AND c.column_id=@columnOrdinal AND c.user_type_id=c.system_type_id AND c.system_type_id=56 AND c.is_nullable=0
 AND ((@clustered=0 AND i.index_id=0 AND i.type=0 AND k.object_id IS NULL AND NOT EXISTS(SELECT 1 FROM sys.objects o WHERE o.parent_object_id=t.object_id)) OR
      (@clustered=1 AND i.index_id=1 AND i.type=1 AND k.type=@kind AND k.is_system_named=0 AND i.is_unique=1
       AND ic.is_descending_key=@descending
       AND (SELECT COUNT(*) FROM sys.index_columns kc WHERE kc.object_id=t.object_id AND kc.index_id=i.index_id)=@columnCount
       AND ((@kind='PK' AND i.is_primary_key=1 AND i.is_unique_constraint=0) OR (@kind='UQ' AND i.is_primary_key=0 AND i.is_unique_constraint=1))
       AND CONVERT(varbinary(512),k.name)=CONVERT(varbinary(512),@constraint) AND (SELECT COUNT(*) FROM sys.objects o WHERE o.parent_object_id=t.object_id)=1))
""";
        foreach(var (n,v) in new[]{("@schema",c.Table.Schema),("@table",c.Table.Name),("@column",c.Column.Name),("@constraint",c.Constraint.Name)})cmd.Parameters.Add(new SqlParameter(n,System.Data.SqlDbType.NVarChar,128){Value=v});
        cmd.Parameters.Add(new SqlParameter("@clustered",System.Data.SqlDbType.Bit){Value=clustered});
        cmd.Parameters.Add(new SqlParameter("@descending",System.Data.SqlDbType.Bit){Value=c.Descending});
        cmd.Parameters.Add(new SqlParameter("@kind",System.Data.SqlDbType.VarChar,2){Value=c.Kind==ConstraintKind.PrimaryKey?"PK":"UQ"});
        cmd.Parameters.Add(new SqlParameter("@columnCount",System.Data.SqlDbType.Int){Value=c.SecondColumn is null?1:2});
        cmd.Parameters.Add(new SqlParameter("@keyOrdinal",System.Data.SqlDbType.Int){Value=1});
        cmd.Parameters.Add(new SqlParameter("@columnOrdinal",System.Data.SqlDbType.Int){Value=c.FirstOrdinal});
        async Task<Layout?> ReadLayout()
        {
            await using var reader=await cmd.ExecuteReaderAsync(token);if(!await reader.ReadAsync(token))return null;
            var layout=new Layout(reader.GetInt32(0),reader.GetInt32(1),reader.GetString(2),reader.GetInt32(3),reader.GetInt32(4),reader.IsDBNull(5)?null:reader.GetString(5),reader.GetString(6),reader.IsDBNull(7)?null:reader.GetInt32(7),reader.IsDBNull(8)?null:reader.GetString(8),reader.GetInt32(9),reader.IsDBNull(10)?null:reader.GetString(10),reader.GetBoolean(11),reader.GetBoolean(12),reader.GetBoolean(13));
            return await reader.ReadAsync(token)?null:layout;
        }
        var layout=await ReadLayout();if(layout is null)return null;
        Layout? second=null;
        if(c.SecondColumn is not null)
        {
            cmd.Parameters["@column"].Value=c.SecondColumn.Name;
            cmd.Parameters["@keyOrdinal"].Value=2;
            cmd.Parameters["@columnOrdinal"].Value=c.SecondOrdinal;
            cmd.Parameters["@descending"].Value=c.SecondDescending;
            second=await ReadLayout();if(second is null)return null;
        }
        var b=new Bound(obs.Snapshot.Fingerprint,obs.Drop,stats,layout,second);return ValidShape(c,b,clustered)?b:null;
    }
    internal static async Task<Review?> Capture(string a,string b,ComparisonReport report,DropObservation? sourceExpected,DropObservation? targetExpected,CancellationToken token)
    {
        if(sourceExpected is null||targetExpected is null)return null;
        var candidates=report.Differences.Where(x=>x.Key.Kind==ObjectKind.Constraint&&x.Action==ChangeAction.Add)
            .SelectMany(x=>new[]{Analyze(report.Source,report.Target,x.Key),AnalyzeUnique(report.Source,report.Target,x.Key)})
            .OfType<Candidate>().Where(Gate).Take(2).ToArray();
        if(candidates.Length!=1)return null;var c=candidates[0];
        async Task<Bound?> Side(string connection,bool clustered)
        {
            await using var db=new SqlConnection(connection);await db.OpenAsync(token);
            await using var tx=(SqlTransaction)await db.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,token);
            var side=await Read(db,tx,c,clustered,token);await tx.CommitAsync(token);return side;
        }
        try
        {
            var s=await Side(a,true);var t=await Side(b,false);
            return s is not null&&t is not null&&s.Catalog==report.SourceFingerprint&&t.Catalog==report.TargetFingerprint&&SqlServerDropExport.Distinct(s.Physical.Identity,t.Physical.Identity)&&
                SqlServerDropExport.SameObservation(s.Physical,sourceExpected)&&SqlServerDropExport.SameObservation(t.Physical,targetExpected)?new(c,s,t):null;
        }
        catch(SqlException){return null;}catch(InvalidOperationException){return null;}
    }
    public static SqlServerClusteredPrimaryKeyExecution? Prepare(ExportPlan plan,ComparisonReport report)=>For(report) is { } reviewed&&Gate(reviewed.Candidate)?PrepareDraft(plan,report):null;
    internal static SqlServerClusteredPrimaryKeyExecution? PrepareDraft(ExportPlan plan,ComparisonReport report)
    {
        if(plan.Engine!=Engine.SqlServer||report.Engine!=Engine.SqlServer||plan.SourceEndpoint is null||plan.TargetEndpoint is null||plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||
            plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||plan.Changes.Length!=1||plan.Requested.Length!=1||plan.Included.Length!=1||plan.Requested[0]!=plan.Included[0]||!plan.AddedDependencies.IsEmpty||
            plan.Changes[0].Key.Kind!=ObjectKind.Constraint||plan.Changes[0].Action!=ChangeAction.Add||plan.Changes[0].Id!=plan.Included[0]||plan.Changes[0].Key.Id!=plan.Included[0]||plan.Changes[0].Risks.Contains(Risk.PossibleDataLoss))return null;
        var review=For(report);if(review is null||!Plans.TryGetValue(plan,out var preview)||!SameReview(review,preview)||review.Candidate.Constraint!=plan.Changes[0].Key)return null;
        var c=AnalyzeCore(report.Source,report.Target,review.Candidate.Constraint,review.Candidate.Kind);
        if(c is null||c.Descending!=review.Candidate.Descending||c.SecondColumn!=review.Candidate.SecondColumn||c.FirstOrdinal!=review.Candidate.FirstOrdinal||c.SecondOrdinal!=review.Candidate.SecondOrdinal||c.SecondDescending!=review.Candidate.SecondDescending||c.Sql!=review.Candidate.Sql||c.ExpectedTarget.Fingerprint!=review.Candidate.ExpectedTarget.Fingerprint||!ValidShape(c,review.Source,true)||!ValidShape(c,review.Target,false)||!SqlServerDropExport.Distinct(review.Source.Physical.Identity,review.Target.Physical.Identity))return null;
        var exports=SqlServerConstraintExport.Build(report.Source,report.Target);var diff=report.Differences.SingleOrDefault(x=>x.Id==c.Constraint.Id);
        if(diff is not {ExportSupported:true}||diff.SourceDefinition!=c.Sql||!diff.Dependencies.IsEmpty||!diff.Risks.SequenceEqual(plan.Changes[0].Risks)||diff.SelectionGranularity!=plan.Changes[0].SelectionGranularity||
            plan.Script!=SqlServerModuleExport.Script(plan.TargetEndpoint.Database,plan.Included,exports))return null;
        var guard=SqlServerDropExport.RelaxationGuard(report.Source,report.Target,review.Source.Physical,review.Target.Physical,c.Table);if(string.IsNullOrWhiteSpace(guard))return null;
        static string L(string s)=>"N'"+s.Replace("'","''",StringComparison.Ordinal)+"'";
        var sql="SET ANSI_NULLS ON;\nSET ANSI_PADDING ON;\nSET ANSI_WARNINGS ON;\nSET ARITHABORT ON;\nSET CONCAT_NULL_YIELDS_NULL ON;\nSET QUOTED_IDENTIFIER ON;\nSET NUMERIC_ROUNDABORT OFF;\nEXEC sys.sp_executesql "+L(guard+"\n"+c.Sql)+";";
        return new(sql,review);
    }
    internal static bool Fresh(Review review,ExportPlan plan)=>Plans.TryGetValue(plan,out var fresh)&&SameReview(review,fresh);
}

public sealed class SqlServerClusteredPrimaryKeyExecution
{
    private readonly SqlServerClusteredPrimaryKeyApply.Review review;
    private (long Rows,string Digest)? before;
    internal SqlServerClusteredPrimaryKeyExecution(string sql,SqlServerClusteredPrimaryKeyApply.Review r)=>(Sql,review)=(sql,r);
    public string Sql{get;}
    public bool IsPrimaryKey=>review.Candidate.Kind==SqlServerClusteredPrimaryKeyApply.ConstraintKind.PrimaryKey;
    public bool NativeValidationPassed=>SqlServerClusteredPrimaryKeyApply.Gate(review.Candidate);
    public ObjectKey Table=>review.Candidate.Table;
    public ImmutableArray<CatalogObject> Expected=>review.Candidate.Expected;
    public string EvidenceSha256=>SqlServerClusteredPrimaryKeyApply.Digest(review);
    public bool MatchesFreshPlan(ExportPlan plan)=>SqlServerClusteredPrimaryKeyApply.Fresh(review,plan);
    public async Task CheckSource(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        var fresh=await SqlServerClusteredPrimaryKeyApply.Read(db,tx,review.Candidate,true,token);
        if(!SqlServerClusteredPrimaryKeyApply.SameBefore(review.Candidate,review.Source,fresh,true))throw new PlanBlockedException("clustered_source","Reviewed clustered key source identity or layout changed");
    }
    private static string Q(string s)=>"["+s.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static void WriterTransaction(SqlConnection db,SqlTransaction tx)
    {
        if(tx.Connection!=db||tx.IsolationLevel!=System.Data.IsolationLevel.Serializable)throw new PlanBlockedException("clustered_transaction","An active serializable writer transaction is required");
    }
    // One or two native int columns: stream the exact ordered tuple multiset in memory
    // under the existing exclusive table lock. No rows or digest are persisted.
    private async Task<(long Rows,string Digest)> Rows(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;var columns=Q(review.Candidate.Column.Name)+(review.Candidate.SecondColumn is { } second?","+Q(second.Name):"");q.CommandText="SELECT "+columns+" FROM "+Q(Table.Schema)+"."+Q(Table.Name)+" ORDER BY "+columns+";";
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);var count=review.Candidate.SecondColumn is null?1:2;var value=new byte[4*count];long rows=0;
        await using var r=await q.ExecuteReaderAsync(token);while(await r.ReadAsync(token)){for(var i=0;i<count;i++){if(r.IsDBNull(i))throw new PlanBlockedException("clustered_rows","Unexpected NULL in reviewed key column");BinaryPrimitives.WriteInt32LittleEndian(value.AsSpan(4*i,4),r.GetInt32(i));}hash.AppendData(value);rows=checked(rows+1);}
        return (rows,Convert.ToHexString(hash.GetHashAndReset()));
    }
    public async Task CheckWriterBefore(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        WriterTransaction(db,tx);before=null;
        await using(var q=db.CreateCommand())
        {
            q.Transaction=tx;q.CommandTimeout=10;q.CommandText="SELECT CASE WHEN IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND HAS_PERMS_BY_NAME(@table,N'OBJECT',N'SELECT')=1 AND HAS_PERMS_BY_NAME(@table,N'OBJECT',N'ALTER')=1 THEN 1 ELSE 0 END;";
            q.Parameters.Add(new SqlParameter("@table",System.Data.SqlDbType.NVarChar,520){Value=Q(Table.Schema)+"."+Q(Table.Name)});
            if(await q.ExecuteScalarAsync(token) is not int allowed||allowed!=1)throw new PlanBlockedException("clustered_writer","Existing ordinary SELECT and ALTER permissions required; no grants");
        }
        var current=await SqlServerClusteredPrimaryKeyApply.Read(db,tx,review.Candidate,false,token);
        if(!SqlServerClusteredPrimaryKeyApply.SameBefore(review.Candidate,review.Target,current,false))throw new PlanBlockedException("clustered_heap","Reviewed heap identity or layout changed before rewrite");
        var digest=await Rows(db,tx,token);
        current=await SqlServerClusteredPrimaryKeyApply.Read(db,tx,review.Candidate,false,token);
        if(!SqlServerClusteredPrimaryKeyApply.SameBefore(review.Candidate,review.Target,current,false))throw new PlanBlockedException("clustered_heap","Heap evidence changed during row observation");
        before=digest;
    }
    public async Task CheckWriterAfter(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        WriterTransaction(db,tx);
        if(before is null||before.Value!=await Rows(db,tx,token))throw new PlanBlockedException("clustered_rows","Heap rewrite did not preserve the reviewed row multiset");
        var current=await SqlServerClusteredPrimaryKeyApply.Read(db,tx,review.Candidate,true,token);
        if(!SqlServerClusteredPrimaryKeyApply.MatchesAfter(review,current))throw new PlanBlockedException("clustered_post","Clustered key layout, selected catalog, statistics or untouched physical object identity differs");
    }
}
