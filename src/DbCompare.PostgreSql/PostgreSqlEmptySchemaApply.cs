using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed record PostgreSqlSchemaExecution(string Sql,string RequiredOwner,ImmutableArray<CatalogObject> Expected);

public sealed partial class PostgreSqlAdapter
{
    private static readonly ObjectKey EmptySchemaProofKey=new(ObjectKind.Permission,"(engine)","PostgreSQL empty schema evidence");
    private sealed record EmptySchemaProof(string Name,string Owner,bool? Independent);
    private sealed record EmptySchemaProofDef(bool? Observed,bool? StandardSearchPath,bool? NoSchemaDefaults,ImmutableArray<EmptySchemaProof> Schemas);
    private sealed record EmptySchemaCandidate(string Sql,string Owner,CatalogObject Schema,CatalogObject Permission,EmptySchemaProof Proof,EmptySchemaProofDef TargetProof);
    private static ImmutableArray<EmptySchemaProof> OrderSchemaProof(IEnumerable<EmptySchemaProof> proofs)=>proofs.OrderBy(x=>x.Name,StringComparer.Ordinal).ToImmutableArray();
    private static EmptySchemaProofDef? SchemaEvidence(CatalogSnapshot snapshot)
    {
        var item=snapshot.Objects.SingleOrDefault(o=>o.Id==EmptySchemaProofKey.Id);if(item is null)return null;
        var d=Parse<EmptySchemaProofDef>(item.Definition);
        return d.Observed==true&&d.StandardSearchPath==true&&d.NoSchemaDefaults==true&&!d.Schemas.IsDefault&&
            d.Schemas.All(x=>x is not null&&!string.IsNullOrEmpty(x.Name)&&!string.IsNullOrEmpty(x.Owner)&&x.Independent is not null)&&
            d.Schemas.Select(x=>x.Name).Distinct(StringComparer.Ordinal).Count()==d.Schemas.Length&&d.Schemas.SequenceEqual(OrderSchemaProof(d.Schemas))?d:null;
    }
    private static bool NoReservedRoleName(CatalogSnapshot snapshot,string name)
    {
        var item=snapshot.Objects.SingleOrDefault(o=>o.Id==EnumOwnerRolesKey.Id);if(item is null)return false;
        var d=Parse<EnumOwnerRoleDef>(item.Definition);
        // Standard "$user",public search_path can make a newly created schema
        // of any login/role name alter existing name resolution. No equality
        // inference or arbitrary user/DB search_path configurations allowed.
        return d.Observed==true&&!d.Roles.IsDefault&&d.Roles.All(r=>r is not null&&!string.IsNullOrEmpty(r.Name)&&r.Name!=name);
    }
    private static EmptySchemaCandidate? TryEmptySchema(ComparisonReport report,ObjectKey k)
    {
        try
        {
            if(k.Kind!=ObjectKind.Schema||k.Parent is not null||k.Schema!=k.Name||string.IsNullOrWhiteSpace(k.Name)||
                k.Name.StartsWith("pg_",StringComparison.Ordinal)||k.Name is "public" or "information_schema")return null;
            var src=SafeTypeEnvironment(report.Source);var dst=SafeTypeEnvironment(report.Target);
            if(src is null||dst is null||src.ServerVersionNum is not (>=170000 and <180000)||dst.ServerVersionNum is not (>=170000 and <180000)||
                src.HasActiveEventTriggers!=false||dst.HasActiveEventTriggers!=false||src.ServerEncoding!="UTF8"||dst.ServerEncoding!="UTF8"||
                src.MaxIdentifierLength is not >0||dst.MaxIdentifierLength is not >0||Encoding.UTF8.GetByteCount(k.Name)>src.MaxIdentifierLength||Encoding.UTF8.GetByteCount(k.Name)>dst.MaxIdentifierLength)return null;
            var a=report.Source.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);var b=report.Target.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
            if(!a.TryGetValue(k.Id,out var schema)||!schema.Supported||b.ContainsKey(k.Id)||Parse<SchemaDef>(schema.Definition).Kind!="schema")return null;
            var pk=new ObjectKey(ObjectKind.Permission,k.Schema,"Schema:"+k.Name);
            if(!a.TryGetValue(pk.Id,out var permission)||b.ContainsKey(pk.Id))return null;
            var p=Parse<PermissionDef>(permission.Definition);
            if(p.Kind!="Schema"||p.Acl is not null)return null;
            if(report.Source.Objects.Any(o=>o.Key.Schema==k.Name&&o.Id!=schema.Id&&o.Id!=permission.Id)||
                report.Target.Objects.Any(o=>o.Key.Schema==k.Name))return null;
            var sourceOwner=OwnerRole(report.Source,p.Owner);var targetOwner=OwnerRole(report.Target,p.Owner);
            if(sourceOwner is null||targetOwner is null||sourceOwner!=targetOwner||!NoReservedRoleName(report.Source,k.Name)||!NoReservedRoleName(report.Target,k.Name))return null;
            var ae=SchemaEvidence(report.Source);var be=SchemaEvidence(report.Target);
            var proof=new EmptySchemaProof(k.Name,p.Owner,true);
            if(ae is null||be is null||!ae.Schemas.Contains(proof)||be.Schemas.Any(x=>x.Name==k.Name))return null;
            return new("CREATE SCHEMA "+Q(k.Name)+" AUTHORIZATION "+Q(p.Owner)+";",p.Owner,schema,permission,proof,be);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }
    public static string? ExplainSchemaApply(ExportPlan plan,ComparisonReport report)
    {
        if(PrepareSchemaApply(plan,report) is not null)return null;
        if(plan.Changes.Length!=1||plan.Changes[0].Key.Kind!=ObjectKind.Schema||plan.Changes[0].Action!=ChangeAction.Add||!plan.AddedDependencies.IsEmpty)
            return "pg_schema_scope: Automatic application requires a single new independently empty schema.";
        return TryEmptySchema(report,plan.Changes[0].Key) is null?
            "pg_schema_proof: Empty namespace, ordinary owner, default privileges or search_path safety are not fully proven.":
            "pg_schema_sql: Exact approved schema review could not be reconstructed.";
    }
    public static PostgreSqlSchemaExecution? PrepareSchemaApply(ExportPlan plan,ComparisonReport report)
    {
        if(plan.Engine!=Engine.PostgreSql||report.Engine!=Engine.PostgreSql||plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||
            plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||plan.Changes.Length!=1||plan.Included.Length!=1||plan.Requested.Length!=1||!plan.AddedDependencies.IsEmpty)return null;
        var d=plan.Changes[0];
        if(d.Key.Kind!=ObjectKind.Schema||d.Action!=ChangeAction.Add||d.Id!=d.Key.Id||plan.Included[0]!=d.Id||plan.Requested[0]!=d.Id||d.Risks.Contains(Risk.PossibleDataLoss))return null;
        var delta=report.Differences.SingleOrDefault(x=>x.Id==d.Id);var candidate=TryEmptySchema(report,d.Key);
        if(candidate is null||delta is null||!delta.ExportSupported||delta.Action!=ChangeAction.Add||delta.SourceDefinition!=candidate.Schema.Definition||delta.TargetDefinition is not null)return null;
        var exact=new StringBuilder(DdlExportHeader).AppendLine(candidate.Sql).AppendLine("COMMIT;").ToString();
        if(plan.Script!=exact)return null;
        var expectedProof=report.Target.Objects.Single(x=>x.Id==EmptySchemaProofKey.Id) with{Definition=ModelJson.Serialize(candidate.TargetProof with{Schemas=OrderSchemaProof(candidate.TargetProof.Schemas.Add(candidate.Proof))})};
        return new(candidate.Sql,candidate.Owner,[candidate.Schema,candidate.Permission,expectedProof]);
    }
}
