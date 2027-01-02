using System.Collections.Immutable;
using System.Data;
using System.Text;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Independent broad typed historical NULL fill. The signed-int fill path,
// the direct nullability path, and all public writer gates are unchanged.
// Never a fallback from direct NOT NULL or a reconstructed table.
internal static class SqlServerTypedNullFill
{
    internal static bool NativeGatePassed=>true;
    // Native proof covers these families only. The draft can still describe
    // other types, but it does not confer writer admission.
    internal static bool WebQualified(Proposal p)=>NativeGatePassed&&p.Literal.Type.Kind is
        NativeScalarKind.Bit or NativeScalarKind.UniqueIdentifier or NativeScalarKind.NVarChar or NativeScalarKind.VarBinary or
        NativeScalarKind.Decimal or NativeScalarKind.Date or NativeScalarKind.Time or NativeScalarKind.DateTime2 or
        NativeScalarKind.DateTimeOffset or NativeScalarKind.TinyInt or NativeScalarKind.SmallInt or
        NativeScalarKind.VarChar or NativeScalarKind.Char or NativeScalarKind.NChar or NativeScalarKind.Binary or NativeScalarKind.Numeric;
    internal sealed record Proposal(SqlServerDirectNullabilityContract.Proposal Direct,ObjectKey Constraint,string Definition,
        SqlServerTypedLiteralDefault.Literal Literal,string Update)
    {
        internal string Tighten=>Direct.Sql;
        internal bool CanApply=>false;
    }
    internal sealed record Effect(int Rows,int NullCount,string BeforeSha256,string UpdatedSha256,string TightenedSha256,string EffectSha256)
    { internal bool CanApply=>false; }
    internal sealed record Consent(string Digest,string EffectSha256,int NullCount,bool Reviewed,bool HistoricalEffectConfirmed,bool BackupConfirmed,bool MaintenanceConfirmed);
    internal sealed record Association(int ObjectId,int TableId,int Ordinal,string Name,string Definition,
        string Created,string Modified,string? Collation,int? CodePage);
    internal sealed class Review(Proposal proposal,SqlServerNativeDirectNullability.Review native,Association source,Association target,
        ImmutableArray<ImmutableArray<NativeScalarValue>> targetRows,NativeScalarRowWitness sourceRows,
        string sourceCounters,string targetCounters,Effect effect,string digest)
    {
        internal Proposal Proposal{get;}=proposal;
        internal SqlServerNativeDirectNullability.Review Native{get;}=native;
        internal Association Source{get;}=source;
        internal Association Target{get;}=target;
        internal ImmutableArray<ImmutableArray<NativeScalarValue>> TargetRows{get;}=targetRows;
        internal NativeScalarRowWitness SourceRows{get;}=sourceRows;
        internal string SourceCounters{get;}=sourceCounters;
        internal string TargetCounters{get;}=targetCounters;
        internal Effect Effect{get;}=effect;
        internal string Digest{get;}=digest;
        private int used;
        internal bool Consume()=>Interlocked.Exchange(ref used,1)==0;
    }
    internal sealed class Witness(Review review,SqlConnection writer,SqlTransaction tx)
    {
        internal Review Review{get;}=review;internal SqlConnection Writer{get;}=writer;internal SqlTransaction Transaction{get;}=tx;
        internal bool Updated{get;set;}internal string? UpdatedPhysicalInventory{get;set;}internal SqlServerNativeDirectNullability.Side? Verified{get;set;}
    }
    private static string Q(string n)=>"["+n.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static string? S(JsonNode? n,string k)=>n?[k]?.GetValue<string>();
    private static readonly NativeScalarWitnessLimits Limit=new(10000,8L*1024*1024);
    private const string BeforeProjection="sql_typed_null_fill_before_v1";
    private const string UpdatedProjection="sql_typed_null_fill_updated_v1";
    private const string AfterProjection="sql_typed_null_fill_after_v1";
    private const string SourceProjection="sql_typed_null_fill_source_v1";
    private static void Need(bool ok,string code){if(!ok)throw new PlanBlockedException(code,"Exact separately confirmed typed existing DEFAULT fill evidence unavailable.");}

