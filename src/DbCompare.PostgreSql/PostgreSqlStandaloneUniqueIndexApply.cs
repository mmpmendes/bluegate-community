using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed record PostgreSqlStandaloneUniqueIndexExecution(string Sql,ObjectKey Table,string RequiredOwner,ImmutableArray<CatalogObject> Expected,ImmutableArray<string> ExpectedCoverage,ImmutableArray<string> RemovedCoverage);

public sealed partial class PostgreSqlAdapter
{
    private const string StandaloneUniqueIndexProofPrefix="PostgreSQL independent standalone UNIQUE index proof: ";
    private static string StandaloneUuidIndexTargetEvidence(ObjectKey k)=>"PostgreSQL independent standalone UUID index column: "+k.Id;
    private static string StandaloneNullableUuidIndexTargetEvidence(ObjectKey k)=>"PostgreSQL independent standalone nullable UUID index column: "+k.Id;
    private static string StandaloneNullableUuidIndexSourceEvidence(ObjectKey k)=>"PostgreSQL standalone nullable UUID NULLS DISTINCT index: "+k.Id;
    // Source and target observation/preview are implemented; automatic apply
    // remains closed until the exact PostgreSQL 17 approval/rollback gate passes.
    public static bool StandaloneNullableUuidIndexNativeGatePassed=>false;
    internal sealed record StandaloneUniqueIndexKey(string Name,int Options);
    private sealed record StandaloneUniqueIndexProof(string Id,ImmutableArray<StandaloneUniqueIndexKey> Keys,string IndexSql,bool NullsNotDistinct);
    private sealed record StandaloneUniqueIndexCandidate(string Sql,ObjectKey Table,string Owner,ImmutableArray<CatalogObject> Expected,ImmutableArray<string> Evidence,ImmutableArray<string> RemovedCoverage,bool NullableUuid);

