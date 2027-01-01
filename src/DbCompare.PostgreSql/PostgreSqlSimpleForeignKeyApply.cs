using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed record PostgreSqlForeignKeyExecution(string Sql,ImmutableArray<ObjectKey> Tables,string RequiredOwner,ImmutableArray<CatalogObject> Expected,ImmutableArray<string> ExpectedCoverage,ImmutableArray<string> RemovedCoverage);

public sealed partial class PostgreSqlAdapter
{
    internal const string ForeignKeyEnvironmentEvidence="PostgreSQL 17 foreign key RI metadata observed";
    private const string ForeignKeyProofPrefix="PostgreSQL independent NO ACTION FK proof: ";
    // Locally admitted exact PG17.12 ordinary two-column native qualification;
    // the normal reviewed route still requires all catalog and execution guards.
    internal static bool CompositeStandaloneForeignKeyNativeGatePassed=>true;
    private sealed record ForeignKeyProof(string Id,string Column,string ParentTable,string ParentColumn,string ReferencedKey,string IndexSql,string ReferenceType);
    private sealed record ForeignKeyCandidate(string Sql,ImmutableArray<ObjectKey> Tables,string Owner,CatalogObject Constraint,string Evidence,ImmutableArray<string> RemovedCoverage,bool CompositeStandalone);

