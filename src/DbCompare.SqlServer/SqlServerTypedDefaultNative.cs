using System.Collections.Immutable;
using System.Data;
using System.Data.SqlTypes;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;
using static DbCompare.SqlServer.SqlServerTypedLiteralDefault;

namespace DbCompare.SqlServer;

// Independent first broad DEFAULT native boundary. One appended suffix on
// an existing ordinary bigint NOT NULL heap, named closed typed literal only.
// Never registers an automatic writer or changes previously proven integer
// path. DDL is dispatched only by the separate labelled native test driver.
internal static class SqlServerTypedDefaultNative
{
    internal static bool NativeGatePassed=>false;
    // Explicit finite typed append operation allowlist; existing signed
    // integer, existing DEFAULT replace/add, MAX and legacy scalars belong to
    // their own separate reviewed paths. No gate change here.
    internal static bool FiniteKind(NativeScalarSpec t)=>t.Engine==Engine.SqlServer&&!t.Unbounded&&t.Kind is
        NativeScalarKind.TinyInt or NativeScalarKind.SmallInt or NativeScalarKind.Int or NativeScalarKind.BigInt or NativeScalarKind.Bit or
        NativeScalarKind.UniqueIdentifier or NativeScalarKind.Char or NativeScalarKind.VarChar or NativeScalarKind.NChar or NativeScalarKind.NVarChar or
        NativeScalarKind.Binary or NativeScalarKind.VarBinary or NativeScalarKind.Decimal or NativeScalarKind.Numeric or
        NativeScalarKind.Date or NativeScalarKind.Time or NativeScalarKind.DateTime2 or NativeScalarKind.DateTimeOffset;
    internal static bool RefusesRequiredVarCharTrailingSpace(CatalogObject column)
    {
        try
        {
            return column.Key.Kind==ObjectKind.Column&&JsonNode.Parse(column.Definition) is JsonObject raw&&Flag(raw,"is_nullable",false)&&
                SqlServerAppendColumnType.FromCatalog(raw) is {} shape&&Parse(shape.Spec,false,S(raw,"defaultDefinition")) is {} literal&&
                RequiredVarCharTrailingSpace(Operation.AppendRequired,literal);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or PlanBlockedException){return false;}
    }
    internal static bool OperationAllowed(Proposal p)=>FiniteKind(p.Effect.Column.Type)&&!RequiredVarCharTrailingSpace(p.Effect.Operation,p.Effect.Literal)&&
        p.Effect.Column.Type.Kind is not (NativeScalarKind.Int or NativeScalarKind.BigInt)&&
        (p.Effect.Operation==Operation.AppendNullable&&p.Effect.Column.Nullable&&p.Effect.Historical==HistoricalEffect.AppendNull||
         p.Effect.Operation==Operation.AppendRequired&&!p.Effect.Column.Nullable&&p.Effect.Historical==HistoricalEffect.AppendLiteral&&
            p.Effect.Literal.Value.Kind!=NativeScalarValueKind.Null);
    internal static bool WebQualified(Proposal p)=>NativeGatePassed&&OperationAllowed(p);
    internal sealed record Proposal(Effect Effect,SqlServerAppendColumnType.Shape SeedShape,SqlServerAppendColumnType.Shape AddedShape,
        CatalogSnapshot ExpectedTarget,ImmutableArray<CatalogObject> ExpectedSelected)
    {internal bool CanApply=>false;}
    internal sealed record NativeColumn(int Ordinal,string Name,int SystemType,int UserType,int Bytes,int Precision,int Scale,bool Nullable,
        string? Collation,int? CodePage,int DefaultId);
    internal sealed record Observation(SqlServerAddNullableDefaultEvidence.Bound Bound,int HighWater,ImmutableArray<NativeColumn> Columns,
        string SecuritySha256,string CountersSha256,NativeScalarRowWitness RowsWitness,ImmutableArray<ImmutableArray<NativeScalarValue>> Rows);
    internal sealed record Review(Proposal Proposal,Observation Source,Observation Target,RowReview Historical,string ReviewSha256)
    {internal bool CanApply=>false;}
    internal sealed record Witness(Review Review,SqlConnection Writer,SqlTransaction Transaction,Observation Before);
    private static readonly StringComparer Ordinal=StringComparer.Ordinal;
    private static readonly StringComparer Fold=StringComparer.OrdinalIgnoreCase;
    private static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
    private static readonly NativeScalarWitnessLimits Limit=new(10000,8L*1024*1024);
    private const string Projection="sql_broad_default_native_rows_v1";
    private static string Q(string s)=>"["+s.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static string? S(JsonNode? n,string key)=>n?[key]?.GetValue<string>();
    private static bool Flag(JsonNode? n,string key,bool expected)=>n?[key] is JsonValue v&&v.TryGetValue<bool>(out var b)&&b==expected;
    private static bool Null(JsonObject n,string key)=>n.ContainsKey(key)&&n[key] is null;
    private static bool Empty(JsonObject n,string key)=>n.ContainsKey(key)&&(n[key] is null||n[key] is JsonArray{Count:0});
    private static CatalogObject? One(CatalogSnapshot s,ObjectKey k)=>s.Objects.SingleOrDefault(o=>o.Key==k);
    private static bool Same(CatalogObject a,CatalogObject b)=>a.Key==b.Key&&a.Definition==b.Definition&&a.Supported==b.Supported&&
        a.UnsupportedReason==b.UnsupportedReason&&a.Dependencies.SequenceEqual(b.Dependencies);
    private static bool Child(CatalogObject c,ObjectKey t)=>Fold.Equals(c.Key.Schema,t.Schema)&&Fold.Equals(c.Key.Parent,t.Name);
    private static bool Inventory(CatalogSnapshot s,ObjectKey t,params ObjectKey[] keys)
    {
        var children=s.Objects.Where(o=>Child(o,t)).ToArray();
        return children.Length==keys.Length&&children.Select(o=>o.Key).ToHashSet().SetEquals(keys)&&
            !s.Objects.Any(o=>o.Key!=t&&!children.Contains(o)&&o.Dependencies.Any(d=>d==t.Id||keys.Any(k=>k.Id==d)));
    }
    private static bool ObservedChild(CatalogObject? c,JsonObject raw,ObjectKey t)=>c is {Supported:true}&&
        c.Dependencies.SequenceEqual([t.Id])&&JsonNode.DeepEquals(JsonNode.Parse(c.Definition),raw);
    private static bool Ordinary(CatalogObject parent,JsonObject raw)
    {
        var normalized=(JsonObject)raw.DeepClone();
        normalized["children"]=null;
        foreach(var c in normalized["columns"]!.AsArray())c!["defaultDefinition"]=null;
        return SqlServerNullabilityExport.OrdinaryTable(parent,normalized);
    }
    internal static Proposal? Describe(CatalogSnapshot source,CatalogSnapshot target,ObjectKey column,ObjectKey constraint,bool required)=>
        DescribeCore(source,target,column,constraint,required,false);
    // Closed explicit native fixture only. Comparison candidates always
    // use Describe above; their historical nullable effect remains NULL.
    internal static Proposal? DescribeWithValues(CatalogSnapshot source,CatalogSnapshot target,ObjectKey column,ObjectKey constraint)=>
        DescribeCore(source,target,column,constraint,false,true);

