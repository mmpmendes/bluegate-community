using System.Collections.Immutable;
using System.Globalization;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

// Native metadata, scoped strictly to the one reviewed table. This is not
// an assertion that historical data is equal across independent databases.
public sealed record PostgreSqlAddDefaultColumnHistory(string Name,int Position,bool NotNull,string? Default,bool HasMissing,int? MissingLiteral);
public sealed record PostgreSqlAddDefaultHistory(long TableOid,string Owner,ImmutableArray<PostgreSqlAddDefaultColumnHistory> Columns);
public sealed record PostgreSqlAddDefaultHistoryProof(PostgreSqlAddDefaultHistory Source,PostgreSqlAddDefaultHistory Target);

public sealed partial class PostgreSqlAdapter
{
    // Invoked only for the selected ADD DEFAULT in a caller-owned transaction.
    // No global catalog evidence change: unrelated DDL keeps existing behavior.
    public static Task<PostgreSqlAddDefaultHistory?> ObserveAddDefaultHistory(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,CancellationToken token)
        =>ReadAddDefaultHistory(db,tx,table,false,token);
    // Fresh read-only connection behind the writer lock: raw absence only.
    public static Task<PostgreSqlAddDefaultHistory?> ObserveAddDefaultHistoryWithoutDefaults(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,CancellationToken token)
        =>ReadAddDefaultHistory(db,tx,table,true,token);
    private static async Task<PostgreSqlAddDefaultHistory?> ReadAddDefaultHistory(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,bool rawAbsence,CancellationToken token)
    {
        if(table.Kind!=ObjectKind.Table||table.Parent is not null)return null;
        await using(var gate=db.CreateCommand())
        {
            gate.Transaction=tx;gate.CommandTimeout=30;gate.CommandText="""
SELECT pg_catalog.current_setting('server_version_num')::int BETWEEN 170000 AND 179999
 AND pg_catalog.has_table_privilege('pg_catalog.pg_class','SELECT')
 AND pg_catalog.has_table_privilege('pg_catalog.pg_namespace','SELECT')
 AND pg_catalog.has_table_privilege('pg_catalog.pg_attribute','SELECT')
 AND pg_catalog.has_table_privilege('pg_catalog.pg_attrdef','SELECT')
 AND pg_catalog.has_table_privilege('pg_catalog.pg_am','SELECT')
 AND pg_catalog.has_table_privilege('pg_catalog.pg_inherits','SELECT')
""";
            if(await gate.ExecuteScalarAsync(token) is not true)return null;
        }
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;
        q.CommandText="""
SELECT t.oid::bigint,pg_catalog.pg_get_userbyid(t.relowner),t.relnatts::int,
 a.attname,a.attnum::int,a.attnotnull,pg_catalog.pg_get_expr(d.adbin,d.adrelid,true),a.atthasmissing,a.attmissingval::text,
 (NOT a.attisdropped AND a.atttypid='pg_catalog.int4'::regtype AND a.atttypmod=-1 AND a.attndims=0 AND a.attidentity='' AND a.attgenerated='' AND a.attislocal AND a.attinhcount=0)
FROM pg_catalog.pg_class t JOIN pg_catalog.pg_namespace n ON n.oid=t.relnamespace JOIN pg_catalog.pg_am am ON am.oid=t.relam
 JOIN pg_catalog.pg_attribute a ON a.attrelid=t.oid AND a.attnum>0
 LEFT JOIN pg_catalog.pg_attrdef d ON d.adrelid=t.oid AND d.adnum=a.attnum
WHERE n.nspname=@schema AND t.relname=@name AND t.relkind='r' AND t.relpersistence='p' AND am.amname='heap'
 AND NOT t.relispartition AND NOT t.relrowsecurity AND NOT t.relforcerowsecurity AND NOT t.relhasrules AND NOT t.relhastriggers
 AND t.reloptions IS NULL AND t.reltablespace=0 AND t.relreplident='d'
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_inherits i WHERE i.inhrelid=t.oid OR i.inhparent=t.oid)
ORDER BY a.attnum
""";
        if(rawAbsence)q.CommandText=q.CommandText.Replace("pg_catalog.pg_get_expr(d.adbin,d.adrelid,true)","d.adbin::text",StringComparison.Ordinal);
        q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("name",table.Name);
        await using var r=await q.ExecuteReaderAsync(token);
        long oid=0;string? owner=null;int count=0;var cols=ImmutableArray.CreateBuilder<PostgreSqlAddDefaultColumnHistory>();
        while(await r.ReadAsync(token))
        {
            var rowOid=r.GetInt64(0);var rowOwner=r.GetString(1);var rowCount=r.GetInt32(2);
            if(oid==0){oid=rowOid;owner=rowOwner;count=rowCount;}
            if(oid!=rowOid||owner!=rowOwner||count!=rowCount||!r.GetBoolean(9))return null;
            if(rawAbsence&&!r.IsDBNull(6))return null;
            var raw=r.IsDBNull(8)?null:r.GetString(8);var present=r.GetBoolean(7);
            if(!TryAddDefaultMissingLiteral(present,raw,out var missing))return null;
            cols.Add(new(r.GetString(3),r.GetInt32(4),r.GetBoolean(5),r.IsDBNull(6)?null:r.GetString(6),present,missing));
        }
        if(oid<=0||string.IsNullOrEmpty(owner)||count<1||count!=cols.Count)return null;
        var result=new PostgreSqlAddDefaultHistory(oid,owner,cols.ToImmutable());return ValidAddDefaultHistory(result)?result:null;
    }

