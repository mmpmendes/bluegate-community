using System.Collections.Immutable;
using System.Data;
using System.Text.Json;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;
using A=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using W=DbCompare.PostgreSql.PostgreSqlNativeWidening;

internal static class PgAdditionalScalarNativeLab
{
    private sealed record Request(string Source,string Target,string Restore,string Nonce);
    private sealed record Observation(ImmutableArray<A.Column> Columns,ImmutableArray<ImmutableArray<NativeScalarValue>> Rows,A.RowWitness Witness,string Cluster);
    private static void Require(bool yes,string reason){if(!yes)throw new InvalidOperationException(reason);}
    private static readonly string[] Names=["r","d","tz","tz3","i","ids","iym","sentinel"];
    private static readonly string[] Send=["float4send","float8send","timetz_send","timetz_send","interval_send","interval_send","interval_send","int4send"];
    private static async Task<Observation> Read(string connection,string marker,CancellationToken ct)
    {
        var b=new NpgsqlConnectionStringBuilder(connection);
        Require(b.Host=="127.0.0.1"&&b.Database=="dbcmp"&&b.Username=="dbcmp_reader"&&b.Port>0&&!string.IsNullOrEmpty(b.Password)&&string.IsNullOrEmpty(b.Options),"fixed isolated reader");
        b.Pooling=false;b.Timeout=5;await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,tx))await setup.ExecuteNonQueryAsync(ct);
        await using(var cmd=new NpgsqlCommand("SELECT marker FROM ONLY public.bg_compound_marker",db,tx))
        await using(var rr=await cmd.ExecuteReaderAsync(ct))Require(await rr.ReadAsync(ct)&&rr.GetString(0)==marker&&!await rr.ReadAsync(ct),"marker mismatch");
        string cluster;
        await using(var cmd=new NpgsqlCommand("SELECT system_identifier::text FROM pg_control_system() WHERE current_setting('server_version_num')='170012' AND current_setting('server_encoding')='UTF8'",db,tx))
            cluster=(string?)await cmd.ExecuteScalarAsync(ct)??throw new InvalidOperationException("fixed PG17.12 UTF8 witness required");
        var cols=ImmutableArray.CreateBuilder<A.Column>();
        await using(var cmd=new NpgsqlCommand("""
SELECT a.attname,a.attnum::int,a.attnotnull,p.oid::bigint,n.nspname,p.typname,a.atttypmod,format_type(a.atttypid,a.atttypmod),p.typlen,p.typbyval,p.typstorage::text,p.typcollation::bigint,a.attcollation::bigint,
 f.oid::bigint,fn.nspname,f.proname,f.proargtypes[0]::bigint,f.prorettype::bigint,(f.oid<16384 AND f.pronargs=1 AND NOT f.proretset AND f.proisstrict AND f.provolatile IN('i','s')),
 (p.typtype='b' AND p.typisdefined AND p.typbasetype=0 AND p.typelem=0),a.attislocal,a.attinhcount::int,a.attndims::int,to_jsonb(a)::text,to_jsonb(p)::text,to_jsonb(f)::text
FROM pg_attribute a JOIN pg_type p ON p.oid=a.atttypid JOIN pg_namespace n ON n.oid=p.typnamespace
JOIN pg_proc f ON f.oid=p.typsend JOIN pg_namespace fn ON fn.oid=f.pronamespace
JOIN pg_class c ON c.oid=a.attrelid
WHERE a.attrelid='bg_id_scope.bg_additional_scalar'::regclass AND a.attnum>0 AND NOT a.attisdropped AND c.relkind='r' AND NOT c.relrowsecurity AND NOT c.relispartition
ORDER BY a.attnum
""",db,tx))
        await using(var r=await cmd.ExecuteReaderAsync(ct))
        while(await r.ReadAsync(ct))
        {
            int idx=cols.Count;Require(idx<Names.Length&&r.GetString(0)==Names[idx]&&r.GetInt32(1)==idx+1&&r.GetString(15)==Send[idx],"exact fixed ordered catalogue");
            var native=new W.NativeType(checked((uint)r.GetInt64(3)),r.GetString(4),r.GetString(5),r.GetInt32(6),r.GetString(7),r.GetInt16(8),r.GetBoolean(9),r.GetString(10),checked((uint)r.GetInt64(11)),checked((uint)r.GetInt64(12)),null);
            var shape=new T.Observation(native,checked((uint)r.GetInt64(13)),r.GetString(14),r.GetString(15),checked((uint)r.GetInt64(16)),checked((uint)r.GetInt64(17)),r.GetBoolean(18),r.GetBoolean(19),r.GetBoolean(20),r.GetInt32(21),r.GetInt32(22));
            Require(idx==7?T.Describe(shape) is not null:A.Describe(shape) is not null,"native descriptor rejected "+Names[idx]);
            cols.Add(new(new(ObjectKind.Column,"bg_id_scope",Names[idx],"bg_additional_scalar"),idx+1,shape,!r.GetBoolean(2),ModelJson.Hash(ModelJson.Serialize(new[]{r.GetString(23),r.GetString(24),r.GetString(25)}))));
        }
        Require(cols.Count==Names.Length,"complete catalogue");
        var rows=ImmutableArray.CreateBuilder<ImmutableArray<NativeScalarValue>>();
        var projection=string.Join(",",Names.Zip(Send,(n,s)=>"pg_catalog."+s+"("+n+")"));
        await using(var cmd=new NpgsqlCommand("SELECT "+projection+" FROM ONLY bg_id_scope.bg_additional_scalar LIMIT 101",db,tx))
        await using(var r=await cmd.ExecuteReaderAsync(ct))
        while(await r.ReadAsync(ct))
        {
            Require(rows.Count<100,"complete bounded rows");var cells=ImmutableArray.CreateBuilder<NativeScalarValue>();
            for(int i=0;i<Names.Length;i++)cells.Add(r.IsDBNull(i)?NativeScalarValue.Null:NativeScalarValue.NativeBytes(r.GetFieldValue<byte[]>(i).ToImmutableArray()));
            rows.Add(cells.ToImmutable());
        }
        await using(var cmd=new NpgsqlCommand("SELECT count(*) FROM ONLY bg_id_scope.bg_additional_scalar",db,tx))Require((long)(await cmd.ExecuteScalarAsync(ct))! == rows.Count,"exact count");
        var c=cols.ToImmutable();var values=rows.ToImmutable();var witness=A.Capture(c,values);
        await tx.CommitAsync(ct);return new(c,values,witness,cluster);
    }
    internal static async Task<int> Run()
    {
        try
        {
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_ADDITIONAL_SCALAR_NATIVE_ONLY")=="1","dedicated lab selector");
            var req=JsonSerializer.Deserialize<Request>(await Console.In.ReadLineAsync()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Require(req is not null&&System.Text.RegularExpressions.Regex.IsMatch(req.Nonce,"^[a-f0-9]{48}$"),"nonce");
            Require(new[]{req!.Source,req.Target,req.Restore}.Select(x=>new NpgsqlConnectionStringBuilder(x).Port).Distinct().Count()==3,"distinct endpoints");
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));var ct=timeout.Token;
            var source=await Read(req.Source,req.Nonce+":source",ct);var target=await Read(req.Target,req.Nonce+":target",ct);var restore=await Read(req.Restore,req.Nonce+":target",ct);
            Require(new[]{source.Cluster,target.Cluster,restore.Cluster}.Distinct().Count()==3,"physical clusters distinct");
            Console.WriteLine("PASS exact native pinned catalogue and independent clusters");
            Require(source.Witness.RowCount==5&&A.SameValues(source.Witness,target.Witness)&&A.SameValues(target.Witness,restore.Witness),"complete exact rows including NULL/duplicates");
            Console.WriteLine("PASS complete mixed native binary rows match independent restore");
            var descriptions=source.Columns.Take(7).Select(c=>A.Describe(c.Native)!).ToArray();
            var floats=source.Rows.Where(r=>r[0].Kind!=NativeScalarValueKind.Null).Select(r=>A.DecodeFloat(descriptions[0],r[0].Bytes.AsSpan())!.Class).ToHashSet();
            var doubles=source.Rows.Where(r=>r[1].Kind!=NativeScalarValueKind.Null).Select(r=>A.DecodeFloat(descriptions[1],r[1].Bytes.AsSpan())!.Class).ToHashSet();
            Require(floats.Contains(A.FloatingClass.NegativeZero)&&floats.Contains(A.FloatingClass.QuietNaN)&&floats.Contains(A.FloatingClass.PositiveInfinity)&&doubles.Contains(A.FloatingClass.NegativeInfinity)&&doubles.Contains(A.FloatingClass.PositiveZero),"actual IEEE categories");
            Console.WriteLine("PASS observed signed zero, NaN and signed infinities");
            var tz=source.Rows.Where(r=>r[2].Kind!=NativeScalarValueKind.Null).Select(r=>A.DecodeTimeWithZone(descriptions[2],r[2].Bytes.AsSpan())!).ToArray();
            Require(tz.Any(v=>v.LocalMicroseconds==86400000000L&&v.SecondsWestOfUtc==-20700)&&tz.Any(v=>v.SecondsWestOfUtc==14400),"native offset seconds west");
            var intervals=source.Rows.Where(r=>r[4].Kind!=NativeScalarValueKind.Null).Select(r=>A.DecodeInterval(descriptions[4],r[4].Bytes.AsSpan())!).ToArray();
            Require(intervals.Any(v=>v.Months==14&&v.Days==-3&&v.Microseconds==1234567)&&intervals.Any(v=>v.Class==A.IntervalClass.PositiveInfinity)&&intervals.Any(v=>v.Class==A.IntervalClass.NegativeInfinity),"native interval independent components and infinities");
            Console.WriteLine("PASS exact timetz zone and interval components including typmods");
            Require(A.DecodeFloat(descriptions[0],new byte[3]) is null&&A.DecodeTimeWithZone(descriptions[2],new byte[11]) is null&&A.DecodeInterval(descriptions[4],new byte[15]) is null&&A.Describe(source.Columns[0].Native with{SendPinnedOrdinary=false}) is null,"malformed/unpinned tokens reject");
            Require(!A.SameValues(source.Witness,A.Capture(source.Columns,source.Rows.RemoveAt(0)))&&!A.SameValues(source.Witness,A.Capture(source.Columns,source.Rows.Add(source.Rows[0]))),"missing and duplicate tuple controls");
            Require(A.SameValues(source.Witness,A.Capture(source.Columns,source.Rows.Reverse())),"order independent multiset");
            Console.WriteLine("PASS malformed input and missing/extra tuple controls; row order independent");
            Console.WriteLine("WITNESS "+source.Witness.ValueSha256);
            return 0;
        }
        catch(Exception e){Console.WriteLine("FAIL "+e.GetType().Name+" "+(e is InvalidOperationException?e.Message:"native witness"));return 1;}
    }
}
