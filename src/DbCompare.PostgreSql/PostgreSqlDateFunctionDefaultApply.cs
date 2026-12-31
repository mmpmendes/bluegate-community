using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Source-code validation gate, no runtime or caller-provided override.
    internal static bool DateFunctionDefaultValidated=>true;
    internal const string DateFunctionDefaultEnvironmentEvidence="PostgreSQL 17.12 pinned make_date metadata observed";
    private const string DateDefaultIdentityPrefix="PostgreSQL independent date column identity: ";
    private const string DateDefaultProofPrefix="PostgreSQL independent make_date DEFAULT proof: ";
    private sealed record DateDefaultIdentityProof(string Id,long Table,long Namespace,long FileNode,long RowType,long ArrayType,int Ordinal,int ServerVersionNumber,ulong AttributeVersion);
    private sealed record DateDefaultProof(string Id,int Year,int Month,int Day);

    // Prove the same stock deterministic function in each endpoint, including
    // the destination when no default exists. No SECURITY DEFINER, config or
    // user implementation; no calling the function as part of observation.
    internal const string DateFunctionEnvironmentSql="""
SELECT pg_catalog.current_setting('server_version_num')::int=170012
 AND pg_catalog.current_setting('search_path')='pg_catalog'
 AND EXISTS(SELECT 1 FROM pg_catalog.pg_proc p JOIN pg_catalog.pg_language l ON l.oid=p.prolang
 WHERE p.oid='pg_catalog.make_date(integer,integer,integer)'::pg_catalog.regprocedure
 AND p.pronamespace='pg_catalog'::pg_catalog.regnamespace AND p.proname='make_date' AND p.prosrc='make_date' AND l.lanname='internal'
 AND p.prorettype='pg_catalog.date'::pg_catalog.regtype AND p.proargtypes='23 23 23'::pg_catalog.oidvector AND p.pronargs=3
 AND p.pronargdefaults=0 AND p.prokind='f' AND p.proisstrict AND p.provolatile='i' AND NOT p.proretset AND NOT p.prosecdef
 AND p.provariadic=0 AND p.proconfig IS NULL)
""";

    // Same independent-column requirements as the earlier integer DEFAULT
    // class. Date support is deliberately separate: one native nullable date
    // column, no default dependencies except the direct owned attrdef and
    // implicit row/array types; capture per-endpoint physical IDs to detect
    // ordinary replacements/rewrites during review and before/after locking.
    // This is metadata only, not a proof of absolute continuity of reusable IDs.
    internal const string DateColumnIdentitySql="""
SELECT a.attrelid::bigint,a.attnum::int,n.oid::bigint,t.relfilenode::bigint,rt.oid::bigint,ar.oid::bigint,pg_catalog.current_setting('server_version_num')::int,a.attoptions
FROM pg_catalog.pg_attribute a JOIN pg_catalog.pg_class t ON t.oid=a.attrelid JOIN pg_catalog.pg_namespace n ON n.oid=t.relnamespace
JOIN pg_catalog.pg_type rt ON rt.oid=t.reltype JOIN pg_catalog.pg_type ar ON ar.oid=rt.typarray
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND t.relkind='r' AND t.relpersistence='p' AND t.relfilenode<>0
AND a.attnum=1 AND NOT a.attisdropped AND a.atttypid='pg_catalog.date'::pg_catalog.regtype AND a.atttypmod=-1 AND a.attcollation=0 AND NOT a.attnotnull
AND a.attidentity='' AND a.attgenerated='' AND a.attacl IS NULL AND a.attislocal AND a.attinhcount=0 AND NOT a.atthasmissing AND a.attfdwoptions IS NULL
AND pg_catalog.current_setting('server_version_num')::int=170012
AND pg_catalog.array_ndims(a.attoptions)=1 AND pg_catalog.array_lower(a.attoptions,1)=1 AND pg_catalog.cardinality(a.attoptions)=1
AND CASE WHEN a.attoptions[1] ~ '^pg_attver=[1-9][0-9]{0,19}$'
 THEN pg_catalog.substr(a.attoptions[1],11)::numeric <= 18446744073709551615 ELSE false END
AND a.attcompression='' AND a.attstorage='p'
AND (SELECT count(*) FROM pg_catalog.pg_attribute x WHERE x.attrelid=t.oid AND x.attnum>0)=1
AND rt.typtype='c' AND rt.typrelid=t.oid AND rt.typnamespace=t.relnamespace AND ar.typelem=rt.oid AND ar.typnamespace=rt.typnamespace
AND EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.classid='pg_catalog.pg_type'::pg_catalog.regclass AND d.objid=rt.oid AND d.objsubid=0
 AND d.refclassid='pg_catalog.pg_class'::pg_catalog.regclass AND d.refobjid=t.oid AND d.refobjsubid=0 AND d.deptype='i')
AND EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.classid='pg_catalog.pg_type'::pg_catalog.regclass AND d.objid=ar.oid AND d.objsubid=0
 AND d.refclassid='pg_catalog.pg_type'::pg_catalog.regclass AND d.refobjid=rt.oid AND d.refobjsubid=0 AND d.deptype='i')
AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.refclassid='pg_catalog.pg_class'::pg_catalog.regclass AND d.refobjid=t.oid
 AND NOT (d.objsubid=0 AND ((d.classid='pg_catalog.pg_type'::pg_catalog.regclass AND d.objid=rt.oid AND d.refobjsubid=0 AND d.deptype='i')
 OR (d.classid='pg_catalog.pg_attrdef'::pg_catalog.regclass AND d.deptype='a' AND d.refobjsubid=1 AND EXISTS(SELECT 1 FROM pg_catalog.pg_attrdef own WHERE own.oid=d.objid AND own.adrelid=t.oid AND own.adnum=1)))))
AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.refclassid='pg_catalog.pg_type'::pg_catalog.regclass AND d.refobjid IN(rt.oid,ar.oid)
 AND NOT(d.classid='pg_catalog.pg_type'::pg_catalog.regclass AND d.objid=ar.oid AND d.objsubid=0 AND d.refobjid=rt.oid AND d.refobjsubid=0 AND d.deptype='i'))
""";

    // Native primitive AST, exact pinned function and ownership dependencies.
    // A textual deparse or a similarly named user function alone is insufficient.
    internal const string DateFunctionDefaultObservationSql="""
SELECT ad.adrelid::bigint,ad.adnum::int,pg_catalog.pg_get_expr(ad.adbin,ad.adrelid,true)
FROM pg_catalog.pg_attrdef ad JOIN pg_catalog.pg_class t ON t.oid=ad.adrelid JOIN pg_catalog.pg_namespace n ON n.oid=t.relnamespace
JOIN pg_catalog.pg_attribute a ON a.attrelid=t.oid AND a.attnum=ad.adnum
JOIN pg_catalog.pg_proc p ON p.oid='pg_catalog.make_date(integer,integer,integer)'::pg_catalog.regprocedure
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND t.relkind='r'
 AND a.attnum=1 AND NOT a.attisdropped AND a.atttypid='pg_catalog.date'::pg_catalog.regtype AND a.atttypmod=-1 AND NOT a.attnotnull
 AND a.attidentity='' AND a.attgenerated='' AND a.attacl IS NULL
 AND pg_catalog.strpos(ad.adbin::text,'{FUNCEXPR :funcid '||p.oid||' :funcresulttype 1082 :funcretset false :funcvariadic false :funcformat 0 :funccollid 0 :inputcollid 0 ')=1
 AND pg_catalog.length(ad.adbin::text)-pg_catalog.length(pg_catalog.replace(ad.adbin::text,'{',''))=4
 AND pg_catalog.length(ad.adbin::text)-pg_catalog.length(pg_catalog.replace(ad.adbin::text,'{CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false ',''))
    =3*pg_catalog.length('{CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false ')
 AND EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.classid='pg_catalog.pg_attrdef'::pg_catalog.regclass AND d.objid=ad.oid AND d.objsubid=0
 AND d.refclassid='pg_catalog.pg_class'::pg_catalog.regclass AND d.refobjid=t.oid AND d.refobjsubid=a.attnum AND d.deptype='a')
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.classid='pg_catalog.pg_attrdef'::pg_catalog.regclass AND d.objid=ad.oid
 AND NOT(d.objsubid=0 AND d.refclassid='pg_catalog.pg_class'::pg_catalog.regclass AND d.refobjid=t.oid AND d.refobjsubid=a.attnum AND d.deptype='a'))
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.refclassid='pg_catalog.pg_attrdef'::pg_catalog.regclass AND d.refobjid=ad.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_description d WHERE d.classoid='pg_catalog.pg_attrdef'::pg_catalog.regclass AND d.objoid=ad.oid)
 AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_seclabel d WHERE d.classoid='pg_catalog.pg_attrdef'::pg_catalog.regclass AND d.objoid=ad.oid)
""";

    // 17.12 reserves one WAL-LSN-based internal version in attoptions.
    // This is scoped physical evidence only: it is not a logical option,
    // not comparable across clusters and cannot prove complete continuity.
    internal static ulong? NativeDateDefaultAttributeVersion(int version,string[]? options)
    {
        if(version!=170012||options is not {Length:1}||options[0] is not { } option||
            !option.StartsWith("pg_attver=",StringComparison.Ordinal))return null;
        var text=option["pg_attver=".Length..];
        return ulong.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out var v)&&v>0&&
            v.ToString(CultureInfo.InvariantCulture)==text?v:null;
    }
    internal static string? DateDefaultIdentityEvidence(ObjectKey key,long table,long ns,long fileNode,long rowType,long arrayType,int ordinal,int version,string[]? options)
    {
        var attributeVersion=NativeDateDefaultAttributeVersion(version,options);
        return key.Kind==ObjectKind.Column&&key.Parent is not null&&table>0&&ns>0&&fileNode>0&&rowType>0&&arrayType>0&&rowType!=arrayType&&ordinal==1&&attributeVersion is not null
            ?DateDefaultIdentityPrefix+ModelJson.Serialize(new DateDefaultIdentityProof(key.Id,table,ns,fileNode,rowType,arrayType,ordinal,version,attributeVersion.Value)):null;
    }
    // Only positive canonical decimal int4 literal components forming a valid
    // Gregorian date in years 1..9999. Fixed SQL function name emitted below.
    private static string DateExpression(DateDefaultProof p)=>FormattableString.Invariant($"make_date({p.Year}, {p.Month}, {p.Day})");
    internal static string? DateFunctionDefaultEvidence(ObjectKey key,string? expression)
    {
        if(key.Kind!=ObjectKind.Column||key.Parent is null||expression is null)return null;
        var m=Regex.Match(expression,@"\Amake_date\(([1-9][0-9]{0,3}), ([1-9][0-9]?), ([1-9][0-9]?)\)\z",RegexOptions.CultureInvariant);
        if(!m.Success||!int.TryParse(m.Groups[1].Value,NumberStyles.None,CultureInfo.InvariantCulture,out var y)||
            !int.TryParse(m.Groups[2].Value,NumberStyles.None,CultureInfo.InvariantCulture,out var month)||!int.TryParse(m.Groups[3].Value,NumberStyles.None,CultureInfo.InvariantCulture,out var d)||
            y is <1 or >9999||month is <1 or >12||d<1||d>DateTime.DaysInMonth(y,month))return null;
        return DateDefaultProofPrefix+ModelJson.Serialize(new DateDefaultProof(key.Id,y,month,d));
    }
    private static bool OrdinaryNullableDate(ColumnDef c)=>c.TypeSchema=="pg_catalog"&&c.Type=="date"&&!c.NotNull&&c.Position==1&&c.Identity==""&&c.Generated==""&&!c.OwnedSequence&&
        c.Collation is null&&c.CollationSchema is null&&c.Options is null&&c.StatisticsTarget==-1&&c.IsLocal&&c.InheritanceCount==0&&c.Storage=="p"&&c.TypeStorage=="p"&&c.Compression=="";

    private static DefaultCandidate? TryDateFunctionDefault(ComparisonReport report,ObjectKey k)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||k.Kind!=ObjectKind.Column||k.Parent is null)return null;
            var a=report.Source.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);var b=report.Target.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
            if(!a.TryGetValue(k.Id,out var ac)||!b.TryGetValue(k.Id,out var bc)||!ac.Supported||!bc.Supported||!ac.Dependencies.SequenceEqual(bc.Dependencies))return null;
            var col=Parse<ColumnDef>(ac.Definition);var dstCol=Parse<ColumnDef>(bc.Definition);
            if(!OrdinaryNullableDate(col)||!OrdinaryNullableDate(dstCol)||col.Default is null||dstCol.Default is not null||(col with{Default=null})!=dstCol)return null;
            var src=SafeTypeEnvironment(report.Source);var dst=SafeTypeEnvironment(report.Target);
            if(src is null||dst is null||src.ServerVersionNum!=170012||dst.ServerVersionNum!=170012||src.HasActiveEventTriggers!=false||dst.HasActiveEventTriggers!=false)return null;
            var tk=new ObjectKey(ObjectKind.Table,k.Schema,k.Parent);var sk=new ObjectKey(ObjectKind.Schema,k.Schema,k.Schema);
            if(!ac.Dependencies.SequenceEqual([tk.Id]))return null;
            foreach(var snap in new[]{report.Source,report.Target})
            {
                if(new[]{CheckEnvironmentEvidence,CheckTableEvidence(tk),DefaultEnvironmentEvidence,ViewEnvironmentEvidence,ViewBaseEvidence(tk),UniqueEnvironmentEvidence,UniqueTableEvidence(tk),DateFunctionDefaultEnvironmentEvidence}
                    .Any(e=>!snap.CoverageLimits.Contains(e,StringComparer.Ordinal)))return null;
                var identities=snap.CoverageLimits.Where(e=>e.StartsWith(DateDefaultIdentityPrefix,StringComparison.Ordinal))
                    .Select(e=>Parse<DateDefaultIdentityProof>(e[DateDefaultIdentityPrefix.Length..])).Where(e=>e.Id==k.Id).ToArray();
                if(identities.Length!=1)return null;
                var ip=identities[0];var identity=DateDefaultIdentityEvidence(k,ip.Table,ip.Namespace,ip.FileNode,ip.RowType,ip.ArrayType,ip.Ordinal,
                    ip.ServerVersionNumber,["pg_attver="+ip.AttributeVersion.ToString(CultureInfo.InvariantCulture)]);
                if(identity is null||!snap.CoverageLimits.Contains(identity,StringComparer.Ordinal))return null;
            }
            if(!a.TryGetValue(tk.Id,out var at)||!b.TryGetValue(tk.Id,out var bt)||!at.Supported||!bt.Supported||at.Definition!=bt.Definition||!at.Dependencies.SequenceEqual(bt.Dependencies)||
                !a.TryGetValue(sk.Id,out var ah)||!b.TryGetValue(sk.Id,out var bh)||!ah.Supported||!bh.Supported||ah.Definition!=bh.Definition)return null;
            var table=Parse<TableDef>(at.Definition);
            if(table.Kind!="r"||table.Persistence!="p"||table.Partition||table.Rls||table.ForceRls||table.Inheritance||table.Options is not null||table.Tablespace is not null||table.PartitionBound is not null||table.PartitionKey is not null||table.AccessMethod!="heap"||table.ReplicaIdentity!="d")return null;
            var tp=new ObjectKey(ObjectKind.Permission,k.Schema,"Table:"+tk.Name);var sp=new ObjectKey(ObjectKind.Permission,k.Schema,"Schema:"+sk.Name);
            if(!a.TryGetValue(tp.Id,out var pa)||!b.TryGetValue(tp.Id,out var pb)||pa.Definition!=pb.Definition||!a.TryGetValue(sp.Id,out var qa)||!b.TryGetValue(sp.Id,out var qb)||qa.Definition!=qb.Definition)return null;
            var p=Parse<PermissionDef>(pa.Definition);var q=Parse<PermissionDef>(qa.Definition);
            if(p.Kind!="Table"||q.Kind!="Schema"||p.Acl is not null||q.Acl is not null)return null;
            var ownerSource=OwnerRole(report.Source,p.Owner);var ownerTarget=OwnerRole(report.Target,p.Owner);
            if(ownerSource is null||ownerTarget is null||ownerSource!=ownerTarget)return null;
            var allowed=new[]{k.Id,tk.Id,tp.Id,sk.Id,sp.Id}.ToHashSet(StringComparer.Ordinal);
            foreach(var snap in new[]{report.Source,report.Target})
                if(snap.Objects.Any(o=>o.Key.Schema==k.Schema&&o.Key.Parent==k.Parent&&o.Id!=k.Id)||
                    snap.Objects.Any(o=>!allowed.Contains(o.Id)&&o.Dependencies.Any(id=>id==k.Id||id==tk.Id)))return null;
            var evidence=DateFunctionDefaultEvidence(k,col.Default);if(evidence is null||!report.Source.CoverageLimits.Contains(evidence,StringComparer.Ordinal))return null;
            DateDefaultProof[] Proofs(CatalogSnapshot snap)=>snap.CoverageLimits.Where(e=>e.StartsWith(DateDefaultProofPrefix,StringComparison.Ordinal)).Select(e=>Parse<DateDefaultProof>(e[DateDefaultProofPrefix.Length..])).Where(e=>e.Id==k.Id).ToArray();
            var matches=Proofs(report.Source);if(matches.Length!=1||Proofs(report.Target).Length!=0||DateExpression(matches[0])!=col.Default)return null;
            return new("ALTER TABLE "+Name(tk)+" ALTER COLUMN "+Q(k.Name)+" SET DEFAULT pg_catalog."+DateExpression(matches[0])+";",tk,p.Owner,ac,evidence);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }
    // Dormant source-only draft for a future date DEFAULT transaction. The
    // caller must obtain both values in a fresh read-only session using the
    // original metadata reader, never the independent lab owner. Matching
    // metadata is necessary but is neither approval nor a destination witness.
    // No execution path calls this predicate while the product gate is closed.
    internal static bool MatchesDateFunctionDefaultFinalSource(ComparisonReport reviewed,ObjectKey column,
        EndpointIdentity? actualSource,CatalogSnapshot currentSource)
    {
        if(reviewed.SourceEndpoint is not { } source||reviewed.TargetEndpoint is not { } target||
            string.IsNullOrWhiteSpace(source.Server)||string.IsNullOrWhiteSpace(source.Database)||
            string.IsNullOrWhiteSpace(target.Server)||string.IsNullOrWhiteSpace(target.Database)||
            source==target||actualSource!=source||reviewed.Source.Engine!=Engine.PostgreSql||
            reviewed.Target.Engine!=Engine.PostgreSql||currentSource.Engine!=Engine.PostgreSql||
            currentSource.Fingerprint!=reviewed.SourceFingerprint)return false;
        return TryDateFunctionDefault(reviewed,column) is not null;
    }

    // Exact ordinary transaction contract for source-only qualification. This
    // binds the reviewed manual artifact, the narrow fully qualified typed
    // command and both complete catalogue expectations. None of these pure
    // predicates attests that a caller has actually obtained fresh observations
    // under the original writer lock. They cannot grant execution eligibility.
    internal sealed class DateFunctionDefaultCatalogDraft
    {
        private readonly ComparisonReport reviewed;
        private readonly ExportPlan plan;
        private readonly CatalogSnapshot expectedTarget;
        internal ObjectKey Column{get;}
        internal ObjectKey Table{get;}
        internal string Owner{get;}
        internal string Sql{get;}
        internal string PlanHash=>plan.PlanSha256;
        internal string SqlHash=>ModelJson.Hash(Sql);
        internal string ExpectedTargetFingerprint=>expectedTarget.Fingerprint;
        internal ImmutableArray<string> AddedCoverage=>expectedTarget.CoverageLimits.Except(reviewed.Target.CoverageLimits,StringComparer.Ordinal).ToImmutableArray();
        internal DateFunctionDefaultCatalogDraft(ComparisonReport reviewed,ExportPlan plan,ObjectKey column,
            ObjectKey table,string owner,string sql,CatalogSnapshot expectedTarget)
        {
            this.reviewed=reviewed;this.plan=plan;this.expectedTarget=expectedTarget;
            Column=column;Table=table;Owner=owner;Sql=sql;
        }
        internal bool MatchesPlan(ExportPlan candidate)=>candidate.Engine==Engine.PostgreSql&&candidate.PlanSha256==PlanHash;
        internal bool MatchesFreshSource(EndpointIdentity? endpoint,CatalogSnapshot snapshot)=>
            MatchesDateFunctionDefaultFinalSource(reviewed,Column,endpoint,snapshot);
        // An independent read-only session must see the committed reviewed
        // destination before mutation and again while the writer's selected
        // change is still uncommitted. A writer snapshot is not a substitute.
        internal bool MatchesFreshCommittedTarget(EndpointIdentity? endpoint,CatalogSnapshot snapshot)=>
            endpoint==reviewed.TargetEndpoint&&snapshot.Engine==Engine.PostgreSql&&
            snapshot.Fingerprint==reviewed.TargetFingerprint;
        // The original writer transaction must independently observe the exact
        // expected destination, including same-endpoint native identity and all
        // unrelated catalogue objects and coverage evidence.
        internal bool MatchesWriterTargetAfter(EndpointIdentity? endpoint,CatalogSnapshot snapshot)=>
            endpoint==reviewed.TargetEndpoint&&snapshot.Engine==Engine.PostgreSql&&
            snapshot.Fingerprint==expectedTarget.Fingerprint;
    }

    internal static DateFunctionDefaultCatalogDraft? BindDateFunctionDefaultCatalogDraft(ExportPlan plan,ComparisonReport report)
    {
        try
        {
            if(report.SourceEndpoint is not { } source||report.TargetEndpoint is not { } target||source==target||
                string.IsNullOrWhiteSpace(source.Server)||string.IsNullOrWhiteSpace(source.Database)||
                string.IsNullOrWhiteSpace(target.Server)||string.IsNullOrWhiteSpace(target.Database)||
                plan.DestructiveAllowed||ApprovedColumnChange(plan,report) is not { } selected||
                TryDateFunctionDefault(report,selected.Key) is not { } candidate||
                DescribeDateFunctionDefaultPostcondition(report,selected.Key) is not { } expected||
                selected.SourceDefinition!=candidate.Column.Definition||
                selected.TargetDefinition!=report.Target.Objects.Single(o=>o.Id==selected.Id).Definition)return null;
            var selection=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,plan.Requested,
                plan.DependenciesAllowed,false,source,target);
            var rebuilt=Plan(report,selection);
            if(rebuilt.PlanSha256!=plan.PlanSha256)return null;
            return new(report,plan,selected.Key,candidate.Table,candidate.Owner,candidate.Sql,expected);
        }
        catch(Exception e) when(e is PlanBlockedException or JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException)
        {return null;}
    }

    // Pure typed proposal for focused tests. It is never a writer/approval spec.
    internal static string? DescribeDateFunctionDefaultCandidate(ComparisonReport report,ObjectKey k)=>TryDateFunctionDefault(report,k)?.Sql;
    internal static CatalogSnapshot? DescribeDateFunctionDefaultPostcondition(ComparisonReport report,ObjectKey k)
    {
        if(TryDateFunctionDefault(report,k) is not { } candidate)return null;
        return CatalogSnapshot.Create(Engine.PostgreSql,report.Target.Objects.Select(o=>o.Id==k.Id?candidate.Column:o),report.Target.CoverageLimits.Append(candidate.Evidence));
    }
}