    internal static bool WithValuesNativeScope(Proposal p)=>p.Effect.Operation==Operation.AppendNullableWithValues&&
        p.Effect.Column.Nullable&&p.Effect.Historical==HistoricalEffect.AppendLiteral&&
        p.Effect.Literal.Value.Kind!=NativeScalarValueKind.Null&&FiniteKind(p.Effect.Column.Type)&&
        p.AddedShape.Bytes is >0 and <=256&&p.Effect.Before.Length==1&&p.Effect.Before[0].Type.Kind==NativeScalarKind.BigInt&&
        !OperationAllowed(p)&&!WebQualified(p);

    private static Proposal? DescribeCore(CatalogSnapshot source,CatalogSnapshot target,ObjectKey column,ObjectKey constraint,bool required,bool withValues)
    {
        try
        {
            if(source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||column.Kind!=ObjectKind.Column||column.Schema!="dbo"||
                column.Parent is not {} name||constraint.Kind!=ObjectKind.Constraint||constraint.Schema!=column.Schema||constraint.Parent!=name||
                source.Objects.Select(o=>o.Id).Distinct(Ordinal).Count()!=source.Objects.Length||target.Objects.Select(o=>o.Id).Distinct(Ordinal).Count()!=target.Objects.Length||
                !source.CoverageLimits.Contains("SQL Server catalog major version: 16")||!target.CoverageLimits.Contains("SQL Server catalog major version: 16"))return null;
            var table=new ObjectKey(ObjectKind.Table,column.Schema,name);var schema=new ObjectKey(ObjectKind.Schema,column.Schema,column.Schema);
            var a=One(source,table);var b=One(target,table);var ss=One(source,schema);var ts=One(target,schema);
            var newCol=One(source,column);var newDef=One(source,constraint);
            if(a is not {Supported:true}||b is not {Supported:true}||ss is null||ts is null||!Same(ss,ts)||!ss.Dependencies.IsEmpty||
                !SqlServerNullabilityExport.DboSchema(ss)||!a.Dependencies.IsEmpty||!b.Dependencies.IsEmpty||
                a.UnsupportedReason!=b.UnsupportedReason||One(target,column)is not null||One(target,constraint)is not null||
                source.Objects.Concat(target.Objects).Any(o=>o.Key!=table&&o.Key.Kind==ObjectKind.Table&&Fold.Equals(o.Key.Schema,table.Schema)&&Fold.Equals(o.Key.Name,table.Name))||
                target.Objects.Any(o=>Fold.Equals(o.Key.Schema,constraint.Schema)&&Fold.Equals(o.Key.Name,constraint.Name)&&
                    o.Key.Kind is not(ObjectKind.Column or ObjectKind.Index or ObjectKind.Schema or ObjectKind.Permission or ObjectKind.Principal))||
                JsonNode.Parse(a.Definition) is not JsonObject st||JsonNode.Parse(b.Definition) is not JsonObject tt||
                st["columns"] is not JsonArray{Count:2} src||tt["columns"] is not JsonArray{Count:1} dst||
                src[0] is not JsonObject seed||src[1] is not JsonObject added||dst[0] is not JsonObject prior||
                st["children"] is not JsonArray{Count:1} defs||defs[0] is not JsonObject def||!Empty(tt,"children")||
                !Ordinary(a,st)||!Ordinary(b,tt)||!JsonNode.DeepEquals(seed,prior)||
                S(seed,"name") is not {} seedName||Fold.Equals(seedName,column.Name)||
                !SqlServerExistingDefaultReview.OrdinaryColumn(seed,"bigint")||!Flag(seed,"is_nullable",false)||!Null(seed,"defaultDefinition")||
                S(added,"name")!=column.Name||added["ordinal"]?.GetValue<int>()!=2||!Flag(added,"is_nullable",!required)||
                SqlServerAppendColumnType.FromCatalog(seed) is not {} seedShape||SqlServerAppendColumnType.FromCatalog(added) is not {} addedShape||
                S(def,"name")!=constraint.Name||S(def,"type_desc")!="DEFAULT_CONSTRAINT"||S(def,"constraintColumn")!=column.Name||
                S(def,"definition") is not {} expression||S(added,"defaultDefinition")!=expression||
                !ObservedChild(newCol,added,table)||!ObservedChild(newDef,def,table))return null;
            var seedKey=new ObjectKey(ObjectKind.Column,table.Schema,seedName,table.Name);
            var seedSource=One(source,seedKey);var seedTarget=One(target,seedKey);
            if(!ObservedChild(seedSource,seed,table)||!ObservedChild(seedTarget,prior,table)||!Same(seedSource!,seedTarget!)||
                !Inventory(source,table,seedKey,column,constraint)||!Inventory(target,table,seedKey))return null;
            st.Remove("columns");tt.Remove("columns");st.Remove("children");tt.Remove("children");
            if(!JsonNode.DeepEquals(st,tt))return null;
            var old=new NativeScalarColumn(seedKey,1,seedShape.Spec,false,ModelJson.Hash(seedSource!.Definition));
            var desired=new NativeScalarColumn(column,2,addedShape.Spec,!required,ModelJson.Hash(newCol!.Definition));
            var effect=BindEffect(withValues?Operation.AppendNullableWithValues:required?Operation.AppendRequired:Operation.AppendNullable,table,constraint,[old],desired,expression,withValues:withValues);
            if(effect is null)return null;
            var expected=CatalogSnapshot.Create(Engine.SqlServer,target.Objects.Select(o=>o.Key==table?a:o).Concat([newCol!,newDef!]),target.CoverageLimits);
            return new(effect,seedShape,addedShape,expected,[a,newCol!,newDef!]);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or PlanBlockedException){return null;}
    }
    private static void Need(bool ok,string code){if(!ok)throw new PlanBlockedException(code,"Exact broad typed DEFAULT native evidence unavailable.");}
    private static SqlCommand Query(SqlConnection db,SqlTransaction tx,string sql)
    {var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=45;q.CommandText=sql;return q;}
    private static bool Bytes(NativeScalarKind k)=>NativeScalarContract.IsText(k)||NativeScalarContract.IsBinary(k);
    private static NativeScalarValue Numeric(SqlDecimal n,NativeScalarSpec s)
    {
        Need(!n.IsNull&&n.Scale==s.Scale,"typed_default_native_scale");
        BigInteger magnitude=0;var words=n.Data;for(int k=words.Length-1;k>=0;k--)magnitude=(magnitude<<32)+(uint)words[k];
        if(!n.IsPositive&&magnitude!=0)magnitude=-magnitude;
        return NativeScalarValue.ExactNumeric(magnitude.ToString(Invariant),n.Scale);
    }
    internal static NativeScalarValue Value(SqlDataReader r,int i,NativeScalarSpec s)
    {
        if(r.IsDBNull(i))return NativeScalarValue.Null;
        if(Bytes(s.Kind)&&r.GetFieldType(i)==typeof(byte[]))return NativeScalarValue.NativeBytes(r.GetFieldValue<byte[]>(i).ToImmutableArray());
        return s.Kind switch
        {
            NativeScalarKind.TinyInt=>NativeScalarValue.Integer(r.GetByte(i)),NativeScalarKind.SmallInt=>NativeScalarValue.Integer(r.GetInt16(i)),
            NativeScalarKind.Int=>NativeScalarValue.Integer(r.GetInt32(i)),NativeScalarKind.BigInt=>NativeScalarValue.Integer(r.GetInt64(i)),
            NativeScalarKind.Bit=>NativeScalarValue.Boolean(r.GetBoolean(i)),
            NativeScalarKind.UniqueIdentifier=>new(NativeScalarValueKind.Guid,r.GetGuid(i).ToString("D")),
            NativeScalarKind.Decimal or NativeScalarKind.Numeric=>Numeric(r.GetSqlDecimal(i),s),
            NativeScalarKind.Date when r.GetDateTime(i).Kind==DateTimeKind.Unspecified&&r.GetDateTime(i).TimeOfDay==TimeSpan.Zero=>
                new(NativeScalarValueKind.Temporal,r.GetDateTime(i).ToString("yyyy-MM-dd",Invariant)),
            NativeScalarKind.Time=>new(NativeScalarValueKind.Temporal,TimeOnly.FromTimeSpan(r.GetTimeSpan(i)).ToString("HH:mm:ss.fffffff",Invariant)),
            NativeScalarKind.DateTime2 when r.GetDateTime(i).Kind==DateTimeKind.Unspecified=>new(NativeScalarValueKind.Temporal,r.GetDateTime(i).ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff",Invariant)),
            NativeScalarKind.DateTimeOffset=>new(NativeScalarValueKind.Temporal,r.GetDateTimeOffset(i).ToString("yyyy-MM-dd'T'HH:mm:ss.fffffffzzz",Invariant)),
            _=>throw new PlanBlockedException("typed_default_native_row_type","Native exact typed witness unavailable.")
        };
    }
    private static async Task<ImmutableArray<ImmutableArray<NativeScalarValue>>> ReadRows(SqlConnection db,SqlTransaction tx,Proposal p,bool present,bool locked,CancellationToken token)
    {
        Need(tx.Connection==db&&(!locked||tx.IsolationLevel==IsolationLevel.Serializable),"typed_default_native_transaction");
        var columns=present?p.Effect.After:p.Effect.Before;var t=p.Effect.Table;
        await using var q=Query(db,tx,"SELECT TOP (10001) "+string.Join(",",columns.Select(c=>Bytes(c.Type.Kind)?"CONVERT(varbinary(8000),"+Q(c.Key.Name)+")":Q(c.Key.Name)))+
            " FROM "+Q(t.Schema)+"."+Q(t.Name)+(locked?" WITH (TABLOCKX,HOLDLOCK)":"")+";");
        await using var r=await q.ExecuteReaderAsync(token);var rows=ImmutableArray.CreateBuilder<ImmutableArray<NativeScalarValue>>();long bytes=0;
        while(await r.ReadAsync(token))
        {
            Need(rows.Count<10000,"typed_default_native_row_bound");var row=ImmutableArray.CreateBuilder<NativeScalarValue>();
            for(int i=0;i<columns.Length;i++)
            {
                var v=Value(r,i,columns[i].Type);bytes+=5+(v.Bytes.IsDefault?(v.Text?.Length??0)*3:v.Bytes.Length);
                Need(bytes<=8L*1024*1024,"typed_default_native_byte_bound");row.Add(v);
            }
            rows.Add(row.ToImmutable());
        }
        return rows.ToImmutable();
    }
    private static bool NativeShape(NativeColumn n,NativeScalarColumn c,SqlServerAppendColumnType.Shape s,int defaultId)=>
        n.Ordinal==c.Ordinal&&n.Name==c.Key.Name&&n.SystemType==s.SystemTypeId&&n.UserType==s.SystemTypeId&&n.Bytes==s.Bytes&&n.Precision==s.Precision&&
        n.Scale==s.Scale&&n.Nullable==c.Nullable&&n.Collation==s.Spec.Collation?.Name&&n.DefaultId==defaultId&&
        (s.Spec.Collation is null?n.CodePage is null:n.CodePage is >0);
    internal static async Task<Observation?> Read(SqlConnection db,SqlTransaction tx,Proposal p,bool present,bool locked,CancellationToken token,Action<string>? diagnostic=null)
    {
        Observation? Reject(string reason){diagnostic?.Invoke(reason);return null;}
        if(tx.Connection!=db||locked&&tx.IsolationLevel!=IsolationLevel.Serializable)return Reject("transaction");
        var e=p.Effect;var t=e.Table;
        // Reuse the previously narrow independent heap/dependency/ACL/default
        // association reader; it does not authorize the new typed family.
        var bound=await SqlServerAddNullableDefaultEvidence.Read(db,tx,t,e.Before[0].Key,e.Column.Key,e.Constraint,present,token,diagnostic:diagnostic);
        if(bound is null)return null;
        if(present)
        {
            if(bound.Shape.Definition is not {} definition)return Reject("default_definition_missing");
            if(ModelJson.Hash(definition)!=e.Literal.ObservedDefinitionSha256)return Reject("default_definition_digest");
            if(Parse(e.Column.Type,e.Column.Nullable,definition)?.ValueSha256!=e.Literal.ValueSha256)return Reject("default_literal_semantics");
        }
        int high;
        var columns=ImmutableArray.CreateBuilder<NativeColumn>();
        await using(var q=Query(db,tx,"""
SELECT CONVERT(int,max_column_id_used) FROM sys.tables WHERE object_id=@obj;
SELECT c.column_id,c.name,CONVERT(int,c.system_type_id),c.user_type_id,CONVERT(int,c.max_length),CONVERT(int,c.precision),CONVERT(int,c.scale),c.is_nullable,
c.collation_name,CONVERT(int,COLLATIONPROPERTY(c.collation_name,'CodePage')),c.default_object_id
FROM sys.columns c WHERE c.object_id=@obj ORDER BY c.column_id;
"""))
        {
            q.Parameters.Add("@obj",SqlDbType.Int).Value=bound.Shape.TableId;
            await using var r=await q.ExecuteReaderAsync(token);
            if(!await r.ReadAsync(token))return Reject("high_water_missing");high=r.GetInt32(0);
            if(await r.ReadAsync(token)||!await r.NextResultAsync(token))return Reject("column_inventory_missing");
            while(await r.ReadAsync(token))columns.Add(new(r.GetInt32(0),r.GetString(1),r.GetInt32(2),r.GetInt32(3),r.GetInt32(4),r.GetInt32(5),r.GetInt32(6),
                r.GetBoolean(7),r.IsDBNull(8)?null:r.GetString(8),r.IsDBNull(9)?null:r.GetInt32(9),r.GetInt32(10)));
        }
        var cols=columns.ToImmutable();
        if(high!=(present?2:1)||cols.Length!=high||!NativeShape(cols[0],e.Before[0],p.SeedShape,0)||
            present&&(!NativeShape(cols[1],e.Column,p.AddedShape,bound.Shape.DefaultId!.Value)))return Reject("native_column_shape");
        // Codepage-specific initial native proof for non-national text only.
        // Unicode native bytes are UTF-16LE irrespective of the collation's
        // nonnational codepage; still observe and preserve that codepage.
        if(present&&e.Column.Type.Kind is NativeScalarKind.VarChar or NativeScalarKind.Char&&cols[1].CodePage is not (1252 or 65001))return Reject("codepage");
        _=await SqlServerAdapter.ObserveNullabilityPermissions(db,tx,bound.Catalog,token);
        string[] parts;
        await using(var q=Query(db,tx,"""
SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,permission_name,state
FROM sys.database_permissions ORDER BY class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT principal_id,name,type,default_schema_name,CONVERT(varchar(256),sid,2) AS sid,owning_principal_id,authentication_type,is_fixed_role
FROM sys.database_principals ORDER BY principal_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT role_principal_id,member_principal_id FROM sys.database_role_members ORDER BY role_principal_id,member_principal_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT object_id,column_id,CONVERT(varchar(100),last_value) AS last_value FROM sys.identity_columns ORDER BY object_id,column_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT object_id,CONVERT(varchar(100),current_value) AS current_value,CONVERT(varchar(100),last_used_value) AS last_used_value,is_exhausted
FROM sys.sequences ORDER BY object_id FOR JSON PATH,INCLUDE_NULL_VALUES;
"""))
        {
            var result=new List<string>();
            await using var r=await q.ExecuteReaderAsync(token);
            do
            {
                var text=new StringBuilder();
                while(await r.ReadAsync(token)){if(r.IsDBNull(0))return Reject("acl_counter_missing");text.Append(r.GetString(0));if(text.Length>8*1024*1024)return Reject("acl_counter_bound");}
                var value=text.Length==0?"[]":text.ToString();if(JsonNode.Parse(value)is not JsonArray)return Reject("acl_counter_shape");result.Add(value);
            }while(await r.NextResultAsync(token));
            if(result.Count!=5)return Reject("acl_counter_inventory");parts=result.ToArray();
        }
        var rows=await ReadRows(db,tx,p,present,locked,token);
        var witness=NativeScalarWitness.Capture(present?e.After:e.Before,rows,Limit,projection:Projection);
        return new(bound,high,cols,ModelJson.Hash(ModelJson.Serialize(parts.Take(3))),ModelJson.Hash(ModelJson.Serialize(parts.Skip(3))),witness,rows);
    }

    private static bool ValidRows(Observation side,ImmutableArray<NativeScalarColumn> shapes)
    {
        if(side.Rows.IsDefault)return false;
        var actual=NativeScalarWitness.Capture(shapes,side.Rows,Limit,projection:Projection);
        return actual.ShapeSha256==side.RowsWitness.ShapeSha256&&NativeScalarWitness.SameValues(actual,side.RowsWitness);
    }
    internal static bool Same(Observation a,Observation? b,ObjectKey table)=>b is not null&&
        SqlServerAddNullableDefaultEvidence.MatchesBefore(a.Bound,b.Bound,table)&&a.HighWater==b.HighWater&&a.Columns.SequenceEqual(b.Columns)&&
        a.SecuritySha256==b.SecuritySha256&&a.CountersSha256==b.CountersSha256&&
        a.RowsWitness.ShapeSha256==b.RowsWitness.ShapeSha256&&NativeScalarWitness.SameValues(a.RowsWitness,b.RowsWitness);
    private static string Digest(Observation o)=>ModelJson.Hash(ModelJson.Serialize(new{o.Bound.Catalog.Fingerprint,o.Bound.Physical.Identity,o.Bound.Physical.DdlSafe,
        Objects=o.Bound.Physical.Objects.OrderBy(x=>x.Key,Ordinal).Select(x=>x.Value),o.Bound.Statistics,o.Bound.Shape,o.HighWater,o.Columns,o.SecuritySha256,o.CountersSha256,o.RowsWitness}));
    internal static Review? Bind(ComparisonReport report,SelectionRequest request,Proposal p,Observation? source,Observation? target)=>
        BindCore(report,request,p,source,target,false);
    internal static Review? BindWithValues(ComparisonReport report,SelectionRequest request,Proposal p,Observation? source,Observation? target)=>
        WithValuesNativeScope(p)?BindCore(report,request,p,source,target,true):null;
    private static Review? BindCore(ComparisonReport report,SelectionRequest request,Proposal p,Observation? source,Observation? target,bool withValues)
    {
        try
        {
            Planning.ValidateFingerprints(report,request);var e=p.Effect;
            if(withValues!=(e.Operation==Operation.AppendNullableWithValues)||report.Engine!=Engine.SqlServer||report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
                request.SourceEndpoint!=report.SourceEndpoint||request.TargetEndpoint!=report.TargetEndpoint||request.AllowDestructive||!request.ObjectIds.SequenceEqual([e.Column.Key.Id])||
                source is null||target is null||source.Bound.Catalog.Fingerprint!=report.SourceFingerprint||target.Bound.Catalog.Fingerprint!=report.TargetFingerprint||
                !source.Bound.Physical.DdlSafe||!target.Bound.Physical.DdlSafe||!SqlServerDropExport.Distinct(source.Bound.Physical.Identity,target.Bound.Physical.Identity)||
                source.Bound.Physical.Identity!.Database!=report.SourceEndpoint.Database||target.Bound.Physical.Identity!.Database!=report.TargetEndpoint.Database||
                !SqlServerWideningStatistics.Empty(source.Bound.Statistics,e.Table)||!SqlServerWideningStatistics.Empty(target.Bound.Statistics,e.Table)||
                !source.Bound.Physical.Objects.TryGetValue(e.Table.Id,out var a)||!target.Bound.Physical.Objects.TryGetValue(e.Table.Id,out var b)||
                a.ObjectId!=source.Bound.Shape.TableId||b.ObjectId!=target.Bound.Shape.TableId||a.SchemaId!=source.Bound.Shape.SchemaId||b.SchemaId!=target.Bound.Shape.SchemaId||
                source.Bound.Statistics.ObjectId!=a.ObjectId||target.Bound.Statistics.ObjectId!=b.ObjectId||
                source.HighWater!=2||target.HighWater!=1||source.Columns.Length!=2||target.Columns.Length!=1||
                !NativeShape(source.Columns[0],e.Before[0],p.SeedShape,0)||!NativeShape(target.Columns[0],e.Before[0],p.SeedShape,0)||
                source.Bound.Shape.SeedId!=1||target.Bound.Shape.SeedId!=1||source.Bound.Shape.ColumnId!=2||
                string.IsNullOrWhiteSpace(source.Bound.Shape.TableCreated)||string.IsNullOrWhiteSpace(target.Bound.Shape.TableCreated)||
                string.IsNullOrWhiteSpace(source.Bound.Shape.DefaultCreated)||source.Bound.Shape.DefaultId is not >0||!NativeShape(source.Columns[1],e.Column,p.AddedShape,source.Bound.Shape.DefaultId.Value)||
                source.Bound.Shape.Definition is not {} definition||ModelJson.Hash(definition)!=e.Literal.ObservedDefinitionSha256||
                target.Bound.Shape.ColumnId is not null||target.Bound.Shape.DefaultId is not null||target.Bound.Shape.DefaultCreated is not null||target.Bound.Shape.Definition is not null||
                !ValidRows(source,e.After)||!ValidRows(target,e.Before)||
                (withValues?DescribeWithValues(report.Source,report.Target,e.Column.Key,e.Constraint):
                    Describe(report.Source,report.Target,e.Column.Key,e.Constraint,e.Operation==Operation.AppendRequired)) is not {} fresh||
                fresh.Effect.EffectIdentitySha256!=e.EffectIdentitySha256||fresh.ExpectedTarget.Fingerprint!=p.ExpectedTarget.Fingerprint||
                !fresh.ExpectedSelected.All(o=>p.ExpectedSelected.Any(x=>Same(o,x)))||fresh.ExpectedSelected.Length!=p.ExpectedSelected.Length||
                ReviewRows(e,target.Rows) is not {} historical)return null;
            var d=report.Differences.SingleOrDefault(d=>d.Id==e.Column.Key.Id);
            if(d is not {Action:ChangeAction.Add,TargetDefinition:null}||!d.Dependencies.IsEmpty||d.Risks.IsDefault||d.Risks.Contains(Risk.PossibleDataLoss))return null;
            return new(p,source,target,historical,ModelJson.Hash(ModelJson.Serialize(new{Scope=withValues?"closed_sql_nullable_with_values_native_v1":"closed_sql_broad_typed_default_native_v1",
                report.SourceEndpoint,report.TargetEndpoint,request.ObjectIds,request.IncludeDependencies,request.AllowDestructive,e.EffectIdentitySha256,
                Expected=p.ExpectedTarget.Fingerprint,Source=Digest(source),Target=Digest(target),historical.ConfirmationSha256})));
        }
        catch(Exception ex) when(ex is PlanBlockedException or InvalidOperationException or ArgumentException){return null;}
    }
    internal static bool After(Review r,Observation? writer)
    {
        var p=r.Proposal;var e=p.Effect;var before=r.Target;var old=before.Bound;
        if(writer is null||writer.Bound.Catalog.Fingerprint!=p.ExpectedTarget.Fingerprint||writer.Bound.Physical.Identity!=old.Physical.Identity||
            !writer.Bound.Physical.DdlSafe||writer.Bound.Physical.Objects.Count!=old.Physical.Objects.Count||
            writer.SecuritySha256!=before.SecuritySha256||writer.CountersSha256!=before.CountersSha256||
            !SqlServerWideningStatistics.SameEmptyTable(old.Statistics,writer.Bound.Statistics,e.Table)||writer.Bound.Shape.TableId!=old.Shape.TableId||
            writer.Bound.Shape.SchemaId!=old.Shape.SchemaId||writer.Bound.Shape.TableCreated!=old.Shape.TableCreated||writer.Bound.Shape.SeedId!=old.Shape.SeedId||
            writer.Bound.Shape.ColumnId!=2||writer.Bound.Shape.DefaultId is not >0||string.IsNullOrWhiteSpace(writer.Bound.Shape.DefaultCreated)||
            writer.Bound.Shape.Definition!=r.Source.Bound.Shape.Definition||writer.HighWater!=2||writer.Columns.Length!=2||
            writer.Columns[0]!=before.Columns[0]||!NativeShape(writer.Columns[1],e.Column,p.AddedShape,writer.Bound.Shape.DefaultId.Value)||
            writer.Columns[1].CodePage!=r.Source.Columns[1].CodePage||!VerifyRows(r.Historical,writer.Rows))return false;
        return old.Physical.Objects.All(x=>writer.Bound.Physical.Objects.TryGetValue(x.Key,out var actual)&&
            (x.Key==e.Table.Id?!string.IsNullOrWhiteSpace(actual.Modified)&&actual==x.Value with{Modified=actual.Modified}:actual==x.Value));
    }
    // Fixed categories diagnose a rejected original exact predicate; no
    // literal, row byte, connection identity or catalogue contents leave it.
    internal static string AfterFailure(Review r,Observation? writer)
    {
        if(writer is null)return "unobserved";
        var p=r.Proposal;var e=p.Effect;var before=r.Target;var old=before.Bound;
        if(writer.Bound.Catalog.Fingerprint!=p.ExpectedTarget.Fingerprint)return "catalog";
        if(writer.Bound.Physical.Identity!=old.Physical.Identity||!writer.Bound.Physical.DdlSafe||writer.Bound.Physical.Objects.Count!=old.Physical.Objects.Count)return "physical_inventory";
        if(writer.SecuritySha256!=before.SecuritySha256)return "permissions";
        if(writer.CountersSha256!=before.CountersSha256)return "counters";
        if(!SqlServerWideningStatistics.SameEmptyTable(old.Statistics,writer.Bound.Statistics,e.Table))return "statistics";
        if(writer.Bound.Shape.TableId!=old.Shape.TableId||writer.Bound.Shape.SchemaId!=old.Shape.SchemaId||
            writer.Bound.Shape.TableCreated!=old.Shape.TableCreated||writer.Bound.Shape.SeedId!=old.Shape.SeedId)return "table_identity";
        if(writer.Bound.Shape.ColumnId!=2||writer.Bound.Shape.DefaultId is not >0||string.IsNullOrWhiteSpace(writer.Bound.Shape.DefaultCreated)||
            writer.Bound.Shape.Definition!=r.Source.Bound.Shape.Definition)return "default_association";
        if(writer.HighWater!=2||writer.Columns.Length!=2||writer.Columns[0]!=before.Columns[0]||
            !NativeShape(writer.Columns[1],e.Column,p.AddedShape,writer.Bound.Shape.DefaultId.Value))return "native_column_shape";
        if(writer.Columns[1].CodePage!=r.Source.Columns[1].CodePage)return "codepage";
        if(!VerifyRows(r.Historical,writer.Rows))
        {
            if(writer.Rows.IsDefault||writer.Rows.Length!=r.Historical.Before.RowCount)return "row_count";
            if(writer.Rows.Any(x=>x.IsDefault||x.Length!=e.After.Length))return "row_shape";
            var prefix=ReviewRows(e,writer.Rows.Select(x=>x.Take(e.Before.Length).ToImmutableArray()))?.Before;
            if(prefix is null||!NativeScalarWitness.SameValues(r.Historical.Before,prefix))return "old_tuple_bytes";
            return "appended_native_value";
        }
        return "physical_objects";
    }
    private static async Task CheckWriter(Review r,SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        Need(tx.Connection==db&&tx.IsolationLevel==IsolationLevel.Serializable,"typed_default_native_writer_transaction");
        var t=r.Proposal.Effect.Table;
        await using var q=Query(db,tx,"SELECT CASE WHEN ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")=1 AND XACT_STATE()=1 AND "+
            "IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND SUSER_SID()=SUSER_SID(ORIGINAL_LOGIN()) AND OBJECT_ID(@table,'U')=@id AND "+
            "HAS_PERMS_BY_NAME(@table,'OBJECT','ALTER')=1 AND HAS_PERMS_BY_NAME(@table,'OBJECT','SELECT')=1"+
            (r.Proposal.Effect.RequiresHistoricalConfirmation?" AND HAS_PERMS_BY_NAME(@table,'OBJECT','UPDATE')=1":"")+" THEN 1 ELSE 0 END;");
        q.Parameters.Add("@table",SqlDbType.NVarChar,517).Value=Q(t.Schema)+"."+Q(t.Name);
        q.Parameters.Add("@id",SqlDbType.Int).Value=r.Target.Bound.Shape.TableId;
        Need(await q.ExecuteScalarAsync(token)is 1,"typed_default_native_writer_permission");
    }
    internal static async Task<Witness> VerifyBefore(Review r,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,
        string? consent,bool confirmed,CancellationToken token)
    {
        Need(source!=writer&&st.Connection==source&&Consent(r.Historical,consent,confirmed),"typed_default_native_consent_or_identity");
        await CheckWriter(r,writer,wt,token);
        var a=await Read(source,st,r.Proposal,true,false,token);var b=await Read(writer,wt,r.Proposal,false,true,token);
        Need(Same(r.Source,a,r.Proposal.Effect.Table)&&Same(r.Target,b,r.Proposal.Effect.Table),"typed_default_native_stale");
        await CheckWriter(r,writer,wt,token);
        var fresh=await Read(writer,wt,r.Proposal,false,true,token);
        Need(Same(r.Target,fresh,r.Proposal.Effect.Table),"typed_default_native_locked_witness_changed");
        return new(r,writer,wt,fresh!);
    }
    internal static async Task VerifyAfter(Review r,Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        Need(w.Review.ReviewSha256==r.ReviewSha256&&w.Writer==writer&&w.Transaction==wt&&source!=writer&&st.Connection==source&&
            Same(r.Target,w.Before,r.Proposal.Effect.Table),"typed_default_native_witness_binding");
        await CheckWriter(r,writer,wt,token);
        string? reason=null;
        var a=await Read(source,st,r.Proposal,true,false,token,x=>reason=x);
        Need(Same(r.Source,a,r.Proposal.Effect.Table),"typed_default_native_after_source_"+(reason??"changed"));
        reason=null;
        var b=await Read(writer,wt,r.Proposal,true,true,token,x=>reason=x);
        Need(b is not null,"typed_default_native_after_target_unobserved_"+(reason??"unknown"));
        if(!After(r,b))throw new PlanBlockedException("typed_default_native_after_target_"+AfterFailure(r,b),"Exact broad typed DEFAULT native evidence unavailable.");
        reason=null;var fresh=await Read(writer,wt,r.Proposal,true,true,token,x=>reason=x);
        Need(fresh is not null,"typed_default_native_after_rescan_unobserved_"+(reason??"unknown"));
        if(!After(r,fresh))throw new PlanBlockedException("typed_default_native_after_rescan_"+AfterFailure(r,fresh),"Exact broad typed DEFAULT native evidence unavailable.");
        Need(Same(b!,fresh,r.Proposal.Effect.Table),"typed_default_native_after_rescan_changed");
    }
}