    // Independent PG17 standalone unique btree: unlike a named UNIQUE/PK,
    // the index owns no constraint and depends automatically on each key
    // attribute. The only other incoming table edge is its row type.
    // Scope includes all outgoing/incoming dependencies on index/table/types.
    private const string StandaloneUniqueIndexObservationSql="""
SELECT x.oid::bigint,keys.columns,pg_get_indexdef(x.oid),i.indnullsnotdistinct,keys.nullable_uuid
FROM pg_index i JOIN pg_class x ON x.oid=i.indexrelid JOIN pg_class t ON t.oid=i.indrelid
JOIN pg_namespace n ON n.oid=t.relnamespace
JOIN pg_am am ON am.oid=x.relam
JOIN LATERAL (
 SELECT jsonb_agg(jsonb_build_object('name',a.attname::text,'options',i.indoption[k.ordinal]) ORDER BY k.ordinal)::text AS columns,
        count(*) AS observed, count(DISTINCT a.attnum) AS distinct_columns,
        bool_and(a.atttypid='pg_catalog.uuid'::regtype AND NOT a.attnotnull) AS nullable_uuid,
        bool_and((a.attnum>0 AND NOT a.attisdropped AND (a.atttypid IN ('int2'::regtype,'int4'::regtype,'int8'::regtype) OR
          (a.atttypid='pg_catalog.uuid'::regtype AND a.atttypid<16384 AND a.attcollation=0::oid
           AND i.indnkeyatts=1 AND i.indoption[k.ordinal]=0 AND NOT i.indnullsnotdistinct)) AND a.atttypmod=-1
          AND quote_ident(a.attname)=a.attname::text
          AND op.opcname=CASE a.atttypid WHEN 'int2'::regtype THEN 'int2_ops' WHEN 'int4'::regtype THEN 'int4_ops' WHEN 'int8'::regtype THEN 'int8_ops' WHEN 'pg_catalog.uuid'::regtype THEN 'uuid_ops' END AND op.oid<16384 AND ons.nspname='pg_catalog'
          AND op.opcdefault AND op.opcintype=a.atttypid AND op.opcmethod=x.relam
          AND i.indcollation[k.ordinal]=0::oid AND i.indoption[k.ordinal] BETWEEN 0 AND 3) IS TRUE) AS ordinary
 FROM generate_series(0,i.indnkeyatts-1) k(ordinal)
 JOIN pg_attribute a ON a.attrelid=t.oid AND a.attnum=i.indkey[k.ordinal]
 JOIN pg_opclass op ON op.oid=i.indclass[k.ordinal]
 JOIN pg_namespace ons ON ons.oid=op.opcnamespace
) keys ON keys.observed=i.indnkeyatts AND keys.distinct_columns=i.indnkeyatts AND keys.ordinary
JOIN pg_type rt ON rt.oid=t.reltype JOIN pg_type ar ON ar.oid=rt.typarray
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_'
AND quote_ident(n.nspname)=n.nspname::text AND quote_ident(t.relname)=t.relname::text AND quote_ident(x.relname)=x.relname::text
AND t.relkind='r' AND t.relpersistence='p' AND NOT t.relispartition AND NOT t.relrowsecurity AND NOT t.relforcerowsecurity AND NOT t.relhasrules AND NOT t.relhastriggers
AND t.relhasindex AND t.relreplident='d' AND t.reloptions IS NULL AND t.reltablespace=0 AND t.relam=(SELECT oid FROM pg_am WHERE amname='heap' AND oid<16384)
AND NOT EXISTS(SELECT 1 FROM pg_inherits h WHERE h.inhrelid=t.oid OR h.inhparent=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_policy p WHERE p.polrelid=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_rewrite w WHERE w.ev_class=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_trigger g WHERE g.tgrelid=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_constraint k WHERE k.conrelid=t.oid OR k.confrelid=t.oid OR k.conindid=x.oid)
AND NOT EXISTS(SELECT 1 FROM pg_index q WHERE q.indrelid=t.oid AND q.indexrelid<>x.oid)
AND NOT EXISTS(SELECT 1 FROM pg_attribute z WHERE z.attrelid=t.oid AND z.attnum>0 AND
 (z.attisdropped OR (z.atttypid NOT IN ('int2'::regtype,'int4'::regtype,'int8'::regtype) AND
  NOT (z.atttypid='pg_catalog.uuid'::regtype AND z.atttypid<16384 AND z.attcollation=0::oid
       AND i.indnkeyatts=1 AND z.attnum=i.indkey[0] AND i.indoption[0]=0 AND NOT i.indnullsnotdistinct)) OR z.atttypmod<>-1 OR z.attacl IS NOT NULL OR z.attidentity<>'' OR z.attgenerated<>'' OR z.atthasdef))
AND x.relkind='i' AND x.relpersistence='p' AND x.relnamespace=t.relnamespace AND x.relowner=t.relowner
AND x.relacl IS NULL AND x.reloptions IS NULL AND x.reltablespace=0 AND x.relreplident='n' AND NOT x.relispartition AND NOT x.relhasrules AND NOT x.relhastriggers
AND am.amname='btree' AND am.oid<16384
AND i.indisunique AND NOT i.indisprimary AND NOT i.indisexclusion AND NOT i.indisclustered AND NOT i.indisreplident AND NOT i.indcheckxmin
AND i.indisvalid AND i.indisready AND i.indislive AND i.indimmediate AND i.indnkeyatts>0 AND i.indnatts=i.indnkeyatts
AND i.indexprs IS NULL AND i.indpred IS NULL
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_extension'::regclass AND d.classid='pg_namespace'::regclass AND d.objid=n.oid)
AND NOT EXISTS(
 WITH scope(cls,id) AS (VALUES ('pg_class'::regclass::oid,t.oid),('pg_class'::regclass::oid,x.oid),
 ('pg_type'::regclass::oid,rt.oid),('pg_type'::regclass::oid,ar.oid)),
 expected(classid,objid,objsubid,refclassid,refobjid,refobjsubid,deptype) AS (VALUES
 ('pg_class'::regclass::oid,t.oid,0,'pg_namespace'::regclass::oid,n.oid,0,'n'::"char"),
 ('pg_type'::regclass::oid,rt.oid,0,'pg_class'::regclass::oid,t.oid,0,'i'::"char"),
 ('pg_type'::regclass::oid,ar.oid,0,'pg_type'::regclass::oid,rt.oid,0,'i'::"char")
 UNION ALL SELECT 'pg_class'::regclass::oid,x.oid,0,'pg_class'::regclass::oid,t.oid,col.attnum::int,'a'::"char"
 FROM unnest(i.indkey::smallint[]) col(attnum)),
 observed AS (SELECT d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.refobjsubid,d.deptype FROM pg_depend d
 WHERE EXISTS(SELECT 1 FROM scope s WHERE (s.cls=d.classid AND s.id=d.objid) OR (s.cls=d.refclassid AND s.id=d.refobjid)))
 (SELECT * FROM observed EXCEPT ALL SELECT * FROM expected)
 UNION ALL (SELECT * FROM expected EXCEPT ALL SELECT * FROM observed))
AND NOT EXISTS(SELECT 1 FROM pg_description d WHERE d.classoid='pg_class'::regclass AND d.objoid=x.oid)
AND NOT EXISTS(SELECT 1 FROM pg_seclabel d WHERE (d.classoid='pg_class'::regclass AND d.objoid IN(t.oid,x.oid))
 OR (d.classoid='pg_namespace'::regclass AND d.objoid=n.oid) OR (d.classoid='pg_type'::regclass AND d.objoid IN(rt.oid,ar.oid)))
""";
    // Separate no-index target proof for an ordinary UUID key. Do not broaden
    // the integer DEFAULT/CHECK/other index proofs: the existing marker applies
    // only to integer columns, and this one disappears on index creation.
    // The full dependency multiset is the same as the source index proof,
    // minus the new index and its own single automatic attribute edge.
    private const string StandaloneUuidIndexTargetObservationSql="""
SELECT t.oid::bigint,a.attnum::int,a.attnotnull
FROM pg_class t JOIN pg_namespace n ON n.oid=t.relnamespace
JOIN pg_attribute a ON a.attrelid=t.oid AND a.attnum>0 AND NOT a.attisdropped
JOIN pg_type rt ON rt.oid=t.reltype JOIN pg_type ar ON ar.oid=rt.typarray
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_'
AND quote_ident(n.nspname)=n.nspname::text AND quote_ident(t.relname)=t.relname::text AND quote_ident(a.attname)=a.attname::text
AND t.relkind='r' AND t.relpersistence='p' AND NOT t.relispartition AND NOT t.relrowsecurity AND NOT t.relforcerowsecurity AND NOT t.relhasrules AND NOT t.relhastriggers
AND t.relreplident='d' AND t.reloptions IS NULL AND t.reltablespace=0 AND t.relam=(SELECT oid FROM pg_am WHERE amname='heap' AND oid<16384)
AND a.atttypid='pg_catalog.uuid'::regtype AND a.atttypid<16384 AND a.atttypmod=-1 AND a.attcollation=0::oid
-- The destination must already have the pinned B-tree default opclass, not
-- merely a source index that deparses without an explicit opclass.
AND EXISTS(SELECT 1 FROM pg_opclass op JOIN pg_namespace ons ON ons.oid=op.opcnamespace JOIN pg_am am ON am.oid=op.opcmethod
 WHERE op.opcintype=a.atttypid AND op.opcdefault AND op.oid<16384 AND op.opcname='uuid_ops' AND ons.nspname='pg_catalog'
 AND am.amname='btree' AND am.oid<16384)
AND NOT EXISTS(SELECT 1 FROM pg_inherits h WHERE h.inhrelid=t.oid OR h.inhparent=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_policy p WHERE p.polrelid=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_rewrite w WHERE w.ev_class=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_trigger g WHERE g.tgrelid=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_constraint k WHERE k.conrelid=t.oid OR k.confrelid=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_index q WHERE q.indrelid=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_attribute z WHERE z.attrelid=t.oid AND z.attnum>0 AND
 (z.attisdropped OR (z.attnum<>a.attnum AND z.atttypid NOT IN ('int2'::regtype,'int4'::regtype,'int8'::regtype)) OR
  z.atttypmod<>-1 OR z.attacl IS NOT NULL OR z.attidentity<>'' OR z.attgenerated<>'' OR z.atthasdef))
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_extension'::regclass AND d.classid='pg_namespace'::regclass AND d.objid=n.oid)
AND NOT EXISTS(
 WITH scope(cls,id) AS (VALUES ('pg_class'::regclass::oid,t.oid),('pg_type'::regclass::oid,rt.oid),('pg_type'::regclass::oid,ar.oid)),
 expected(classid,objid,objsubid,refclassid,refobjid,refobjsubid,deptype) AS (VALUES
 ('pg_class'::regclass::oid,t.oid,0,'pg_namespace'::regclass::oid,n.oid,0,'n'::"char"),
 ('pg_type'::regclass::oid,rt.oid,0,'pg_class'::regclass::oid,t.oid,0,'i'::"char"),
 ('pg_type'::regclass::oid,ar.oid,0,'pg_type'::regclass::oid,rt.oid,0,'i'::"char")),
 observed AS (SELECT d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.refobjsubid,d.deptype FROM pg_depend d
 WHERE EXISTS(SELECT 1 FROM scope s WHERE (s.cls=d.classid AND s.id=d.objid) OR (s.cls=d.refclassid AND s.id=d.refobjid)))
 (SELECT * FROM observed EXCEPT ALL SELECT * FROM expected)
 UNION ALL (SELECT * FROM expected EXCEPT ALL SELECT * FROM observed))
AND NOT EXISTS(SELECT 1 FROM pg_seclabel d WHERE (d.classoid='pg_class'::regclass AND d.objoid=t.oid)
 OR (d.classoid='pg_namespace'::regclass AND d.objoid=n.oid) OR (d.classoid='pg_type'::regclass AND d.objoid IN(rt.oid,ar.oid)))
""";
    private static bool OrdinaryStandaloneUuidColumn(ColumnDef c)=>
        c.TypeSchema=="pg_catalog"&&c.Type=="uuid"&&c.Identity==""&&c.Generated==""&&!c.OwnedSequence&&
        c.Collation is null&&c.CollationSchema is null&&c.Options is null&&c.StatisticsTarget==-1&&c.IsLocal&&c.InheritanceCount==0&&
        c.Storage==c.TypeStorage&&c.Compression=="";

