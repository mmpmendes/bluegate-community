using System.Buffers.Binary;
using System.Text.RegularExpressions;
using DbCompare.Core;
using Npgsql;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using L=DbCompare.PostgreSql.PostgreSqlBroadDefaultLiteral;

namespace DbCompare.PostgreSql;

// Closed native lab scope. Only the exact fixture driver can establish a
// bounded-character review context; ordinary Web and all other callers retain
// the existing singleton CONST contract. No generic expression evaluation.
public sealed partial class PostgreSqlAdapter
{
    private static readonly AsyncLocal<string?> BoundedCharacterNativeLab=new();
    internal static bool BoundedCharacterDefaultNativeGatePassed=>false;
    private sealed class BoundedNativeScope(string? previous):IDisposable
    {public void Dispose()=>BoundedCharacterNativeLab.Value=previous;}
    internal static IDisposable BeginBoundedCharacterNativeLab(string table,bool fill)
    {
        if(BoundedCharacterDefaultNativeGatePassed||Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")!="1"||
            Environment.GetEnvironmentVariable("BLUEGATE_PG_BOUNDED_CHAR_DEFAULT_NATIVE_PROOF")!="1"||
            Environment.GetEnvironmentVariable(fill?"BLUEGATE_PG_BROAD_NULL_FILL_ONLY":"BLUEGATE_PG_BROAD_DEFAULT_NATIVE_ONLY")!="1"||
            (fill?table is not("bg_broad_fill_char" or "bg_broad_fill_varchar_bounded"):table is not("bg_col_default_ext_required" or "bg_col_default_ext_nullable")))
            throw new PlanBlockedException("pg_bounded_character_native_scope","Only the exact closed bounded character qualification fixture is allowed.");
        var prior=BoundedCharacterNativeLab.Value;BoundedCharacterNativeLab.Value=table;return new BoundedNativeScope(prior);
    }
    private static bool BoundedCharacterObservedInScope(ObjectKey key)=>key.Schema=="bg_id_scope"&&key.Parent is not null&&BoundedCharacterNativeLab.Value==key.Parent;

    // Exactly pg_catalog bpchar/varchar self-typmod coercion observed on 17.12.
    // Never use the original deparse or raw tree as SQL. Verify function AND
    // cast identity live in the same read transaction before rendering our own
    // closed literal. No inferred coercion of unknown/short/overlong bytes.
    internal static async Task<string?> ObserveBoundedCharacterCoercion(NpgsqlConnection db,NpgsqlTransaction tx,T.Observation type,CancellationToken ct)
    {
        if(L.BoundedCharacterCoercionIdentity(type) is not {} identity)return null;
        await using var q=new NpgsqlCommand("""
SELECT jsonb_build_object('function',to_jsonb(p),'cast',to_jsonb(c),'language',to_jsonb(l))::text
FROM pg_catalog.pg_proc p JOIN pg_catalog.pg_namespace n ON n.oid=p.pronamespace
JOIN pg_catalog.pg_language l ON l.oid=p.prolang
JOIN pg_catalog.pg_cast c ON c.castfunc=p.oid
WHERE current_setting('server_version_num')='170012'
 AND p.oid=@function::oid AND p.oid<16384 AND n.nspname='pg_catalog' AND p.proname=@name AND p.prosrc=@name
 AND p.proowner=10 AND p.prokind='f' AND NOT p.proretset AND NOT p.prosecdef AND p.proisstrict AND p.provolatile='i' AND p.proparallel='s'
 AND p.provariadic=0 AND p.pronargs=3 AND p.pronargdefaults=0 AND p.proargtypes[0]=@type::oid AND p.proargtypes[1]=23 AND p.proargtypes[2]=16 AND p.prorettype=@type::oid
 AND p.probin IS NULL AND p.proconfig IS NULL AND p.proacl IS NULL AND p.proallargtypes IS NULL AND p.proargmodes IS NULL AND p.proargdefaults IS NULL
 AND l.oid=12 AND l.lanname='internal'
 AND c.oid<16384 AND c.castsource=@type::oid AND c.casttarget=@type::oid AND c.castcontext='i' AND c.castmethod='f'
""",db,tx){CommandTimeout=10};
        q.Parameters.AddWithValue("function",(long)identity.FunctionOid);q.Parameters.AddWithValue("name",identity.Name);q.Parameters.AddWithValue("type",(long)type.Native.Oid);
        await using var r=await q.ExecuteReaderAsync(ct);if(!await r.ReadAsync(ct)||r.IsDBNull(0))return null;
        var raw=r.GetString(0);if(await r.ReadAsync(ct))return null;
        return ModelJson.Hash(ModelJson.Serialize(new{Scope="pg17_12_bounded_character_coercion_identity_v1",identity,type.Native.Oid,Raw=raw}));
    }
    private static async Task<(L.Literal Literal,string? CoercionEvidence)?> NormalizeObservedBroadDefault(NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey column,T.Observation type,string raw,CancellationToken ct)
    {
        if(L.Normalize(type,raw) is {} singleton)return(singleton,null);
        if(!BoundedCharacterObservedInScope(column)||L.NormalizeBoundedCharacterCoercion(type,raw) is not {} bounded)return null;
        var evidence=await ObserveBoundedCharacterCoercion(db,tx,type,ct);return evidence is null?null:(bounded,evidence);
    }
}
