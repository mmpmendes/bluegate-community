using System.Globalization;
using Npgsql;
using NpgsqlTypes;

namespace DbCompare.PostgreSql;

// Native observation for the additional CHECK comparison draft.
// This is not a table-safety/owner/lock proof and cannot authorize execution.
// The product catalog caller stays gated until native validation.
internal static class PostgreSqlCheckComparisonObservation
{
    internal sealed record Candidate(string Schema,string Table,string Constraint,string Column,string Operator,int Literal);
    internal sealed record Observation(string Schema,string Table,string Constraint,string Column,string CanonicalColumn,
        string Operator,string? Expression,string Definition,bool Environment,bool ConstraintShape,bool ColumnShape,
        bool NativeOperatorAndFunction,bool PrimitiveTree,bool Dependencies);

    internal static Candidate? Prove(Observation o)
    {
        if(!o.Environment||!o.ConstraintShape||!o.ColumnShape||!o.NativeOperatorAndFunction||!o.PrimitiveTree||!o.Dependencies||
            string.IsNullOrEmpty(o.Schema)||string.IsNullOrEmpty(o.Table)||string.IsNullOrEmpty(o.Constraint)||string.IsNullOrEmpty(o.Column)||
            o.Operator is not ("<=" or "=")||o.Expression is null)return null;
        var quoted="\""+o.Column.Replace("\"","\"\"")+"\"";
        if(o.CanonicalColumn!=o.Column&&o.CanonicalColumn!=quoted)return null;
        var prefix=o.CanonicalColumn+" "+o.Operator+" ";
        if(!o.Expression.StartsWith(prefix,StringComparison.Ordinal)||o.Definition!="CHECK ("+o.Expression+")")return null;
        var literal=o.Expression[prefix.Length..];
        if(!int.TryParse(literal,NumberStyles.None,CultureInfo.InvariantCulture,out var number)||number<0||
            number.ToString(CultureInfo.InvariantCulture)!=literal)return null;
        return new(o.Schema,o.Table,o.Constraint,o.Column,o.Operator,number);
    }