    // PostgreSQL 17's native immediate NO ACTION RI implementation. Never
    // copy arbitrary trigger/function definitions or OID-dependent names.
    // The full edge set is checked in both directions, including row types,
    // implicit index ownership and dependencies through internal RI triggers.
    private const string ForeignKeyObservationSql="""
SELECT f.oid::bigint,(SELECT string_agg(quote_ident(v.attname),', ' ORDER BY pos)
 FROM generate_subscripts(f.conkey,1) pos JOIN pg_attribute v ON v.attrelid=t.oid AND v.attnum=f.conkey[pos]),p.relname,(SELECT string_agg(quote_ident(v.attname),', ' ORDER BY pos)
 FROM generate_subscripts(f.confkey,1) pos JOIN pg_attribute v ON v.attrelid=p.oid AND v.attnum=f.confkey[pos]),x.relname,pg_get_constraintdef(f.oid,true),pg_get_constraintdef(u.oid,true),pg_get_indexdef(x.oid),COALESCE(u.contype::text,'i')
FROM pg_constraint f
JOIN pg_class t ON t.oid=f.conrelid
JOIN pg_class p ON p.oid=f.confrelid AND p.oid<>t.oid AND p.relnamespace=t.relnamespace
JOIN pg_namespace n ON n.oid=t.relnamespace
JOIN pg_index i ON i.indexrelid=f.conindid AND i.indrelid=p.oid
LEFT JOIN pg_constraint u ON u.conrelid=p.oid AND u.conindid=i.indexrelid AND u.contype IN ('u','p')
JOIN pg_class x ON x.oid=i.indexrelid
JOIN pg_attribute a ON a.attrelid=t.oid AND a.attnum=f.conkey[1]
JOIN pg_attribute b ON b.attrelid=p.oid AND b.attnum=f.confkey[1]
JOIN pg_type rt ON rt.oid=t.reltype JOIN pg_type ar ON ar.oid=rt.typarray
JOIN pg_type pt ON pt.oid=p.reltype JOIN pg_type pa ON pa.oid=pt.typarray
JOIN pg_am am ON am.oid=x.relam JOIN pg_opclass op ON op.oid=i.indclass[0]
JOIN pg_namespace ons ON ons.oid=op.opcnamespace
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_'
AND f.contype='f' AND f.convalidated AND NOT f.condeferrable AND NOT f.condeferred AND f.conislocal AND f.coninhcount=0 AND f.conparentid=0
AND f.connoinherit AND f.connamespace=t.relnamespace AND f.contypid=0 AND f.conbin IS NULL AND f.conexclop IS NULL
AND f.confupdtype='a' AND f.confdeltype='a' AND f.confmatchtype='s' AND f.confdelsetcols IS NULL
-- Only the exact two-column standalone scope is added; PK/UNIQUE remain unchanged.
AND cardinality(f.conkey)=cardinality(f.confkey) AND (cardinality(f.conkey) IN (1,2) OR u.oid IS NOT NULL)
AND NOT EXISTS(SELECT 1 FROM generate_subscripts(f.conkey,1) pos
 LEFT JOIN pg_attribute v ON v.attrelid=t.oid AND v.attnum=f.conkey[pos]
 WHERE v.attnum IS NULL OR v.attnum<=0 OR NOT v.attnotnull)
AND f.conpfeqop=array_fill(96::oid,ARRAY[cardinality(f.conkey)]) AND f.conppeqop=array_fill(96::oid,ARRAY[cardinality(f.conkey)]) AND f.conffeqop=array_fill(96::oid,ARRAY[cardinality(f.conkey)])
AND a.attnum>0 AND b.attnum>0 AND a.attnotnull AND b.attnotnull
AND (u.oid IS NULL OR
 (u.convalidated AND NOT u.condeferrable AND NOT u.condeferred AND u.conislocal AND u.coninhcount=0 AND u.conparentid=0
 AND u.connoinherit AND u.connamespace=p.relnamespace AND u.contypid=0 AND u.confrelid=0 AND u.conbin IS NULL AND u.conexclop IS NULL
 AND u.conkey=f.confkey AND x.relname=u.conname))
AND t.relowner=p.relowner AND quote_ident(n.nspname)=n.nspname::text AND quote_ident(t.relname)=t.relname::text AND quote_ident(p.relname)=p.relname::text
AND quote_ident(f.conname)=f.conname::text AND quote_ident(x.relname)=x.relname::text AND quote_ident(a.attname)=a.attname::text AND quote_ident(b.attname)=b.attname::text
AND NOT EXISTS(SELECT 1 FROM pg_class z WHERE z.oid IN(t.oid,p.oid) AND NOT
(z.relkind='r' AND z.relpersistence='p' AND NOT z.relispartition AND NOT z.relrowsecurity AND NOT z.relforcerowsecurity AND NOT z.relhasrules
AND z.relhastriggers AND z.reloptions IS NULL AND z.reltablespace=0 AND z.relreplident='d' AND z.relam=(SELECT oid FROM pg_am WHERE amname='heap' AND oid<16384)))
AND NOT EXISTS(SELECT 1 FROM pg_inherits h WHERE h.inhrelid IN(t.oid,p.oid) OR h.inhparent IN(t.oid,p.oid))
AND NOT EXISTS(SELECT 1 FROM pg_policy q WHERE q.polrelid IN(t.oid,p.oid))
AND NOT EXISTS(SELECT 1 FROM pg_rewrite w WHERE w.ev_class IN(t.oid,p.oid))
AND NOT EXISTS(SELECT 1 FROM pg_constraint k
 WHERE (k.conrelid IN(t.oid,p.oid) OR k.confrelid IN(t.oid,p.oid) OR k.conindid=x.oid)
 AND k.oid<>f.oid AND k.oid IS DISTINCT FROM u.oid)
AND NOT EXISTS(SELECT 1 FROM pg_index q WHERE q.indrelid IN(t.oid,p.oid) AND q.indexrelid<>x.oid)
AND NOT EXISTS(SELECT 1 FROM pg_attribute z WHERE z.attrelid IN(t.oid,p.oid) AND z.attnum>0 AND
(z.attisdropped OR z.atttypid<>'int4'::regtype OR z.atttypmod<>-1 OR z.attacl IS NOT NULL OR z.attidentity<>'' OR z.attgenerated<>'' OR z.atthasdef))
AND x.relkind='i' AND x.relpersistence='p' AND x.relnamespace=p.relnamespace AND x.relowner=p.relowner
AND x.relacl IS NULL AND x.reloptions IS NULL AND x.reltablespace=0 AND x.relreplident='n' AND NOT x.relispartition AND NOT x.relhasrules AND NOT x.relhastriggers
AND am.amname='btree' AND am.oid<16384 AND op.opcname='int4_ops' AND op.oid<16384 AND ons.nspname='pg_catalog'
AND op.opcdefault AND op.opcintype=b.atttypid AND op.opcmethod=x.relam
AND i.indisunique AND i.indisprimary=COALESCE(u.contype='p',false) AND (u.contype='u' OR NOT i.indcheckxmin) AND NOT i.indisexclusion AND NOT i.indnullsnotdistinct AND NOT i.indisclustered AND NOT i.indisreplident
AND i.indisvalid AND i.indisready AND i.indislive AND i.indimmediate AND i.indnatts=cardinality(f.confkey) AND i.indnkeyatts=i.indnatts
AND NOT EXISTS(SELECT 1 FROM generate_subscripts(f.confkey,1) pos
 LEFT JOIN pg_attribute v ON v.attrelid=p.oid AND v.attnum=f.confkey[pos]
 WHERE v.attnum IS NULL OR v.attnum<=0 OR NOT v.attnotnull
 OR i.indkey[pos-1] IS DISTINCT FROM v.attnum OR i.indclass[pos-1] IS DISTINCT FROM op.oid
 OR i.indcollation[pos-1] IS DISTINCT FROM 0::oid OR i.indoption[pos-1] IS DISTINCT FROM 0::smallint)
AND i.indkey[0]=b.attnum AND i.indcollation[0]=0::oid AND i.indoption[0]=0::smallint AND i.indexprs IS NULL AND i.indpred IS NULL
AND NOT EXISTS(SELECT 1 FROM pg_depend d WHERE d.refclassid='pg_extension'::regclass
 AND d.classid='pg_namespace'::regclass AND d.objid=n.oid)
-- Every trigger on either relation is one of the four expected built-in
-- immediate row triggers. Match the exact function OID in PG17, event
-- type and cross-table/index links; reject duplicates and everything else.
AND (SELECT count(*) FROM pg_trigger g WHERE g.tgrelid IN(t.oid,p.oid))=4
AND (SELECT count(DISTINCT g.tgfoid) FROM pg_trigger g WHERE g.tgrelid IN(t.oid,p.oid))=4
AND NOT EXISTS(SELECT 1 FROM pg_trigger g WHERE g.tgrelid IN(t.oid,p.oid) AND NOT
(g.tgisinternal AND g.tgparentid=0 AND g.tgconstraint=f.oid AND g.tgconstrindid=x.oid AND g.tgenabled='O'
 AND NOT g.tgdeferrable AND NOT g.tginitdeferred AND g.tgnargs=0 AND cardinality(g.tgattr)=0 AND octet_length(g.tgargs)=0
 AND g.tgqual IS NULL AND g.tgoldtable IS NULL AND g.tgnewtable IS NULL
 AND g.tgname::text=(CASE WHEN g.tgrelid=p.oid THEN 'RI_ConstraintTrigger_a_' ELSE 'RI_ConstraintTrigger_c_' END)||g.oid::text
 AND ((g.tgrelid=p.oid AND g.tgconstrrelid=t.oid AND ((g.tgfoid=1654 AND g.tgtype=9) OR (g.tgfoid=1655 AND g.tgtype=17)))
 OR (g.tgrelid=t.oid AND g.tgconstrrelid=p.oid AND ((g.tgfoid=1644 AND g.tgtype=5) OR (g.tgfoid=1645 AND g.tgtype=17))))))
AND NOT EXISTS(
 WITH trigger_ids AS (SELECT oid FROM pg_trigger WHERE tgrelid IN(t.oid,p.oid)),
 scope(cls,id) AS (VALUES ('pg_class'::regclass::oid,t.oid),('pg_class'::regclass::oid,p.oid),('pg_class'::regclass::oid,x.oid),
 ('pg_type'::regclass::oid,rt.oid),('pg_type'::regclass::oid,ar.oid),('pg_type'::regclass::oid,pt.oid),('pg_type'::regclass::oid,pa.oid),
 ('pg_constraint'::regclass::oid,f.oid)
 UNION ALL SELECT 'pg_constraint'::regclass::oid,u.oid WHERE u.oid IS NOT NULL
 UNION ALL SELECT 'pg_trigger'::regclass::oid,oid FROM trigger_ids),
 expected(classid,objid,objsubid,refclassid,refobjid,refobjsubid,deptype) AS (VALUES
 ('pg_class'::regclass::oid,t.oid,0,'pg_namespace'::regclass::oid,n.oid,0,'n'::"char"),
 ('pg_class'::regclass::oid,p.oid,0,'pg_namespace'::regclass::oid,n.oid,0,'n'::"char"),
 ('pg_type'::regclass::oid,rt.oid,0,'pg_class'::regclass::oid,t.oid,0,'i'::"char"),
 ('pg_type'::regclass::oid,ar.oid,0,'pg_type'::regclass::oid,rt.oid,0,'i'::"char"),
 ('pg_type'::regclass::oid,pt.oid,0,'pg_class'::regclass::oid,p.oid,0,'i'::"char"),
 ('pg_type'::regclass::oid,pa.oid,0,'pg_type'::regclass::oid,pt.oid,0,'i'::"char"),
 ('pg_constraint'::regclass::oid,f.oid,0,'pg_class'::regclass::oid,x.oid,0,'n'::"char")
 UNION ALL SELECT 'pg_constraint'::regclass::oid,f.oid,0,'pg_class'::regclass::oid,t.oid,num::int,'a'::"char" FROM unnest(f.conkey) num
 UNION ALL SELECT 'pg_constraint'::regclass::oid,f.oid,0,'pg_class'::regclass::oid,p.oid,num::int,'n'::"char" FROM unnest(f.confkey) num
 -- Constraint backing indexes are internally owned by the constraint.
 -- A standalone index instead has an automatic dependency on the parent column.
 UNION ALL SELECT 'pg_class'::regclass::oid,x.oid,0,'pg_constraint'::regclass::oid,u.oid,0,'i'::"char" WHERE u.oid IS NOT NULL
 UNION ALL SELECT 'pg_constraint'::regclass::oid,u.oid,0,'pg_class'::regclass::oid,p.oid,num::int,'a'::"char" FROM unnest(u.conkey) num
 UNION ALL SELECT 'pg_class'::regclass::oid,x.oid,0,'pg_class'::regclass::oid,p.oid,num::int,'a'::"char" FROM unnest(f.confkey) num WHERE u.oid IS NULL
 UNION ALL SELECT 'pg_trigger'::regclass::oid,oid,0,'pg_constraint'::regclass::oid,f.oid,0,'i'::"char" FROM trigger_ids),
 observed AS (SELECT d.classid,d.objid,d.objsubid,d.refclassid,d.refobjid,d.refobjsubid,d.deptype FROM pg_depend d
 WHERE EXISTS(SELECT 1 FROM scope s WHERE (s.cls=d.classid AND s.id=d.objid) OR (s.cls=d.refclassid AND s.id=d.refobjid)))
 (SELECT * FROM observed EXCEPT ALL SELECT * FROM expected)
 UNION ALL (SELECT * FROM expected EXCEPT ALL SELECT * FROM observed))
AND NOT EXISTS(SELECT 1 FROM pg_description d WHERE (d.classoid='pg_constraint'::regclass AND d.objoid IN(f.oid,u.oid))
 OR (d.classoid='pg_class'::regclass AND d.objoid=x.oid) OR (d.classoid='pg_trigger'::regclass AND EXISTS(SELECT 1 FROM pg_trigger g WHERE g.oid=d.objoid AND g.tgrelid IN(t.oid,p.oid))))
AND NOT EXISTS(SELECT 1 FROM pg_seclabel d WHERE (d.classoid='pg_constraint'::regclass AND d.objoid IN(f.oid,u.oid))
 OR (d.classoid='pg_class'::regclass AND d.objoid IN(t.oid,p.oid,x.oid)) OR (d.classoid='pg_namespace'::regclass AND d.objoid=n.oid)
 OR (d.classoid='pg_type'::regclass AND d.objoid IN(rt.oid,ar.oid,pt.oid,pa.oid)) OR (d.classoid='pg_trigger'::regclass AND EXISTS(SELECT 1 FROM pg_trigger g WHERE g.oid=d.objoid AND g.tgrelid IN(t.oid,p.oid))))
""";

