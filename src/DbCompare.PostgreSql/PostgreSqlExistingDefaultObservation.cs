using System.Globalization;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Read-only, operation-specific observation. Not called by inventory or
    // any writer. A repeatable snapshot is not proof of freshness after a lock.
    internal sealed record ExistingDefaultObservation(string ColumnId, string ClusterId,long DatabaseOid,string Database,
        string Principal,string Owner,long DefaultOid,string RelationTupleVersion,string DefaultTupleVersion,int Literal,MissingValueEvidence Historical,DefaultAttributeMetadata AttributeMetadata);

    internal static async Task<ExistingDefaultObservation?> ReadScopedExistingDefault(
        NpgsqlConnection db,NpgsqlTransaction tx,ObjectKey column,CancellationToken token)
    {
        if(column.Kind!=ObjectKind.Column||column.Parent is null)return null;
        await using(var gate=db.CreateCommand())
        {
            gate.Transaction=tx;gate.CommandTimeout=45;
            gate.CommandText="""
SELECT pg_catalog.current_setting('server_version_num')::int BETWEEN 170000 AND 179999
 AND pg_catalog.current_setting('transaction_isolation') IN ('repeatable read','serializable')
 AND pg_catalog.current_setting('search_path')='pg_catalog'
 AND current_user=session_user
 AND pg_catalog.has_function_privilege('pg_catalog.pg_control_system()','EXECUTE')
 AND NOT EXISTS(SELECT 1 FROM unnest(ARRAY['pg_attribute','pg_class','pg_namespace','pg_type','pg_am','pg_inherits',
 'pg_database','pg_attrdef','pg_depend','pg_description','pg_seclabel','pg_constraint','pg_event_trigger']) k(name)
 WHERE NOT pg_catalog.has_table_privilege('pg_catalog.'||k.name,'SELECT'))
""";
            if(await gate.ExecuteScalarAsync(token) is not true)return null;
        }
        var missing=await ReadScopedMissingValueMetadata(db,tx,column,true,token);
        if(missing is null||!DeterminateHistory(missing.Evidence,column))return null;
        var historical=missing.Evidence;
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=45;
        q.CommandText="""
SELECT sys.system_identifier::text,db.oid::bigint,pg_catalog.current_database(),current_user::text,
 pg_catalog.pg_get_userbyid(t.relowner),ad.oid::bigint,t.xmin::text||':'||t.ctid::text,
 ad.xmin::text||':'||ad.ctid::text,pg_catalog.pg_get_expr(ad.adbin,ad.adrelid),t.oid::bigint,a.attnum::int
FROM pg_catalog.pg_attrdef ad JOIN pg_catalog.pg_class t ON t.oid=ad.adrelid
JOIN pg_catalog.pg_namespace n ON n.oid=t.relnamespace
JOIN pg_catalog.pg_attribute a ON a.attrelid=t.oid AND a.attnum=ad.adnum
JOIN pg_catalog.pg_type rt ON rt.oid=t.reltype JOIN pg_catalog.pg_type ar ON ar.oid=rt.typarray
JOIN pg_catalog.pg_database db ON db.datname=pg_catalog.current_database()
CROSS JOIN pg_catalog.pg_control_system() sys
WHERE n.nspname=@schema AND t.relname=@table AND a.attname=@column
AND n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_' AND t.relkind='r'
AND NOT t.relhasrules AND NOT t.relhastriggers AND NOT t.relhassubclass
AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_event_trigger e WHERE e.evtenabled<>'D')
AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_constraint c WHERE c.conrelid=t.oid OR c.confrelid=t.oid)
AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_attrdef other WHERE other.adrelid=t.oid AND other.oid<>ad.oid)
AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_attribute other WHERE other.attrelid=t.oid AND other.attnum>0
 AND (other.attisdropped OR other.atttypid<>23 OR other.atttypmod<>-1 OR other.attidentity<>'' OR other.attgenerated<>'' OR other.attacl IS NOT NULL))
AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.classid='pg_catalog.pg_class'::regclass AND d.objid=t.oid AND d.deptype='e')
AND rt.typtype='c' AND rt.typrelid=t.oid AND ar.typelem=rt.oid AND ar.typnamespace=rt.typnamespace
AND EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.classid='pg_catalog.pg_type'::regclass AND d.objid=rt.oid AND d.objsubid=0
 AND d.refclassid='pg_catalog.pg_class'::regclass AND d.refobjid=t.oid AND d.refobjsubid=0 AND d.deptype='i')
AND EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.classid='pg_catalog.pg_type'::regclass AND d.objid=ar.oid AND d.objsubid=0
 AND d.refclassid='pg_catalog.pg_type'::regclass AND d.refobjid=rt.oid AND d.refobjsubid=0 AND d.deptype='i')
AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.refclassid='pg_catalog.pg_class'::regclass AND d.refobjid=t.oid
 AND NOT (d.objsubid=0 AND ((d.classid='pg_catalog.pg_type'::regclass AND d.objid=rt.oid AND d.refobjsubid=0 AND d.deptype='i')
  OR (d.classid='pg_catalog.pg_attrdef'::regclass AND d.objid=ad.oid AND d.refobjsubid=a.attnum AND d.deptype='a'))))
AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.refclassid='pg_catalog.pg_type'::regclass AND d.refobjid IN (rt.oid,ar.oid)
 AND NOT (d.classid='pg_catalog.pg_type'::regclass AND d.objid=ar.oid AND d.objsubid=0 AND d.refobjid=rt.oid AND d.refobjsubid=0 AND d.deptype='i'))
AND strpos(ad.adbin::text,'{CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false ')=1
AND length(ad.adbin::text)-length(replace(ad.adbin::text,'{',''))=1
AND (SELECT count(*) FROM pg_catalog.pg_depend d WHERE d.classid='pg_catalog.pg_attrdef'::regclass AND d.objid=ad.oid)=1
AND EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.classid='pg_catalog.pg_attrdef'::regclass AND d.objid=ad.oid
 AND d.objsubid=0 AND d.refclassid='pg_catalog.pg_class'::regclass AND d.refobjid=t.oid AND d.refobjsubid=a.attnum AND d.deptype='a')
AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_depend d WHERE d.refclassid='pg_catalog.pg_attrdef'::regclass AND d.refobjid=ad.oid)
AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_description d WHERE d.classoid='pg_catalog.pg_attrdef'::regclass AND d.objoid=ad.oid)
AND NOT EXISTS(SELECT 1 FROM pg_catalog.pg_seclabel d WHERE d.classoid='pg_catalog.pg_attrdef'::regclass AND d.objoid=ad.oid)
""";
        q.Parameters.AddWithValue("schema",column.Schema);q.Parameters.AddWithValue("table",column.Parent);q.Parameters.AddWithValue("column",column.Name);
        await using var reader=await q.ExecuteReaderAsync(token);
        if(!await reader.ReadAsync(token)||reader.IsDBNull(8)||historical!.RelationOid!=reader.GetInt64(9)||historical.AttributeNumber!=reader.GetInt32(10))return null;
        var literalText=reader.GetString(8);
        if(DefaultEvidence(column,literalText) is null||!int.TryParse(literalText,NumberStyles.None,CultureInfo.InvariantCulture,out var literal))return null;
        var observation=new ExistingDefaultObservation(column.Id,reader.GetString(0),reader.GetInt64(1),reader.GetString(2),reader.GetString(3),reader.GetString(4),reader.GetInt64(5),reader.GetString(6),reader.GetString(7),literal,historical,missing.Metadata);
        return await reader.ReadAsync(token)||!ValidObservation(observation,column)?null:observation;
    }

    private static bool DeterminateHistory(MissingValueEvidence? h,ObjectKey column)=>h is not null&&h.ColumnId==column.Id&&h.RelationOid>0&&h.AttributeNumber>0&&
        (h.Kind switch{MissingValueKind.Absent=>h.Literal is null,MissingValueKind.Int4Literal=>h.Literal is not null,_=>false});
    private static bool ValidObservation(ExistingDefaultObservation o,ObjectKey column)=>o.ColumnId==column.Id&&DeterminateHistory(o.Historical,column)&&ValidDefaultAttributeMetadata(o.AttributeMetadata)&&
        ulong.TryParse(o.ClusterId,NumberStyles.None,CultureInfo.InvariantCulture,out var id)&&id>0&&id.ToString(CultureInfo.InvariantCulture)==o.ClusterId&&o.DatabaseOid>0&&o.DefaultOid>0&&o.Literal>=0&&
        !string.IsNullOrEmpty(o.Database)&&!string.IsNullOrEmpty(o.Principal)&&!string.IsNullOrEmpty(o.Owner)&&ValidTupleVersion(o.RelationTupleVersion)&&ValidTupleVersion(o.DefaultTupleVersion);
    // Reject unavailable or special transaction IDs; ordinary visible xmin/ctid
    // reduce ambiguity but do not by themselves prove continuity or non-freeze.
    private static bool ValidTupleVersion(string value)
    {
        if(string.IsNullOrEmpty(value))return false;
        var split=value.Split(':');
        if(split.Length!=2||!uint.TryParse(split[0],NumberStyles.None,CultureInfo.InvariantCulture,out var xmin)||xmin<3||xmin.ToString(CultureInfo.InvariantCulture)!=split[0]||
            !split[1].StartsWith('(')||!split[1].EndsWith(')'))return false;
        var pair=split[1][1..^1].Split(',');
        return pair.Length==2&&uint.TryParse(pair[0],NumberStyles.None,CultureInfo.InvariantCulture,out var block)&&block.ToString(CultureInfo.InvariantCulture)==pair[0]&&
            ushort.TryParse(pair[1],NumberStyles.None,CultureInfo.InvariantCulture,out var offset)&&offset>0&&offset.ToString(CultureInfo.InvariantCulture)==pair[1];
    }

    // This review binds only the typed observations, never a permission to execute.
    // The global catalog/report, actual endpoint and distinct-principal checks,
    // lock/freshness proof and transaction/postcondition checks remain mandatory.
    internal sealed record ExistingDefaultReview(string PlanHash,string SqlHash,ObjectKey Column,string Owner,
        ExistingDefaultObservation Source,ExistingDefaultObservation Target, string ReviewHash);
    internal static ExistingDefaultReview? PrepareScopedExistingDefaultReview(ExportPlan plan,ComparisonReport report,
        ExistingDefaultObservation? source,ExistingDefaultObservation? target)
    {
        var candidate=PrepareExistingDefaultCandidateCore(plan,report,requireSyntheticHistory:false);
        if(candidate is null||source is null||target is null||plan.SourceEndpoint is null||plan.TargetEndpoint is null)return null;
        var column=candidate.Column.Key;
        if(!ValidObservation(source,column)||!ValidObservation(target,column)||source.ClusterId==target.ClusterId&&source.DatabaseOid==target.DatabaseOid||
            source.Database!=plan.SourceEndpoint.Database||target.Database!=plan.TargetEndpoint.Database||source.Owner!=candidate.Owner||target.Owner!=candidate.Owner||
            source.Principal==candidate.Owner||target.Principal==candidate.Owner||
            DefaultEvidence(column,source.Literal.ToString(CultureInfo.InvariantCulture))!=candidate.AddedEvidence||DefaultEvidence(column,target.Literal.ToString(CultureInfo.InvariantCulture))!=candidate.RemovedEvidence)return null;
        var hash=ModelJson.Hash(ModelJson.Serialize(new{plan.PlanSha256,plan.ScriptSha256,column,candidate.Owner,Source=source,Target=target}));
        return new(plan.PlanSha256,plan.ScriptSha256,column,candidate.Owner,source,target,hash);
    }
    internal static bool MatchesScopedExistingDefaultReview(ExistingDefaultReview review,ExportPlan plan,ComparisonReport report,ExistingDefaultObservation? source,ExistingDefaultObservation? target)=>
        PrepareScopedExistingDefaultReview(plan,report,source,target) is { } current&&current==review;
    internal static bool MatchesScopedExistingDefaultReader(ExistingDefaultReview review,ExistingDefaultObservation? source,ExistingDefaultObservation? target)=>
        source is not null&&target is not null&&review.Source==source&&review.Target==target;
    internal static bool MatchesScopedExistingDefaultWriter(ExistingDefaultReview review,ExistingDefaultObservation? writer)=>
        writer is not null&&writer.Principal==review.Owner&&writer==review.Target with{Principal=review.Owner};
    // Caller must still prove writer lock continuity and catalog/data postconditions.
    // DEFAULT replacement may change its own pg_attrdef OID/tuple, so compare
    // historical value and relation identity separately from that replaced object.
    internal static bool MatchesScopedExistingDefaultPostcondition(ExistingDefaultReview review,ExistingDefaultObservation? after)=>
        after is not null&&ValidObservation(after,review.Column)&&after.ClusterId==review.Target.ClusterId&&after.DatabaseOid==review.Target.DatabaseOid&&
        after.Database==review.Target.Database&&after.Owner==review.Owner&&after.Principal==review.Owner&&after.Literal==review.Source.Literal&&
        MissingValueUnchanged(review.Target.Historical,after.Historical)&&after.AttributeMetadata==review.Target.AttributeMetadata;
}
