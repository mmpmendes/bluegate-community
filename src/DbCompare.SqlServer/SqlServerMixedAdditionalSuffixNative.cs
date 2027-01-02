using System.Collections.Immutable;
using System.Data;
using System.Text;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;
using A=DbCompare.SqlServer.SqlServerAdditionalScalar;
using E=DbCompare.SqlServer.SqlServerAdditionalLiteralDefault;
using G=DbCompare.SqlServer.SqlServerAppendNullableColumns;
using M=DbCompare.SqlServer.SqlServerMixedMaxSuffixClosed;
using P=DbCompare.SqlServer.SqlServerMixedAdditionalSuffix;
using R=DbCompare.SqlServer.SqlServerAdditionalNullableAppendNative;
using T=DbCompare.SqlServer.SqlServerTypedDefaultNative;

namespace DbCompare.SqlServer;

// No public writer/route. Actual selected native graph and row codec use
// independent finite and additional lanes in one atomic suffix statement.
internal static class SqlServerMixedAdditionalSuffixNative
{
    internal sealed record Scope(P.Proposal Proposal,CatalogSnapshot Source,CatalogSnapshot Target,DropObservation SourcePhysical,DropObservation TargetPhysical,bool Max=false);
    internal sealed record NativeMeta(A.NativeMetadata Column,int DefaultId,int RuleId);
    internal sealed record NativeDefault(int Id,int TableId,int Ordinal,string Name,string Definition);
    internal sealed record Layout(int ObjectId,int Filegroup,long Partition,long Hobt,long Allocation)
    {internal bool Valid=>ObjectId>0&&Filegroup>0&&Partition>0&&Hobt>0&&Allocation>0;}
    internal sealed record Side(G.Side Graph,ImmutableArray<NativeMeta> Metadata,ImmutableArray<NativeDefault> Defaults,
        ImmutableArray<P.ColumnBinding> Bindings,Layout Layout,string SecurityAndCountersSha256,string UnrelatedLayoutSha256,
        string UnrelatedStatisticsSha256,P.RowsWitness Rows,ImmutableArray<ImmutableArray<P.Cell>> Values,M.Layout? MaxLayout=null);
    internal sealed class Review(Scope scope,Side source,Side target,P.Historical historical,string digest,M.PhysicalReview? physical=null)
    {
        internal Scope Scope{get;}=scope;internal Side Source{get;}=source;internal Side Target{get;}=target;internal P.Historical Historical{get;}=historical;
        internal M.PhysicalReview? Physical{get;}=physical;internal string Digest{get;}=digest;int consumed;internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
    }
    internal sealed record Consent(string Digest,string EffectSha256,int RowCount,long RequiredCells,bool HistoricalConfirmed,bool Backup,bool Maintenance,bool Reviewed,string? PhysicalEffectSha256=null,bool PhysicalConfirmed=false);
    internal sealed class Witness(Review review,SqlConnection writer,SqlTransaction tx)
    {
        internal Review Review{get;}=review;internal SqlConnection Writer{get;}=writer;internal SqlTransaction Transaction{get;}=tx;
        internal Side? After{get;set;}internal M.ObservedWitness? MaxObserved{get;set;}internal Consent? MaxConsent{get;set;}int dispatched;internal bool Dispatched=>Volatile.Read(ref dispatched)==1;internal bool Begin()=>Interlocked.CompareExchange(ref dispatched,1,0)==0;
    }
    static string Q(string n)=>"["+n.Replace("]","]]",StringComparison.Ordinal)+"]";
    static string? S(JsonNode? n,string k)=>n?[k]?.GetValue<string>();
    static void Need(bool b,string code){if(!b)throw new PlanBlockedException(code,"Exact closed mixed suffix native evidence unavailable.");}
    static SqlCommand Query(SqlConnection db,SqlTransaction tx,string sql){var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=45;q.CommandText=sql;return q;}
    internal static Scope? Describe(CatalogSnapshot a,CatalogSnapshot b,ObjectKey table,ImmutableArray<string> selected,DropObservation? left,DropObservation? right)
    {
        if(left is not {DdlSafe:true,Identity:not null}||right is not {DdlSafe:true,Identity:not null}||
            !SqlServerDropExport.Distinct(left.Identity,right.Identity)||P.Project(a,b,table,selected) is not {} p||
            !left.Objects.ContainsKey(table.Id)||!right.Objects.ContainsKey(table.Id))return null;
        return new(p,a,b,left,right);
    }

    // Separate explicitly closed entry point. The ordinary Describe remains
    // non-MAX and the existing adapter/normal Web cannot reach this path.
    internal static Scope? DescribeMax(CatalogSnapshot a,CatalogSnapshot b,ObjectKey table,ImmutableArray<string> selected,DropObservation? left,DropObservation? right)
    {
        if(M.QualifiedReference is null||left is not {DdlSafe:true,Identity:not null}||right is not {DdlSafe:true,Identity:not null}||
            !SqlServerDropExport.Distinct(left.Identity,right.Identity)||P.ProjectMax(a,b,table,selected) is not {} p||
            !left.Objects.ContainsKey(table.Id)||!right.Objects.ContainsKey(table.Id))return null;
        return new(p,a,b,left,right,true);
    }

