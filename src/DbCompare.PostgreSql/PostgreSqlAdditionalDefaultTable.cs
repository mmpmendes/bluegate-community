using System.Collections.Immutable;
using System.Text;
using DbCompare.Core;
using Npgsql;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;
using X=DbCompare.PostgreSql.PostgreSqlAdditionalDefaultLiteral;
using L=DbCompare.PostgreSql.PostgreSqlBroadDefaultLiteral;

namespace DbCompare.PostgreSql;
public sealed partial class PostgreSqlAdapter
{
    internal static bool AdditionalDefaultNativeQualified=>false;
    internal sealed record DefaultColumn(AdditionalAppendColumn Column,L.NativeDefault? Current,string? Sql,string? BinaryHex,L.NativeMissing Historical,L.Missing Missing,string Digest);
    internal sealed record AdditionalDefaultTable(AdditionalAppendScope Scope,ImmutableArray<DefaultColumn> Columns,string Logical,string Permissions,string Raw,string Digest);
    internal sealed record AdditionalDefaultRows(S.RowWitness Witness,ImmutableArray<ImmutableArray<NativeScalarValue>> Values,string Digest);
    private static void RequireAdditionalDefault(bool ok,string code)
    {if(!ok)throw new PlanBlockedException(code,"Exact native additional DEFAULT proof required. Recompare.");}
    private static async Task<string> AdditionalDefaultRawDigest(NpgsqlConnection db,NpgsqlTransaction tx,AdditionalAppendScope native,int originalColumnCount,bool normalizeNew,ImmutableArray<DefaultColumn> defaults,CancellationToken ct)
    {
        var count=0;long bytes=0;var hashes=new List<string>();
        var created=Array.Empty<long>();
        var normalizedDefaults=defaults.Where(x=>x.Current is not null&&normalizeNew&&x.Column.Ordinal>originalColumnCount)
            .Select(x=>x.Current!.Oid).ToArray();
        const string allToast="""
SELECT to_jsonb(c)::text FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
WHERE n.nspname='pg_toast' AND NOT(c.oid::bigint=ANY(@tables)) AND (EXISTS(
 SELECT 1 FROM pg_class p JOIN pg_namespace own ON own.oid=p.relnamespace WHERE p.reltoastrelid=c.oid AND own.nspname NOT IN('pg_catalog','information_schema') AND own.nspname !~ '^pg_')
 OR EXISTS(SELECT 1 FROM pg_index i JOIN pg_class p ON p.reltoastrelid=i.indrelid JOIN pg_namespace own ON own.oid=p.relnamespace WHERE i.indexrelid=c.oid AND own.nspname NOT IN('pg_catalog','information_schema') AND own.nspname !~ '^pg_'))
""";
        var allToastAttributes=allToast.Replace("SELECT to_jsonb(c)::text FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace","SELECT to_jsonb(a)::text FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid JOIN pg_namespace n ON n.oid=c.relnamespace",StringComparison.Ordinal);
        foreach(var template in RelatedSchemaRawQueries.Append("SELECT to_jsonb(p)::text FROM pg_sequence p").Append(allToast).Append(allToastAttributes))
        {
            var sql=template switch
            {
                _ when template.StartsWith("SELECT to_jsonb(c)::text FROM pg_class c JOIN pg_namespace",StringComparison.Ordinal)&&template!=allToast
                    =>template.Replace("to_jsonb(c)::text","(CASE WHEN c.oid::bigint=@selected THEN to_jsonb(c)-'relnatts' ELSE to_jsonb(c) END)::text",StringComparison.Ordinal),
                _ when template.StartsWith("SELECT to_jsonb(a)::text FROM pg_attribute a JOIN pg_class",StringComparison.Ordinal)&&template!=allToastAttributes
                    =>template+" AND NOT(a.attrelid::bigint=@selected AND a.attnum>@original)",
                "SELECT to_jsonb(a)::text FROM pg_attrdef a"=>"SELECT to_jsonb(a)::text FROM pg_attrdef a WHERE NOT(a.oid::bigint=ANY(@defaults))",
                _ when template.StartsWith("SELECT to_jsonb(d)::text FROM pg_depend d ",StringComparison.Ordinal)
                    =>template[..^1]+" OR (d.classid='pg_attrdef'::regclass AND d.objid::bigint=ANY(@defaults)))",
                _=>template
            };
            await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=20};
            if(sql.Contains("@selected",StringComparison.Ordinal))q.Parameters.AddWithValue("selected",native.RelationOid);
            if(sql.Contains("@defaults",StringComparison.Ordinal))q.Parameters.AddWithValue("defaults",normalizedDefaults);
            if(sql.Contains("@original",StringComparison.Ordinal))q.Parameters.AddWithValue("original",originalColumnCount);
            if(sql.Contains("@namespace",StringComparison.Ordinal))q.Parameters.AddWithValue("namespace",0L);
            if(sql.Contains("@tables",StringComparison.Ordinal))q.Parameters.AddWithValue("tables",created);
            if(sql.Contains("@types",StringComparison.Ordinal))q.Parameters.AddWithValue("types",Array.Empty<long>());
            if(sql.Contains("@constraints",StringComparison.Ordinal))q.Parameters.AddWithValue("constraints",Array.Empty<long>());
            if(sql.Contains("@triggers",StringComparison.Ordinal))q.Parameters.AddWithValue("triggers",Array.Empty<long>());
            var rows=new List<string>();await using var r=await q.ExecuteReaderAsync(ct);
            while(await r.ReadAsync(ct))
            {
                RequireAdditionalDefault(!r.IsDBNull(0)&&++count<=65536,"pg_additional_default_raw_scope");
                var value=r.GetString(0);bytes+=Encoding.UTF8.GetByteCount(value);
                RequireAdditionalDefault(bytes<=16*1024*1024,"pg_additional_default_raw_scope");rows.Add(ModelJson.Hash(value));
            }
            hashes.Add(ModelJson.Hash(ModelJson.Serialize(rows.Order(StringComparer.Ordinal).ToArray())));
        }
        return ModelJson.Hash(ModelJson.Serialize(hashes));
    }


    internal static async Task<AdditionalDefaultTable?> ReadAdditionalDefaultTable(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,CatalogSnapshot catalog,
        int? originalCount,bool normalizeNew,CancellationToken ct)
    {
        var scope=await ObserveAdditionalScope(db,tx,table,true,ct);if(scope is null)return null;
        var original=originalCount??scope.Columns.Length;
        if(original<1||original>scope.Columns.Length||scope.Columns.Length-original>64)return null;
        var schema=new ObjectKey(ObjectKind.Schema,table.Schema,table.Schema);var tp=new ObjectKey(ObjectKind.Permission,table.Schema,"Table:"+table.Name);
        var sp=new ObjectKey(ObjectKind.Permission,table.Schema,"Schema:"+table.Schema);
        var owner=scope.Environment.Owner;var objects=catalog.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        if(!objects.TryGetValue(table.Id,out var tr)||!tr.Supported||Parse<TableDef>(tr.Definition)!=new TableDef("r","p",false,false,false,null,null,null,"heap",null,"d",false)||
           !objects.TryGetValue(schema.Id,out var sr)||!sr.Supported||!objects.TryGetValue(tp.Id,out var tpr)||!objects.TryGetValue(sp.Id,out var spr)||
           Parse<PermissionDef>(tpr.Definition)!=new PermissionDef("Table",owner,null)||Parse<PermissionDef>(spr.Definition)!=new PermissionDef("Schema",owner,null)||
           SafeTypeEnvironment(catalog) is not {ServerVersionNum:170012,HasActiveEventTriggers:false}||OwnerRole(catalog,owner) is not {} role)return null;
        var children=catalog.Objects.Where(o=>o.Key.Schema==table.Schema&&o.Key.Parent==table.Name).ToArray();
        if(children.Length!=scope.Columns.Length||children.Any(o=>o.Key.Kind!=ObjectKind.Column||!o.Supported||!o.Dependencies.SequenceEqual([table.Id])))return null;
        var ids=children.Select(o=>o.Id).Append(table.Id).ToHashSet(StringComparer.Ordinal);
        if(catalog.Objects.Any(o=>!ids.Contains(o.Id)&&o.Id!=tp.Id&&o.Dependencies.Any(ids.Contains)))return null;
        var cols=ImmutableArray.CreateBuilder<DefaultColumn>();
        foreach(var c in scope.Columns)
        {
            if(!objects.TryGetValue(c.Key.Id,out var obj))return null;var def=Parse<ColumnDef>(obj.Definition);
            DefaultColumn observed;
            if(c.Extra is not null)
            {
                var a=await ObserveAdditionalDefaultColumn(db,tx,c.Key,c.Native,ct);
                if(a is null||a.TableOid!=scope.RelationOid||a.Ordinal!=c.Ordinal||a.Nullable!=c.Nullable||a.AttributeVersion!=c.AttributeVersion||
                    X.DecodeMissing(c.Native,a.Historical) is not {} missing)return null;
                observed=new(c,a.Current?.Native,a.Current?.Value.Sql,a.Current?.Value.BinaryHex,a.Historical,missing,a.Digest);
            }
            else
            {
                var a=await ObserveBroadDefaultColumn(db,tx,c.Key,c.Native,ct);
                if(a is null||a.TableOid!=scope.RelationOid||a.Ordinal!=c.Ordinal||a.Nullable!=c.Nullable||a.AttributeVersion!=c.AttributeVersion||
                    L.DecodeMissing(c.Native,a.Historical) is not {} missing)return null;
                observed=new(c,a.Current?.Native,a.Current?.Value.Sql,a.Current?.Value.BinaryHex,a.Historical,missing,a.Digest);
            }
            if(def!=new ColumnDef(c.Ordinal,c.Canonical,"pg_catalog",!c.Nullable,observed.Current?.DeparsedExpression,"","",null,null,false,
                c.Native.Native.Storage,c.Native.Native.Storage,"",-1,null,true,0))return null;
            cols.Add(observed);
        }
        var defaults=cols.ToImmutable();var raw=await AdditionalDefaultRawDigest(db,tx,scope,original,normalizeNew,defaults,ct);
        var logical=ModelJson.Hash(ModelJson.Serialize(new{tr.Definition,Schema=sr.Definition}));
        var perms=ModelJson.Hash(ModelJson.Serialize(new{Table=tpr.Definition,Schema=spr.Definition,role}));
        var digest=ModelJson.Hash(ModelJson.Serialize(new{scope,defaults,catalog.Fingerprint,raw,logical,perms}));
        return new(scope,defaults,logical,perms,raw,digest);
    }
    internal static async Task<AdditionalDefaultRows?> ReadAdditionalDefaultRows(NpgsqlConnection db,NpgsqlTransaction tx,AdditionalDefaultTable table,CancellationToken ct)
    {
        if(!ReferenceEquals(tx.Connection,db))return null;
        var fields=table.Scope.Columns.Select(c=>c.SendSql+"("+Q(c.Key.Name)+")");
        var rows=ImmutableArray.CreateBuilder<ImmutableArray<NativeScalarValue>>();long bytes=0;
        await using var q=new NpgsqlCommand("SELECT "+string.Join(", ",fields)+" FROM ONLY "+Name(table.Scope.Table)+" LIMIT 10001",db,tx){CommandTimeout=45};
        await using var reader=await q.ExecuteReaderAsync(ct);
        while(await reader.ReadAsync(ct))
        {
            if(rows.Count==10000)return null;var cells=ImmutableArray.CreateBuilder<NativeScalarValue>(table.Scope.Columns.Length);
            for(int i=0;i<table.Scope.Columns.Length;i++)
            {
                if(reader.IsDBNull(i)){cells.Add(NativeScalarValue.Null);bytes+=5;}
                else{var v=reader.GetFieldValue<byte[]>(i);bytes+=v.Length+5L;cells.Add(NativeScalarValue.NativeBytes(v.ToImmutableArray()));}
                if(bytes>16*1024*1024)return null;
            }
            rows.Add(cells.ToImmutable());
        }
        var observed=rows.ToImmutable();var witness=S.Capture(AdditionalAppendProjection(table.Scope),observed);
        return new(witness,observed,ModelJson.Hash(ModelJson.Serialize(new{table.Digest,witness})));
    }
}
