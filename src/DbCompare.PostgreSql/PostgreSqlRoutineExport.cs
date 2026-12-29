using System.Text;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    private static readonly ObjectKey RoutineEnvironmentKey=new(ObjectKind.Permission,"(engine)","PostgreSQL default routine privileges");
    private sealed record RoutineEnvironment(int? ServerVersionNum,string? ServerEncoding,int? MaxIdentifierLength,bool? HasCustomRoutineDefaults,bool? HasActiveEventTriggers,bool? StandardConformingStrings);
    private sealed record RoutineDef(string Kind,string? Sql,string Owner,string? Acl,string? IdentityTypes,bool? EligibleMetadata);
    // No quoted/dynamic SQL bodies, modes, defaults, custom types, variadics,
    // SECURITY DEFINER, extension ownership, custom execution context or grants.
    // The actual parsed body and its dependencies are read by the PG17 engine.
    private const string RoutineMetadataSql="""
(p.prokind='f' AND l.lanname='sql' AND l.oid<16384 AND p.prosqlbody IS NOT NULL AND p.prosrc='' AND p.probin IS NULL
 AND p.proacl IS NULL AND NOT p.prosecdef AND NOT p.proleakproof AND NOT p.proretset AND p.proconfig IS NULL
 AND p.proargmodes IS NULL AND p.proallargtypes IS NULL AND p.pronargdefaults=0 AND p.provariadic=0 AND p.prosupport=0 AND p.protrftypes IS NULL
 AND p.prorettype IN (16,17,20,21,23,25,700,701,1043,1082,1114,1184,1700,2950)
 AND NOT EXISTS(SELECT 1 FROM unnest(p.proargtypes::oid[]) a(type_oid) WHERE a.type_oid NOT IN (16,17,20,21,23,25,700,701,1043,1082,1114,1184,1700,2950))
 AND NOT EXISTS(SELECT 1 FROM unnest(p.proargnames) a(name) WHERE a.name ~ '[[:cntrl:]]'))
""";
    private static bool RoutineEnvironmentSafe(RoutineEnvironment? e)=>e is {ServerVersionNum:>=170000 and <180000,ServerEncoding:"UTF8",MaxIdentifierLength:>0,HasCustomRoutineDefaults:false,HasActiveEventTriggers:false,StandardConformingStrings:true};
    private static RoutineEnvironment? RoutineEnvironmentOf(CatalogSnapshot snapshot)
    {
        var o=snapshot.Objects.SingleOrDefault(x=>x.Id==RoutineEnvironmentKey.Id);if(o is null)return null;
        try{return Parse<RoutineEnvironment>(o.Definition);}
        catch(Exception e) when(e is JsonException or InvalidOperationException){return null;}
    }
    private static bool RoutineFits(ObjectKey key,RoutineDef d,RoutineEnvironment? e)
    {
        if(!RoutineEnvironmentSafe(e)||d.EligibleMetadata!=true||d.Kind!="f"||d.Acl is not null||string.IsNullOrWhiteSpace(d.Owner)||d.IdentityTypes is null||d.Sql is null||key.Kind!=ObjectKind.Function||key.Parent is null)return false;
        // pg_get_functiondef is the canonical server deparser. Accept only
        // the scalar RETURN form, not a BEGIN ATOMIC statement list. No
        // control characters in identifiers/argument names that could fake a
        // deparser body boundary. Never derive SQL from arbitrary user text.
        if(!d.Sql.StartsWith("CREATE OR REPLACE FUNCTION ",StringComparison.Ordinal)||!d.Sql.Contains("\nRETURN ",StringComparison.Ordinal)||d.Sql.Contains("\nBEGIN ATOMIC",StringComparison.Ordinal))return false;
        var encoded=new UTF8Encoding(false,true);
        try{return new[]{key.Schema,key.Name}.All(x=>x.Length>0&&!x.Any(char.IsControl)&&encoded.GetByteCount(x)<=e!.MaxIdentifierLength!.Value)&&!key.Parent.Any(char.IsControl);}
        catch(EncoderFallbackException){return false;}
    }
    private static HashSet<string> RoutineCandidates(CatalogSnapshot a,CatalogSnapshot b,IReadOnlyDictionary<string,CatalogObject> am,IReadOnlyDictionary<string,CatalogObject> bm)
    {
        var result=new HashSet<string>(StringComparer.Ordinal);
        var src=RoutineEnvironmentOf(a);var dst=RoutineEnvironmentOf(b);
        if(!RoutineEnvironmentSafe(src)||!RoutineEnvironmentSafe(dst)||dst!.MaxIdentifierLength<src!.MaxIdentifierLength)return result;
        var targetNames=bm.Values.Where(x=>x.Key.Kind is ObjectKind.Function or ObjectKind.Procedure)
            .GroupBy(x=>(x.Key.Schema,x.Key.Name)).ToDictionary(g=>g.Key,g=>g.ToArray());
        var memo=new Dictionary<string,bool>(StringComparer.Ordinal);var visiting=new HashSet<string>(StringComparer.Ordinal);
        bool Verify(CatalogObject x,int depth)
        {
            if(depth>128)return false;if(memo.TryGetValue(x.Id,out var prior))return prior;
            if(!visiting.Add(x.Id))return false;
            bool Good()
            {
                if(!x.Supported||x.Key.Kind!=ObjectKind.Function)return false;
                var d=Parse<RoutineDef>(x.Definition);
                if(!RoutineFits(x.Key,d,src)||!RoutineFits(x.Key,d,dst))return false;
                var schema=new ObjectKey(ObjectKind.Schema,x.Key.Schema,x.Key.Schema);
                var permission=new ObjectKey(ObjectKind.Permission,schema.Schema,"Schema:"+schema.Name);
                if(!am.ContainsKey(schema.Id)||!bm.ContainsKey(schema.Id)||!am.TryGetValue(permission.Id,out var sp)||!bm.TryGetValue(permission.Id,out var tp)||sp.Definition!=tp.Definition)return false;
                if(bm.TryGetValue(x.Id,out var y))
                {
                    if(!y.Supported||x.Definition!=y.Definition||!x.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals(y.Dependencies))return false;
                }
                else
                {
                    // PostgreSQL signature identity is argument types, not
                    // parameter names. A function/procedure/aggregate with a
                    // differently named parameter must not evade collision.
                    if(targetNames.TryGetValue((x.Key.Schema,x.Key.Name),out var sameName)&&sameName.Any(o=>Parse<RoutineDef>(o.Definition).IdentityTypes is not { } types||types==d.IdentityTypes))return false;
                }
                if(!x.Dependencies.Contains(schema.Id,StringComparer.Ordinal))return false;
                return x.Dependencies.Where(id=>id!=schema.Id).Distinct(StringComparer.Ordinal).All(id=>am.TryGetValue(id,out var dep)&&Verify(dep,depth+1));
            }
            bool ok;
            try{ok=Good();}catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException){ok=false;}
            visiting.Remove(x.Id);memo[x.Id]=ok;return ok;
        }
        foreach(var x in a.Objects.Where(x=>x.Key.Kind==ObjectKind.Function&&!bm.ContainsKey(x.Id)))if(Verify(x,0))result.Add(x.Id);
        return result;
    }
    private static string RoutineSql(RoutineDef d)
    {
        const string prefix="CREATE OR REPLACE FUNCTION ";
        if(d.Sql is null||!d.Sql.StartsWith(prefix,StringComparison.Ordinal)||d.EligibleMetadata!=true)
            throw new PlanBlockedException("routine_metadata","Unproven parsed routine definition");
        // Never overwrite a function which appears after review. Only replace
        // the engine-generated header, preserving the complete signature/body.
        return "CREATE FUNCTION "+d.Sql[prefix.Length..].TrimEnd().TrimEnd(';')+";";
    }
    private static string RoutineLiteral(string value)=>"E'"+value.Replace("\\","\\\\",StringComparison.Ordinal).Replace("'","''",StringComparison.Ordinal)+"'";
    private static string RoutineExact(string expression,string value)=>"("+expression+")::text COLLATE pg_catalog.\"C\"="+RoutineLiteral(value);
    private static string SignaturePredicate(ObjectKey k,RoutineDef d,string p="p",string n="n")=>
        RoutineExact(n+".nspname",k.Schema)+" AND "+RoutineExact(p+".proname",k.Name)+" AND "+RoutineExact("pg_catalog.oidvectortypes("+p+".proargtypes)",d.IdentityTypes??throw new PlanBlockedException("routine_metadata","Missing signature"));
    private static string RoutineGuardBody(string condition)=>"DO LANGUAGE plpgsql "+RoutineLiteral("BEGIN IF NOT ("+condition+") THEN RAISE EXCEPTION 'Reviewed SQL function pre/postcondition not met'; END IF; END;")+";";
    private static string RoutineGuard(CatalogObject x,PermissionDef permission,IReadOnlyDictionary<string,CatalogObject> source,bool absent,bool sameOwner)
    {
        var k=x.Key;var d=Parse<RoutineDef>(x.Definition);
        var schema=new ObjectKey(ObjectKind.Schema,k.Schema,k.Schema);
        var ns="EXISTS(SELECT 1 FROM pg_catalog.pg_namespace n WHERE "+RoutineExact("n.nspname",k.Schema)+" AND "+RoutineExact("pg_catalog.pg_get_userbyid(n.nspowner)",permission.Owner)+" AND "+(permission.Acl is null?"n.nspacl IS NULL":RoutineExact("n.nspacl",permission.Acl))+")";
        var env="pg_catalog.current_setting('server_version_num')::int BETWEEN 170000 AND 179999 AND pg_catalog.current_setting('server_encoding')='UTF8' AND pg_catalog.current_setting('standard_conforming_strings')='on' AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_default_acl WHERE defaclobjtype='f') AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_event_trigger WHERE evtenabled <> 'D')";
        var baseQuery="SELECT 1 FROM pg_catalog.pg_proc p JOIN pg_catalog.pg_namespace n ON n.oid=p.pronamespace JOIN pg_catalog.pg_language l ON l.oid=p.prolang WHERE "+SignaturePredicate(k,d);
        if(absent)return RoutineGuardBody(env+" AND "+ns+" AND NOT EXISTS("+baseQuery+")");
        var refs=x.Dependencies.Where(id=>id!=schema.Id).Distinct(StringComparer.Ordinal).Select(id=>source.TryGetValue(id,out var dep)?dep:throw new PlanBlockedException("routine_metadata","Missing routine dependency")).ToArray();
        var expectedRefs=refs.Select(dep=>"d.refclassid='pg_catalog.pg_proc'::regclass AND EXISTS(SELECT 1 FROM pg_catalog.pg_proc q JOIN pg_catalog.pg_namespace m ON m.oid=q.pronamespace WHERE q.oid=d.refobjid AND "+SignaturePredicate(dep.Key,Parse<RoutineDef>(dep.Definition),"q","m")+")").ToArray();
        var where="d.classid='pg_catalog.pg_proc'::regclass AND d.objid=p.oid";
        var schemaRef="d.refclassid='pg_catalog.pg_namespace'::regclass AND d.refobjid=p.pronamespace";
        var known="("+string.Join(" OR ",expectedRefs.Prepend(schemaRef).Select(q=>"("+q+")"))+")";
        var dependencyGuard=" AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE "+where+" AND (d.objsubid<>0 OR d.refobjsubid<>0 OR d.deptype<>'n' OR NOT "+known+"))"+
            string.Concat(expectedRefs.Select(q=>" AND EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE "+where+" AND "+q+")"));
        return RoutineGuardBody(env+" AND "+ns+" AND EXISTS("+baseQuery+" AND "+RoutineMetadataSql+" AND "+RoutineExact("pg_catalog.pg_get_functiondef(p.oid)",d.Sql!) +
            (sameOwner?" AND "+RoutineExact("pg_catalog.pg_get_userbyid(p.proowner)",d.Owner):"")+dependencyGuard+")");
    }
    private static IEnumerable<string> RoutinePlanGuards(ComparisonReport report,Difference[] selected)
    {
        var source=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var target=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var ids=selected.Select(x=>x.Id).ToHashSet(StringComparer.Ordinal);var checkedIds=new HashSet<string>(StringComparer.Ordinal);
        PermissionDef Permission(CatalogObject x)
        {
            var key=new ObjectKey(ObjectKind.Permission,x.Key.Schema,"Schema:"+x.Key.Schema);
            return target.TryGetValue(key.Id,out var o)?Parse<PermissionDef>(o.Definition):throw new PlanBlockedException("routine_metadata","Reviewed destination schema permission is missing");
        }
        IEnumerable<string> Check(CatalogObject x)
        {
            if(!checkedIds.Add(x.Id))yield break;
            var selectedHere=ids.Contains(x.Id);
            if(!selectedHere&&!target.ContainsKey(x.Id))throw new PlanBlockedException("routine_metadata","Missing reviewed equal routine");
            yield return RoutineGuard(x,Permission(x),source,selectedHere,!selectedHere);
            foreach(var id in x.Dependencies.Where(id=>source[id].Key.Kind==ObjectKind.Function))foreach(var guard in Check(source[id]))yield return guard;
        }
        yield return "SET LOCAL standard_conforming_strings=on;";
        foreach(var d in selected)foreach(var guard in Check(source[d.Id]))yield return guard;
        foreach(var d in OrderRoutines(selected))
        {
            var x=source[d.Id];yield return RoutineSql(Parse<RoutineDef>(x.Definition));
            yield return RoutineGuard(x,Permission(x),source,false,false);
        }
    }
    private static IEnumerable<Difference> OrderRoutines(IEnumerable<Difference> differences)
    {
        var pending=differences.OrderBy(x=>x.Id,StringComparer.Ordinal).ToList();
        while(pending.Count>0)
        {
            var ids=pending.Select(x=>x.Id).ToHashSet(StringComparer.Ordinal);
            var next=pending.Find(x=>x.Dependencies.All(id=>!ids.Contains(id)));
            if(next is null)throw new PlanBlockedException("routine_cycle","Routine dependency cycle prevents safe ordering");
            pending.Remove(next);yield return next;
        }
    }
}