    static P.Cell GetCell(SqlDataReader reader,int index,long? length,P.Entry c)
    {
        if(length is null)
        {
            Need(reader.IsDBNull(index)&&c.Nullable,"mixed_suffix_null");
            return c.Additional?new(null,A.Cell.Null):new(NativeScalarValue.Null,null);
        }
        if(c.Extra is {IsMax:true} max)
        {
            Need(length is >=0 and <=M.ByteLimit&&!reader.IsDBNull(index),"mixed_suffix_max_length");
            var bytes=reader.GetFieldValue<byte[]>(index);
            var raw=M.CompleteBytes(max,length,bytes);Need(raw is not null,"mixed_suffix_max_complete_bytes");
            return new(null,raw);
        }
        Need(length is >=0 and <=8000&&!reader.IsDBNull(index),"mixed_suffix_length");
        if(c.Finite is {} finite)
        {
            var v=T.Value(reader,index,finite.Type);
            Need(v.Kind!=NativeScalarValueKind.Null&&
                (NativeScalarContract.IsText(finite.Type.Kind)||NativeScalarContract.IsBinary(finite.Type.Kind)?!v.Bytes.IsDefault&&v.Bytes.Length==length:
                    c.FiniteShape!.Bytes==length),"mixed_suffix_finite_length");
            return new(v,null);
        }
        var shape=c.Extra!;
        var cell=shape.Kind switch
        {
            A.Kind.Real=>A.Ieee(reader.GetFloat(index)),A.Kind.Float53=>A.Ieee(reader.GetDouble(index)),
            A.Kind.Money or A.Kind.SmallMoney=>A.Money(reader.GetSqlMoney(index),shape.Kind),
            A.Kind.DateTime=>A.Cell.Chronons(8,reader.GetSqlDateTime(index).DayTicks,reader.GetSqlDateTime(index).TimeTicks),
            A.Kind.SmallDateTime when reader.GetSqlDateTime(index).TimeTicks%18000==0=>A.Cell.Chronons(4,reader.GetSqlDateTime(index).DayTicks,reader.GetSqlDateTime(index).TimeTicks/18000),
            _=>null
        };
        Need(cell is not null&&cell.NativeLength==length,"mixed_suffix_additional_length");
        return new(null,cell);
    }
    static string Projection(P.Entry e,string expr)=>e.Extra is {IsMax:true}?"CASE WHEN DATALENGTH("+expr+")<=8388608 THEN CONVERT(varbinary(max),"+expr+") END":e.Finite is {} c&&(NativeScalarContract.IsText(c.Type.Kind)||NativeScalarContract.IsBinary(c.Type.Kind))?
        "CONVERT(varbinary(8000),"+expr+")":expr;
    static async Task<ImmutableArray<ImmutableArray<P.Cell>>> Values(SqlConnection db,SqlTransaction tx,ObjectKey table,ImmutableArray<P.Entry> columns,bool locked,CancellationToken ct)
    {
        Need(tx.Connection==db&&(!locked||tx.IsolationLevel==IsolationLevel.Serializable),"mixed_suffix_transaction");
        var expressions=columns.Select(c=>"CONVERT(bigint,DATALENGTH("+Q(c.Key.Name)+")),"+Projection(c,Q(c.Key.Name)));
        await using var q=Query(db,tx,"SELECT TOP (10001) "+string.Join(",",expressions)+" FROM "+Q(table.Schema)+"."+Q(table.Name)+(locked?" WITH (TABLOCKX,HOLDLOCK)":" WITH (TABLOCK,HOLDLOCK)")+";");
        var rows=ImmutableArray.CreateBuilder<ImmutableArray<P.Cell>>();long bytes=0;
        await using var r=await q.ExecuteReaderAsync(columns.Any(c=>c.Extra?.IsMax==true)?CommandBehavior.SequentialAccess:CommandBehavior.Default,ct);
        while(await r.ReadAsync(ct))
        {
            Need(rows.Count<10000,"mixed_suffix_row_limit");var row=ImmutableArray.CreateBuilder<P.Cell>();
            for(int i=0;i<columns.Length;i++)
            {
                long? len=r.IsDBNull(i*2)?null:r.GetInt64(i*2);
                Need(len is null or >=0,"mixed_suffix_length");bytes+=10+(len??0);Need(bytes<=M.ByteLimit,"mixed_suffix_byte_limit");
                row.Add(GetCell(r,i*2+1,len,columns[i]));
            }
            rows.Add(row.ToImmutable());
        }
        return rows.ToImmutable();
    }
    static async Task<ImmutableArray<NativeMeta>> Metadata(SqlConnection db,SqlTransaction tx,int id,CancellationToken ct)
    {
        await using var q=Query(db,tx,"""
SELECT c.column_id,CONVERT(int,c.system_type_id),c.user_type_id,CONVERT(int,c.max_length),CONVERT(int,c.precision),CONVERT(int,c.scale),c.is_nullable,
c.collation_name,CONVERT(int,COLLATIONPROPERTY(c.collation_name,'CodePage')),c.default_object_id,c.rule_object_id
FROM sys.columns c WHERE c.object_id=@oid ORDER BY c.column_id;
""");
        q.Parameters.Add("@oid",SqlDbType.Int).Value=id;await using var r=await q.ExecuteReaderAsync(ct);
        var arr=ImmutableArray.CreateBuilder<NativeMeta>();
        while(await r.ReadAsync(ct))
        {
            if(arr.Count>=10||Enumerable.Range(0,11).Where(i=>i is not(7 or 8)).Any(r.IsDBNull))return default;
            arr.Add(new(new(16,r.GetInt32(0),r.GetInt32(1),r.GetInt32(2),r.GetInt32(3),r.GetInt32(4),r.GetInt32(5),r.GetBoolean(6),r.IsDBNull(7)?null:r.GetString(7),r.IsDBNull(8)?null:r.GetInt32(8)),r.GetInt32(9),r.GetInt32(10)));
        }
        return arr.ToImmutable();
    }
    static async Task<ImmutableArray<NativeDefault>> Defaults(SqlConnection db,SqlTransaction tx,int id,CancellationToken ct)
    {
        await using var q=Query(db,tx,"""
SELECT d.object_id,d.parent_object_id,d.parent_column_id,d.name,d.definition
FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id AND c.default_object_id=d.object_id
WHERE d.parent_object_id=@oid AND d.is_system_named=0 ORDER BY d.object_id;
""");
        q.Parameters.Add("@oid",SqlDbType.Int).Value=id;await using var r=await q.ExecuteReaderAsync(ct);
        var arr=ImmutableArray.CreateBuilder<NativeDefault>();
        while(await r.ReadAsync(ct))
        {
            if(arr.Count>=8||Enumerable.Range(0,5).Any(r.IsDBNull))return default;
            arr.Add(new(r.GetInt32(0),r.GetInt32(1),r.GetInt32(2),r.GetString(3),r.GetString(4)));
        }
        return arr.ToImmutable();
    }
    static async Task<Layout?> ReadLayout(SqlConnection db,SqlTransaction tx,G.NativeTable n,CancellationToken ct)
    {
        if(n.Partitions is not [var heap]||heap.IndexId!=0||heap.Number!=1||heap.Compression!=0||n.Indexes.Length!=1)return null;
        await using var q=Query(db,tx,"""
SELECT a.allocation_unit_id,CONVERT(int,a.type),a.container_id,a.data_space_id
FROM sys.partitions p JOIN sys.allocation_units a ON (a.type IN(1,3) AND a.container_id=p.hobt_id) OR(a.type=2 AND a.container_id=p.partition_id)
WHERE p.object_id=@oid AND p.index_id=0 AND p.partition_number=1 AND HAS_PERMS_BY_NAME('sys.allocation_units','OBJECT','SELECT')=1
ORDER BY a.allocation_unit_id;
""");
        q.Parameters.Add("@oid",SqlDbType.Int).Value=n.Id;await using var r=await q.ExecuteReaderAsync(ct);
        if(!await r.ReadAsync(ct)||Enumerable.Range(0,4).Any(r.IsDBNull))return null;
        var layout=new Layout(n.Id,n.Filegroup,heap.PartitionId,heap.HobtId,r.GetInt64(0));
        return layout.Valid&&r.GetInt32(1)==1&&r.GetInt64(2)==heap.HobtId&&r.GetInt32(3)==n.Filegroup&&!await r.ReadAsync(ct)?layout:null;
    }

