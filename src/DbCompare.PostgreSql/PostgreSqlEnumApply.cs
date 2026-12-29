using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed record PostgreSqlEnumExecution(string Sql,string RequiredOwner,ImmutableArray<CatalogObject> Expected);

public sealed partial class PostgreSqlAdapter
{
    private static readonly ObjectKey TypeNamespaceKey=new(ObjectKind.Permission,"(engine)","PostgreSQL type namespaces");
    private sealed record TypeNamespaceName(string Schema,string Name);
    private sealed record TypeNamespaceDef(ImmutableArray<TypeNamespaceName> Names);
    private static ImmutableArray<TypeNamespaceName> OrderNamespace(IEnumerable<TypeNamespaceName> names)=>names
        .OrderBy(x=>x.Schema,StringComparer.Ordinal).ThenBy(x=>x.Name,StringComparer.Ordinal).ToImmutableArray();
    private static TypeNamespaceDef? NamespaceOf(CatalogSnapshot snapshot)
    {
        var row=snapshot.Objects.SingleOrDefault(x=>x.Id==TypeNamespaceKey.Id);
        if(row is null)return null;
        try
        {
            var d=Parse<TypeNamespaceDef>(row.Definition);
            return !d.Names.IsDefault&&d.Names.All(x=>x is not null&&!string.IsNullOrEmpty(x.Schema)&&!string.IsNullOrEmpty(x.Name))&&
                d.Names.Distinct().Count()==d.Names.Length&&d.Names.SequenceEqual(OrderNamespace(d.Names))?d:null;
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException){return null;}
    }
    // Strict typed application policy. The reviewed SQL is independently
    // reconstructed from the proven catalogue and must match byte-for-byte;
    // a separate owner-bound writer and serializable transaction are enforced
    // by Web DdlApply. Never accept an arbitrary SQL script here.
    public static PostgreSqlEnumExecution? PrepareEnumApply(ExportPlan plan,ComparisonReport report)
    {
        try
        {
            if(plan.Engine!=Engine.PostgreSql||report.Engine!=Engine.PostgreSql||plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||
                plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||plan.Changes.Length!=1||plan.Included.Length!=1||plan.Requested.Length!=1||!plan.AddedDependencies.IsEmpty)return null;
            var change=plan.Changes[0];var k=change.Key;
            if(k.Kind!=ObjectKind.Type||change.Action!=ChangeAction.Add||change.Risks.Contains(Risk.PossibleDataLoss)||change.Id!=k.Id||plan.Included[0]!=k.Id||plan.Requested[0]!=k.Id)return null;
            var delta=report.Differences.SingleOrDefault(x=>x.Id==k.Id);
            var type=report.Source.Objects.SingleOrDefault(x=>x.Id==k.Id);
            if(delta is null||!delta.ExportSupported||delta.Action!=ChangeAction.Add||type is null||!type.Supported||report.Target.Objects.Any(x=>x.Id==k.Id)||delta.SourceDefinition!=type.Definition||delta.TargetDefinition is not null)return null;
            var d=Parse<TypeDef>(type.Definition);var src=SafeTypeEnvironment(report.Source);var dst=SafeTypeEnvironment(report.Target);
            if(src is null||dst is null||src.ServerVersionNum is not (>=170000 and <180000)||dst.ServerVersionNum is not (>=170000 and <180000)||src.HasActiveEventTriggers!=false||dst.HasActiveEventTriggers!=false||
                !SafeEnumCreation(type,report.Source,report.Target)||d.ArrayOrdinary!=true||d.ArrayName!="_"+k.Name||d.ArrayOwner!=d.Owner||d.ArrayAcl is not null||
                d.ArrayName is null||Encoding.UTF8.GetByteCount(d.ArrayName)>src.MaxIdentifierLength||Encoding.UTF8.GetByteCount(d.ArrayName)>dst.MaxIdentifierLength)return null;
            var schema=new ObjectKey(ObjectKind.Schema,k.Schema,k.Schema);
            // No new schema, dependent column/object, or other selected work.
            if(!report.Source.Objects.Any(x=>x.Id==schema.Id&&x.Supported)||!report.Target.Objects.Any(x=>x.Id==schema.Id&&x.Supported)||
                !type.Dependencies.SequenceEqual([schema.Id])||report.Source.Objects.Any(x=>x.Id!=type.Id&&x.Dependencies.Contains(type.Id,StringComparer.Ordinal)))return null;
            var sourceNames=NamespaceOf(report.Source);var targetNames=NamespaceOf(report.Target);
            var name=new TypeNamespaceName(k.Schema,k.Name);var arrayName=new TypeNamespaceName(k.Schema,d.ArrayName);
            if(sourceNames is null||targetNames is null||!sourceNames.Names.Contains(name)||!sourceNames.Names.Contains(arrayName)||targetNames.Names.Contains(name)||targetNames.Names.Contains(arrayName))return null;
            var sql=EnumSql(k,d);
            var reconstructed=new StringBuilder("-- PostgreSQL reviewed DDL export (no execution by DbCompare)\nBEGIN;\nSET LOCAL search_path TO pg_catalog;\nSET LOCAL lock_timeout='3s';\n").AppendLine(sql).AppendLine("COMMIT;").ToString();
            if(plan.Script!=reconstructed)return null;
            var targetNamespace=report.Target.Objects.Single(x=>x.Id==TypeNamespaceKey.Id);
            var expectedNamespace=targetNamespace with {Definition=ModelJson.Serialize(new TypeNamespaceDef(OrderNamespace(targetNames.Names.Add(name).Add(arrayName))))};
            return new(sql,d.Owner,[type,expectedNamespace]);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }
}