    internal static Proposal? Analyze(CatalogSnapshot source,CatalogSnapshot target,ObjectKey column)
    {
        try
        {
            if(SqlServerDirectNullabilityContract.AnalyzeForTypedFill(source,target,column) is not {Direction:SqlServerDirectNullabilityContract.Direction.Tighten} p)return null;
            var before=p.Before.Single(c=>c.Key==column);var after=p.After.Single(c=>c.Key==column);
            var src=source.Objects.Single(o=>o.Key==column);var dst=target.Objects.Single(o=>o.Key==column);
            var raw=S(JsonNode.Parse(dst.Definition),"defaultDefinition");
            if(raw is null||raw!=S(JsonNode.Parse(src.Definition),"defaultDefinition")||before.Type!=after.Type||!before.Nullable||after.Nullable||
                SqlServerTypedLiteralDefault.Parse(before.Type,true,raw) is not {Value.Kind:not NativeScalarValueKind.Null} literal||
                SqlServerTypedLiteralDefault.Parse(after.Type,false,raw)?.ValueSha256!=literal.ValueSha256)return null;
            var d=target.Objects.SingleOrDefault(o=>o.Key.Kind==ObjectKind.Constraint&&o.Key.Schema==p.Table.Schema&&o.Key.Parent==p.Table.Name&&
                S(JsonNode.Parse(o.Definition),"type_desc")=="DEFAULT_CONSTRAINT"&&S(JsonNode.Parse(o.Definition),"constraintColumn")==column.Name);
            var a=d is null?null:source.Objects.SingleOrDefault(o=>o.Key==d.Key);
            if(d is not {Supported:true}||a is not {Supported:true}||!p.PreservedComponents.Contains(d.Key)||d.Definition!=a.Definition||
                S(JsonNode.Parse(d.Definition),"name")!=d.Key.Name||S(JsonNode.Parse(d.Definition),"definition")!=raw||
                !d.Dependencies.SequenceEqual([p.Table.Id])||!a.Dependencies.SequenceEqual([p.Table.Id]))return null;
            return new(p,d.Key,raw,literal,"UPDATE "+Q(p.Table.Schema)+"."+Q(p.Table.Name)+" SET "+Q(column.Name)+" = DEFAULT WHERE "+Q(column.Name)+" IS NULL;");
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException){return null;}
    }