    static async Task<M.Layout?> ReadMaxLayout(SqlConnection db,SqlTransaction tx,G.NativeTable n,bool full,CancellationToken ct)
    {
        if(n.Partitions is not [var heap]||heap.IndexId!=0||heap.Number!=1||heap.Compression!=0||n.Indexes.Length!=1)return null;
        await using var q=Query(db,tx,"""
SELECT t.lob_data_space_id,a.allocation_unit_id,CONVERT(int,a.type),a.container_id,a.data_space_id
FROM sys.tables t JOIN sys.partitions p ON p.object_id=t.object_id JOIN sys.allocation_units a ON (a.type IN(1,3) AND a.container_id=p.hobt_id) OR(a.type=2 AND a.container_id=p.partition_id)
WHERE t.object_id=@oid AND p.index_id=0 AND p.partition_number=1 AND HAS_PERMS_BY_NAME('sys.allocation_units','OBJECT','SELECT')=1
ORDER BY a.allocation_unit_id;
""");
        q.Parameters.Add("@oid",SqlDbType.Int).Value=n.Id;await using var r=await q.ExecuteReaderAsync(ct);
        int? lob=null;var units=ImmutableArray.CreateBuilder<M.Unit>();
        while(await r.ReadAsync(ct))
        {
            if(units.Count>=3||Enumerable.Range(0,5).Any(r.IsDBNull))return null;
            int current=r.GetInt32(0);if(lob is not null&&lob!=current)return null;lob=current;
            units.Add(new(r.GetInt64(1),r.GetInt32(2),r.GetInt64(3),r.GetInt32(4)));
        }
        if(lob is null)return null;
        var layout=new M.Layout(n.Id,n.Filegroup,heap.PartitionId,heap.HobtId,lob.Value,units.ToImmutable());
        return layout.Valid&&(full?layout.Units.Any(x=>x.Type==2):layout.Units is [{Type:1}])?layout:null;
    }

