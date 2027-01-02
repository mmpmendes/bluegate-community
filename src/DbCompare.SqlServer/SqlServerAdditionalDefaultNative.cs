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
using A=DbCompare.SqlServer.SqlServerAdditionalScalar;

namespace DbCompare.SqlServer;

// Independent first broad DEFAULT native boundary. One appended additional-scalar suffix on
// an existing ordinary bigint NOT NULL heap, named closed typed literal only.
// Never registers an automatic writer or changes previously proven integer/finite
// path. DDL is dispatched only by the separate labelled native test driver.
internal static class SqlServerAdditionalDefaultNative
{
    internal static bool NativeGatePassed=>false;

    internal sealed record Proposal(ObjectKey Table,ObjectKey Seed,ObjectKey Column,ObjectKey Constraint,
        SqlServerAdditionalLiteralDefault.Literal Literal,bool Required,SqlServerAppendColumnType.Shape SeedShape,
        string Sql,CatalogSnapshot ExpectedTarget,ImmutableArray<CatalogObject> ExpectedSelected)
    {internal bool CanApply=>false;}
    // Pure observed shape for reading an existing exact named DEFAULT.
    // It carries neither an append operation nor any writer authority.
    internal sealed record ReadScope(ObjectKey Table,ObjectKey Seed,ObjectKey Column,ObjectKey Constraint,
        SqlServerAdditionalLiteralDefault.Literal Literal,CatalogObject ColumnDefinition);
    static ReadScope Scope(Proposal p)=>new(p.Table,p.Seed,p.Column,p.Constraint,p.Literal,p.ExpectedSelected.Single(x=>x.Key==p.Column));
    internal sealed record NativeColumn(int Ordinal,string Name,int SystemType,int UserType,int Bytes,int Precision,int Scale,bool Nullable,
        string? Collation,int? CodePage,int DefaultId);
    internal sealed record Row(long Seed,A.Cell? Added=null);
    internal sealed record RowWitness(string Digest,int Count,long Bytes);
    internal sealed record Observation(SqlServerAddNullableDefaultEvidence.Bound Bound,int HighWater,ImmutableArray<NativeColumn> Columns,
        string SecuritySha256,string CountersSha256,A.Bound? Added,RowWitness RowsWitness,ImmutableArray<Row> Rows);
    internal sealed record Review(Proposal Proposal,Observation Source,Observation Target,RowWitness ExpectedRows,string? EffectSha256,string ReviewSha256)
    {internal bool CanApply=>false;}
    internal sealed record Witness(Review Review,SqlConnection Writer,SqlTransaction Transaction,Observation Before);
    private static readonly StringComparer Ordinal=StringComparer.Ordinal;
    private static readonly StringComparer Fold=StringComparer.OrdinalIgnoreCase;
    private static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
    private const long Limit=8L*1024*1024;
    private static readonly string Projection=ModelJson.Hash("sql_additional_default_native_rows_v1");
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
    internal static Proposal? Describe(CatalogSnapshot source,CatalogSnapshot target,ObjectKey column,ObjectKey constraint,bool required)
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
                SqlServerAppendColumnType.FromCatalog(seed) is not {} seedShape||
                S(def,"name")!=constraint.Name||S(def,"type_desc")!="DEFAULT_CONSTRAINT"||S(def,"constraintColumn")!=column.Name||
                S(def,"definition") is not {} expression||S(added,"defaultDefinition")!=expression||
                !ObservedChild(newCol,added,table)||!ObservedChild(newDef,def,table))return null;
            var seedKey=new ObjectKey(ObjectKind.Column,table.Schema,seedName,table.Name);
            var seedSource=One(source,seedKey);var seedTarget=One(target,seedKey);
            if(!ObservedChild(seedSource,seed,table)||!ObservedChild(seedTarget,prior,table)||!Same(seedSource!,seedTarget!)||
                !Inventory(source,table,seedKey,column,constraint)||!Inventory(target,table,seedKey))return null;
            st.Remove("columns");tt.Remove("columns");st.Remove("children");tt.Remove("children");
            if(!JsonNode.DeepEquals(st,tt))return null;
            var literal=SqlServerAdditionalLiteralDefault.Parse(newCol!,expression);
            if(literal is null||literal.Shape.Ordinal!=2||literal.Shape.Nullable==required||A.Declaration(literal.Shape) is not {} decl)return null;
            var sql="ALTER TABLE "+Q(table.Schema)+"."+Q(table.Name)+" ADD "+Q(column.Name)+" "+decl+
                (required?" NOT NULL":" NULL")+" CONSTRAINT "+Q(constraint.Name)+" DEFAULT "+literal.Sql+";";
            var expected=CatalogSnapshot.Create(Engine.SqlServer,target.Objects.Select(o=>o.Key==table?a:o).Concat([newCol!,newDef!]),target.CoverageLimits);
            return new(table,seedKey,column,constraint,literal,required,seedShape,sql,expected,[a,newCol!,newDef!]);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or PlanBlockedException){return null;}
    }
    private static void Need(bool ok,string code){if(!ok)throw new PlanBlockedException(code,"Exact broad typed DEFAULT native evidence unavailable.");}
    private static SqlCommand Query(SqlConnection db,SqlTransaction tx,string sql)
    {var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=45;q.CommandText=sql;return q;}

    static A.Cell Cell(SqlDataReader r,int i,long length,A.Kind kind)
    {
        if(r.IsDBNull(i))throw new PlanBlockedException("additional_default_native_cell","Native non-NULL length has no value.");
        return kind switch
        {
            A.Kind.Real=>A.Ieee(r.GetFloat(i)),A.Kind.Float53=>A.Ieee(r.GetDouble(i)),
            A.Kind.Money or A.Kind.SmallMoney=>A.Money(r.GetSqlMoney(i),kind)??throw new PlanBlockedException("additional_default_native_money","Exact money unavailable."),
            A.Kind.DateTime=>A.Cell.Chronons(8,r.GetSqlDateTime(i).DayTicks,r.GetSqlDateTime(i).TimeTicks),
            A.Kind.SmallDateTime when r.GetSqlDateTime(i).TimeTicks%18000==0=>A.Cell.Chronons(4,r.GetSqlDateTime(i).DayTicks,r.GetSqlDateTime(i).TimeTicks/18000),
            A.Kind.VarCharMax or A.Kind.NVarCharMax or A.Kind.VarBinaryMax=>A.Cell.Raw(length,r.GetFieldValue<byte[]>(i).ToImmutableArray()),
            _=>throw new PlanBlockedException("additional_default_native_cell","Exact native additional scalar unavailable.")
        };
    }
    internal static RowWitness? CaptureRows(IEnumerable<Row> rows,A.Bound? added)
    {
        var entries=new List<string>();long bytes=0;
        foreach(var row in rows)
        {
            if(entries.Count>=10000||bytes>Limit-8)return null;
            bytes+=8;
            if(added is null)
            {
                if(row.Added is not null)return null;
                entries.Add(ModelJson.Hash(ModelJson.Serialize(new{row.Seed})));
            }
            else
            {
                if(row.Added is null||A.Capture([added],[[row.Added]],new(1,Limit-bytes)) is not {} cell)return null;
                bytes+=cell.Bytes;
                entries.Add(ModelJson.Hash(ModelJson.Serialize(new{row.Seed,cell.RowsSha256,cell.ShapeSha256})));
            }
        }
        entries.Sort(Ordinal);
        return new(ModelJson.Hash(ModelJson.Serialize(new{Projection,added,entries})),entries.Count,bytes);
    }
    static async Task<ImmutableArray<Row>> ReadRows(SqlConnection db,SqlTransaction tx,ReadScope p,bool present,bool locked,CancellationToken token)
    {
        Need(tx.Connection==db&&(!locked||tx.IsolationLevel==IsolationLevel.Serializable),"additional_default_native_transaction");
        string col=Q(p.Column.Name);
        string projected=p.Literal.Shape.IsMax?"CASE WHEN DATALENGTH("+col+")<=8388608 THEN CONVERT(varbinary(max),"+col+") END":col;
        await using var q=Query(db,tx,"SELECT TOP (10001) "+Q(p.Seed.Name)+(present?",CONVERT(bigint,DATALENGTH("+col+")),"+projected:"")+
            " FROM "+Q(p.Table.Schema)+"."+Q(p.Table.Name)+(locked?" WITH (TABLOCKX,HOLDLOCK)":"")+";");
        await using var r=await q.ExecuteReaderAsync(token);var rows=ImmutableArray.CreateBuilder<Row>();long bytes=0;
        while(await r.ReadAsync(token))
        {
            Need(rows.Count<10000&&!r.IsDBNull(0),"additional_default_native_row_bound");
            bytes+=8;A.Cell? cell=null;
            if(present)
            {
                if(r.IsDBNull(1)){Need(r.IsDBNull(2),"additional_default_native_null");cell=A.Cell.Null;}
                else
                {
                    long len=r.GetInt64(1);Need(len>=0&&len<=Limit-bytes-10,"additional_default_native_byte_bound");
                    cell=Cell(r,2,len,p.Literal.Shape.Kind);Need(cell.NativeLength==len,"additional_default_native_length");
                    bytes+=len;
                }
                bytes+=10;
            }
            Need(bytes<=Limit,"additional_default_native_byte_bound");rows.Add(new(r.GetInt64(0),cell));
        }
        return rows.ToImmutable();
    }
    static bool SeedMatches(NativeColumn c,ReadScope p)=>c.Ordinal==1&&c.Name==p.Seed.Name&&c.SystemType==127&&c.UserType==127&&
        c.Bytes==8&&c.Precision==19&&c.Scale==0&&!c.Nullable&&c.Collation is null&&c.CodePage is null&&c.DefaultId==0;
    static A.Bound? BindAdded(NativeColumn c,ReadScope p,int? defaultId)
    {
        if(c.Name!=p.Column.Name||defaultId is not >0||c.DefaultId!=defaultId)return null;
        if(p.Literal.Shape.Kind==A.Kind.VarCharMax&&c.CodePage is not (1252 or 65001))return null;
        return A.Bind(p.Literal.Shape,new(16,c.Ordinal,c.SystemType,c.UserType,c.Bytes,c.Precision,c.Scale,c.Nullable,c.Collation,c.CodePage),p.Literal.Representation,Projection);
    }
    // The server evaluates only our re-parsed bounded single literal. The
    // actual typed result must independently agree with the exact rational,
    // money, chronon or complete bytes model; no implicit rounded result.
    internal static async Task<bool> ProbeLiteral(SqlConnection db,SqlTransaction tx,ReadScope p,A.Bound added,CancellationToken token)
    {
        if(SqlServerAdditionalLiteralDefault.Parse(p.ColumnDefinition,
            JsonNode.Parse(p.ColumnDefinition.Definition)?["defaultDefinition"]?.GetValue<string>()) is not {} literal||
            literal.ValueSha256!=p.Literal.ValueSha256||literal.Sql!=p.Literal.Sql||literal.Shape!=p.Literal.Shape||
            A.Declaration(literal.Shape)is not {} decl)return false;
        string type=decl.Split(" COLLATE ",StringSplitOptions.None)[0];
        var expression="CAST("+literal.Sql+" AS "+type+")"+(literal.Shape.Collation is not null?" COLLATE "+literal.Shape.Collation:"");
        var projected=literal.Shape.IsMax?"CONVERT(varbinary(max),v.[value])":"v.[value]";
        await using var cmd=Query(db,tx,"SELECT CONVERT(bigint,DATALENGTH(v.[value])),"+projected+" FROM (SELECT "+expression+" AS [value]) v;");
        await using var reader=await cmd.ExecuteReaderAsync(token);
        if(!await reader.ReadAsync(token))return false;
        A.Cell value;
        if(reader.IsDBNull(0)){if(!reader.IsDBNull(1))return false;value=A.Cell.Null;}
        else
        {
            var len=reader.GetInt64(0);if(len<0||len>Limit-10)return false;
            value=Cell(reader,1,len,literal.Shape.Kind);if(value.NativeLength!=len)return false;
        }
        return !await reader.ReadAsync(token)&&SqlServerAdditionalLiteralDefault.MatchNative(literal,added.Native,value);
    }
    internal static Task<Observation?> Read(SqlConnection db,SqlTransaction tx,Proposal p,bool present,bool locked,CancellationToken token)
        =>ReadObserved(db,tx,Scope(p),present,locked,token);
    internal static async Task<Observation?> ReadObserved(SqlConnection db,SqlTransaction tx,ReadScope p,bool present,bool locked,CancellationToken token,bool additionalFill=false,Action<string>? diagnostic=null)
    {
        Observation? Reject(string reason){diagnostic?.Invoke(reason);return null;}
        if(tx.Connection!=db||locked&&tx.IsolationLevel!=IsolationLevel.Serializable)return Reject("transaction");
        var e=p;var t=e.Table;
        // Reuse the previously narrow independent heap/dependency/ACL/default
        // association reader; it does not authorize the new typed family.
        var bound=await SqlServerAddNullableDefaultEvidence.Read(db,tx,t,e.Seed,e.Column,e.Constraint,present,token,additionalFill,diagnostic);
        if(bound is null)return null;
        if(present&&(bound.Shape.Definition is not {} definition||ModelJson.Hash(definition)!=e.Literal.ObservedDefinitionSha256||
            SqlServerAdditionalLiteralDefault.Parse(p.ColumnDefinition,definition)?.ValueSha256!=e.Literal.ValueSha256))return Reject("default_literal");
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
            if(!await r.ReadAsync(token))return Reject("column_high_water_missing");high=r.GetInt32(0);
            if(await r.ReadAsync(token)||!await r.NextResultAsync(token))return Reject("column_high_water_shape");
            while(await r.ReadAsync(token))columns.Add(new(r.GetInt32(0),r.GetString(1),r.GetInt32(2),r.GetInt32(3),r.GetInt32(4),r.GetInt32(5),r.GetInt32(6),
                r.GetBoolean(7),r.IsDBNull(8)?null:r.GetString(8),r.IsDBNull(9)?null:r.GetInt32(9),r.GetInt32(10)));
        }
        var cols=columns.ToImmutable();
        if(high!=(present?2:1)||cols.Length!=high||!SeedMatches(cols[0],p))return Reject("column_inventory");
        var added=present?BindAdded(cols[1],p,bound.Shape.DefaultId):null;
        if(present&&added is null)return Reject("selected_native_metadata");
        if(present&&!await ProbeLiteral(db,tx,p,added!,token))return Reject("selected_literal_probe");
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
                while(await r.ReadAsync(token)){if(r.IsDBNull(0))return Reject("security_counter_missing");text.Append(r.GetString(0));if(text.Length>8*1024*1024)return Reject("security_counter_bound");}
                var value=text.Length==0?"[]":text.ToString();if(JsonNode.Parse(value)is not JsonArray)return Reject("security_counter_shape");result.Add(value);
            }while(await r.NextResultAsync(token));
            if(result.Count!=5)return Reject("security_counter_count");parts=result.ToArray();
        }
        var rows=await ReadRows(db,tx,p,present,locked,token);
        if(CaptureRows(rows,added) is not {} witness)return Reject("complete_rows_witness");
        return new(bound,high,cols,ModelJson.Hash(ModelJson.Serialize(parts.Take(3))),ModelJson.Hash(ModelJson.Serialize(parts.Skip(3))),added,witness,rows);
    }

    internal static bool Same(Observation a,Observation? b,ObjectKey table,ObjectKey? additionalFillColumn=null)=>b is not null&&
        SqlServerAddNullableDefaultEvidence.MatchesBefore(a.Bound,b.Bound,table,additionalFillColumn)&&a.HighWater==b.HighWater&&a.Columns.SequenceEqual(b.Columns)&&
        a.SecuritySha256==b.SecuritySha256&&a.CountersSha256==b.CountersSha256&&a.Added==b.Added&&
        a.RowsWitness==b.RowsWitness&&CaptureRows(a.Rows,a.Added)==a.RowsWitness&&CaptureRows(b.Rows,b.Added)==b.RowsWitness;
    internal static string Digest(Observation o)=>ModelJson.Hash(ModelJson.Serialize(new{o.Bound.Catalog.Fingerprint,o.Bound.Physical.Identity,o.Bound.Physical.DdlSafe,
        Objects=o.Bound.Physical.Objects.OrderBy(x=>x.Key,Ordinal).Select(x=>x.Value),o.Bound.Statistics,o.Bound.Shape,o.HighWater,o.Columns,o.SecuritySha256,o.CountersSha256,o.Added,o.RowsWitness}));
    static bool ValidSide(Observation o,Proposal p,bool present)=>ValidObservedSide(o,Scope(p),present);
    internal static bool ValidObservedSide(Observation o,ReadScope p,bool present,bool additionalFill=false)
    {
        var bound=o.Bound;var sh=bound.Shape;
        return bound.Physical.DdlSafe&&bound.Physical.Identity is not null&&bound.Physical.Objects.TryGetValue(p.Table.Id,out var physical)&&
            physical.ObjectId==sh.TableId&&physical.SchemaId==sh.SchemaId&&sh.SeedId==1&&!string.IsNullOrWhiteSpace(sh.TableCreated)&&
            (additionalFill&&present?SqlServerAdditionalFillStatistics.Valid(bound.Statistics,p.Table,p.Column):SqlServerWideningStatistics.Empty(bound.Statistics,p.Table))&&bound.Statistics.ObjectId==sh.TableId&&
            o.HighWater==(present?2:1)&&o.Columns.Length==o.HighWater&&SeedMatches(o.Columns[0],p)&&
            (present?sh.ColumnId==2&&sh.DefaultId is >0&&!string.IsNullOrWhiteSpace(sh.DefaultCreated)&&
                sh.Definition is {} def&&ModelJson.Hash(def)==p.Literal.ObservedDefinitionSha256&&o.Added is not null&&BindAdded(o.Columns[1],p,sh.DefaultId)==o.Added:
                sh.ColumnId is null&&sh.DefaultId is null&&sh.DefaultCreated is null&&sh.Definition is null&&o.Added is null)&&
            CaptureRows(o.Rows,o.Added)==o.RowsWitness;
    }
    internal static Review? Bind(ComparisonReport report,SelectionRequest request,Proposal p,Observation? source,Observation? target)
    {
        try
        {
            Planning.ValidateFingerprints(report,request);
            if(report.Engine!=Engine.SqlServer||report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
                request.SourceEndpoint!=report.SourceEndpoint||request.TargetEndpoint!=report.TargetEndpoint||request.AllowDestructive||!request.ObjectIds.SequenceEqual([p.Column.Id])||
                report.Differences.SingleOrDefault(x=>x.Id==p.Column.Id)is not {Action:ChangeAction.Add,TargetDefinition:null} diff||
                !diff.Dependencies.IsEmpty||diff.Risks.IsDefault||diff.Risks.Contains(Risk.PossibleDataLoss)||
                source is null||target is null||source.Bound.Catalog.Fingerprint!=report.SourceFingerprint||target.Bound.Catalog.Fingerprint!=report.TargetFingerprint||
                !ValidSide(source,p,true)||!ValidSide(target,p,false)||!SqlServerDropExport.Distinct(source.Bound.Physical.Identity,target.Bound.Physical.Identity)||
                source.Bound.Physical.Identity!.Database!=report.SourceEndpoint.Database||target.Bound.Physical.Identity!.Database!=report.TargetEndpoint.Database||
                Describe(report.Source,report.Target,p.Column,p.Constraint,p.Required) is not {} fresh||
                fresh.Table!=p.Table||fresh.Seed!=p.Seed||fresh.Column!=p.Column||fresh.Constraint!=p.Constraint||fresh.Required!=p.Required||fresh.SeedShape!=p.SeedShape||
                fresh.Literal.Shape!=p.Literal.Shape||fresh.Literal.ValueSha256!=p.Literal.ValueSha256||fresh.Literal.ObservedDefinitionSha256!=p.Literal.ObservedDefinitionSha256||
                fresh.Sql!=p.Sql||fresh.ExpectedTarget.Fingerprint!=p.ExpectedTarget.Fingerprint||fresh.ExpectedSelected.Length!=p.ExpectedSelected.Length||
                !fresh.ExpectedSelected.All(o=>p.ExpectedSelected.Any(x=>Same(o,x)))||source.Added is null)return null;
            // Bind exact provided cell to the independently reparsed literal under native metadata.
            if(!SqlServerAdditionalLiteralDefault.MatchNative(fresh.Literal,source.Added.Native,p.Literal.Value))return null;
            var historicalCell=p.Required?fresh.Literal.Value:A.Cell.Null;
            if(CaptureRows(target.Rows.Select(r=>r with{Added=historicalCell}),source.Added) is not {} expected)return null;
            var effect=p.Required?ModelJson.Hash(ModelJson.Serialize(new{p.Literal.ValueSha256,Before=target.RowsWitness,Expected=expected})):null;
            return new(p,source,target,expected,effect,ModelJson.Hash(ModelJson.Serialize(new{Scope="sql_additional_default_native_v1",
                report.SourceEndpoint,report.TargetEndpoint,request.ObjectIds,request.IncludeDependencies,request.AllowDestructive,p.Sql,p.ExpectedTarget.Fingerprint,
                Source=Digest(source),Target=Digest(target),effect,expected})));
        }
        catch(Exception ex) when(ex is PlanBlockedException or InvalidOperationException or ArgumentException){return null;}
    }
    internal static bool Consent(Review r,string? hash,bool confirmed)=>r.Proposal.Required?
        confirmed&&r.EffectSha256 is {Length:64}&&hash==r.EffectSha256:!confirmed&&hash is null&&r.EffectSha256 is null;
    internal static bool After(Review r,Observation? writer)
    {
        var p=r.Proposal;var before=r.Target;var old=before.Bound;
        if(writer is null||!ValidSide(writer,p,true)||writer.Bound.Catalog.Fingerprint!=p.ExpectedTarget.Fingerprint||
            writer.Bound.Physical.Identity!=old.Physical.Identity||writer.Bound.Physical.Objects.Count!=old.Physical.Objects.Count||
            writer.SecuritySha256!=before.SecuritySha256||writer.CountersSha256!=before.CountersSha256||
            !SqlServerWideningStatistics.SameEmptyTable(old.Statistics,writer.Bound.Statistics,p.Table)||writer.Bound.Shape.TableId!=old.Shape.TableId||
            writer.Bound.Shape.SchemaId!=old.Shape.SchemaId||writer.Bound.Shape.TableCreated!=old.Shape.TableCreated||
            writer.Columns[0]!=before.Columns[0]||writer.Added!=r.Source.Added||writer.RowsWitness!=r.ExpectedRows)return false;
        return old.Physical.Objects.All(x=>writer.Bound.Physical.Objects.TryGetValue(x.Key,out var actual)&&
            (x.Key==p.Table.Id?!string.IsNullOrWhiteSpace(actual.Modified)&&actual==x.Value with{Modified=actual.Modified}:actual==x.Value));
    }
    private static async Task CheckWriter(Review r,SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        Need(tx.Connection==db&&tx.IsolationLevel==IsolationLevel.Serializable,"additional_default_native_writer_transaction");
        var t=r.Proposal.Table;
        await using var q=Query(db,tx,"SELECT CASE WHEN ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")=1 AND XACT_STATE()=1 AND "+
            "IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND SUSER_SID()=SUSER_SID(ORIGINAL_LOGIN()) AND OBJECT_ID(@table,'U')=@id AND "+
            "HAS_PERMS_BY_NAME(@table,'OBJECT','ALTER')=1 AND HAS_PERMS_BY_NAME(@table,'OBJECT','SELECT')=1"+
            (r.Proposal.Required?" AND HAS_PERMS_BY_NAME(@table,'OBJECT','UPDATE')=1":"")+" THEN 1 ELSE 0 END;");
        q.Parameters.Add("@table",SqlDbType.NVarChar,517).Value=Q(t.Schema)+"."+Q(t.Name);
        q.Parameters.Add("@id",SqlDbType.Int).Value=r.Target.Bound.Shape.TableId;
        Need(await q.ExecuteScalarAsync(token)is 1,"additional_default_native_writer_permission");
    }
    internal static async Task<Witness> VerifyBefore(Review r,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,
        string? consent,bool confirmed,CancellationToken token)
    {
        Need(source!=writer&&st.Connection==source&&Consent(r,consent,confirmed),"additional_default_native_consent_or_identity");
        await CheckWriter(r,writer,wt,token);
        var a=await Read(source,st,r.Proposal,true,false,token);var b=await Read(writer,wt,r.Proposal,false,true,token);
        Need(Same(r.Source,a,r.Proposal.Table)&&Same(r.Target,b,r.Proposal.Table),"additional_default_native_stale");
        await CheckWriter(r,writer,wt,token);
        Need(r.Source.Added is {} add&&await ProbeLiteral(writer,wt,Scope(r.Proposal),add,token),"additional_default_native_literal_mismatch");
        var fresh=await Read(writer,wt,r.Proposal,false,true,token);
        Need(Same(r.Target,fresh,r.Proposal.Table),"additional_default_native_locked_witness_changed");
        return new(r,writer,wt,fresh!);
    }
    internal static async Task<Observation> VerifyAfter(Review r,Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        Need(w.Review.ReviewSha256==r.ReviewSha256&&w.Writer==writer&&w.Transaction==wt&&source!=writer&&st.Connection==source&&
            Same(r.Target,w.Before,r.Proposal.Table),"additional_default_native_witness_binding");
        await CheckWriter(r,writer,wt,token);
        var a=await Read(source,st,r.Proposal,true,false,token);var b=await Read(writer,wt,r.Proposal,true,true,token);
        Need(Same(r.Source,a,r.Proposal.Table)&&After(r,b),"additional_default_native_postcondition");
        var fresh=await Read(writer,wt,r.Proposal,true,true,token);
        Need(After(r,fresh)&&Same(b!,fresh,r.Proposal.Table),"additional_default_native_postscan");
        return fresh!;
    }
}