    private static bool DirectShape(Proposal p,out int ix)
    {
        ix=-1;var d=p.Direct;
        if(d.Direction!=SqlServerDirectNullabilityContract.Direction.Tighten||d.Before.IsDefaultOrEmpty||d.After.IsDefaultOrEmpty||d.Before.Length!=d.After.Length||
            !d.Before.Select(c=>c.Ordinal).SequenceEqual(Enumerable.Range(1,d.Before.Length))||
            !d.After.Select(c=>c.Ordinal).SequenceEqual(Enumerable.Range(1,d.After.Length)))return false;
        var b=d.Before.SingleOrDefault(c=>c.Key==d.Column);var a=d.After.SingleOrDefault(c=>c.Key==d.Column);
        if(b is null||a is null||b.Ordinal!=a.Ordinal||b.Type!=a.Type||!b.Nullable||a.Nullable||
            p.Constraint.Kind!=ObjectKind.Constraint||p.Constraint.Schema!=d.Table.Schema||p.Constraint.Parent!=d.Table.Name||!d.PreservedComponents.Contains(p.Constraint)||
            d.Before.Where(c=>c.Key!=d.Column).Any(c=>!d.After.Contains(c))||
            SqlServerTypedLiteralDefault.Parse(b.Type,true,p.Definition)is not {Value.Kind:not NativeScalarValueKind.Null} fresh||
            fresh.ValueSha256!=p.Literal.ValueSha256||fresh.ObservedDefinitionSha256!=p.Literal.ObservedDefinitionSha256||
            fresh.Type!=p.Literal.Type||fresh.Sql!=p.Literal.Sql)return false;
        var table=Q(d.Table.Schema)+"."+Q(d.Table.Name);var col=Q(d.Column.Name);
        if(p.Update!="UPDATE "+table+" SET "+col+" = DEFAULT WHERE "+col+" IS NULL;"||
            d.ExpectedSelected.SingleOrDefault(o=>o.Key==d.Column) is not {} selected||
            ModelJson.Hash(selected.Definition)!=a.NativeDefinitionSha256||
            JsonNode.Parse(selected.Definition) is not JsonObject raw||S(raw,"defaultDefinition")!=p.Definition||
            d.ExpectedTarget.Objects.SingleOrDefault(o=>o.Key==p.Constraint) is not {} defaultObject||
            S(JsonNode.Parse(defaultObject.Definition),"definition")!=p.Definition||
            S(JsonNode.Parse(defaultObject.Definition),"constraintColumn")!=d.Column.Name)return false;
        raw["defaultDefinition"]=null;
        if(SqlServerAdapter.SafeColumnDefinition(selected with{Definition=raw.ToJsonString()},false) is not {} definition||
            p.Tighten!="ALTER TABLE "+table+" ALTER COLUMN "+definition+";")return false;
        // Even an internal caller may not substitute a typed value behind
        // a matching expression hash.
        var x=new NativeScalarColumn(new(ObjectKind.Column,"probe","value","table"),1,p.Literal.Type,true,p.Literal.ObservedDefinitionSha256);
        if(NativeScalarWitness.Capture([x],[[p.Literal.Value]],projection:"sql_default_literal_v1").ValueSha256!=fresh.ValueSha256)return false;
        ix=b.Ordinal-1;return true;
    }
    private static IEnumerable<ImmutableArray<NativeScalarValue>> ExactRows(ImmutableArray<NativeScalarColumn> columns,ImmutableArray<ImmutableArray<NativeScalarValue>> rows)
    {
        foreach(var row in rows)
        {
            Need(!row.IsDefault&&row.Length==columns.Length&&row.All(v=>v is not null),"typed_null_fill_tuple");
            for(int i=0;i<row.Length;i++)
            {
                var t=columns[i].Type;var cell=row[i];
                if(cell.Kind!=NativeScalarValueKind.Null&&t.Kind is NativeScalarKind.Char or NativeScalarKind.NChar or NativeScalarKind.Binary)
                    Need(cell.Kind==NativeScalarValueKind.NativeBytes&&!cell.Bytes.IsDefault&&cell.Bytes.Length==t.Length*(t.Kind==NativeScalarKind.NChar?2:1),
                        "typed_null_fill_fixed_bytes");
            }
            yield return row;
        }
    }
    private static NativeScalarRowWitness WitnessRows(ImmutableArray<NativeScalarColumn> columns,ImmutableArray<ImmutableArray<NativeScalarValue>> rows,string projection)=>
        NativeScalarWitness.Capture(columns,ExactRows(columns,rows),Limit,projection:projection);
    private static ImmutableArray<ImmutableArray<NativeScalarValue>> Fill(Proposal p,ImmutableArray<ImmutableArray<NativeScalarValue>> rows,int ix)=>
        rows.Select(row=>row[ix].Kind==NativeScalarValueKind.Null?row.SetItem(ix,p.Literal.Value):row).ToImmutableArray();