    // Shared native graph observes every actual column/child. Prefix view
    // is applied only after complete added-column/default validation below.
    internal static ImmutableArray<P.ColumnBinding> BindColumns(G.Side side,P.Proposal p,bool full,ImmutableArray<NativeMeta> meta,ImmutableArray<NativeDefault> defs)
    {
        var cols=full?p.All:p.Old;var n=side.Native;
        if(meta.IsDefault||defs.IsDefault||n.MaxColumnId!=cols.Length||n.Columns.Length!=cols.Length||meta.Length!=cols.Length||
            !n.Columns.Select(x=>x.Id).SequenceEqual(Enumerable.Range(1,cols.Length))||n.Children.Length!=defs.Length||
            defs.Length!=cols.Count(x=>x.Constraint is not null)||defs.Select(x=>x.Id).Distinct().Count()!=defs.Length||
            defs.Select(x=>x.Ordinal).Distinct().Count()!=defs.Length||!n.Statistics.IsEmpty)return default;
        var bindings=ImmutableArray.CreateBuilder<P.ColumnBinding>();
        for(int i=0;i<cols.Length;i++)
        {
            var c=cols[i];var observed=n.Columns[i];var m=meta[i];var nm=m.Column;
            if(observed.Id!=c.Ordinal||observed.Name!=c.Key.Name||observed.Identity||observed.IdentitySeed is not null||observed.IdentityIncrement is not null||
                observed.IdentityLast is not null||observed.NotForReplication is not null||m.RuleId!=0||
                observed.SystemType!=nm.SystemTypeId||observed.UserType!=nm.UserTypeId||observed.Bytes!=nm.MaxLength||observed.Precision!=nm.Precision||
                observed.Scale!=nm.Scale||observed.Nullable!=nm.Nullable||observed.Collation!=nm.Collation||observed.Id!=nm.ColumnId||observed.DefaultId!=m.DefaultId)return default;
            if(c.Constraint is null){if(m.DefaultId!=0)return default;}
            else if(defs.SingleOrDefault(x=>x.Ordinal==c.Ordinal) is not {} d||d.Id<=0||d.Id!=m.DefaultId||d.TableId!=n.Id||d.Name!=c.Constraint.Key.Name||
                S(JsonNode.Parse(c.Constraint.Definition),"definition")!=d.Definition||
                n.Children.SingleOrDefault(x=>x.Id==d.Id) is not {Type:"D"} child||child.Name!=d.Name||child.ParentId!=n.Id||child.ColumnId!=c.Ordinal||
                child.BackingIndex is not null||string.IsNullOrEmpty(child.Created)||string.IsNullOrEmpty(child.Modified))return default;
            if(c.FiniteShape is {} fs)
            {
                if(nm.MajorVersion!=16||nm.SystemTypeId!=fs.SystemTypeId||nm.UserTypeId!=fs.SystemTypeId||nm.MaxLength!=fs.Bytes||nm.Precision!=fs.Precision||
                    nm.Scale!=fs.Scale||nm.Nullable!=c.Nullable||nm.Collation!=fs.Spec.Collation?.Name||
                    (fs.Spec.Collation is null?nm.CodePage is not null:nm.CodePage!=65001))return default;
                bindings.Add(new(c,null));
            }
            else if(c.Extra is {} shape&&(!shape.IsMax||P.MaxProfile(p)&&nm.CodePage==(shape.Kind switch{A.Kind.VarCharMax=>65001,A.Kind.NVarCharMax=>1252,_=>(int?)null}))&&A.Bind(shape,nm,P.Representation(shape),P.ExtraProjection) is {} bound)
                bindings.Add(new(c,bound));
            else return default;
        }
        var prefix=side with{Native=n with{Columns=n.Columns.Take(p.Old.Length).ToImmutableArray(),MaxColumnId=p.Old.Length,Children=[]}};
        if(!G.GraphMatches(p.Table,prefix,side.Catalog,p.Old.Select(c=>c.Finite!).ToImmutableArray(),[]))return default;
        return bindings.ToImmutable();
    }

