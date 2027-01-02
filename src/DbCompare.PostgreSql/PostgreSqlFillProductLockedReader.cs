using System.Data;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Fresh independent target reader while the owner holds ACCESS EXCLUSIVE:
    // ordinary pg_get_expr would try to open that relation. Replay the
    // complete observed fixed catalog path using its existing raw DEFAULT
    // substitutions, and independently observe unchanged relation identity,
    // exact selected raw attribute and the full raw ledger. No lock or
    // target data scan is performed by this independent reader.
    internal sealed record FillProductLockedReader(ReadOnlyCatalogJournal Journal,NullNativeScope Scope,string SelectedRaw,string Digest);
    private static string FillLockedDigest(ReadOnlyCatalogJournal journal,NullNativeScope scope,string selected)=>
        FillHash(new{Policy="pg_fill_product_locked_reader_v1",journal.Digest,Scope=scope,SelectedRaw=selected});
    private static async Task<string?> ReadFillLockedSelected(NpgsqlConnection db,NpgsqlTransaction tx,NullNativeScope scope,CancellationToken ct)
    {
        var env=await ReadFillIdentityEnvironment(db,tx,scope.Table.Schema,ct);
        if(env!=scope.Environment||new EndpointIdentity(db.Host+":"+db.Port,db.Database)!=scope.Endpoint)return null;
        var ordinal=scope.Columns.Single(c=>c.Scalar.Key==scope.Selected).Scalar.Ordinal;
        const string sql="""
SELECT c.oid::bigint,c.relfilenode::bigint,c.reltype::bigint,rt.typarray::bigint,c.relnatts::int,c.reltoastrelid::bigint,
       to_jsonb(a)::text,a.xmin::text,a.ctid::text,to_jsonb(d)::text,d.xmin::text,d.ctid::text
FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
JOIN pg_catalog.pg_type rt ON rt.oid=c.reltype
JOIN pg_catalog.pg_attribute a ON a.attrelid=c.oid AND a.attnum=@ordinal
JOIN pg_catalog.pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum
WHERE n.nspname=@schema AND c.relname=@table AND a.attname=@column AND NOT a.attisdropped
""";
        string selected;
        await using(var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=20})
        {
            q.Parameters.AddWithValue("ordinal",ordinal);q.Parameters.AddWithValue("schema",scope.Table.Schema);
            q.Parameters.AddWithValue("table",scope.Table.Name);q.Parameters.AddWithValue("column",scope.Selected.Name);
            await using var r=await q.ExecuteReaderAsync(ct);
            if(!await r.ReadAsync(ct)||r.GetInt64(0)!=scope.RelationOid||r.GetInt64(1)!=scope.FileNode||
                r.GetInt64(2)!=scope.RowTypeOid||r.GetInt64(3)!=scope.ArrayTypeOid||r.GetInt32(4)!=scope.Columns.Length||r.GetInt64(5)!=scope.ToastOid)return null;
            var attrRevision=PostgreSqlCatalogTupleRevision.Parse(r.GetString(7),r.GetString(8));
            var defRevision=PostgreSqlCatalogTupleRevision.Parse(r.GetString(10),r.GetString(11));
            if(attrRevision is null||defRevision is null)return null;
            selected=FillHash(new{Attribute=r.GetString(6),attrRevision,Default=r.GetString(9),defRevision});if(await r.ReadAsync(ct))return null;
        }
        var ledger=await NullRawDigest(db,tx,scope.RelationOid,ordinal,scope.ToastOid,ct);
        return ledger==scope.OtherRaw?selected:null;
    }
    private static async Task<FillProductLockedReader> CaptureFillLockedReader(NpgsqlConnectionStringBuilder target,FillNativeRead? basic,BroadFillRead? broad,CancellationToken ct)
    {
        if((basic is null)==(broad is null))throw new PlanBlockedException("pg_fill_product_locked_reader","One exact native scope required.");
        var expected=basic?.Scope.PermissionsScope??broad!.Scope.AclScope;
        var principal=basic?.Principal??broad!.Principal;var fingerprint=basic?.Catalog.Fingerprint??broad!.Catalog.Fingerprint;
        await using var db=new NpgsqlConnection(target.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        RequireNativeFill(await RelatedSchemaPrincipal(db,tx,false,ct)==principal&&principal==target.Username&&principal!=expected.Environment.Owner,"pg_fill_product_locked_principal");
        var catalog=await CatalogInTransaction(db,tx,ct);
        RequireNativeFill(catalog.Fingerprint==fingerprint,"pg_fill_product_locked_catalog");
        if(basic is not null)
        {
            var observed=await ReadFillNativeScope(db,tx,expected.Selected,catalog,ct);
            RequireNativeFill(observed is not null&&FillHash(observed)==FillHash(basic.Scope),"pg_fill_product_locked_scope");
        }
        else
        {
            var observed=await ReadBroadFillScope(db,tx,expected.Selected,catalog,ct);
            RequireNativeFill(observed is not null&&BroadFillHash(observed)==BroadFillHash(broad!.Scope),"pg_fill_product_locked_scope");
        }
        var journal=await CaptureReadOnlyCatalogJournal(db,tx,ct);var selected=await ReadFillLockedSelected(db,tx,expected,ct);
        RequireNativeFill(journal is not null&&journal.Fingerprint==fingerprint&&journal.Endpoint==expected.Endpoint&&
            journal.Physical==expected.Environment.Database&&NativeScalarContract.IsDigest(journal.Digest)&&selected is not null,"pg_fill_product_locked_journal");
        await tx.CommitAsync(ct);return new(journal!,expected,selected!,FillLockedDigest(journal!,expected,selected!));
    }
    internal static async Task<bool> MatchesFillLockedReader(NpgsqlConnectionStringBuilder target,FillProductLockedReader observed,string principal,string fingerprint,CancellationToken ct)
    {
        if(observed.Digest!=FillLockedDigest(observed.Journal,observed.Scope,observed.SelectedRaw)||target.Username!=principal||
            principal==observed.Scope.Environment.Owner||ClusterEndpoint(target)!=observed.Scope.Endpoint||observed.Journal.Fingerprint!=fingerprint||
            observed.Journal.Endpoint!=observed.Scope.Endpoint||observed.Journal.Physical!=observed.Scope.Environment.Database)return false;
        await using var db=new NpgsqlConnection(target.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        if(await RelatedSchemaPrincipal(db,tx,false,ct)!=principal||!await observed.Journal.Matches(db,tx,ct))return false;
        if(await ReadFillLockedSelected(db,tx,observed.Scope,ct)!=observed.SelectedRaw)return false;
        await tx.CommitAsync(ct);return true;
    }
}