    internal static Effect? DescribeEffect(Proposal p,ImmutableArray<ImmutableArray<NativeScalarValue>> rows)
    {
        try
        {
            if(rows.IsDefaultOrEmpty||rows.Length>Limit.MaxRows||!DirectShape(p,out int ix))return null;
            var old=WitnessRows(p.Direct.Before,rows,BeforeProjection);
            var missing=rows.Count(row=>row[ix].Kind==NativeScalarValueKind.Null);
            if(missing==0)return null; // direct tightening is a different operation
            var expected=Fill(p,rows,ix);
            var updated=WitnessRows(p.Direct.Before,expected,UpdatedProjection);
            var tightened=WitnessRows(p.Direct.After,expected,AfterProjection);
            var digest=ModelJson.Hash(ModelJson.Serialize(new{Scope="sql_typed_null_fill_effect_v1",p.Direct.Table,p.Direct.Column,p.Constraint,
                p.Literal.ObservedDefinitionSha256,p.Literal.ValueSha256,BeforeShape=p.Direct.Before,AfterShape=p.Direct.After,p.Update,p.Tighten,Rows=rows.Length,NullCount=missing,
                Before=old.ValueSha256,Updated=updated.ValueSha256,Tightened=tightened.ValueSha256}));
            return new(rows.Length,missing,old.ValueSha256,updated.ValueSha256,tightened.ValueSha256,digest);
        }
        catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException){return null;}
    }

    // Before/updated/tightened are separate exact native row observations,
    // all with complete tuple identity. Only NULL in the selected cell may
    // change; nonnull selected values and all unselected cells are retained.
    internal static bool Matches(Proposal p,Effect reviewed,ImmutableArray<ImmutableArray<NativeScalarValue>> before,
        ImmutableArray<ImmutableArray<NativeScalarValue>> actual,int affected,bool tightened)
    {
        try
        {
            if(DescribeEffect(p,before)!=reviewed||affected!=reviewed.NullCount||actual.IsDefault||actual.Length!=reviewed.Rows)return false;
            var expected=tightened?reviewed.TightenedSha256:reviewed.UpdatedSha256;
            return WitnessRows(tightened?p.Direct.After:p.Direct.Before,actual,tightened?AfterProjection:UpdatedProjection).ValueSha256==expected;
        }
        catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException){return false;}
    }
    internal static bool Accepts(Review review,Consent c)=>c.Reviewed&&c.HistoricalEffectConfirmed&&c.BackupConfirmed&&c.MaintenanceConfirmed&&
        NativeScalarContract.IsDigest(review.Digest)&&NativeScalarContract.IsDigest(review.Effect.EffectSha256)&&c.Digest==review.Digest&&c.EffectSha256==review.Effect.EffectSha256&&c.NullCount==review.Effect.NullCount&&c.NullCount>0;

    private static async Task<Association?> ReadDefault(SqlConnection db,SqlTransaction tx,Proposal p,SqlServerNativeDirectNullability.Side side,CancellationToken token)
    {
        if(tx.Connection!=db||!side.Acl.Physical.Objects.TryGetValue(p.Direct.Table.Id,out var table))return null;
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;
        q.CommandText="""
SELECT d.object_id,d.parent_object_id,d.parent_column_id,d.name,d.definition,CONVERT(varchar(30),o.create_date,126),CONVERT(varchar(30),o.modify_date,126),
 c.collation_name,CONVERT(int,COLLATIONPROPERTY(c.collation_name,'CodePage'))
FROM sys.default_constraints d JOIN sys.objects o ON o.object_id=d.object_id JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id
WHERE d.parent_object_id=@table AND CONVERT(varbinary(256),d.name)=CONVERT(varbinary(256),@name) AND c.default_object_id=d.object_id
 AND CONVERT(varbinary(256),c.name)=CONVERT(varbinary(256),@column) AND d.is_system_named=0
 AND HAS_PERMS_BY_NAME('sys.default_constraints','OBJECT','SELECT')=1;
""";
        q.Parameters.Add("@table",SqlDbType.Int).Value=table.ObjectId;q.Parameters.Add("@name",SqlDbType.NVarChar,128).Value=p.Constraint.Name;
        q.Parameters.Add("@column",SqlDbType.NVarChar,128).Value=p.Direct.Column.Name;
        await using var r=await q.ExecuteReaderAsync(token);
        if(!await r.ReadAsync(token)||Enumerable.Range(0,7).Any(r.IsDBNull))return null;
        var a=new Association(r.GetInt32(0),r.GetInt32(1),r.GetInt32(2),r.GetString(3),r.GetString(4),r.GetString(5),r.GetString(6),
            r.IsDBNull(7)?null:r.GetString(7),r.IsDBNull(8)?null:r.GetInt32(8));
        if(await r.ReadAsync(token)||a.ObjectId<=0||a.TableId!=table.ObjectId||a.Ordinal!=p.Direct.Before.Single(c=>c.Key==p.Direct.Column).Ordinal||
            a.Name!=p.Constraint.Name||a.Definition!=p.Definition||a.Collation!=p.Literal.Type.Collation?.Name||
            string.IsNullOrWhiteSpace(a.Created)||string.IsNullOrWhiteSpace(a.Modified)||
            (a.Collation is null?a.CodePage is not null:a.CodePage is not >0)||
            (p.Literal.Type.Kind is NativeScalarKind.Char or NativeScalarKind.VarChar&&a.CodePage is not (1252 or 65001)))return null;
        // Initial nonnational text proof only supported observed codepage
        // profiles. Genuine Unicode is native UTF-16LE, not ASCII.
        return SqlServerTypedLiteralDefault.Parse(p.Literal.Type,false,a.Definition)?.ValueSha256==p.Literal.ValueSha256?a:null;
    }
    private static async Task<string> Counters(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;
        q.CommandText="""
SELECT object_id,column_id,CONVERT(varchar(100),last_value) AS last_value FROM sys.identity_columns ORDER BY object_id,column_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT object_id,CONVERT(varchar(100),current_value) AS current_value,CONVERT(varchar(100),last_used_value) AS last_used_value,is_exhausted
FROM sys.sequences ORDER BY object_id FOR JSON PATH,INCLUDE_NULL_VALUES;
""";
        var parts=new List<string>();await using var r=await q.ExecuteReaderAsync(token);
        do
        {
            var text=new StringBuilder();while(await r.ReadAsync(token)){Need(!r.IsDBNull(0),"typed_null_fill_counter_visibility");text.Append(r.GetString(0));Need(text.Length<=8*1024*1024,"typed_null_fill_counter_bound");}
            var value=text.Length==0?"[]":text.ToString();Need(JsonNode.Parse(value)is JsonArray,"typed_null_fill_counter_inventory");parts.Add(value);
        }while(await r.NextResultAsync(token));
        Need(parts.Count==2,"typed_null_fill_counter_inventory");return ModelJson.Hash(ModelJson.Serialize(parts));
    }

    internal static async Task<Review?> Capture(ComparisonReport report,SelectionRequest request,ObjectKey column,SqlConnection src,SqlTransaction st,
        SqlConnection dst,SqlTransaction dt,CancellationToken token)
    {
        var p=Analyze(report.Source,report.Target,column);if(p is null||src==dst)return null;
        var a=await SqlServerNativeDirectNullability.Read(src,st,p.Direct,report.Source,p.Direct.After,token,fillStatistics:true);
        var b=await SqlServerNativeDirectNullability.Read(dst,dt,p.Direct,report.Target,p.Direct.Before,token,fillStatistics:true);
        var contract=SqlServerDirectNullabilityContract.BindForTypedFill(report,request,column,a?.Acl,b?.Acl);
        if(contract is null||a is null||b is null)return null;
        var se=await ReadDefault(src,st,p,a,token);var te=await ReadDefault(dst,dt,p,b,token);
        if(se is null||te is null||se.CodePage!=te.CodePage||se.Collation!=te.Collation)return null;
        var sr=await SqlServerNativeDirectNullability.Rows(src,st,p.Direct,true,false,token);
        var sourceRows=WitnessRows(p.Direct.After,sr,SourceProjection);
        var rows=await SqlServerNativeDirectNullability.Rows(dst,dt,p.Direct,false,false,token);var effect=DescribeEffect(p,rows);
        var sourceCounters=await Counters(src,st,token);var targetCounters=await Counters(dst,dt,token);
        if(effect is null||!SqlServerNativeDirectNullability.Same(a,await SqlServerNativeDirectNullability.Read(src,st,p.Direct,report.Source,p.Direct.After,token,fillStatistics:true))||
            !SqlServerNativeDirectNullability.Same(b,await SqlServerNativeDirectNullability.Read(dst,dt,p.Direct,report.Target,p.Direct.Before,token,fillStatistics:true)))return null;
        var native=new SqlServerNativeDirectNullability.Review(contract,a,b,report.Source,report.Target);
        var digest=ModelJson.Hash(ModelJson.Serialize(new{Scope="sql_typed_existing_default_fill_native_v1",Native=SqlServerNativeDirectNullability.Digest(native),
            Source=se,Target=te,p.Literal.ObservedDefinitionSha256,p.Literal.ValueSha256,p.Update,p.Tighten,Effect=effect,SourceRows=sourceRows,sourceCounters,targetCounters}));
        return new(p,native,se,te,rows,sourceRows,sourceCounters,targetCounters,effect,digest);
    }

    private static async Task<SqlServerNativeDirectNullability.Side> Boundary(Review r,SqlConnection src,SqlTransaction st,SqlConnection writer,SqlTransaction wt,bool post,CancellationToken token,bool updated=false)
    {
        var p=r.Proposal.Direct;
        Need(src!=writer&&st.Connection==src&&wt.Connection==writer&&wt.IsolationLevel==IsolationLevel.Serializable,"typed_null_fill_transaction");
        var a=await SqlServerNativeDirectNullability.Read(src,st,p,r.Native.SourceCatalog,p.After,token,fillStatistics:true);
        var b=await SqlServerNativeDirectNullability.Read(writer,wt,p,post?p.ExpectedTarget:r.Native.TargetCatalog,post?p.After:p.Before,token,fillStatistics:true);
        if(a is null||b is null)throw new PlanBlockedException("typed_null_fill_boundary_unobserved","Exact separately confirmed typed existing DEFAULT fill evidence unavailable.");
        Need(SqlServerNativeDirectNullability.Same(r.Native.Source,a)&&SqlServerDirectNullabilityContract.WriterMatches(r.Native.Contract,b!.Acl,post),"typed_null_fill_boundary_identity");
        Need(post?SqlServerNativeDirectNullability.PhysicalAfterExistingFill(p,r.Native.Target.PhysicalInventory,b.PhysicalInventory):
            updated?SqlServerNativeDirectNullability.PhysicalAfterExistingFillUpdate(p,r.Native.Target.PhysicalInventory,b.PhysicalInventory):r.Native.Target.PhysicalInventory==b.PhysicalInventory,
            post?"typed_null_fill_boundary_post_physical_"+SqlServerNativeDirectNullability.PhysicalAfterMismatch(p,r.Native.Target.PhysicalInventory,b.PhysicalInventory):"typed_null_fill_boundary_pre_physical");
        Need(await ReadDefault(src,st,r.Proposal,a!,token)==r.Source&&await ReadDefault(writer,wt,r.Proposal,b!,token)==r.Target,
            "typed_null_fill_association");
        var sourceRows=WitnessRows(p.After,await SqlServerNativeDirectNullability.Rows(src,st,p,true,false,token),SourceProjection);
        Need(NativeScalarWitness.SameValues(r.SourceRows,sourceRows)&&sourceRows.ShapeSha256==r.SourceRows.ShapeSha256&&
            await Counters(src,st,token)==r.SourceCounters&&await Counters(writer,wt,token)==r.TargetCounters,"typed_null_fill_source_or_counters");
        return b!;
    }
    internal static async Task<Witness> VerifyBefore(Review r,Consent consent,SqlConnection src,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        Need(Accepts(r,consent)&&r.Consume(),"typed_null_fill_consent");
        var p=r.Proposal.Direct;var rows=await SqlServerNativeDirectNullability.Rows(writer,wt,p,false,true,token);
        Need(DescribeEffect(r.Proposal,rows)==r.Effect&&SqlServerNativeDirectNullability.SameRows(p.Before,r.TargetRows,rows),"typed_null_fill_stale_rows");
        await Boundary(r,src,st,writer,wt,false,token);return new(r,writer,wt);
    }
    internal static async Task VerifyUpdated(Review r,Witness w,int affected,SqlConnection src,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        Need(w.Review==r&&w.Writer==writer&&w.Transaction==wt&&!w.Updated&&affected==r.Effect.NullCount,"typed_null_fill_count");
        var rows=await SqlServerNativeDirectNullability.Rows(writer,wt,r.Proposal.Direct,false,true,token);
        Need(Matches(r.Proposal,r.Effect,r.TargetRows,rows,affected,false),"typed_null_fill_values");
        w.UpdatedPhysicalInventory=(await Boundary(r,src,st,writer,wt,false,token,updated:true)).PhysicalInventory;w.Updated=true;
    }
    internal static async Task VerifyAfter(Review r,Witness w,SqlConnection src,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        Need(w.Review==r&&w.Writer==writer&&w.Transaction==wt&&w.Updated&&w.Verified is null,"typed_null_fill_witness");
        var rows=await SqlServerNativeDirectNullability.Rows(writer,wt,r.Proposal.Direct,true,true,token);
        Need(Matches(r.Proposal,r.Effect,r.TargetRows,rows,r.Effect.NullCount,true),"typed_null_fill_values");
        var verified=await Boundary(r,src,st,writer,wt,true,token);
        Need(w.UpdatedPhysicalInventory is not null&&SqlServerNativeDirectNullability.PhysicalAfterExistingFill(r.Proposal.Direct,w.UpdatedPhysicalInventory,verified.PhysicalInventory),"typed_null_fill_statistics_after_update");
        w.Verified=verified;
    }
    internal static async Task VerifyRolledBack(Review r,Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken token)
    {
        var p=r.Proposal.Direct;var side=await SqlServerNativeDirectNullability.Read(reader,tx,p,r.Native.TargetCatalog,p.Before,token,fillStatistics:true);
        Need(w.Review==r&&w.Verified is not null&&side is not null&&w.UpdatedPhysicalInventory is not null&&
            SqlServerNativeDirectNullability.PhysicalAfterExistingFillRollback(p,r.Native.Target.PhysicalInventory,w.UpdatedPhysicalInventory,side.PhysicalInventory)&&
            SqlServerNativeDirectNullability.Same(r.Native.Target,side with{PhysicalInventory=r.Native.Target.PhysicalInventory})&&
            await ReadDefault(reader,tx,r.Proposal,side!,token)==r.Target&&await Counters(reader,tx,token)==r.TargetCounters&&
            SqlServerNativeDirectNullability.SameRows(p.Before,r.TargetRows,await SqlServerNativeDirectNullability.Rows(reader,tx,p,false,false,token)),
            "typed_null_fill_rollback");
    }
    internal static async Task VerifyCommitted(Review r,Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken token)
    {
        var p=r.Proposal.Direct;var side=await SqlServerNativeDirectNullability.Read(reader,tx,p,p.ExpectedTarget,p.After,token,fillStatistics:true);
        Need(w.Review==r&&w.Verified is not null&&side is not null&&w.Verified.PhysicalInventory==side.PhysicalInventory&&
            side.Acl.SecurityInventorySha256==r.Native.Target.Acl.SecurityInventorySha256&&side.Acl.PrincipalIdentitySha256==r.Native.Target.Acl.PrincipalIdentitySha256&&
            SqlServerDropExport.SameObservation(w.Verified.Acl.Physical,side.Acl.Physical)&&await ReadDefault(reader,tx,r.Proposal,side!,token)==r.Target&&
            await Counters(reader,tx,token)==r.TargetCounters&&Matches(r.Proposal,r.Effect,r.TargetRows,
                await SqlServerNativeDirectNullability.Rows(reader,tx,p,true,false,token),r.Effect.NullCount,true),"typed_null_fill_commit");
    }
}