    internal static string? StandaloneUniqueIndexEvidence(ObjectKey k,string column,string sql)=>
        StandaloneUniqueIndexEvidence(k,[new StandaloneUniqueIndexKey(column,0)],sql,false);

    internal static string? StandaloneUniqueIndexEvidence(ObjectKey k,ImmutableArray<string> columns,string sql,bool nullsNotDistinct)=>
        columns.IsDefault?null:StandaloneUniqueIndexEvidence(k,columns.Select(n=>new StandaloneUniqueIndexKey(n,0)).ToImmutableArray(),sql,nullsNotDistinct);

    internal static string? StandaloneUniqueIndexEvidence(ObjectKey k,ImmutableArray<StandaloneUniqueIndexKey> keys,string sql,bool nullsNotDistinct)
    {
        if(k.Kind!=ObjectKind.Index||k.Parent is null||keys.IsDefaultOrEmpty||keys.Any(key=>key is null||key.Options is <0 or >3))return null;
        var columns=keys.Select(x=>x.Name);
        if(columns.Distinct(StringComparer.Ordinal).Count()!=keys.Length||
            new[]{k.Schema,k.Parent,k.Name}.Concat(columns).Any(n=>!PlainViewName(n)))return null;
        var canonical="CREATE UNIQUE INDEX "+k.Name+" ON "+k.Schema+"."+k.Parent+" USING btree ("+
            string.Join(", ",keys.Select(key=>key.Name+IndexOrderClause(key.Options)))+")"+NullsNotDistinctClause(nullsNotDistinct);
        if(sql!=canonical)return null;
        return StandaloneUniqueIndexProofPrefix+ModelJson.Serialize(new StandaloneUniqueIndexProof(k.Id,keys,canonical,nullsNotDistinct));
    }