    // Actual typed literal conversion independent from expected value; no
    // expression or caller-provided SQL, only the previous closed codec.
    static async Task<bool> LiteralProbe(SqlConnection db,SqlTransaction tx,ObjectKey seed,P.ColumnBinding binding,CancellationToken ct)
    {
        var e=binding.Entry;
        if(e.Constraint is null)return true;
        if(e.ExtraLiteral is {} lit&&binding.Extra is {} extra)
        {
            // Existing independent native literal probe does not depend on
            // singleton table shape or seed in the expression query.
            var scope=new SqlServerAdditionalDefaultNative.ReadScope(new(ObjectKind.Table,e.Key.Schema,e.Key.Parent!),seed,e.Key,e.Constraint.Key,lit,e.Raw);
            return await SqlServerAdditionalDefaultNative.ProbeLiteral(db,tx,scope,extra,ct);
        }
        if(e.FiniteLiteral is not {} f||e.FiniteShape is not {} shape||
            SqlServerTypedLiteralDefault.Parse(e.Finite!.Type,e.Nullable,S(JsonNode.Parse(e.Raw.Definition),"defaultDefinition")) is not {} parsed||
            parsed.Sql!=f.Sql||parsed.ValueSha256!=f.ValueSha256)return false;
        string type=shape.Spec.Kind switch{NativeScalarKind.Int=>"int",NativeScalarKind.SmallInt=>"smallint",NativeScalarKind.Bit=>"bit",NativeScalarKind.VarChar=>"varchar(8)",_=>""};
        if(type.Length==0)return false;
        var expr="CAST("+f.Sql+" AS "+type+")"+(shape.Spec.Collation is not null?" COLLATE "+shape.Spec.Collation.Name:"");
        await using var q=Query(db,tx,"SELECT CONVERT(bigint,DATALENGTH(v.value)),"+Projection(e,"v.value")+" FROM (SELECT "+expr+" AS value) v;");
        await using var r=await q.ExecuteReaderAsync(ct);
        if(!await r.ReadAsync(ct))return false;
        var cell=GetCell(r,1,r.IsDBNull(0)?null:r.GetInt64(0),e);
        var expected=P.CaptureRows([binding],[[new(f.Value,null)]]);var actual=P.CaptureRows([binding],[[cell]]);
        return expected is not null&&expected==actual&&!await r.ReadAsync(ct);
    }

