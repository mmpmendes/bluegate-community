using System.Collections.Immutable;
using System.Data;
using System.Text;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;
using A=DbCompare.SqlServer.SqlServerAdditionalScalar;
using N=DbCompare.SqlServer.SqlServerAdditionalDefaultNative;

namespace DbCompare.SqlServer;

// Closed existing DEFAULT historical-data operation for additional native
// scalars. No fallback from direct NOT NULL or a different DEFAULT. First
// independently modeled ordinary heap: bigint NOT NULL seed + one selected
// native scalar. Unsupported graph/ACL/physical layout stays unavailable.
internal static class SqlServerAdditionalExistingDefaultFill
{
    internal static bool NativeGatePassed=>false;
    internal static bool WebQualified(Proposal p)=>p.Before.Literal.Shape.Kind is A.Kind.Real or A.Kind.Float53 or A.Kind.Money or A.Kind.SmallMoney or
        A.Kind.DateTime or A.Kind.SmallDateTime or A.Kind.VarCharMax or A.Kind.NVarCharMax or A.Kind.VarBinaryMax; // independently native-proven families, isolated Web qualification
    internal sealed record Proposal(N.ReadScope Before,N.ReadScope After,string Update,string Tighten,CatalogSnapshot ExpectedTarget,
        ImmutableArray<CatalogObject> ExpectedSelected)
    {internal bool CanApply=>false;}
    internal sealed record Association(int DefaultId,int TableId,int Ordinal,string Name,string Definition,string Created,string Modified);
    internal sealed record Partition(int Index,int Number,long Id,long Hobt,int Compression);
    internal sealed record Allocation(long Id,int Type,long Container,int Filegroup);
    internal sealed record Layout(Partition Heap,ImmutableArray<Allocation> Units)
    {
        internal string Digest=>ModelJson.Hash(ModelJson.Serialize(new{Heap,Units}));
        internal bool Valid=>Heap is {Index:0,Number:1,Id:>0,Hobt:>0,Compression:>=0}&&!Units.IsDefaultOrEmpty&&
            Units.Select(x=>x.Id).Distinct().Count()==Units.Length&&Units.Select(x=>x.Type).Distinct().Count()==Units.Length&&
            Units.SequenceEqual(Units.OrderBy(x=>x.Id))&&Units.All(x=>x.Id>0&&x.Filegroup>0&&x.Type is >=1 and <=3&&
                x.Container==(x.Type==2?Heap.Id:Heap.Hobt));
        internal bool Same(Layout? other)=>other is not null&&Valid&&other.Valid&&Heap==other.Heap&&Units.SequenceEqual(other.Units);
        internal bool OverflowBefore=>Valid&&Heap.Compression==0&&Units.Length==2&&Units.Any(x=>x.Type==1)&&Units.Any(x=>x.Type==2)&&Units[0].Filegroup==Units[1].Filegroup;
        internal Allocation? AddedOverflow(Layout actual)=>OverflowBefore&&actual.Valid&&actual.Heap==Heap&&actual.Units.Length==3&&
            Units.All(x=>actual.Units.Contains(x))&&actual.Units.SingleOrDefault(x=>x.Type==3) is {} added&&added.Filegroup==Units[0].Filegroup&&
            added.Container==Heap.Hobt&&!Units.Any(x=>x.Id==added.Id)?added:null;
    }
    internal sealed record Side(N.Observation Native,Association Association,string LayoutSha256,Layout PhysicalLayout,string UnrelatedLayoutSha256,string UnrelatedStatisticsSha256);
    internal sealed record PhysicalEffect(string Kind,string OriginalLayoutSha256,Partition Heap,int Filegroup);
    internal const string OverflowEffect="sql16_max_add_one_row_overflow_allocation_v1";
    internal const string OverflowWarning="SQL Server adds exactly one ROW_OVERFLOW allocation unit in the original heap, partition and filegroup during ALTER; original IN_ROW and LOB allocation identities and all non-NULL historical row bytes must remain intact. Extra physical allocation requires explicit confirmation and maintenance capacity.";
    internal sealed record Effect(int Rows,int NullCount,N.RowWitness Before,N.RowWitness Updated,N.RowWitness Tightened,PhysicalEffect? Physical);
    internal sealed class Review(Proposal proposal,Side source,Side target,Effect effect,string digest)
    {
        internal Proposal Proposal{get;}=proposal;internal Side Source{get;}=source;internal Side Target{get;}=target;
        internal Effect Effect{get;}=effect;internal string Digest{get;}=digest;
        internal bool CanApply=>false;
        int used;internal bool Consume()=>Interlocked.CompareExchange(ref used,1,0)==0;
    }
    internal sealed record Approval(string Digest,int NullCount,bool Reviewed,bool HistoricalEffectConfirmed,bool BackupConfirmed,bool MaintenanceConfirmed,bool PhysicalEffectConfirmed=false);
    internal sealed class Witness(Review review,SqlConnection writer,SqlTransaction transaction)
    {
        internal Review Review{get;}=review;internal SqlConnection Writer{get;}=writer;internal SqlTransaction Transaction{get;}=transaction;
        internal bool Updated{get;set;}internal Side? UpdatedSide{get;set;}internal Side? Verified{get;set;}internal Allocation? AddedOverflow{get;set;}
    }
    static string Q(string s)=>"["+s.Replace("]","]]",StringComparison.Ordinal)+"]";
    static string? S(JsonNode? n,string k)=>n?[k]?.GetValue<string>();
    static bool Flag(JsonNode? n,string k,bool b)=>n?[k] is JsonValue v&&v.TryGetValue<bool>(out var value)&&value==b;
    static bool Null(JsonObject n,string k)=>n.ContainsKey(k)&&n[k] is null;
    static CatalogObject? One(CatalogSnapshot s,ObjectKey k)=>s.Objects.SingleOrDefault(o=>o.Key==k);
    static bool SameObject(CatalogObject a,CatalogObject b)=>a.Key==b.Key&&a.Definition==b.Definition&&a.Supported==b.Supported&&
        a.UnsupportedReason==b.UnsupportedReason&&a.Dependencies.SequenceEqual(b.Dependencies);
    static bool Child(CatalogObject c,ObjectKey t)=>StringComparer.OrdinalIgnoreCase.Equals(c.Key.Schema,t.Schema)&&StringComparer.OrdinalIgnoreCase.Equals(c.Key.Parent,t.Name);
    static bool Inventory(CatalogSnapshot s,ObjectKey t,params ObjectKey[] keys)
    {
        var children=s.Objects.Where(o=>Child(o,t)).ToArray();
        return children.Length==keys.Length&&children.Select(o=>o.Key).ToHashSet().SetEquals(keys)&&
            !s.Objects.Any(o=>o.Key!=t&&!children.Contains(o)&&o.Dependencies.Any(d=>d==t.Id||keys.Any(k=>k.Id==d)));
    }
    static bool Observed(CatalogObject? c,JsonObject raw,ObjectKey t)=>c is {Supported:true}&&
        c.Dependencies.SequenceEqual([t.Id])&&JsonNode.DeepEquals(JsonNode.Parse(c.Definition),raw);
    static bool Ordinary(CatalogObject parent,JsonObject raw)
    {
        var normalized=(JsonObject)raw.DeepClone();normalized["children"]=null;
        foreach(var c in normalized["columns"]!.AsArray())c!["defaultDefinition"]=null;
        return SqlServerNullabilityExport.OrdinaryTable(parent,normalized);
    }
    internal static Proposal? Analyze(CatalogSnapshot source,CatalogSnapshot target,ObjectKey column)
    {
        try
        {
            if(source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||column.Kind!=ObjectKind.Column||column.Schema!="dbo"||
                column.Parent is not {} name||!source.CoverageLimits.Contains("SQL Server catalog major version: 16")||
                !target.CoverageLimits.Contains("SQL Server catalog major version: 16")||
                source.Objects.Select(o=>o.Id).Distinct(StringComparer.Ordinal).Count()!=source.Objects.Length||
                target.Objects.Select(o=>o.Id).Distinct(StringComparer.Ordinal).Count()!=target.Objects.Length)return null;
            var table=new ObjectKey(ObjectKind.Table,column.Schema,name);var schema=new ObjectKey(ObjectKind.Schema,column.Schema,column.Schema);
            var st=One(source,table);var tt=One(target,table);var ss=One(source,schema);var ts=One(target,schema);
            if(st is not {Supported:true}||tt is not {Supported:true}||ss is null||ts is null||!SameObject(ss,ts)||!ss.Dependencies.IsEmpty||
                !SqlServerNullabilityExport.DboSchema(ss)||!st.Dependencies.IsEmpty||!tt.Dependencies.IsEmpty||st.UnsupportedReason!=tt.UnsupportedReason||
                source.Objects.Concat(target.Objects).Any(o=>o.Key!=table&&o.Key.Kind==ObjectKind.Table&&StringComparer.OrdinalIgnoreCase.Equals(o.Key.Schema,table.Schema)&&StringComparer.OrdinalIgnoreCase.Equals(o.Key.Name,table.Name))||
                JsonNode.Parse(st.Definition) is not JsonObject a||JsonNode.Parse(tt.Definition) is not JsonObject b||
                a["columns"] is not JsonArray{Count:2} ac||b["columns"] is not JsonArray{Count:2} bc||
                ac[0] is not JsonObject seed||bc[0] is not JsonObject oldSeed||ac[1] is not JsonObject desired||bc[1] is not JsonObject prior||
                a["children"] is not JsonArray{Count:1} ad||b["children"] is not JsonArray{Count:1} bd||
                ad[0] is not JsonObject def||bd[0] is not JsonObject oldDef||!JsonNode.DeepEquals(def,oldDef)||
                !Ordinary(st,a)||!Ordinary(tt,b)||!JsonNode.DeepEquals(seed,oldSeed)||
                S(seed,"name") is not {} seedName||StringComparer.OrdinalIgnoreCase.Equals(seedName,column.Name)||
                !SqlServerExistingDefaultReview.OrdinaryColumn(seed,"bigint")||!Flag(seed,"is_nullable",false)||!Null(seed,"defaultDefinition")||
                S(desired,"name")!=column.Name||!Flag(desired,"is_nullable",false)||!Flag(prior,"is_nullable",true)||
                desired["ordinal"]?.GetValue<int>()!=2||prior["ordinal"]?.GetValue<int>()!=2||
                S(def,"name") is not {} constraintName||S(def,"type_desc")!="DEFAULT_CONSTRAINT"||S(def,"constraintColumn")!=column.Name||
                S(def,"definition") is not {} expression||S(desired,"defaultDefinition")!=expression||S(prior,"defaultDefinition")!=expression)return null;
            var seedKey=new ObjectKey(ObjectKind.Column,table.Schema,seedName,table.Name);
            var constraint=new ObjectKey(ObjectKind.Constraint,table.Schema,constraintName,table.Name);
            var sourceSeed=One(source,seedKey);var targetSeed=One(target,seedKey);var sourceColumn=One(source,column);var targetColumn=One(target,column);
            var sourceDefault=One(source,constraint);var targetDefault=One(target,constraint);
            if(!Observed(sourceSeed,seed,table)||!Observed(targetSeed,oldSeed,table)||!SameObject(sourceSeed!,targetSeed!)||
                !Observed(sourceColumn,desired,table)||!Observed(targetColumn,prior,table)||
                !Observed(sourceDefault,def,table)||!Observed(targetDefault,oldDef,table)||!SameObject(sourceDefault!,targetDefault!)||
                !Inventory(source,table,seedKey,column,constraint)||!Inventory(target,table,seedKey,column,constraint))return null;
            if(constraintName.StartsWith("<system-generated:",StringComparison.Ordinal)||constraintName.Length>128||constraintName.Any(char.IsControl)||
                string.IsNullOrWhiteSpace(constraintName)||seedName.Length>128||seedName.Any(char.IsControl))return null;
            var normalized=(JsonObject)desired.DeepClone();normalized["is_nullable"]=true;if(!JsonNode.DeepEquals(normalized,prior))return null;
            ac[1]=normalized;if(!JsonNode.DeepEquals(a,b))return null;
            var before=SqlServerAdditionalLiteralDefault.Parse(targetColumn!,expression);
            var after=SqlServerAdditionalLiteralDefault.Parse(sourceColumn!,expression);
            if(before is null||after is null||before.Value.IsNull||after.Value.IsNull||before.ValueSha256!=after.ValueSha256||
                before.Shape.Nullable!=true||after.Shape.Nullable||A.Declaration(after.Shape) is not {} declaration)return null;
            var scopeBefore=new N.ReadScope(table,seedKey,column,constraint,before,targetColumn!);
            var scopeAfter=new N.ReadScope(table,seedKey,column,constraint,after,sourceColumn!);
            string qualified=Q(table.Schema)+"."+Q(table.Name);
            var expected=CatalogSnapshot.Create(Engine.SqlServer,target.Objects.Select(o=>o.Key==table?st:o.Key==column?sourceColumn!:o),target.CoverageLimits);
            return new(scopeBefore,scopeAfter,
                "UPDATE "+qualified+" SET "+Q(column.Name)+" = DEFAULT WHERE "+Q(column.Name)+" IS NULL;",
                "ALTER TABLE "+qualified+" ALTER COLUMN "+Q(column.Name)+" "+declaration+" NOT NULL;",expected,[st,sourceColumn!]);
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException or FormatException or PlanBlockedException){return null;}
    }
    internal static ImmutableArray<N.Row> Filled(Proposal p,ImmutableArray<N.Row> rows)=>rows.IsDefault?default:
        rows.Select(row=>row.Added is {IsNull:true}?row with{Added=p.Before.Literal.Value}:row).ToImmutableArray();
    internal static Effect? DescribeEffect(Proposal p,Side source,Side target)
    {
        if(source.Native.Added is not {} after||target.Native.Added is not {} before||
            before.Shape!=p.Before.Literal.Shape||after.Shape!=p.After.Literal.Shape||
            before.Native with{Nullable=false}!=after.Native||before.Representation!=after.Representation||
            target.Native.Rows.IsDefaultOrEmpty||target.Native.Rows.Any(r=>r.Added is null)||
            N.CaptureRows(target.Native.Rows,before) is not {} old||old!=target.Native.RowsWitness||
            !SqlServerAdditionalLiteralDefault.MatchNative(p.Before.Literal,before.Native,p.Before.Literal.Value)||
            !SqlServerAdditionalLiteralDefault.MatchNative(p.After.Literal,after.Native,p.Before.Literal.Value))return null;
        int missing=target.Native.Rows.Count(r=>r.Added!.IsNull);if(missing==0)return null;
        var filled=Filled(p,target.Native.Rows);
        var updated=N.CaptureRows(filled,before);var tightened=N.CaptureRows(filled,after);
        PhysicalEffect? physical=null;
        if(p.Before.Literal.Shape.IsMax)
        {
            if(!target.PhysicalLayout.OverflowBefore)return null;
            physical=new(OverflowEffect,target.LayoutSha256,target.PhysicalLayout.Heap,target.PhysicalLayout.Units[0].Filegroup);
        }
        return updated is not null&&tightened is not null?new(old.Count,missing,old,updated,tightened,physical):null;
    }
    static SqlCommand Query(SqlConnection db,SqlTransaction tx,string sql)
    {var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=45;q.CommandText=sql;return q;}
    static void Need(bool ok,string code){if(!ok)throw new PlanBlockedException(code,"Exact confirmed additional native DEFAULT fill unavailable.");}
    internal static async Task<Side?> Read(SqlConnection db,SqlTransaction tx,N.ReadScope scope,bool locked,CancellationToken token,Action<string>? diagnostic=null)
    {
        Side? Reject(string reason){diagnostic?.Invoke(reason);return null;}
        var native=await N.ReadObserved(db,tx,scope,true,locked,token,additionalFill:true,diagnostic:diagnostic);if(native is null)return null;
        Association association;Layout layout;string unrelatedLayout;string unrelatedStatistics;
        await using(var q=Query(db,tx,"""
SELECT d.object_id,d.parent_object_id,d.parent_column_id,d.name,d.definition,CONVERT(varchar(30),o.create_date,126),CONVERT(varchar(30),o.modify_date,126)
FROM sys.default_constraints d JOIN sys.objects o ON o.object_id=d.object_id
JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id
WHERE d.parent_object_id=@obj AND d.object_id=@def AND d.is_system_named=0 AND c.default_object_id=d.object_id
 AND CONVERT(varbinary(256),d.name)=CONVERT(varbinary(256),@name) AND CONVERT(varbinary(256),c.name)=CONVERT(varbinary(256),@column)
 AND HAS_PERMS_BY_NAME('sys.partitions','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.allocation_units','OBJECT','SELECT')=1;
SELECT p.index_id,p.partition_number,p.partition_id,p.hobt_id,p.data_compression
FROM sys.partitions p WHERE object_id=@obj ORDER BY p.index_id,p.partition_number FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT u.allocation_unit_id,u.type,u.container_id,u.data_space_id
FROM sys.allocation_units u WHERE EXISTS(SELECT 1 FROM sys.partitions p WHERE p.object_id=@obj AND
 ((u.type IN(1,3) AND u.container_id=p.hobt_id) OR (u.type=2 AND u.container_id=p.partition_id)))
ORDER BY u.allocation_unit_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT p.object_id,p.index_id,p.partition_number,p.partition_id,p.hobt_id,p.data_compression
FROM sys.partitions p JOIN sys.tables t ON t.object_id=p.object_id WHERE t.is_ms_shipped=0 AND p.object_id<>@obj
ORDER BY p.object_id,p.index_id,p.partition_number FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT u.allocation_unit_id,u.type,u.container_id,u.data_space_id
FROM sys.allocation_units u WHERE EXISTS(SELECT 1 FROM sys.partitions p JOIN sys.tables t ON t.object_id=p.object_id WHERE t.is_ms_shipped=0 AND p.object_id<>@obj AND
 ((u.type IN(1,3) AND u.container_id=p.hobt_id) OR (u.type=2 AND u.container_id=p.partition_id)))
ORDER BY u.allocation_unit_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT st.object_id,st.stats_id,st.name,st.auto_created,st.user_created,st.no_recompute,st.has_filter,sc.stats_column_id,sc.column_id,c.name AS column_name,
 CASE WHEN EXISTS(SELECT 1 FROM sys.indexes i WHERE i.object_id=st.object_id AND i.index_id=st.stats_id) THEN 1 ELSE 0 END AS index_backed
FROM sys.stats st JOIN sys.tables t ON t.object_id=st.object_id LEFT JOIN sys.stats_columns sc ON sc.object_id=st.object_id AND sc.stats_id=st.stats_id
LEFT JOIN sys.columns c ON c.object_id=sc.object_id AND c.column_id=sc.column_id WHERE t.is_ms_shipped=0 AND st.object_id<>@obj
ORDER BY st.object_id,st.stats_id,sc.stats_column_id FOR JSON PATH,INCLUDE_NULL_VALUES;
"""))
        {
            q.Parameters.Add("@obj",SqlDbType.Int).Value=native.Bound.Shape.TableId;
            q.Parameters.Add("@def",SqlDbType.Int).Value=native.Bound.Shape.DefaultId!.Value;
            q.Parameters.Add("@name",SqlDbType.NVarChar,128).Value=scope.Constraint.Name;
            q.Parameters.Add("@column",SqlDbType.NVarChar,128).Value=scope.Column.Name;
            await using var r=await q.ExecuteReaderAsync(token);
            if(!await r.ReadAsync(token)||Enumerable.Range(0,7).Any(r.IsDBNull))return Reject("default_association_missing");
            association=new(r.GetInt32(0),r.GetInt32(1),r.GetInt32(2),r.GetString(3),r.GetString(4),r.GetString(5),r.GetString(6));
            if(await r.ReadAsync(token)||!await r.NextResultAsync(token))return Reject("default_association_shape");
            var result=new List<string>();
            do
            {
                var text=new StringBuilder();while(await r.ReadAsync(token)){if(r.IsDBNull(0))return Reject("layout_missing");text.Append(r.GetString(0));if(text.Length>8*1024*1024)return Reject("layout_bound");}
                string raw=text.Length==0?"[]":text.ToString();if(JsonNode.Parse(raw)is not JsonArray)return Reject("layout_shape");result.Add(raw);
            }while(await r.NextResultAsync(token));
            if(result.Count!=5||JsonNode.Parse(result[0]) is not JsonArray{Count:1} parts||parts[0] is not JsonObject part||
                JsonNode.Parse(result[1]) is not JsonArray units||units.Count is <1 or >3)return Reject("layout_partition_shape");
            try
            {
                if(part.Count!=5||units.Any(x=>x is not JsonObject{Count:4}))return Reject("layout_shape");
                layout=new(new(part["index_id"]!.GetValue<int>(),part["partition_number"]!.GetValue<int>(),part["partition_id"]!.GetValue<long>(),
                    part["hobt_id"]!.GetValue<long>(),part["data_compression"]!.GetValue<int>()),
                    units.Select(x=>new Allocation(x!["allocation_unit_id"]!.GetValue<long>(),x["type"]!.GetValue<int>(),x["container_id"]!.GetValue<long>(),x["data_space_id"]!.GetValue<int>())).ToImmutableArray());
                if(!layout.Valid)return Reject("layout_partition_shape");
            }
            catch(Exception e) when(e is InvalidOperationException or NullReferenceException or FormatException or OverflowException){return Reject("layout_shape");}
            unrelatedLayout=ModelJson.Hash(ModelJson.Serialize(result.Skip(2).Take(2).ToArray()));
            unrelatedStatistics=ModelJson.Hash(result[4]);
        }
        // Allocation identifiers are actual observations; this first scope
        // does not assume that a native MAX transition can preserve them.
        return new(native,association,layout.Digest,layout,unrelatedLayout,unrelatedStatistics);
    }
    static string Digest(Side s)=>ModelJson.Hash(ModelJson.Serialize(new{Native=N.Digest(s.Native),s.Association,s.LayoutSha256,s.UnrelatedLayoutSha256,s.UnrelatedStatisticsSha256}));
    static bool Valid(Side s,N.ReadScope p)=>N.ValidObservedSide(s.Native,p,true,additionalFill:true)&&
        s.PhysicalLayout.Valid&&s.LayoutSha256==s.PhysicalLayout.Digest&&NativeScalarContract.IsDigest(s.UnrelatedLayoutSha256)&&NativeScalarContract.IsDigest(s.UnrelatedStatisticsSha256)&&s.Association.DefaultId==s.Native.Bound.Shape.DefaultId&&
        s.Association.TableId==s.Native.Bound.Shape.TableId&&s.Association.Ordinal==2&&s.Association.Name==p.Constraint.Name&&
        s.Association.Definition==s.Native.Bound.Shape.Definition&&s.Association.Created==s.Native.Bound.Shape.DefaultCreated&&
        !string.IsNullOrWhiteSpace(s.Association.Modified);
    internal static bool Same(Side a,Side? b)=>b is not null&&a.Native.Added is {} bound&&a.Association==b.Association&&a.LayoutSha256==b.LayoutSha256&&a.PhysicalLayout.Same(b.PhysicalLayout)&&a.UnrelatedLayoutSha256==b.UnrelatedLayoutSha256&&a.UnrelatedStatisticsSha256==b.UnrelatedStatisticsSha256&&
        N.Same(a.Native,b.Native,new(ObjectKind.Table,bound.Shape.Key.Schema,bound.Shape.Key.Parent!),bound.Shape.Key);
    static Side WithStatistics(Side s,SqlServerWideningStatistics.Observation stats)=>s with{Native=s.Native with{Bound=s.Native.Bound with{Statistics=stats}}};
    static bool SameStructure(Side a,Side? b,ObjectKey table,ObjectKey col,bool updated)=>b is not null&&a.Association==b.Association&&a.LayoutSha256==b.LayoutSha256&&a.PhysicalLayout.Same(b.PhysicalLayout)&&a.UnrelatedLayoutSha256==b.UnrelatedLayoutSha256&&a.UnrelatedStatisticsSha256==b.UnrelatedStatisticsSha256&&
        (!updated||SqlServerAdditionalFillStatistics.Updated(a.Native.Bound.Statistics,b.Native.Bound.Statistics,table,col))&&
        N.Same(a.Native,(updated?WithStatistics(b,a.Native.Bound.Statistics):b).Native with{Rows=a.Native.Rows,RowsWitness=a.Native.RowsWitness},table,col);
    internal static bool FreshAfterRollback(Review a,Review? b)=>b is not null&&a.Effect==b.Effect&&Same(a.Source,b.Source)&&
        SqlServerAdditionalFillStatistics.Updated(a.Target.Native.Bound.Statistics,b.Target.Native.Bound.Statistics,a.Proposal.Before.Table,a.Proposal.Before.Column)&&
        Same(a.Target,WithStatistics(b.Target,a.Target.Native.Bound.Statistics))&&a.Proposal.Update==b.Proposal.Update&&a.Proposal.Tighten==b.Proposal.Tighten&&
        ((a.Digest==b.Digest)==SqlServerAdditionalFillStatistics.Same(a.Target.Native.Bound.Statistics,b.Target.Native.Bound.Statistics,a.Proposal.Before.Table,a.Proposal.Before.Column));
    internal static Review? Bind(ComparisonReport report,SelectionRequest request,Proposal p,Side? source,Side? target)
    {
        try
        {
            Planning.ValidateFingerprints(report,request);
            if(report.Engine!=Engine.SqlServer||report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
                request.SourceEndpoint!=report.SourceEndpoint||request.TargetEndpoint!=report.TargetEndpoint||request.AllowDestructive||
                !request.ObjectIds.SequenceEqual([p.Before.Column.Id])||report.Differences.SingleOrDefault(d=>d.Id==p.Before.Column.Id) is not{Action:ChangeAction.Change} diff||
                !diff.Dependencies.IsEmpty||diff.Risks.IsDefault||diff.Risks.Contains(Risk.PossibleDataLoss)||
                source is null||target is null||source.Native.Bound.Catalog.Fingerprint!=report.SourceFingerprint||target.Native.Bound.Catalog.Fingerprint!=report.TargetFingerprint||
                !Valid(source,p.After)||!Valid(target,p.Before)||!SqlServerDropExport.Distinct(source.Native.Bound.Physical.Identity,target.Native.Bound.Physical.Identity)||
                source.Native.Bound.Physical.Identity!.Database!=report.SourceEndpoint.Database||target.Native.Bound.Physical.Identity!.Database!=report.TargetEndpoint.Database||
                Analyze(report.Source,report.Target,p.Before.Column)is not {} fresh||fresh.Update!=p.Update||fresh.Tighten!=p.Tighten||
                fresh.Before.Literal.ValueSha256!=p.Before.Literal.ValueSha256||fresh.After.Literal.ValueSha256!=p.After.Literal.ValueSha256||
                fresh.Before.Literal.Shape!=p.Before.Literal.Shape||fresh.After.Literal.Shape!=p.After.Literal.Shape||
                fresh.Before.Table!=p.Before.Table||fresh.Before.Seed!=p.Before.Seed||fresh.Before.Column!=p.Before.Column||fresh.Before.Constraint!=p.Before.Constraint||
                fresh.ExpectedTarget.Fingerprint!=p.ExpectedTarget.Fingerprint||fresh.ExpectedSelected.Length!=p.ExpectedSelected.Length||
                !fresh.ExpectedSelected.All(o=>p.ExpectedSelected.Any(x=>SameObject(o,x)))||
                !SqlServerAdditionalLiteralDefault.MatchNative(fresh.Before.Literal,target.Native.Added!.Native,p.Before.Literal.Value)||
                !SqlServerAdditionalLiteralDefault.MatchNative(fresh.After.Literal,source.Native.Added!.Native,p.After.Literal.Value)||
                DescribeEffect(fresh,source,target)is not {} effect)return null;
            return new(fresh,source,target,effect,ModelJson.Hash(ModelJson.Serialize(new{Kind="sql_additional_existing_default_fill_v1",
                report.SourceEndpoint,report.TargetEndpoint,request.ObjectIds,request.IncludeDependencies,request.AllowDestructive,fresh.Update,fresh.Tighten,
                Value=fresh.Before.Literal.ValueSha256,Expected=fresh.ExpectedTarget.Fingerprint,Source=Digest(source),Target=Digest(target),effect})));
        }
        catch(Exception e) when(e is InvalidOperationException or PlanBlockedException or ArgumentException){return null;}
    }
    internal static async Task<Review?> Capture(ComparisonReport report,SelectionRequest request,ObjectKey column,SqlConnection src,SqlTransaction st,
        SqlConnection target,SqlTransaction tt,CancellationToken token)
    {
        if(src==target||Analyze(report.Source,report.Target,column)is not {} p)return null;
        var a=await Read(src,st,p.After,false,token);var b=await Read(target,tt,p.Before,false,token);
        var r=Bind(report,request,p,a,b);
        return r is not null&&Same(r.Source,await Read(src,st,p.After,false,token))&&Same(r.Target,await Read(target,tt,p.Before,false,token))?r:null;
    }
    internal static bool Accepts(Review r,Approval a)=>a.Reviewed&&a.HistoricalEffectConfirmed&&a.BackupConfirmed&&a.MaintenanceConfirmed&&
        a.Digest==r.Digest&&a.NullCount==r.Effect.NullCount&&a.NullCount>0&&a.PhysicalEffectConfirmed==(r.Effect.Physical is not null);
    static async Task CheckWriter(Review r,SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        Need(tx.Connection==db&&tx.IsolationLevel==IsolationLevel.Serializable,"additional_fill_writer_transaction");var t=r.Proposal.Before.Table;
        await using var q=Query(db,tx,"SELECT CASE WHEN ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")=1 AND XACT_STATE()=1 AND "+
            "IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND SUSER_SID()=SUSER_SID(ORIGINAL_LOGIN()) AND OBJECT_ID(@table,'U')=@id AND "+
            "HAS_PERMS_BY_NAME(@table,'OBJECT','ALTER')=1 AND HAS_PERMS_BY_NAME(@table,'OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME(@table,'OBJECT','UPDATE')=1 THEN 1 ELSE 0 END;");
        q.Parameters.Add("@table",SqlDbType.NVarChar,517).Value=Q(t.Schema)+"."+Q(t.Name);q.Parameters.Add("@id",SqlDbType.Int).Value=r.Target.Native.Bound.Shape.TableId;
        Need(await q.ExecuteScalarAsync(token)is 1,"additional_fill_writer_permission");
    }
    internal static bool LayoutAfter(Review r,Side after)=>
        after.UnrelatedLayoutSha256==r.Target.UnrelatedLayoutSha256&&after.UnrelatedStatisticsSha256==r.Target.UnrelatedStatisticsSha256&&after.LayoutSha256==after.PhysicalLayout.Digest&&
        (r.Effect.Physical is {} physical?
            r.Target.PhysicalLayout.OverflowBefore&&physical==new PhysicalEffect(OverflowEffect,r.Target.LayoutSha256,r.Target.PhysicalLayout.Heap,r.Target.PhysicalLayout.Units[0].Filegroup)&&
            r.Proposal.Before.Literal.Shape.IsMax&&r.Target.PhysicalLayout.AddedOverflow(after.PhysicalLayout) is not null:
            !r.Proposal.Before.Literal.Shape.IsMax&&after.LayoutSha256==r.Target.LayoutSha256&&r.Target.PhysicalLayout.Same(after.PhysicalLayout));
    internal static bool Post(Review r,Side? after)
    {
        var p=r.Proposal;var before=r.Target;var old=before.Native;var actual=after?.Native;
        if(after is null||actual is null||!Valid(after,p.After)||actual.Bound.Catalog.Fingerprint!=p.ExpectedTarget.Fingerprint||
            after.Association!=before.Association||!LayoutAfter(r,after)||actual.Bound.Shape!=old.Bound.Shape||
            actual.HighWater!=old.HighWater||actual.Columns.Length!=2||actual.Columns[0]!=old.Columns[0]||
            actual.Columns[1]!=old.Columns[1] with{Nullable=false}||actual.Added!=r.Source.Native.Added||
            actual.SecuritySha256!=old.SecuritySha256||actual.CountersSha256!=old.CountersSha256||actual.RowsWitness!=r.Effect.Tightened||
            actual.Bound.Physical.Identity!=old.Bound.Physical.Identity||actual.Bound.Physical.Objects.Count!=old.Bound.Physical.Objects.Count||
            !SqlServerAdditionalFillStatistics.Tightened(old.Bound.Statistics,actual.Bound.Statistics,p.Before.Table,p.Before.Column))return false;
        return old.Bound.Physical.Objects.All(x=>actual.Bound.Physical.Objects.TryGetValue(x.Key,out var observed)&&
            (x.Key==p.Before.Table.Id?!string.IsNullOrWhiteSpace(observed.Modified)&&observed==x.Value with{Modified=observed.Modified}:observed==x.Value));
    }
    // Diagnostic categories are fixed strings only; their checks are never
    // used as authority in place of the original complete evidence checks.
    internal static string BeforeFailure(Side old,Side current,ObjectKey table,ObjectKey col,bool updated,bool ignoreRows)
    {
        if(old.Association!=current.Association)return "default_association";
        if(old.LayoutSha256!=current.LayoutSha256||!old.PhysicalLayout.Same(current.PhysicalLayout)||old.UnrelatedLayoutSha256!=current.UnrelatedLayoutSha256)return "allocation_layout";
        var a=old.Native;var b=current.Native;
        if(a.Bound.Catalog.Fingerprint!=b.Bound.Catalog.Fingerprint)return "catalog";
        if(a.Bound.Shape!=b.Bound.Shape)return "bound_shape";
        if(!SqlServerDropExport.SameObservation(a.Bound.Physical,b.Bound.Physical))return "physical_inventory";
        if(!(updated?SqlServerAdditionalFillStatistics.Updated(a.Bound.Statistics,b.Bound.Statistics,table,col):SqlServerAdditionalFillStatistics.Same(a.Bound.Statistics,b.Bound.Statistics,table,col)))return "statistics";
        if(a.HighWater!=b.HighWater||!a.Columns.SequenceEqual(b.Columns)||a.Added!=b.Added)return "native_columns";
        if(old.UnrelatedStatisticsSha256!=current.UnrelatedStatisticsSha256)return "unrelated_statistics";
        if(a.SecuritySha256!=b.SecuritySha256)return "permissions";
        if(a.CountersSha256!=b.CountersSha256)return "counters";
        if(!ignoreRows&&a.RowsWitness!=b.RowsWitness)return "complete_rows";
        return "native_witness";
    }
    internal static string PostFailure(Review r,Side after)
    {
        var p=r.Proposal;var prior=r.Target;var a=prior.Native;var b=after.Native;
        if(b.Bound.Catalog.Fingerprint!=p.ExpectedTarget.Fingerprint)return "catalog";
        if(after.Association!=prior.Association)return "default_association";
        if(after.UnrelatedStatisticsSha256!=prior.UnrelatedStatisticsSha256)return "unrelated_statistics";
        if(!LayoutAfter(r,after))return "allocation_layout";
        if(b.Bound.Shape!=a.Bound.Shape)return "bound_shape";
        if(b.HighWater!=a.HighWater||b.Columns.Length!=2||b.Columns[0]!=a.Columns[0]||b.Columns[1]!=a.Columns[1] with{Nullable=false}||b.Added!=r.Source.Native.Added)return "native_columns";
        if(b.SecuritySha256!=a.SecuritySha256)return "permissions";
        if(b.CountersSha256!=a.CountersSha256)return "counters";
        if(b.RowsWitness!=r.Effect.Tightened)return "complete_rows";
        if(!SqlServerAdditionalFillStatistics.Tightened(a.Bound.Statistics,b.Bound.Statistics,p.Before.Table,p.Before.Column))return "statistics";
        if(!Valid(after,p.After))return "side_invalid";
        return "physical_inventory";
    }
    static async Task<Side> Boundary(Review r,SqlConnection src,SqlTransaction st,SqlConnection writer,SqlTransaction wt,int phase,CancellationToken token)
    {
        Need(src!=writer&&st.Connection==src&&wt.Connection==writer&&wt.IsolationLevel==IsolationLevel.Serializable,"additional_fill_transaction");
        await CheckWriter(r,writer,wt,token);
        string prefix=phase switch{0=>"additional_fill_before",1=>"additional_fill_after_update",2=>"additional_fill_after_alter",_=>throw new PlanBlockedException("additional_fill_invalid_phase","Invalid native boundary phase.")};
        async Task<Side> Observe(SqlConnection db,SqlTransaction tx,N.ReadScope scope,bool locked,string role)
        {
            string? reason=null;Side? actual;
            try{actual=await Read(db,tx,scope,locked,token,x=>reason=x);}
            catch(PlanBlockedException e)
            {
                // No arbitrary remote error text or values. Fixed reasons
                // classify actual row/byte/provider observation failure.
                string failure=e.Code switch
                {
                    "additional_default_native_row_bound"=>"row_bound",
                    "additional_default_native_byte_bound"=>"byte_bound",
                    "additional_default_native_null"=>"native_null",
                    "additional_default_native_length"=>"native_length",
                    "additional_default_native_cell"=>"native_cell",
                    "additional_default_native_money"=>"native_money",
                    "additional_default_native_transaction"=>"transaction",
                    _=>"read_blocked"
                };
                throw new PlanBlockedException(prefix+"_"+role+"_"+failure,"Exact confirmed additional native DEFAULT fill unavailable.");
            }
            return actual??throw new PlanBlockedException(prefix+"_"+role+"_unobserved_"+(reason??"unknown"),"Exact confirmed additional native DEFAULT fill unavailable.");
        }
        var a=await Observe(src,st,r.Proposal.After,false,"source");
        if(!Same(r.Source,a))throw new PlanBlockedException(prefix+"_source_"+BeforeFailure(r.Source,a,r.Proposal.After.Table,r.Proposal.After.Column,false,false),"Exact confirmed additional native DEFAULT fill unavailable.");
        var b=await Observe(writer,wt,phase==2?r.Proposal.After:r.Proposal.Before,true,"target");
        if(phase==2)
        {
            if(!Post(r,b))throw new PlanBlockedException(prefix+"_target_"+PostFailure(r,b),"Exact confirmed additional native DEFAULT fill unavailable.");
        }
        else
        {
            if(!SameStructure(r.Target,b,r.Proposal.Before.Table,r.Proposal.Before.Column,phase==1))throw new PlanBlockedException(prefix+"_target_"+BeforeFailure(r.Target,b,r.Proposal.Before.Table,r.Proposal.Before.Column,phase==1,true),"Exact confirmed additional native DEFAULT fill unavailable.");
            Need(b.Native.RowsWitness==(phase==0?r.Effect.Before:r.Effect.Updated),prefix+"_target_complete_rows");
        }
        return b;
    }
    internal static async Task<Witness> VerifyBefore(Review r,Approval approval,SqlConnection src,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        Need(Accepts(r,approval)&&r.Consume(),"additional_fill_consent");
        // Lock the selected native relation before *any* authoritative writer
        // metadata observation; the subsequent Boundary revalidates identity,
        // permissions, row witness and association under this same lock.
        await CheckWriter(r,writer,wt,token);
        var t=r.Proposal.Before.Table;
        await using(var cmd=Query(writer,wt,"SELECT COUNT_BIG(*) FROM (SELECT TOP (10001) 1 AS marker FROM "+Q(t.Schema)+"."+Q(t.Name)+" WITH (TABLOCKX,HOLDLOCK)) locked_rows;"))
            Need(await cmd.ExecuteScalarAsync(token)is long count&&count==r.Effect.Rows,"additional_fill_stale_row_count");
        await Boundary(r,src,st,writer,wt,0,token);return new(r,writer,wt);
    }
    internal static async Task VerifyUpdated(Review r,Witness w,int affected,SqlConnection src,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        Need(w.Review==r&&w.Writer==writer&&w.Transaction==wt&&!w.Updated&&affected==r.Effect.NullCount,"additional_fill_count");
        w.UpdatedSide=await Boundary(r,src,st,writer,wt,1,token);w.Updated=true;
    }
    internal static async Task VerifyAfter(Review r,Witness w,SqlConnection src,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        Need(w.Review==r&&w.Writer==writer&&w.Transaction==wt&&w.Updated&&w.Verified is null,"additional_fill_witness");
        var post=await Boundary(r,src,st,writer,wt,2,token);
        Need(w.UpdatedSide is not null&&SqlServerAdditionalFillStatistics.Tightened(w.UpdatedSide.Native.Bound.Statistics,post.Native.Bound.Statistics,r.Proposal.Before.Table,r.Proposal.Before.Column),"additional_fill_statistics_after_update");
        w.AddedOverflow=r.Effect.Physical is not null?r.Target.PhysicalLayout.AddedOverflow(post.PhysicalLayout):null;
        Need((w.AddedOverflow is not null)==(r.Effect.Physical is not null),"additional_fill_physical_witness");
        w.Verified=post;
    }
    internal static async Task VerifyRolledBack(Review r,Witness w,SqlConnection read,SqlTransaction tx,CancellationToken token)
    {
        var actual=await Read(read,tx,r.Proposal.Before,false,token);
        Need(w.Review==r&&w.Verified is not null&&w.UpdatedSide is not null&&actual is not null&&
            SqlServerAdditionalFillStatistics.RolledBack(r.Target.Native.Bound.Statistics,w.UpdatedSide.Native.Bound.Statistics,actual.Native.Bound.Statistics,r.Proposal.Before.Table,r.Proposal.Before.Column)&&
            Same(r.Target,WithStatistics(actual,r.Target.Native.Bound.Statistics)),"additional_fill_rollback");
    }
    internal static async Task VerifyCommitted(Review r,Witness w,SqlConnection read,SqlTransaction tx,CancellationToken token)
    {
        var fresh=await Read(read,tx,r.Proposal.After,false,token);
        Need(w.Review==r&&w.Verified is not null&&Post(r,fresh)&&Same(w.Verified,fresh)&&w.AddedOverflow==(r.Effect.Physical is not null?r.Target.PhysicalLayout.AddedOverflow(fresh!.PhysicalLayout):null),"additional_fill_commit");
    }
}