    internal static bool TryAddDefaultMissingLiteral(bool present,string? raw,out int? missing)
    {
        missing=null;
        if(!present)return raw is null;
        if(raw is null||raw.Length<3||raw[0]!='{'||raw[^1]!='}'||!int.TryParse(raw[1..^1],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var number)||raw!="{"+number.ToString(CultureInfo.InvariantCulture)+"}")return false;
        missing=number;return true;
    }
    private static bool ValidAddDefaultHistory(PostgreSqlAddDefaultHistory? h)=>h is {TableOid:>0}&&!string.IsNullOrEmpty(h.Owner)&&!h.Columns.IsDefaultOrEmpty&&
        h.Columns.Select(c=>c.Name).Distinct(StringComparer.Ordinal).Count()==h.Columns.Length&&h.Columns.Select((c,i)=>!string.IsNullOrEmpty(c.Name)&&c.Position==i+1&&c.HasMissing==c.MissingLiteral.HasValue).All(x=>x);
    public static bool SameAddDefaultHistory(PostgreSqlAddDefaultHistory? a,PostgreSqlAddDefaultHistory? b)=>ValidAddDefaultHistory(a)&&ValidAddDefaultHistory(b)&&a!.TableOid==b!.TableOid&&a.Owner==b.Owner&&a.Columns.SequenceEqual(b.Columns);
    public static PostgreSqlAddDefaultHistoryProof? PrepareAddDefaultHistoryProof(PostgreSqlAddDefaultHistory? source,PostgreSqlAddDefaultHistory? target,string column,int literal,string owner)
    {
        if(literal<0||column.Length==0||!ValidAddDefaultHistory(source)||!ValidAddDefaultHistory(target)||source!.Owner!=owner||target!.Owner!=owner||source.Columns.Length!=target.Columns.Length+1)return null;
        var selected=source.Columns[^1];
        if(selected.Name!=column||!selected.NotNull||selected.Default!=literal.ToString(CultureInfo.InvariantCulture)||target.Columns.Any(c=>c.Name==column))return null;
        for(int i=0;i<target.Columns.Length;i++)
        {
            var a=source.Columns[i];var b=target.Columns[i];
            // Source/destination are distinct databases and historical missing
            // values may legitimately differ; preserve each, never equate them.
            if(a.Name!=b.Name||a.Position!=b.Position||a.NotNull!=b.NotNull||a.Default is not null||b.Default is not null)return null;
        }
        return new(source,target);
    }
    public static bool MatchesAddDefaultHistoryAfter(PostgreSqlAddDefaultHistoryProof proof,PostgreSqlAddDefaultHistory? after,string column,int literal,string owner)
    {
        if(PrepareAddDefaultHistoryProof(proof.Source,proof.Target,column,literal,owner) is null||!ValidAddDefaultHistory(after)||after!.TableOid!=proof.Target.TableOid||after.Owner!=owner||after.Columns.Length!=proof.Target.Columns.Length+1)return false;
        return after.Columns.Take(proof.Target.Columns.Length).SequenceEqual(proof.Target.Columns)&&after.Columns[^1]==new PostgreSqlAddDefaultColumnHistory(column,after.Columns.Length,true,literal.ToString(CultureInfo.InvariantCulture),true,literal);
    }
}
