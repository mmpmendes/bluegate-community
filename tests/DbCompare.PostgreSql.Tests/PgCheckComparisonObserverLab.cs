using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;
using NpgsqlTypes;

// Test assembly only. Never exposed as a Web route, production writer or catalog marker.
internal static class PgCheckComparisonObserverLab
{
    const string Schema="p0_check_observer";
    const string OidSql="SELECT c.oid FROM pg_catalog.pg_constraint c JOIN pg_catalog.pg_namespace n ON n.oid=c.connamespace WHERE n.nspname='p0_check_observer' AND c.conname=@name";
    sealed record Request(string Phase,string Source,string Target);
    sealed record Reply(string[] Checks);
    public static async Task<int> Run()
    {
        string stage="input"; string? invariant=null;
        try
        {
            var input=await Console.In.ReadLineAsync();
            if(input is null||input.Length>32768)throw new InvalidOperationException();
            var req=JsonSerializer.Deserialize<Request>(input,ModelJson.Options)??throw new InvalidOperationException();
            if(req.Phase is not ("normal" or "permission"))throw new InvalidOperationException();
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var token=timeout.Token;
            var sb=Local(req.Source);var tb=Local(req.Target);
            if(sb.Port==tb.Port)throw new InvalidOperationException();
            await using var a=new NpgsqlConnection(sb.ConnectionString);await using var b=new NpgsqlConnection(tb.ConnectionString);
            stage="open";await a.OpenAsync(token);await b.OpenAsync(token);
            if(req.Phase=="permission")
            {
                stage="handshake";Console.WriteLine("CHECK_OBSERVER_CONNECTIONS_OPEN");await Console.Out.FlushAsync(token);
                if(await Console.In.ReadLineAsync(token)!="CHECK_OBSERVER_PRIVILEGE_REVOKED")throw new InvalidOperationException();
            }
            stage="transactions";await using var at=await a.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            await using var bt=await b.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            await Execute(a,at,"SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog",token);
            await Execute(b,bt,"SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog",token);
            var checks=new List<string>();
            void Check(bool ok,string label){if(!ok){invariant=label;throw new InvalidOperationException();}checks.Add(label);}
            stage="identity";
            Check(await Scalar(a,at,"SHOW transaction_read_only",token)=="on"&&await Scalar(b,bt,"SHOW transaction_read_only",token)=="on","both transactions read only");
            Check(await Scalar(a,at,"SHOW search_path",token)=="pg_catalog"&&await Scalar(b,bt,"SHOW search_path",token)=="pg_catalog","canonical search path");
            const string identity="SELECT system_identifier::text||':'||current_database() FROM pg_catalog.pg_control_system()";
            var x=await Scalar(a,at,identity,token);var y=await Scalar(b,bt,identity,token);
            Check(x is not null&&y is not null&&x.EndsWith(":dbcmp",StringComparison.Ordinal)&&y.EndsWith(":dbcmp",StringComparison.Ordinal)&&x!=y,"distinct physical fixture databases");
            if(req.Phase=="permission")
            {
                stage="effective_permission";
                Check(await Scalar(b,bt,"SELECT pg_catalog.has_table_privilege('pg_catalog.pg_operator','SELECT')::text",token)=="false","reader permission genuinely denied");
                var oid=await Oid(b,bt,"ck_le",token);Check(oid!=0,"denied selected native constraint exists");
                stage="permission_observation";bool refused;
                try{refused=await PostgreSqlCheckComparisonObservation.Observe(b,bt,oid,token) is null;}
                catch(PostgresException e) when(e.SqlState=="42501"){refused=true;}
                Check(refused,"actual observer refuses denied catalog");
            }
            else
            {
                stage="positive";
                foreach(var (db,tx,side) in new[]{(a,at,"source"),(b,bt,"target")})
                {
                    foreach(var (name,table,column,op,proc) in new[]{("ck_le","le_case","id","<=","int4le"),("ck_eq","eq_case","Quoted id","=","int4eq")})
                    {
                        stage="positive_oid";
                        var oid=await Oid(db,tx,name,token);
                        var expected=new PostgreSqlCheckComparisonObservation.Candidate(Schema,table,name,column,op,1);
                        stage="positive_observer";
                        Check(oid!=0&&await PostgreSqlCheckComparisonObservation.Observe(db,tx,oid,token)==expected,side+" exact candidate "+name);
                        stage="positive_native";
                        Check(await Native(db,tx,oid,op,proc,token),side+" native function/operator/tree/dependencies "+name);
                    }
                }
                stage="negative";
                foreach(var name in new[]{"ck_reverse_le","ck_reverse_eq","ck_custom_op","ck_expression","ck_cast","ck_bigint","ck_negative","ck_notvalid","ck_noinherit","ck_commented"})
                {
                    var oid=await Oid(a,at,name,token);
                    Check(oid!=0&&await PostgreSqlCheckComparisonObservation.Observe(a,at,oid,token) is null,"refuses actual "+name);
                }
                Check(await PostgreSqlCheckComparisonObservation.Observe(a,at,0,token) is null,"refuses absent constraint OID");
                await Execute(a,at,"SET LOCAL search_path TO public,pg_catalog",token);
                Check(await Scalar(a,at,"SHOW search_path",token)!="pg_catalog"&&await PostgreSqlCheckComparisonObservation.Observe(a,at,await Oid(a,at,"ck_le",token),token) is null,"refuses noncanonical path");
            }
            stage="rollback";await at.RollbackAsync(token);await bt.RollbackAsync(token);
            Console.WriteLine(ModelJson.Serialize(new Reply(checks.ToArray())));return 0;
        }
        catch(Exception e)
        {
            var state=e is PostgresException pg&&pg.SqlState.Length==5&&pg.SqlState.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'Z')?pg.SqlState:"none";
            Console.Error.WriteLine("CHECK observer fixture failed; stage="+stage+"; invariant="+(invariant??"none")+"; error="+e.GetType().Name+"; sqlstate="+state);return 1;
        }
    }
    static NpgsqlConnectionStringBuilder Local(string raw)
    {
        var b=new NpgsqlConnectionStringBuilder(raw){Pooling=false};
        if(b.Host!="127.0.0.1"||b.Database!="dbcmp"||b.Username!="dbcmp_reader"||b.Port<1024||b.SslMode!=SslMode.Disable)throw new InvalidOperationException();
        return b;
    }
    static async Task Execute(NpgsqlConnection db,NpgsqlTransaction tx,string sql,CancellationToken token)
    {await using var c=db.CreateCommand();c.Transaction=tx;c.CommandTimeout=10;c.CommandText=sql;await c.ExecuteNonQueryAsync(token);}
    static async Task<string?> Scalar(NpgsqlConnection db,NpgsqlTransaction tx,string sql,CancellationToken token)
    {await using var c=db.CreateCommand();c.Transaction=tx;c.CommandTimeout=10;c.CommandText=sql;return Convert.ToString(await c.ExecuteScalarAsync(token),System.Globalization.CultureInfo.InvariantCulture);}
    static async Task<uint> Oid(NpgsqlConnection db,NpgsqlTransaction tx,string name,CancellationToken token)
    {await using var c=db.CreateCommand();c.Transaction=tx;c.CommandTimeout=10;c.CommandText=OidSql;c.Parameters.AddWithValue("name",name);
        await using var r=await c.ExecuteReaderAsync(token);if(!await r.ReadAsync(token))return 0;var oid=r.GetFieldValue<uint>(0);return await r.ReadAsync(token)?0:oid;}
    static async Task<bool> Native(NpgsqlConnection db,NpgsqlTransaction tx,uint oid,string op,string proc,CancellationToken token)
    {
        // Independent expected operator and function names from fixed native
        // catalog identities, plus the stock internal implementation. A textual
        // pretty-print or a similarly named user operator cannot satisfy this.
        await using var cmd=db.CreateCommand();cmd.Transaction=tx;cmd.CommandTimeout=10;
        cmd.CommandText="""
SELECT c.conbin::text,o.oid::bigint,p.oid::bigint,a.attnum,
 (c.convalidated AND c.conislocal AND c.coninhcount=0 AND c.conparentid=0
 AND NOT c.connoinherit AND NOT c.condeferrable AND NOT c.condeferred AND cardinality(c.conkey)=1
 AND a.atttypid='pg_catalog.int4'::regtype AND a.atttypmod=-1 AND NOT a.attisdropped
 AND o.oprnamespace='pg_catalog'::regnamespace AND o.oprleft='pg_catalog.int4'::regtype
 AND o.oprright='pg_catalog.int4'::regtype AND o.oprresult='pg_catalog.bool'::regtype
 AND p.pronamespace='pg_catalog'::regnamespace AND p.prorettype='pg_catalog.bool'::regtype
 AND p.pronargs=2 AND p.proargtypes='23 23'::oidvector AND p.prokind='f' AND NOT p.proretset
 AND p.proisstrict AND p.provolatile='i' AND NOT p.prosecdef AND p.provariadic=0 AND p.proconfig IS NULL
 AND l.lanname='internal' AND p.prosrc=@proc AND p.proname=@proc
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.refclassid='pg_catalog.pg_constraint'::regclass AND d.refobjid=c.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.classid='pg_catalog.pg_constraint'::regclass AND d.objid=c.oid
 AND NOT (d.objsubid=0 AND d.refclassid='pg_catalog.pg_class'::regclass AND d.refobjid=c.conrelid AND d.refobjsubid IN(0,a.attnum) AND d.deptype IN('a','n'))))
FROM pg_catalog.pg_constraint c JOIN pg_catalog.pg_attribute a ON a.attrelid=c.conrelid AND a.attnum=c.conkey[1]
JOIN pg_catalog.pg_operator o ON o.oid=(@operator_signature)::pg_catalog.regoperator
JOIN pg_catalog.pg_proc p ON p.oid=o.oprcode AND p.oid=(@function_signature)::pg_catalog.regprocedure
JOIN pg_catalog.pg_language l ON l.oid=p.prolang WHERE c.oid=@oid
""";
        cmd.Parameters.AddWithValue("oid",NpgsqlDbType.Oid,oid);cmd.Parameters.AddWithValue("proc",proc);
        cmd.Parameters.AddWithValue("operator_signature","pg_catalog."+op+"(integer,integer)");
        cmd.Parameters.AddWithValue("function_signature","pg_catalog."+proc+"(integer,integer)");
        await using var r=await cmd.ExecuteReaderAsync(token);
        if(!await r.ReadAsync(token)||!r.GetBoolean(4))return false;
        var tree=r.GetString(0);var operatorOid=r.GetInt64(1);var functionOid=r.GetInt64(2);var att=r.GetInt16(3);
        var nodes=Regex.Matches(tree,@"\{([A-Z]+)\b").Select(m=>m.Groups[1].Value).ToArray();
        return nodes.SequenceEqual(new[]{"OPEXPR","VAR","CONST"})
            &&tree.StartsWith("{OPEXPR :opno "+operatorOid+" :opfuncid "+functionOid+" :opresulttype 16 ",StringComparison.Ordinal)
            &&tree.Contains("{VAR :varno 1 :varattno "+att+" :vartype 23 :vartypmod -1 :varcollid 0 ",StringComparison.Ordinal)
            &&tree.Contains("{CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false ",StringComparison.Ordinal)
            &&!await r.ReadAsync(token);
    }
}