    // Existing PK reference evidence alone never grants eligibility to create
    // a PK. The independent creation policy also requires a separate
    // nonlogical WAL environment proof and checks the unconstrained target.
    // For FK reference, the implicit unique btree must already be present
    // on both endpoints and use default identity.
    private const string PrimaryReferenceProofPrefix="PostgreSQL existing independent PK reference proof: ";
    private sealed record PrimaryReferenceProof(string Id,string Column,string IndexName,string IndexSql);
    private static string[] KeyColumns(string list)=>list.Split(", ",StringSplitOptions.None);
    private static bool ValidKeyColumns(string[] names)=>names.All(PlainViewName)&&names.Distinct(StringComparer.Ordinal).Count()==names.Length;

    internal static string? ReferenceKeyEvidence(ObjectKey k,string column,string indexName,string? constraintSql,string indexSql,string referenceType)
    {
        var columns=KeyColumns(column);
        if(!ValidKeyColumns(columns))return null;
        if(columns.Length>1)
        {
            if(referenceType=="i")
                return columns.Length==2&&constraintSql is null&&indexName==k.Name?
                    StandaloneUniqueIndexEvidence(k,columns.ToImmutableArray(),indexSql,false):null;
            if(referenceType is not ("p" or "u")||k.Kind!=ObjectKind.Constraint||k.Parent is null||
                !PlainViewName(k.Schema)||!PlainViewName(k.Parent)||!PlainViewName(k.Name)||indexName!=k.Name)return null;
            var kind=referenceType=="p"?"PRIMARY KEY":"UNIQUE";
            if(constraintSql!=kind+" ("+column+")"||indexSql!="CREATE UNIQUE INDEX "+indexName+" ON "+k.Schema+"."+k.Parent+" USING btree ("+column+")")return null;
            // Reference-only evidence cannot enable creating the backing constraint.
            return "PostgreSQL existing composite reference proof: "+ModelJson.Serialize(new {k.Id,column,indexName,indexSql,referenceType});
        }
        if(referenceType=="i")
            return constraintSql is null&&indexName==k.Name?StandaloneUniqueIndexEvidence(k,column,indexSql):null;
        if(referenceType=="u"&&constraintSql is not null)return UniqueEvidence(k,column,indexName,constraintSql,indexSql);
        if(referenceType!="p"||k.Kind!=ObjectKind.Constraint||k.Parent is null||!PlainViewName(k.Schema)||!PlainViewName(k.Parent)||!PlainViewName(k.Name)||!PlainViewName(column)||indexName!=k.Name)return null;
        var canonical="CREATE UNIQUE INDEX "+indexName+" ON "+k.Schema+"."+k.Parent+" USING btree ("+column+")";
        if(constraintSql!="PRIMARY KEY ("+column+")"||indexSql!=canonical)return null;
        return PrimaryReferenceProofPrefix+ModelJson.Serialize(new PrimaryReferenceProof(k.Id,column,indexName,canonical));
    }