    // PostgreSQL stores DESC and NULLS FIRST in the low two bits of indoption.
    // The spellings below match pg_get_indexdef for ordinary btree keys.
    private static string IndexOrderClause(int options)=>options switch
    {
        0=>"",
        1=>" DESC NULLS LAST",
        2=>" NULLS FIRST",
        3=>" DESC",
        _=>throw new ArgumentOutOfRangeException(nameof(options))
    };

    private static string NullsNotDistinctClause(bool nullsNotDistinct)=>nullsNotDistinct?" NULLS NOT DISTINCT":"";

    private static StandaloneUniqueIndexCandidate? TryStandaloneUniqueIndex(ComparisonReport report,ObjectKey k)
    {
        try
        {
            if(k.Kind!=ObjectKind.Index||k.Parent is null)return null;
            var a=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var b=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            if(!a.TryGetValue(k.Id,out var ix)||!ix.Supported||b.ContainsKey(k.Id))return null;
            var def=Parse<IndexDef>(ix.Definition);if(!def.Valid||def.Method!="btree"||def.Clustered||def.ReplicaIdentity)return null;
            var src=SafeTypeEnvironment(report.Source);var dst=SafeTypeEnvironment(report.Target);
            if(src is null||dst is null||src.ServerVersionNum is not (>=170000 and <180000)||dst.ServerVersionNum is not (>=170000 and <180000)||
                src.HasActiveEventTriggers!=false||dst.HasActiveEventTriggers!=false||src.ServerEncoding!="UTF8"||dst.ServerEncoding!="UTF8")return null;
            var tk=new ObjectKey(ObjectKind.Table,k.Schema,k.Parent);var sk=new ObjectKey(ObjectKind.Schema,k.Schema,k.Schema);
            foreach(var snap in new[]{report.Source,report.Target})
                if(!snap.CoverageLimits.Contains(UniqueEnvironmentEvidence,StringComparer.Ordinal)||!snap.CoverageLimits.Contains(CheckEnvironmentEvidence,StringComparer.Ordinal)||
                    !snap.CoverageLimits.Contains(DefaultEnvironmentEvidence,StringComparer.Ordinal)||!snap.CoverageLimits.Contains(ViewEnvironmentEvidence,StringComparer.Ordinal)||
                    !snap.CoverageLimits.Contains(ViewBaseEvidence(tk),StringComparer.Ordinal)||!snap.CoverageLimits.Contains(UniqueTableEvidence(tk),StringComparer.Ordinal))return null;
            StandaloneUniqueIndexProof[] Proofs(CatalogSnapshot snap)=>snap.CoverageLimits.Where(s=>s.StartsWith(StandaloneUniqueIndexProofPrefix,StringComparison.Ordinal))
                .Select(s=>Parse<StandaloneUniqueIndexProof>(s[StandaloneUniqueIndexProofPrefix.Length..])).Where(s=>s.Id==k.Id).ToArray();
            var matches=Proofs(report.Source);if(matches.Length!=1||Proofs(report.Target).Length!=0)return null;
            var proof=matches[0];var evidence=StandaloneUniqueIndexEvidence(k,proof.Keys,proof.IndexSql,proof.NullsNotDistinct);
            if(evidence is null||def.Sql!=proof.IndexSql||!report.Source.CoverageLimits.Contains(evidence,StringComparer.Ordinal))return null;
            var keyNames=proof.Keys.Select(x=>x.Name).ToArray();
            if(src.MaxIdentifierLength is not >0||dst.MaxIdentifierLength is not >0||
                new[]{k.Schema,k.Name,k.Parent}.Concat(keyNames).Any(n=>n.Length>src.MaxIdentifierLength||n.Length>dst.MaxIdentifierLength))return null;
            if(!a.TryGetValue(tk.Id,out var at)||!b.TryGetValue(tk.Id,out var bt)||!at.Supported||!bt.Supported||at.Definition!=bt.Definition||
                !a.TryGetValue(sk.Id,out var ah)||!b.TryGetValue(sk.Id,out var bh)||!ah.Supported||!bh.Supported||ah.Definition!=bh.Definition)return null;
            var table=Parse<TableDef>(at.Definition);
            if(table.Kind!="r"||table.Persistence!="p"||table.Partition||table.Rls||table.ForceRls||table.Inheritance||table.Options is not null||table.Tablespace is not null||table.AccessMethod!="heap"||table.ReplicaIdentity!="d")return null;
            var ap=new ObjectKey(ObjectKind.Permission,k.Schema,"Table:"+tk.Name);var sp=new ObjectKey(ObjectKind.Permission,k.Schema,"Schema:"+sk.Name);
            if(!a.TryGetValue(ap.Id,out var pa)||!b.TryGetValue(ap.Id,out var pb)||pa.Definition!=pb.Definition||
                !a.TryGetValue(sp.Id,out var qa)||!b.TryGetValue(sp.Id,out var qb)||qa.Definition!=qb.Definition)return null;
            var owner=Parse<PermissionDef>(pa.Definition).Owner;
            var os=OwnerRole(report.Source,owner);var ot=OwnerRole(report.Target,owner);if(os is null||ot is null||os!=ot)return null;
            bool Child(CatalogObject o)=>o.Key.Schema==k.Schema&&o.Key.Parent==k.Parent;
            var ac=a.Values.Where(o=>Child(o)&&o.Key.Kind==ObjectKind.Column).ToDictionary(o=>o.Id,StringComparer.Ordinal);
            var bc=b.Values.Where(o=>Child(o)&&o.Key.Kind==ObjectKind.Column).ToDictionary(o=>o.Id,StringComparer.Ordinal);
            if(ac.Count==0||ac.Count!=bc.Count||ac.Values.Any(o=>!o.Supported||!bc.TryGetValue(o.Id,out var c)||!c.Supported||o.Definition!=c.Definition||!o.Dependencies.SequenceEqual(c.Dependencies)))return null;
            var removed=ImmutableArray.CreateBuilder<string>();
            var nullableUuid=false;
            var tableMarker=CheckTableEvidence(tk);
            if(!report.Target.CoverageLimits.Contains(tableMarker,StringComparer.Ordinal)||report.Source.CoverageLimits.Contains(tableMarker,StringComparer.Ordinal))return null;
            removed.Add(tableMarker);
            foreach(var o in ac.Values)
            {
                var c=Parse<ColumnDef>(o.Definition);
                bool uuid=OrdinaryStandaloneUuidColumn(c)&&keyNames.Length==1&&keyNames[0]==o.Key.Name&&
                    proof.Keys[0].Options==0&&!proof.NullsNotDistinct;
                if((!OrdinaryIntegerIndexColumn(c)&&!uuid)||c.Default is not null||
                    !o.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([tk.Id]))return null;
                if(uuid&&!c.NotNull)nullableUuid=true;
                var marker=uuid?(c.NotNull?StandaloneUuidIndexTargetEvidence(o.Key):StandaloneNullableUuidIndexTargetEvidence(o.Key)):IndependentDefaultColumnEvidence(o.Key);
                if(uuid)
                {
                    var alternate=c.NotNull?StandaloneNullableUuidIndexTargetEvidence(o.Key):StandaloneUuidIndexTargetEvidence(o.Key);
                    if(report.Target.CoverageLimits.Contains(alternate,StringComparer.Ordinal)||report.Source.CoverageLimits.Contains(alternate,StringComparer.Ordinal))return null;
                }
                if(!report.Target.CoverageLimits.Contains(marker,StringComparer.Ordinal)||report.Source.CoverageLimits.Contains(marker,StringComparer.Ordinal))return null;
                removed.Add(marker);
            }
            var nullableSourceEvidence=StandaloneNullableUuidIndexSourceEvidence(k);
            if(report.Source.CoverageLimits.Contains(nullableSourceEvidence,StringComparer.Ordinal)!=nullableUuid||
                report.Target.CoverageLimits.Contains(nullableSourceEvidence,StringComparer.Ordinal))return null;
            var columns=keyNames.Select(n=>new ObjectKey(ObjectKind.Column,k.Schema,n,k.Parent).Id).ToArray();
            if(columns.Any(id=>!ac.ContainsKey(id))||
                !ix.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([tk.Id,..columns]))return null;
            foreach(var snap in new[]{report.Source,report.Target})
                if(snap.Objects.Any(o=>Child(o)&&(o.Key.Kind is ObjectKind.Constraint or ObjectKind.Trigger or ObjectKind.Policy or ObjectKind.Permission||
                    o.Key.Kind==ObjectKind.Index&&o.Id!=k.Id))||
                    snap.Objects.Any(o=>o.Key.Kind==ObjectKind.Constraint&&(o.Dependencies.Contains(tk.Id,StringComparer.Ordinal)||o.Dependencies.Intersect(columns,StringComparer.Ordinal).Any())))return null;
            var ae=IndexEvidence(report.Source);var be=IndexEvidence(report.Target);var an=RelationNames(report.Source);var bn=RelationNames(report.Target);
            if(ae is null||be is null||an is null||bn is null||!an.Names.Contains(new RelationNamespaceName(k.Schema,k.Name,"i"))||
                bn.Names.Any(n=>n.Schema==k.Schema&&n.Name==k.Name))return null;
            var sourceIndexes=ae.Indexes.Where(x=>x.Schema==tk.Schema&&x.Table==tk.Name).ToArray();
            if(sourceIndexes.Length!=1||be.Indexes.Any(x=>x.Schema==tk.Schema&&x.Table==tk.Name))return null;
            var entry=sourceIndexes[0];
            if(entry.Name!=k.Name||entry.Owner!=owner||entry.Ordinary!=false||!entry.Keys.SequenceEqual(keyNames,StringComparer.Ordinal))return null;
            var expectedProof=b[IndexProofKey.Id] with{Definition=ModelJson.Serialize(be with{Indexes=OrderIndexProof(be.Indexes.Add(entry))})};
            var expectedNames=b[RelationNamespaceKey.Id] with{Definition=ModelJson.Serialize(bn with{Names=OrderRelationNamespace(bn.Names.Add(new RelationNamespaceName(k.Schema,k.Name,"i")))})};
            return new("SET LOCAL default_tablespace = '';\nCREATE UNIQUE INDEX "+Q(k.Name)+" ON "+Name(tk)+" USING btree ("+string.Join(", ",proof.Keys.Select(key=>Q(key.Name)+IndexOrderClause(key.Options)))+")"+NullsNotDistinctClause(proof.NullsNotDistinct)+";",
                tk,owner,[ix,expectedProof,expectedNames],nullableUuid?[evidence,nullableSourceEvidence]:[evidence],removed.ToImmutable(),nullableUuid);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }
    private static bool IsStandaloneUniqueIndexChange(PlanChange change,ComparisonReport report)
    {
        if(change.Key.Kind!=ObjectKind.Index||change.Action!=ChangeAction.Add)return false;
        try
        {
            var c=report.Source.Objects.SingleOrDefault(x=>x.Id==change.Id);
            return c is not null&&Parse<IndexDef>(c.Definition).Sql.StartsWith("CREATE UNIQUE INDEX ",StringComparison.Ordinal);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException){return false;}
    }
    public static bool IsStandaloneUniqueIndexScope(ExportPlan plan,ComparisonReport report)=>plan.Engine==Engine.PostgreSql&&plan.Changes.Length==1&&IsStandaloneUniqueIndexChange(plan.Changes[0],report);
    public static string? ExplainStandaloneUniqueIndexApply(ExportPlan plan,ComparisonReport report)=>PrepareStandaloneUniqueIndexApply(plan,report) is not null?null:
        "pg_unique_index_proof: Only a new standalone ordinary UNIQUE btree on existing integer columns with verified key order and NULL handling or one existing NOT NULL uuid ASC key with default NULL handling (nullable uuid preview only until native gate), with independent heap, owner, namespace and exact native dependency proof may apply automatically.";
    public static PostgreSqlStandaloneUniqueIndexExecution? PrepareStandaloneUniqueIndexApply(ExportPlan plan,ComparisonReport report)
    {
        if(!IsStandaloneUniqueIndexScope(plan,report)||report.Engine!=Engine.PostgreSql||plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||
            plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||plan.Requested.Length!=1||plan.Included.Length!=1||!plan.AddedDependencies.IsEmpty)return null;
        var d=plan.Changes[0];if(d.Id!=d.Key.Id||plan.Requested[0]!=d.Id||plan.Included[0]!=d.Id||d.Risks.Contains(Risk.PossibleDataLoss))return null;
        var candidate=TryStandaloneUniqueIndex(report,d.Key);var actual=report.Differences.SingleOrDefault(x=>x.Id==d.Id);
        if(candidate is null||candidate.NullableUuid&&!StandaloneNullableUuidIndexNativeGatePassed||actual is null||!actual.ExportSupported||actual.Action!=ChangeAction.Add||actual.SourceDefinition!=candidate.Expected[0].Definition||actual.TargetDefinition is not null||
            plan.Script!=new StringBuilder(DdlExportHeader).AppendLine(candidate.Sql).AppendLine("COMMIT;").ToString())return null;
        return new(candidate.Sql,candidate.Table,candidate.Owner,candidate.Expected,candidate.Evidence,candidate.RemovedCoverage);
    }
}
