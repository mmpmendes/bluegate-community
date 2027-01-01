using System.Text;
using System.Globalization;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Research-only objects: no production planner, selection or writer calls
    // this observer or draft builder. Scope completeness is not yet proven.
    internal sealed record IdentityObservation(ObjectKey Table,ObjectKey Column,ObjectKey Sequence,
        long TableOid,int AttributeNumber,long SequenceOid,string TableOwner,string SequenceOwner,
        string Mode,long Start,long Increment,long Min,long Max,long Cache,bool Cycle,
        bool? CompleteScopeObserved,int ServerVersionNumber,ulong AttributeVersion);
    internal sealed record IdentityDraft(string Sql,ObjectKey Table,ObjectKey Column,ObjectKey Sequence,string Owner);

    // The exact tested 17.12 server stores an engine-reserved WAL-based
    // attribute version. Admit one canonical, positive uint64 token only.
    // Its value is a scoped physical witness, not a logical column option or
    // a substitute for endpoint, relation, dependency and freshness guards.
    internal static ulong? NativeIdentityAttributeVersion(int version,string[]? options)
    {
        if(version!=170012||options is not {Length:1}||options[0] is not { } option||
           !option.StartsWith("pg_attver=",StringComparison.Ordinal))return null;
        var text=option["pg_attver=".Length..];
        return ulong.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out var value)&&value>0&&
            value.ToString(CultureInfo.InvariantCulture)==text?value:null;
    }
    // One scoped catalogue read. The internal sequence->column edge is observed
    // by OID/attnum; this is deliberately not a full dependency/visibility proof.
    // Failures abort the caller's read and never establish absence or safety.
    internal static async Task<IdentityObservation?> ObserveIdentityCandidate(
        NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey table,CancellationToken token)
    {
        if(table.Kind!=ObjectKind.Table||table.Parent is not null)return null;
        await using(var gate=db.CreateCommand())
        {
            gate.Transaction=tx;gate.CommandTimeout=45;
            gate.CommandText="""
SELECT pg_catalog.current_setting('server_version_num')::int=170012
 AND pg_catalog.has_table_privilege('pg_catalog.pg_class','SELECT')
 AND pg_catalog.has_table_privilege('pg_catalog.pg_namespace','SELECT')
 AND pg_catalog.has_table_privilege('pg_catalog.pg_attribute','SELECT')
 AND pg_catalog.has_table_privilege('pg_catalog.pg_sequence','SELECT')
 AND pg_catalog.has_table_privilege('pg_catalog.pg_depend','SELECT')
 AND pg_catalog.has_table_privilege('pg_catalog.pg_type','SELECT')
 AND pg_catalog.has_table_privilege('pg_catalog.pg_am','SELECT')
 AND pg_catalog.has_table_privilege('pg_catalog.pg_inherits','SELECT')
""";
            if(await gate.ExecuteScalarAsync(token) is not true)return null;
        }
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=45;
        q.CommandText="""
SELECT t.oid::bigint,a.attnum::int,a.attname,s.oid::bigint,s.relname,
 pg_catalog.pg_get_userbyid(t.relowner),pg_catalog.pg_get_userbyid(s.relowner),a.attidentity::text,
 p.seqstart,p.seqincrement,p.seqmin,p.seqmax,p.seqcache,p.seqcycle,
 pg_catalog.current_setting('server_version_num')::int,a.attoptions
FROM pg_catalog.pg_class t
JOIN pg_catalog.pg_namespace n ON n.oid=t.relnamespace
JOIN pg_catalog.pg_am am ON am.oid=t.relam
JOIN pg_catalog.pg_attribute a ON a.attrelid=t.oid AND a.attnum>0 AND NOT a.attisdropped
JOIN pg_catalog.pg_depend d ON d.refclassid='pg_catalog.pg_class'::regclass AND d.refobjid=t.oid
 AND d.refobjsubid=a.attnum AND d.classid='pg_catalog.pg_class'::regclass AND d.objsubid=0 AND d.deptype='i'
JOIN pg_catalog.pg_class s ON s.oid=d.objid AND s.relkind='S' AND s.relnamespace=t.relnamespace
JOIN pg_catalog.pg_sequence p ON p.seqrelid=s.oid
WHERE n.nspname=@schema AND t.relname=@table AND t.relkind='r' AND t.relpersistence='p'
 AND NOT t.relispartition AND NOT t.relrowsecurity AND NOT t.relforcerowsecurity AND NOT t.relhasrules AND NOT t.relhastriggers
 AND t.reloptions IS NULL AND t.reltablespace=0 AND t.relreplident='d' AND am.amname='heap'
 AND a.attnum=1 AND a.atttypid='pg_catalog.int4'::regtype AND a.atttypmod=-1 AND a.attnotnull AND a.attidentity IN ('a','d')
 AND a.attgenerated='' AND a.attacl IS NULL AND a.attstattarget IS NULL AND array_ndims(a.attoptions)=1 AND array_lower(a.attoptions,1)=1 AND cardinality(a.attoptions)=1
 AND a.attislocal AND a.attinhcount=0 AND a.attstorage='p' AND a.attcompression=''
 AND p.seqtypid='pg_catalog.int4'::regtype AND s.relacl IS NULL AND t.relacl IS NULL
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_inherits i WHERE i.inhrelid=t.oid OR i.inhparent=t.oid)
 AND (SELECT count(*) FROM pg_catalog.pg_attribute z WHERE z.attrelid=t.oid AND z.attnum>0)=1
""";
        q.Parameters.AddWithValue("schema",table.Schema);q.Parameters.AddWithValue("table",table.Name);
        await using var r=await q.ExecuteReaderAsync(token);
        if(!await r.ReadAsync(token))return null;
        var col=new ObjectKey(ObjectKind.Column,table.Schema,r.GetString(2),table.Name);
        var seq=new ObjectKey(ObjectKind.Sequence,table.Schema,r.GetString(4));
        var version=r.GetInt32(14);
        var attributeVersion=NativeIdentityAttributeVersion(version,r.IsDBNull(15)?null:r.GetFieldValue<string[]>(15));
        if(attributeVersion is null)return null;
        var partial=new IdentityObservation(table,col,seq,r.GetInt64(0),r.GetInt32(1),r.GetInt64(3),
            r.GetString(5),r.GetString(6),r.GetString(7),r.GetInt64(8),r.GetInt64(9),r.GetInt64(10),r.GetInt64(11),r.GetInt64(12),r.GetBoolean(13),null,version,attributeVersion.Value);
        return await r.ReadAsync(token)?null:partial;
    }

    // A pure draft for synthetic tests only, not a plan or execution spec.
    // The true flag is not established by the current observer. Do not infer it
    // from a catalogue row or pass it from user input in a future integration.
    internal static IdentityDraft? PrepareIdentityDraft(IdentityObservation o,bool? destinationContextComplete)
    {
        static bool ValidName(string s)=>!string.IsNullOrEmpty(s)&&!s.Contains('\0')&&Encoding.UTF8.GetByteCount(s)<=63;
        if(o.CompleteScopeObserved!=true||destinationContextComplete!=true||o.ServerVersionNumber!=170012||o.AttributeVersion==0||
            o.Table.Kind!=ObjectKind.Table||o.Table.Parent is not null||o.Column.Kind!=ObjectKind.Column||o.Sequence.Kind!=ObjectKind.Sequence||o.Sequence.Parent is not null||
            o.Column.Parent!=o.Table.Name||o.Column.Schema!=o.Table.Schema||o.Sequence.Schema!=o.Table.Schema||
            !ValidName(o.Table.Schema)||!ValidName(o.Table.Name)||!ValidName(o.Column.Name)||!ValidName(o.Sequence.Name)||o.Table.Name==o.Sequence.Name||
            o.TableOid<=0||o.SequenceOid<=0||o.TableOid==o.SequenceOid||o.AttributeNumber!=1||string.IsNullOrWhiteSpace(o.TableOwner)||o.SequenceOwner!=o.TableOwner||
            o.Mode is not ("a" or "d")||o.Start!=1||o.Increment!=1||o.Min!=1||o.Max!=2147483647||o.Cache!=1||o.Cycle)return null;
        var mode=o.Mode=="a"?"ALWAYS":"BY DEFAULT";
        var sql="CREATE TABLE "+Name(o.Table)+" ("+Q(o.Column.Name)+" integer GENERATED "+mode+
            " AS IDENTITY (SEQUENCE NAME "+Name(o.Sequence)+" START WITH 1 INCREMENT BY 1 MINVALUE 1 MAXVALUE 2147483647 CACHE 1 NO CYCLE));";
        return new(sql,o.Table,o.Column,o.Sequence,o.TableOwner);
    }
}