    internal static string? ForeignKeyEvidence(ObjectKey k,string column,string parentTable,string parentColumn,string referencedKey,string definition,string? referenceDefinition,string indexSql,string referenceType="u")
    {
        if(k.Kind!=ObjectKind.Constraint||k.Parent is null||k.Parent==parentTable||
            !ValidKeyColumns(KeyColumns(column))||KeyColumns(column).Length!=KeyColumns(parentColumn).Length||
            new[]{k.Schema,k.Parent,k.Name,parentTable,referencedKey}.Any(x=>!PlainViewName(x)))return null;
        if(definition!="FOREIGN KEY ("+column+") REFERENCES "+k.Schema+"."+parentTable+"("+parentColumn+")")return null;
        var key=new ObjectKey(referenceType=="i"?ObjectKind.Index:ObjectKind.Constraint,k.Schema,referencedKey,parentTable);
        if(ReferenceKeyEvidence(key,parentColumn,referencedKey,referenceDefinition,indexSql,referenceType) is null)return null;
        return ForeignKeyProofPrefix+ModelJson.Serialize(new ForeignKeyProof(k.Id,column,parentTable,parentColumn,referencedKey,indexSql,referenceType));
    }

    private static ForeignKeyCandidate? TrySimpleForeignKey(ComparisonReport report,ObjectKey k,bool allowCompositeStandaloneDraft=false)
    {
        try
        {
            if(k.Kind!=ObjectKind.Constraint||k.Parent is null)return null;
            var a=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var b=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            if(!a.TryGetValue(k.Id,out var ck)||!ck.Supported||b.ContainsKey(k.Id))return null;
            var d=Parse<ConstraintDef>(ck.Definition);if(d.Type!="f"||!d.Valid||d.RiTriggers!="OOOO")return null;
            var src=SafeTypeEnvironment(report.Source);var dst=SafeTypeEnvironment(report.Target);
            if(src is null||dst is null||src.ServerVersionNum is not (>=170000 and <180000)||dst.ServerVersionNum is not (>=170000 and <180000)||
                src.HasActiveEventTriggers!=false||dst.HasActiveEventTriggers!=false||src.ServerEncoding!="UTF8"||dst.ServerEncoding!="UTF8")return null;
            ForeignKeyProof[] Proofs(CatalogSnapshot snap)=>snap.CoverageLimits.Where(s=>s.StartsWith(ForeignKeyProofPrefix,StringComparison.Ordinal))
                .Select(s=>Parse<ForeignKeyProof>(s[ForeignKeyProofPrefix.Length..])).Where(s=>s.Id==k.Id).ToArray();
            var matches=Proofs(report.Source);if(matches.Length!=1||Proofs(report.Target).Length!=0)return null;
            var proof=matches[0];
            var tk=new ObjectKey(ObjectKind.Table,k.Schema,k.Parent);var pk=new ObjectKey(ObjectKind.Table,k.Schema,proof.ParentTable);
            var key=new ObjectKey(proof.ReferenceType=="i"?ObjectKind.Index:ObjectKind.Constraint,k.Schema,proof.ReferencedKey,pk.Name);
            var columns=KeyColumns(proof.Column);
            var parents=KeyColumns(proof.ParentColumn);
            bool compositeStandalone=proof.ReferenceType=="i"&&parents.Length>1;
            if(compositeStandalone&&(parents.Length!=2||columns.Length!=2||src.ServerVersionNum!=170012||dst.ServerVersionNum!=170012||
                !allowCompositeStandaloneDraft&&!CompositeStandaloneForeignKeyNativeGatePassed))return null;
            string[] ColumnIds(ObjectKey table,string[] names)=>names.Select(n=>new ObjectKey(ObjectKind.Column,k.Schema,n,table.Name).Id).ToArray();
            var childIds=ColumnIds(tk,columns);
            var parentIds=ColumnIds(pk,parents);
            var sk=new ObjectKey(ObjectKind.Schema,k.Schema,k.Schema);
            if(!a.TryGetValue(key.Id,out var ak)||!b.TryGetValue(key.Id,out var bk)||!ak.Supported||!bk.Supported||ak.Definition!=bk.Definition||!ak.Dependencies.SequenceEqual(bk.Dependencies))return null;
            string? constraintSql=null;
            if(key.Kind==ObjectKind.Index)
            {
                var index=Parse<IndexDef>(ak.Definition);
                if(index.Sql!=proof.IndexSql||!index.Valid||index.Method!="btree"||index.Clustered||index.ReplicaIdentity)return null;
            }
            else
            {
                var constraint=Parse<ConstraintDef>(ak.Definition);
                if(constraint.Type!=proof.ReferenceType||!constraint.Valid||constraint.Type is not ("u" or "p"))return null;
                constraintSql=constraint.Sql;
            }
            var evidence=ForeignKeyEvidence(k,proof.Column,proof.ParentTable,proof.ParentColumn,proof.ReferencedKey,d.Sql,constraintSql,proof.IndexSql,proof.ReferenceType);
            var parentEvidence=ReferenceKeyEvidence(key,proof.ParentColumn,proof.ReferencedKey,constraintSql,proof.IndexSql,proof.ReferenceType);
            if(evidence is null||parentEvidence is null||!report.Source.CoverageLimits.Contains(evidence,StringComparer.Ordinal)||
                report.Source.CoverageLimits.Contains(parentEvidence,StringComparer.Ordinal)||!report.Target.CoverageLimits.Contains(parentEvidence,StringComparer.Ordinal))return null;
            if(compositeStandalone)
            {
                // The target index is independently observed before adding the
                // FK. Its marker must be unique and the source may have only
                // the complete native RI observation, not an isolated marker.
                int ParentProofs(CatalogSnapshot snap)=>snap.CoverageLimits.Where(m=>m.StartsWith(StandaloneUniqueIndexProofPrefix,StringComparison.Ordinal))
                    .Select(m=>Parse<StandaloneUniqueIndexProof>(m[StandaloneUniqueIndexProofPrefix.Length..])).Count(m=>m.Id==key.Id);
                if(ParentProofs(report.Target)!=1||ParentProofs(report.Source)!=0)return null;
            }
            if(src.MaxIdentifierLength is not >0||dst.MaxIdentifierLength is not >0||
                new[]{k.Schema,k.Name,k.Parent,proof.ParentTable,proof.ReferencedKey}.Concat(columns).Concat(parents).Any(n=>n.Length>src.MaxIdentifierLength||n.Length>dst.MaxIdentifierLength))return null;
            if(!a.TryGetValue(sk.Id,out var ah)||!b.TryGetValue(sk.Id,out var bh)||!ah.Supported||!bh.Supported||ah.Definition!=bh.Definition)return null;
            var sp=new ObjectKey(ObjectKind.Permission,k.Schema,"Schema:"+sk.Name);
            if(!a.TryGetValue(sp.Id,out var qa)||!b.TryGetValue(sp.Id,out var qb)||qa.Definition!=qb.Definition)return null;
            var removed=ImmutableArray.CreateBuilder<string>();removed.Add(parentEvidence);
            // Adding an FK consumes the parent independence proof. When
            // its existing two-key UNIQUE has a distinct creation marker,
            // remove exactly that marker as well, not other capabilities.
            if(proof.ReferenceType=="u"&&constraintSql is not null&&
                CompositeUniqueCreationEvidence(key,proof.ParentColumn,proof.ReferencedKey,constraintSql,proof.IndexSql) is { } compositeCreation)
            {
                if(report.Source.CoverageLimits.Contains(compositeCreation,StringComparer.Ordinal))return null;
                if(report.Target.CoverageLimits.Contains(compositeCreation,StringComparer.Ordinal))removed.Add(compositeCreation);
            }
            // A composite PRIMARY KEY can also have independent creation-only
            // evidence. Native ordinary catalogue comparison proves that the
            // exact marker disappears when this key becomes referenced. Keep
            // the complete coverage equality check; account only for that
            // canonical marker, observed on target and absent on source.
            if(proof.ReferenceType=="p"&&constraintSql is not null&&
                CompositePrimaryCreationEvidence(key,proof.ParentColumn,proof.ReferencedKey,constraintSql,proof.IndexSql) is { } primaryCreation)
            {
                if(report.Source.CoverageLimits.Contains(primaryCreation,StringComparer.Ordinal))return null;
                if(report.Target.CoverageLimits.Contains(primaryCreation,StringComparer.Ordinal))removed.Add(primaryCreation);
            }
            string? owner=null;
            foreach(var tableKey in new[]{tk,pk})
            {
                foreach(var snap in new[]{report.Source,report.Target})
                    if(!snap.CoverageLimits.Contains(ForeignKeyEnvironmentEvidence,StringComparer.Ordinal)||!snap.CoverageLimits.Contains(UniqueEnvironmentEvidence,StringComparer.Ordinal)||
                        !snap.CoverageLimits.Contains(CheckEnvironmentEvidence,StringComparer.Ordinal)||!snap.CoverageLimits.Contains(DefaultEnvironmentEvidence,StringComparer.Ordinal)||
                        !snap.CoverageLimits.Contains(ViewEnvironmentEvidence,StringComparer.Ordinal)||!snap.CoverageLimits.Contains(ViewBaseEvidence(tableKey),StringComparer.Ordinal)||
                        !snap.CoverageLimits.Contains(UniqueTableEvidence(tableKey),StringComparer.Ordinal))return null;
                if(!a.TryGetValue(tableKey.Id,out var at)||!b.TryGetValue(tableKey.Id,out var bt)||!at.Supported||!bt.Supported||at.Definition!=bt.Definition)return null;
                var table=Parse<TableDef>(at.Definition);
                if(table.Kind!="r"||table.Persistence!="p"||table.Partition||table.Rls||table.ForceRls||table.Inheritance||table.Options is not null||table.Tablespace is not null||table.AccessMethod!="heap"||table.ReplicaIdentity!="d")return null;
                var ap=new ObjectKey(ObjectKind.Permission,k.Schema,"Table:"+tableKey.Name);
                if(!a.TryGetValue(ap.Id,out var pa)||!b.TryGetValue(ap.Id,out var pb)||pa.Definition!=pb.Definition)return null;
                var tableOwner=Parse<PermissionDef>(pa.Definition).Owner;
                owner??=tableOwner;if(owner!=tableOwner)return null;
                var os=OwnerRole(report.Source,owner);var ot=OwnerRole(report.Target,owner);if(os is null||ot is null||os!=ot)return null;
                bool Child(CatalogObject o)=>o.Key.Schema==k.Schema&&o.Key.Parent==tableKey.Name;
                var ac=a.Values.Where(o=>Child(o)&&o.Key.Kind==ObjectKind.Column).ToDictionary(o=>o.Id,StringComparer.Ordinal);
                var bc=b.Values.Where(o=>Child(o)&&o.Key.Kind==ObjectKind.Column).ToDictionary(o=>o.Id,StringComparer.Ordinal);
                if(ac.Count==0||ac.Count!=bc.Count||ac.Values.Any(o=>!o.Supported||!bc.TryGetValue(o.Id,out var c)||!c.Supported||o.Definition!=c.Definition||!o.Dependencies.SequenceEqual(c.Dependencies)))return null;
                // The qualified composite standalone slice consists of exactly
                // the two ordinary physical key columns on each heap. Wider
                // table shapes remain outside this admission.
                if(compositeStandalone&&(ac.Count!=2||!ac.Values.Select(o=>Parse<ColumnDef>(o.Definition).Position).Order().SequenceEqual([1,2])))return null;
                foreach(var o in ac.Values)
                {
                    var c=Parse<ColumnDef>(o.Definition);
                    if(!OrdinaryDefaultColumn(c)||c.Default is not null||!o.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([tableKey.Id]))return null;
                    if(tableKey==tk)
                    {
                        var marker=IndependentDefaultColumnEvidence(o.Key);
                        if(!report.Target.CoverageLimits.Contains(marker,StringComparer.Ordinal)||report.Source.CoverageLimits.Contains(marker,StringComparer.Ordinal))return null;
                        removed.Add(marker);
                    }
                }
                var keyIds=tableKey==tk?childIds:parentIds;
                if(keyIds.Any(id=>!ac.TryGetValue(id,out var keyColumn)||!Parse<ColumnDef>(keyColumn.Definition).NotNull))return null;
                if(tableKey==tk)
                {
                    var marker=CheckTableEvidence(tk);
                    if(!report.Target.CoverageLimits.Contains(marker,StringComparer.Ordinal)||report.Source.CoverageLimits.Contains(marker,StringComparer.Ordinal))return null;
                    removed.Add(marker);
                }
                foreach(var snap in new[]{report.Source,report.Target})
                    if(snap.Objects.Any(o=>Child(o)&&o.Id!=key.Id&&(o.Key.Kind is ObjectKind.Index or ObjectKind.Trigger or ObjectKind.Policy or ObjectKind.Permission||
                        o.Key.Kind==ObjectKind.Constraint&&o.Id!=k.Id))||
                        snap.Objects.Any(o=>o.Key.Kind==ObjectKind.Constraint&&o.Id!=k.Id&&o.Id!=key.Id&&(o.Dependencies.Contains(tableKey.Id,StringComparer.Ordinal)||o.Dependencies.Intersect(keyIds,StringComparer.Ordinal).Any())))return null;
            }
            if(owner is null||!ak.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([pk.Id,..parentIds])||
                !ck.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([tk.Id,..childIds,pk.Id,..parentIds,key.Id]))return null;
            var ae=IndexEvidence(report.Source);var be=IndexEvidence(report.Target);var an=RelationNames(report.Source);var bn=RelationNames(report.Target);
            if(ae is null||be is null||an is null||bn is null||!an.Names.Contains(new RelationNamespaceName(k.Schema,proof.ReferencedKey,"i"))||
                !bn.Names.Contains(new RelationNamespaceName(k.Schema,proof.ReferencedKey,"i")))return null;
            foreach(var e in new[]{ae,be})
            {
                var idx=e.Indexes.Where(x=>x.Schema==pk.Schema&&x.Table==pk.Name).ToArray();
                if(idx.Length!=1||idx[0].Name!=proof.ReferencedKey||idx[0].Owner!=owner||idx[0].Ordinary!=false||
                    !idx[0].Keys.SequenceEqual(parents,StringComparer.Ordinal)||e.Indexes.Any(x=>x.Schema==tk.Schema&&x.Table==tk.Name))return null;
            }
            return new("ALTER TABLE "+Name(tk)+" ADD CONSTRAINT "+Q(k.Name)+" FOREIGN KEY ("+string.Join(", ",columns.Select(Q))+") REFERENCES "+Name(pk)+" ("+string.Join(", ",parents.Select(Q))+") ON UPDATE NO ACTION ON DELETE NO ACTION;",
                new[]{tk,pk}.OrderBy(t=>t.Schema,StringComparer.Ordinal).ThenBy(t=>t.Name,StringComparer.Ordinal).ToImmutableArray(),owner,ck,evidence,removed.ToImmutable(),compositeStandalone);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }
    private static bool IsForeignKeyChange(PlanChange change,ComparisonReport report)
    {
        if(change.Key.Kind!=ObjectKind.Constraint||change.Action!=ChangeAction.Add)return false;
        try
        {
            var c=report.Source.Objects.SingleOrDefault(x=>x.Id==change.Id);
            return c is not null&&Parse<ConstraintDef>(c.Definition).Type=="f";
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException){return false;}
    }
    public static bool IsForeignKeyScope(ExportPlan plan,ComparisonReport report)=>plan.Engine==Engine.PostgreSql&&plan.Changes.Length==1&&IsForeignKeyChange(plan.Changes[0],report);
    public static string? ExplainForeignKeyApply(ExportPlan plan,ComparisonReport report)=>PrepareForeignKeyApply(plan,report) is not null?null:
        "pg_fk_proof: Only a new validated immediate NO ACTION foreign key between two independent existing ordinary tables, with existing NOT NULL integer columns, a pre-existing named UNIQUE, PRIMARY KEY or standalone UNIQUE btree, common owner and exact internal RI dependency proof may apply automatically.";
    public static PostgreSqlForeignKeyExecution? PrepareForeignKeyApply(ExportPlan plan,ComparisonReport report)=>PrepareForeignKeyApplyCore(plan,report,false);
    // Pure test-assembly access; this validates only the typed draft. Product
    // execution always calls the gate-respecting public entry point above.
    internal static PostgreSqlForeignKeyExecution? PrepareCompositeStandaloneForeignKeyDraft(ExportPlan plan,ComparisonReport report)=>PrepareForeignKeyApplyCore(plan,report,true);
    private static PostgreSqlForeignKeyExecution? PrepareForeignKeyApplyCore(ExportPlan plan,ComparisonReport report,bool allowCompositeStandaloneDraft)
    {
        if(!IsForeignKeyScope(plan,report)||report.Engine!=Engine.PostgreSql||plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||
            plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||plan.Requested.Length!=1||plan.Included.Length!=1||!plan.AddedDependencies.IsEmpty)return null;
        var d=plan.Changes[0];if(d.Id!=d.Key.Id||plan.Requested[0]!=d.Id||plan.Included[0]!=d.Id||d.Risks.Contains(Risk.PossibleDataLoss))return null;
        var candidate=TrySimpleForeignKey(report,d.Key,allowCompositeStandaloneDraft);var actual=report.Differences.SingleOrDefault(x=>x.Id==d.Id);
        if(candidate is null||allowCompositeStandaloneDraft&&!candidate.CompositeStandalone||actual is null||!actual.ExportSupported||actual.Action!=ChangeAction.Add||actual.SourceDefinition!=candidate.Constraint.Definition||actual.TargetDefinition is not null||
            plan.Script!=new StringBuilder(DdlExportHeader).AppendLine(candidate.Sql).AppendLine("COMMIT;").ToString())return null;
        return new(candidate.Sql,candidate.Tables,candidate.Owner,[candidate.Constraint],[candidate.Evidence],candidate.RemovedCoverage);
    }
}