    static async Task<string[]?> Inventories(SqlConnection db,SqlTransaction tx,G.Side graph,CancellationToken ct)
    {
        _=await SqlServerAdapter.ObserveNullabilityPermissions(db,tx,graph.Catalog,ct);
        await using var q=Query(db,tx,"""
SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,permission_name,state FROM sys.database_permissions ORDER BY class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT principal_id,name,type,default_schema_name,CONVERT(varchar(256),sid,2) AS sid,owning_principal_id,authentication_type,is_fixed_role FROM sys.database_principals ORDER BY principal_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT role_principal_id,member_principal_id FROM sys.database_role_members ORDER BY role_principal_id,member_principal_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT object_id,column_id,CONVERT(varchar(100),last_value) AS last_value FROM sys.identity_columns ORDER BY object_id,column_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT object_id,CONVERT(varchar(100),current_value) AS current_value,CONVERT(varchar(100),last_used_value) AS last_used_value,is_exhausted FROM sys.sequences ORDER BY object_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT p.object_id,p.index_id,p.partition_number,p.partition_id,p.hobt_id,p.data_compression,a.allocation_unit_id,a.type,a.container_id,a.data_space_id FROM sys.partitions p JOIN sys.tables t ON t.object_id=p.object_id JOIN sys.allocation_units a ON (a.type IN(1,3) AND a.container_id=p.hobt_id) OR(a.type=2 AND a.container_id=p.partition_id) WHERE t.is_ms_shipped=0 AND p.object_id<>@oid ORDER BY p.object_id,p.index_id,p.partition_number,a.allocation_unit_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT st.object_id,st.stats_id,st.name,st.auto_created,st.user_created,st.no_recompute,st.has_filter,sc.stats_column_id,sc.column_id FROM sys.stats st JOIN sys.tables t ON t.object_id=st.object_id LEFT JOIN sys.stats_columns sc ON sc.object_id=st.object_id AND sc.stats_id=st.stats_id WHERE t.is_ms_shipped=0 AND st.object_id<>@oid ORDER BY st.object_id,st.stats_id,sc.stats_column_id FOR JSON PATH,INCLUDE_NULL_VALUES;
""");
        q.Parameters.Add("@oid",SqlDbType.Int).Value=graph.Native.Id;
        var parts=new List<string>();await using var reader=await q.ExecuteReaderAsync(ct);
        do
        {
            var text=new StringBuilder();while(await reader.ReadAsync(ct)){if(reader.IsDBNull(0))return null;text.Append(reader.GetString(0));if(text.Length>8*1024*1024)return null;}
            var raw=text.Length==0?"[]":text.ToString();if(JsonNode.Parse(raw)is not JsonArray)return null;parts.Add(raw);
        }while(await reader.NextResultAsync(ct));
        return parts.Count==7?[ModelJson.Hash(ModelJson.Serialize(parts.Take(5))),ModelJson.Hash(parts[5]),ModelJson.Hash(parts[6])]:null;
    }
    internal static async Task<Side?> Read(SqlConnection db,SqlTransaction tx,Scope s,bool source,bool after,bool locked,CancellationToken ct)
    {
        if(source&&after||s.Max!=P.MaxProfile(s.Proposal)||s.Max&&M.QualifiedReference is null)return null;
        var p=s.Proposal;bool full=source||after;var columns=full?p.All:p.Old;
        // Actual exclusive lock (writer) precedes catalogue/physical/ACL
        // evidence; whole-row bytes from the same transaction.
        var values=await Values(db,tx,p.Table,columns,locked,ct);
        if(await R.ReadGraph(db,tx,p.Table,source?s.Source:after?p.ExpectedTarget:s.Target,ct) is not {} graph)return null;
        M.Layout? maxLayout=null;Layout? layout;
        if(s.Max)
        {
            maxLayout=await ReadMaxLayout(db,tx,graph.Native,full,ct);if(maxLayout is null)return null;
            layout=new(maxLayout.ObjectId,maxLayout.Filegroup,maxLayout.Partition,maxLayout.Hobt,maxLayout.Units.Single(x=>x.Type==1).Id);
        }
        else layout=await ReadLayout(db,tx,graph.Native,ct);
        if(layout is null)return null;
        var meta=await Metadata(db,tx,graph.Native.Id,ct);var defaults=await Defaults(db,tx,graph.Native.Id,ct);
        var bindings=BindColumns(graph,p,full,meta,defaults);
        if(bindings.IsDefault||P.CaptureRows(bindings,values) is not {} witness||await Inventories(db,tx,graph,ct) is not {} digests)return null;
        if(full)foreach(var binding in bindings.Skip(p.Old.Length))if(!await LiteralProbe(db,tx,p.Old[0].Key,binding,ct))return null;
        return new(graph,meta,defaults,bindings,layout,digests[0],digests[1],digests[2],witness,values,maxLayout);
    }
    static string OrdinaryDigest(Side s)=>ModelJson.Hash(ModelJson.Serialize(new{s.Graph.Catalog.Fingerprint,s.Graph.Physical.Identity,
        Objects=s.Graph.Physical.Objects.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value),s.Graph.Native,s.Metadata,s.Defaults,Binding=P.BindingDigest(s.Bindings),s.Layout,
        s.SecurityAndCountersSha256,s.UnrelatedLayoutSha256,s.UnrelatedStatisticsSha256,s.Rows}));
    static string Digest(Side s)=>s.MaxLayout is {} max?ModelJson.Hash(ModelJson.Serialize(new{Ordinary=OrdinaryDigest(s),MaxLayout=max})):OrdinaryDigest(s);
    internal static bool Same(Side? a,Side? b)=>a is not null&&b is not null&&Digest(a)==Digest(b)&&SqlServerDropExport.SameObservation(a.Graph.Physical,b.Graph.Physical);
    internal static async Task<Review?> Capture(Scope s,SqlConnection source,SqlTransaction st,SqlConnection target,SqlTransaction tt,CancellationToken ct)
    {
        if(source==target||st.Connection!=source||tt.Connection!=target||
            (s.Max?DescribeMax(s.Source,s.Target,s.Proposal.Table,s.Proposal.Added.Select(c=>c.Key.Id).ToImmutableArray(),s.SourcePhysical,s.TargetPhysical):Describe(s.Source,s.Target,s.Proposal.Table,s.Proposal.Added.Select(c=>c.Key.Id).ToImmutableArray(),s.SourcePhysical,s.TargetPhysical)) is not {} fresh||
            fresh.Proposal.Digest!=s.Proposal.Digest)return null;
        var a=await Read(source,st,s,true,false,false,ct);var b=await Read(target,tt,s,false,false,false,ct);
        return Bind(s,a,b);
    }
    static string ReviewDigest(Scope s,Side a,Side b,P.Historical effect,M.PhysicalReview? physical=null)=>physical is null?
        ModelJson.Hash(ModelJson.Serialize(new{s.Proposal.Digest,Source=Digest(a),Target=Digest(b),effect.EffectSha256})):
        ModelJson.Hash(ModelJson.Serialize(new{s.Proposal.Digest,Source=Digest(a),Target=Digest(b),effect.EffectSha256,Physical=physical.EffectSha256}));
    internal static Review? Bind(Scope s,Side? a,Side? b)
    {
        if(a is null||b is null||!P.ExactProposal(s.Proposal)||!SqlServerDropExport.SameObservation(s.SourcePhysical,a.Graph.Physical)||
            !SqlServerDropExport.SameObservation(s.TargetPhysical,b.Graph.Physical)||a.Graph.Catalog.Fingerprint!=s.Source.Fingerprint||b.Graph.Catalog.Fingerprint!=s.Target.Fingerprint||
            !a.Layout.Valid||!b.Layout.Valid||a.Layout.ObjectId!=a.Graph.Native.Id||b.Layout.ObjectId!=b.Graph.Native.Id||
            P.CaptureRows(a.Bindings,a.Values)!=a.Rows||P.CaptureRows(b.Bindings,b.Values)!=b.Rows||
            P.Review(s.Proposal,b.Bindings,a.Bindings,b.Values) is not {} effect)return null;
        M.PhysicalReview? physical=null;
        if(s.Max)
        {
            if(a.MaxLayout is not {} al||b.MaxLayout is not {} bl||a.Graph.Physical.Identity is not {} ai||b.Graph.Physical.Identity is not {} bi||
                M.BindBytes(s.Proposal,a.Metadata.Select(x=>x.Column).ToImmutableArray(),b.Metadata.Select(x=>x.Column).ToImmutableArray(),a.Values,b.Values) is not {} rows||
                rows.Source!=a.Rows||rows.Historical.EffectSha256!=effect.EffectSha256||M.Prepare(rows,ai,bi,al,bl) is not {} prepared)return null;
            physical=prepared;
        }
        else if(a.MaxLayout is not null||b.MaxLayout is not null||P.MaxProfile(s.Proposal))return null;
        return new(s,a,b,effect,ReviewDigest(s,a,b,effect,physical),physical);
    }
    internal static Consent ExactConsent(Review r)=>new(r.Digest,r.Historical.EffectSha256,r.Historical.Before.Count,r.Historical.RequiredCells,r.Scope.Proposal.HistoryRequired,true,true,true,r.Physical?.EffectSha256,r.Physical is not null);
    static M.Consent MaxConsent(Consent c)=>new(c.PhysicalEffectSha256??"",c.EffectSha256,c.RowCount,c.RequiredCells,c.HistoricalConfirmed,c.PhysicalConfirmed,c.Backup,c.Maintenance,c.Reviewed);
    internal static bool Accepts(Review r,Consent c)=>ExactConsent(r)==c&&P.ExactProposal(r.Scope.Proposal)&&r.Historical.Before==r.Target.Rows&&
        P.Review(r.Scope.Proposal,r.Target.Bindings,r.Source.Bindings,r.Target.Values) is {} fresh&&fresh.EffectSha256==r.Historical.EffectSha256&&
        fresh.Expected==r.Historical.Expected&&r.Digest==ReviewDigest(r.Scope,r.Source,r.Target,fresh,r.Physical)&&
        (r.Scope.Max?r.Physical is {} physical&&M.Accepts(physical,MaxConsent(c)):r.Physical is null);
    internal static bool After(Review r,Side? b)
    {
        if(b is null||b.Graph.Catalog.Fingerprint!=r.Scope.Proposal.ExpectedTarget.Fingerprint||b.Graph.Physical.Identity!=r.Target.Graph.Physical.Identity||
            !b.Graph.Physical.DdlSafe||b.Graph.Physical.Objects.Count!=r.Target.Graph.Physical.Objects.Count||(!r.Scope.Max&&b.Layout!=r.Target.Layout)||
            b.SecurityAndCountersSha256!=r.Target.SecurityAndCountersSha256||b.UnrelatedLayoutSha256!=r.Target.UnrelatedLayoutSha256||
            b.UnrelatedStatisticsSha256!=r.Target.UnrelatedStatisticsSha256||!P.Verify(r.Historical,b.Bindings,b.Values))return false;
        if(r.Scope.Max)
        {
            if(r.Physical is not {} review||r.Target.MaxLayout is not {} initial||b.MaxLayout is not {} result||
                M.Classify(initial,result) is not {} transition||transition.Pattern!=review.Reference.Pattern)return false;
        }
        else if(b.MaxLayout is not null)return false;
        var old=r.Target.Graph.Native;var n=b.Graph.Native;
        if(old.Id!=n.Id||old.SchemaId!=n.SchemaId||old.Created!=n.Created||old.Filegroup!=n.Filegroup||
            n.MaxColumnId!=old.MaxColumnId+r.Scope.Proposal.Added.Length||!n.Columns.Take(old.Columns.Length).SequenceEqual(old.Columns)||
            !n.Indexes.SequenceEqual(old.Indexes)||!n.Partitions.SequenceEqual(old.Partitions)||!n.Keys.SequenceEqual(old.Keys)||!n.Statistics.SequenceEqual(old.Statistics)||
            !b.Metadata.Select(x=>x.Column).SequenceEqual(r.Source.Metadata.Select(x=>x.Column)))return false;
        foreach(var x in r.Source.Defaults)
            if(b.Defaults.SingleOrDefault(d=>d.Ordinal==x.Ordinal) is not {} actual||actual.Definition!=x.Definition||actual.Name!=x.Name)return false;
        return r.Target.Graph.Physical.Objects.All(x=>b.Graph.Physical.Objects.TryGetValue(x.Key,out var actual)&&
            (x.Key==r.Scope.Proposal.Table.Id?!string.IsNullOrEmpty(actual.Modified)&&string.CompareOrdinal(actual.Modified,x.Value.Modified)>=0&&(actual with{Modified=x.Value.Modified})==x.Value:actual==x.Value));
    }
    static async Task Writer(Review r,SqlConnection db,SqlTransaction tx,CancellationToken ct)
    {
        await G.Writer(db,tx,r.Scope.Proposal.Table,ct);
        await using var q=Query(db,tx,"SELECT CASE WHEN SUSER_SID()=SUSER_SID(ORIGINAL_LOGIN()) AND OBJECT_ID(@table,'U')=@id"+
            (r.Scope.Proposal.HistoryRequired?" AND HAS_PERMS_BY_NAME(@table,'OBJECT','UPDATE')=1":"")+" THEN 1 ELSE 0 END;");
        q.Parameters.Add("@table",SqlDbType.NVarChar,517).Value=Q(r.Scope.Proposal.Table.Schema)+"."+Q(r.Scope.Proposal.Table.Name);
        q.Parameters.Add("@id",SqlDbType.Int).Value=r.Target.Graph.Native.Id;
        Need(await q.ExecuteScalarAsync(ct)is 1,"mixed_suffix_writer");
    }
    internal static async Task<Witness> VerifyBefore(Review r,Consent c,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken ct)
    {
        Need(source!=writer&&st.Connection==source&&Accepts(r,c)&&r.Consume(),"mixed_suffix_consent");
        await Writer(r,writer,wt,ct);
        var b=await Read(writer,wt,r.Scope,false,false,true,ct);var a=await Read(source,st,r.Scope,true,false,false,ct);
        Need(Same(r.Target,b)&&Same(r.Source,a),"mixed_suffix_stale");
        return new(r,writer,wt){MaxConsent=r.Scope.Max?c:null};
    }
    internal static async Task<string> BeginDispatch(Review r,Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken ct)
    {
        Need(w.Review==r&&w.Writer==writer&&w.Transaction==wt&&source!=writer&&st.Connection==source&&!w.Dispatched,"mixed_suffix_witness");
        await Writer(r,writer,wt,ct);
        var b=await Read(writer,wt,r.Scope,false,false,true,ct);var a=await Read(source,st,r.Scope,true,false,false,ct);
        Need(Same(r.Target,b)&&Same(r.Source,a)&&w.Begin(),"mixed_suffix_stale");
        return r.Scope.Proposal.Sql;
    }
    internal static async Task VerifyAfter(Review r,Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken ct)
    {
        Need(w.Review==r&&w.Writer==writer&&w.Transaction==wt&&w.Dispatched&&w.After is null,"mixed_suffix_witness");
        await Writer(r,writer,wt,ct);
        var b=await Read(writer,wt,r.Scope,false,true,true,ct);var a=await Read(source,st,r.Scope,true,false,false,ct);
        Need(Same(r.Source,a)&&After(r,b),"mixed_suffix_postcondition");
        if(r.Scope.Max)
        {
            Need(r.Physical is not null&&w.MaxConsent is not null&&r.Target.MaxLayout is not null&&b?.MaxLayout is not null,"mixed_suffix_max_witness");
            w.MaxObserved=M.Observe(r.Physical!,MaxConsent(w.MaxConsent!),r.Target.MaxLayout!,b!.MaxLayout!);Need(w.MaxObserved is not null,"mixed_suffix_max_transition");
        }
        w.After=b;
    }
    internal static async Task VerifyRolledBack(Review r,Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken ct)
    {
        Need(w.Review==r&&w.Dispatched&&reader!=w.Writer,"mixed_suffix_rollback");var actual=await Read(reader,tx,r.Scope,false,false,false,ct);
        Need(Same(r.Target,actual)&&(!r.Scope.Max||r.Physical is {} physical&&actual?.Graph.Physical.Identity is {} identity&&actual.MaxLayout is {} layout&&M.RolledBack(physical,identity,layout)),"mixed_suffix_rollback");
    }
    internal static async Task VerifyCommitted(Review r,Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken ct)
    {
        Need(w.Review==r&&w.Dispatched&&w.After is not null&&reader!=w.Writer,"mixed_suffix_commit");var actual=await Read(reader,tx,r.Scope,false,true,false,ct);
        Need(Same(w.After,actual)&&After(r,w.After)&&(!r.Scope.Max||w.MaxObserved is {} observed&&actual?.Graph.Physical.Identity is {} identity&&actual.MaxLayout is {} layout&&M.Committed(observed,identity,layout)),"mixed_suffix_commit");
    }
}
