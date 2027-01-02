using System.Collections.Immutable;
using System.Text.Json;
using DbCompare.Core;
using Npgsql;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using L=DbCompare.PostgreSql.PostgreSqlBroadDefaultLiteral;

namespace DbCompare.PostgreSql;

// Closed native lab and separately qualified normal Web contexts. No other
// operation may observe coercion trees, and neither context permits expression
// evaluation. Default Web policy remains the prior singleton CONST contract.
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
    public static bool BoundedCharacterAddDefaultWebQualified=>false;
    public static bool BoundedCharacterExistingFillWebQualified=>false;
    private static readonly AsyncLocal<ImmutableHashSet<ObjectKey>?> BoundedCharacterWebReview=new();
    private sealed class BoundedWebScope(ImmutableHashSet<ObjectKey>? previous):IDisposable
    {public void Dispose()=>BoundedCharacterWebReview.Value=previous;}
    // Initial qualification is only the exact independently proven typmods.
    // Preserve singleton behavior even for other bounded native declarations.
    private static bool BoundedCharacterWebType(ColumnDef c)=>c.TypeSchema=="pg_catalog"&&c.Type is "character(4)" or "character varying(12)"&&
        c.Default is not null&&c.Collation is null&&c.CollationSchema is null;
    internal static ImmutableHashSet<ObjectKey> BoundedCharacterWebKeys(ComparisonReport report,ImmutableArray<string> selection,bool fill)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||selection.IsDefaultOrEmpty||selection.Distinct(StringComparer.Ordinal).Count()!=selection.Length)return [];
            var diff=report.Differences.Where(d=>selection.Contains(d.Id,StringComparer.Ordinal)).ToArray();
            if(diff.Length!=selection.Length||diff.Any(d=>d.Key.Kind!=ObjectKind.Column||d.Key.Parent is null)||diff.Select(d=>(d.Key.Schema,d.Key.Parent)).Distinct().Count()!=1)return [];
            if(fill?(diff.Length!=1||FillProductCandidate(report,diff[0])!=true):diff.Any(d=>BroadDefaultWebCandidate(report,d) is not(PostgreSqlBroadDefaultEffect.Operation.AddRequiredDefault or PostgreSqlBroadDefaultEffect.Operation.AddNullableDefault)))return [];
            if(!fill)
            {
                var table=new ObjectKey(ObjectKind.Table,diff[0].Key.Schema,diff[0].Key.Parent!);
                var a=OrderedAppendColumns(report.Source,table);var b=OrderedAppendColumns(report.Target,table);
                if(!a.Skip(b.Length).Select(o=>o.Id).ToHashSet(StringComparer.Ordinal).SetEquals(selection))return [];
            }
            return diff.Where(d=>d.SourceDefinition is not null&&BoundedCharacterWebType(Parse<ColumnDef>(d.SourceDefinition))).Select(d=>d.Key).ToImmutableHashSet();
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return [];}
    }
    private static IDisposable BeginBoundedCharacterWebReview(ComparisonReport report,ImmutableArray<string> selected,bool fill)
    {
        var prior=BoundedCharacterWebReview.Value;
        BoundedCharacterWebReview.Value=(fill?BoundedCharacterExistingFillWebQualified:BoundedCharacterAddDefaultWebQualified)?BoundedCharacterWebKeys(report,selected,fill):null;
        return new BoundedWebScope(prior);
    }
    private static bool BoundedCharacterObservedInScope(ObjectKey key)=>(key.Schema=="bg_id_scope"&&key.Parent is not null&&BoundedCharacterNativeLab.Value==key.Parent)||
        BoundedCharacterWebReview.Value?.Contains(key)==true;
    // The provider-owned actual observations, not the visible declaration,
    // identify the separately qualified route. Any detached or non-selected
    // coercion witness is invalid; singleton-only reviews preserve old gates.
    internal static bool BoundedCharacterWebEvidenceAllowed(ComparisonReport report,ImmutableArray<string> selected,bool fill,
        IEnumerable<(ObjectKey Key,L.BoundDefault? Current)> observed)
    {
        var coercions=observed.Where(x=>x.Current?.Native.BoundedCharacterCoercionEvidenceSha256 is not null).ToArray();
        if(coercions.Length==0)return true;
        if(!(fill?BoundedCharacterExistingFillWebQualified:BoundedCharacterAddDefaultWebQualified))return false;
        var allowed=BoundedCharacterWebKeys(report,selected,fill);
        return coercions.All(x=>allowed.Contains(x.Key)&&NativeScalarContract.IsDigest(x.Current!.Native.BoundedCharacterCoercionEvidenceSha256!))&&
            coercions.GroupBy(x=>x.Key).All(g=>g.Select(x=>x.Current!.Native.BoundedCharacterCoercionEvidenceSha256).Distinct(StringComparer.Ordinal).Count()==1);
    }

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
 AND p.oid=@function::oid AND p.oid<16384 AND n.oid=11 AND n.nspname='pg_catalog' AND p.proname=@name AND p.prosrc=@name
 AND p.proowner=10 AND p.prokind='f' AND NOT p.proretset AND NOT p.prosecdef AND NOT p.proleakproof AND p.proisstrict AND p.provolatile='i' AND p.proparallel='s'
 AND p.procost=1 AND p.prorows=0
 AND ((p.oid=668 AND p.prosupport=0) OR (p.oid=669 AND EXISTS(SELECT 1 FROM pg_catalog.pg_proc support WHERE support.oid=p.prosupport AND support.oid<16384 AND support.pronamespace=11 AND support.proname='varchar_support')))
 AND p.provariadic=0 AND p.pronargs=3 AND p.pronargdefaults=0 AND p.proargtypes[0]=@type::oid AND p.proargtypes[1]=23 AND p.proargtypes[2]=16 AND p.prorettype=@type::oid
 AND p.probin IS NULL AND p.proconfig IS NULL AND p.proacl IS NULL AND p.proallargtypes IS NULL AND p.proargmodes IS NULL AND p.proargdefaults IS NULL
 AND p.proargnames IS NULL AND p.prosqlbody IS NULL AND p.protrftypes IS NULL
 AND l.oid=12 AND l.lanname='internal'
 AND c.oid=@cast::oid AND c.oid<16384 AND c.castsource=@type::oid AND c.casttarget=@type::oid AND c.castcontext='i' AND c.castmethod='f'
""",db,tx){CommandTimeout=10};
        q.Parameters.AddWithValue("function",(long)identity.FunctionOid);q.Parameters.AddWithValue("name",identity.Name);q.Parameters.AddWithValue("type",(long)type.Native.Oid);
        q.Parameters.AddWithValue("cast",identity.FunctionOid==668?10204L:10205L);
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