    // Query a single known constraint OID in an existing transaction. OIDs are
    // verified locally and are deliberately not compared across databases.
    // Missing privileges, wrong version/path or incomplete proof never yields a
    // candidate. The single-object method is used by the isolated native lab.
    private const string ObservationSqlBase="""
SELECT n.nspname,t.relname,c.conname,a.attname,pg_catalog.quote_ident(a.attname),o.oprname,
 pg_catalog.pg_get_expr(c.conbin,c.conrelid,true),pg_catalog.pg_get_constraintdef(c.oid,true),
 (pg_catalog.current_setting('server_version_num')::int >= 170000 AND pg_catalog.current_setting('server_version_num')::int < 180000
  AND pg_catalog.current_setting('search_path')='pg_catalog'
  AND pg_catalog.has_table_privilege('pg_catalog.pg_constraint','SELECT') AND pg_catalog.has_table_privilege('pg_catalog.pg_class','SELECT')
  AND pg_catalog.has_table_privilege('pg_catalog.pg_namespace','SELECT') AND pg_catalog.has_table_privilege('pg_catalog.pg_attribute','SELECT')
  AND pg_catalog.has_table_privilege('pg_catalog.pg_operator','SELECT') AND pg_catalog.has_table_privilege('pg_catalog.pg_proc','SELECT')
  AND pg_catalog.has_table_privilege('pg_catalog.pg_language','SELECT')
  AND pg_catalog.has_table_privilege('pg_catalog.pg_depend','SELECT') AND pg_catalog.has_table_privilege('pg_catalog.pg_description','SELECT')
  AND pg_catalog.has_table_privilege('pg_catalog.pg_seclabel','SELECT')),
 (c.contype='c' AND c.convalidated AND c.conislocal AND c.coninhcount=0 AND c.conparentid=0 AND NOT c.connoinherit
  AND NOT c.condeferrable AND NOT c.condeferred AND c.connamespace=t.relnamespace AND pg_catalog.cardinality(c.conkey)=1),
 (a.attnum>0 AND NOT a.attisdropped AND a.atttypid='pg_catalog.int4'::regtype AND a.atttypmod=-1),
 (o.oprnamespace='pg_catalog'::regnamespace AND o.oprleft='pg_catalog.int4'::regtype AND o.oprright='pg_catalog.int4'::regtype
  AND o.oprresult='pg_catalog.bool'::regtype AND p.pronamespace='pg_catalog'::regnamespace AND p.prorettype='pg_catalog.bool'::regtype
  AND p.pronargs=2 AND p.proargtypes='23 23'::oidvector AND p.prokind='f' AND NOT p.proretset AND p.proisstrict AND p.provolatile='i'
  AND NOT p.prosecdef AND p.provariadic=0 AND p.proconfig IS NULL AND l.lanname='internal'
  AND p.proname=CASE o.oprname WHEN '<=' THEN 'int4le' WHEN '=' THEN 'int4eq' END
  AND p.prosrc=CASE o.oprname WHEN '<=' THEN 'int4le' WHEN '=' THEN 'int4eq' END
  AND ((o.oprname='<=' AND o.oid='pg_catalog.<=(integer,integer)'::regoperator AND p.oid='pg_catalog.int4le(integer,integer)'::regprocedure)
    OR (o.oprname='=' AND o.oid='pg_catalog.=(integer,integer)'::regoperator AND p.oid='pg_catalog.int4eq(integer,integer)'::regprocedure))),
 (pg_catalog.strpos(c.conbin::text,'{OPEXPR :opno '||o.oid||' :opfuncid '||p.oid||' :opresulttype 16 ')=1
  AND pg_catalog.length(c.conbin::text)-pg_catalog.length(pg_catalog.replace(c.conbin::text,'{',''))=3
  AND pg_catalog.strpos(c.conbin::text,'{VAR :varno 1 :varattno '||a.attnum||' :vartype 23 :vartypmod -1 :varcollid 0 ')>0
  AND pg_catalog.strpos(c.conbin::text,'{CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false ')>0),
 (NOT EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.refclassid='pg_catalog.pg_constraint'::regclass AND d.refobjid=c.oid)
  AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.classid='pg_catalog.pg_constraint'::regclass AND d.objid=c.oid
    AND NOT (d.objsubid=0 AND d.refclassid='pg_catalog.pg_class'::regclass AND d.refobjid=t.oid AND d.refobjsubid IN (0,a.attnum) AND d.deptype IN ('a','n')))
  AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_description d WHERE d.classoid='pg_catalog.pg_constraint'::regclass AND d.objoid=c.oid)
  AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_seclabel d WHERE d.classoid='pg_catalog.pg_constraint'::regclass AND d.objoid=c.oid))
FROM pg_catalog.pg_constraint c JOIN pg_catalog.pg_class t ON t.oid=c.conrelid
JOIN pg_catalog.pg_namespace n ON n.oid=t.relnamespace
JOIN pg_catalog.pg_attribute a ON a.attrelid=t.oid AND a.attnum=c.conkey[1]
JOIN pg_catalog.pg_operator o ON o.oprname IN ('<=','=')
JOIN pg_catalog.pg_proc p ON p.oid=o.oprcode
JOIN pg_catalog.pg_language l ON l.oid=p.prolang
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_'
 AND pg_catalog.strpos(c.conbin::text,'{OPEXPR :opno '||o.oid||' :opfuncid '||p.oid||' :opresulttype 16 ')=1
""";
    internal const string CatalogObservationSql=ObservationSqlBase;
    internal const string ObservationSql=ObservationSqlBase+" AND c.oid=@constraint_oid";

    // Set-based catalog observation; no per-object network round-trip. A
    // duplicate observation is left for the catalog caller to reject.
    internal static async Task<IReadOnlyList<Observation>> ObserveCatalog(NpgsqlConnection connection,NpgsqlTransaction transaction,CancellationToken token)
    {
        await using var command=connection.CreateCommand();command.Transaction=transaction;command.CommandTimeout=45;command.CommandText=ObservationSqlBase;
        await using var reader=await command.ExecuteReaderAsync(token);
        var observations=new List<Observation>();
        while(await reader.ReadAsync(token))observations.Add(Read(reader));
        return observations;
    }
    private static Observation Read(NpgsqlDataReader reader)=>new(reader.GetString(0),reader.GetString(1),reader.GetString(2),reader.GetString(3),reader.GetString(4),reader.GetString(5),
        reader.IsDBNull(6)?null:reader.GetString(6),reader.GetString(7),reader.GetBoolean(8),reader.GetBoolean(9),reader.GetBoolean(10),
        reader.GetBoolean(11),reader.GetBoolean(12),reader.GetBoolean(13));

    internal static async Task<Candidate?> Observe(NpgsqlConnection connection,NpgsqlTransaction transaction,uint constraintOid,CancellationToken token)
    {
        await using var command=connection.CreateCommand();command.Transaction=transaction;command.CommandTimeout=45;command.CommandText=ObservationSql;
        command.Parameters.AddWithValue("constraint_oid",NpgsqlDbType.Oid,constraintOid);
        await using var reader=await command.ExecuteReaderAsync(token);
        if(!await reader.ReadAsync(token))return null;
        var raw=Read(reader);
        var proof=Prove(raw);
        return await reader.ReadAsync(token)?null:proof;
    }
}
