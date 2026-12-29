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
    private static readonly ObjectKey EnumOwnerRolesKey=new(ObjectKind.Permission,"(engine)","PostgreSQL enum owner role evidence");
    private static readonly ObjectKey EnumInboundKey=new(ObjectKind.Permission,"(engine)","PostgreSQL enum inbound dependency evidence");
    private sealed record EnumOwnerRole(string Name,bool? CanLogin,bool? Inherit,bool? Superuser,bool? CreateRole,bool? CreateDb,bool? Replication,bool? BypassRls,int? ConnectionLimit,bool? NoPasswordExpiry,bool? HasMembership,bool? HasRoleConfig,bool? IsDatabaseOwner);
    private sealed record EnumOwnerRoleDef(bool? Observed,ImmutableArray<EnumOwnerRole> Roles);
    private sealed record EnumInboundName(string Schema,string Name,string? ArrayName,bool? Independent);
    private sealed record EnumInboundDef(bool? Observed,ImmutableArray<EnumInboundName> Enums);
    private static ImmutableArray<EnumOwnerRole> OrderRoles(IEnumerable<EnumOwnerRole> roles)=>roles.OrderBy(x=>x.Name,StringComparer.Ordinal).ToImmutableArray();
    private static ImmutableArray<EnumInboundName> OrderInbound(IEnumerable<EnumInboundName> names)=>names.OrderBy(x=>x.Schema,StringComparer.Ordinal).ThenBy(x=>x.Name,StringComparer.Ordinal).ToImmutableArray();
    private static EnumOwnerRole? OwnerRole(CatalogSnapshot snapshot,string name)
    {
        var row=snapshot.Objects.SingleOrDefault(x=>x.Id==EnumOwnerRolesKey.Id);if(row is null)return null;
        var evidence=Parse<EnumOwnerRoleDef>(row.Definition);
        if(evidence.Observed!=true||evidence.Roles.IsDefault||evidence.Roles.Any(x=>x is null||string.IsNullOrEmpty(x.Name))||evidence.Roles.Select(x=>x.Name).Distinct(StringComparer.Ordinal).Count()!=evidence.Roles.Length||!evidence.Roles.SequenceEqual(OrderRoles(evidence.Roles)))return null;
        var role=evidence.Roles.SingleOrDefault(x=>x.Name==name);
        return role is {CanLogin:true,Inherit:true,Superuser:false,CreateRole:false,CreateDb:false,Replication:false,BypassRls:false,ConnectionLimit:not null,NoPasswordExpiry:true,HasMembership:false,HasRoleConfig:false,IsDatabaseOwner:false}?role:null;
    }
    private static EnumInboundDef? InboundOf(CatalogSnapshot snapshot)
    {
        var row=snapshot.Objects.SingleOrDefault(x=>x.Id==EnumInboundKey.Id);if(row is null)return null;
        var evidence=Parse<EnumInboundDef>(row.Definition);
        return evidence.Observed==true&&!evidence.Enums.IsDefault&&evidence.Enums.All(x=>x is not null&&!string.IsNullOrEmpty(x.Schema)&&!string.IsNullOrEmpty(x.Name)&&x.Independent is not null)&&
            evidence.Enums.Select(x=>(x.Schema,x.Name)).Distinct().Count()==evidence.Enums.Length&&evidence.Enums.SequenceEqual(OrderInbound(evidence.Enums))?evidence:null;
    }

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
            // Do not treat matching role names as matching privilege contexts.
            // Require ordinary, equivalent login attributes with no role
            // memberships, database ownership or role/config preconditions.
            var ownerSource=OwnerRole(report.Source,d.Owner);var ownerTarget=OwnerRole(report.Target,d.Owner);
            if(ownerSource is null||ownerTarget is null||ownerSource!=ownerTarget)return null;
            // Complete inbound pg_depend evidence includes custom arrays,
            // routines/domains and objects not represented in visible planner
            // dependency lists. Only the enum's own implicit array edge is
            // excluded. Never infer absence from an incomplete catalogue.
            var inboundSource=InboundOf(report.Source);var inboundTarget=InboundOf(report.Target);
            var inbound=new EnumInboundName(k.Schema,k.Name,d.ArrayName,true);
            if(inboundSource is null||inboundTarget is null||!inboundSource.Enums.Contains(inbound)||inboundTarget.Enums.Any(x=>x.Schema==k.Schema&&x.Name==k.Name))return null;
            var sourceNames=NamespaceOf(report.Source);var targetNames=NamespaceOf(report.Target);
            var name=new TypeNamespaceName(k.Schema,k.Name);var arrayName=new TypeNamespaceName(k.Schema,d.ArrayName);
            if(sourceNames is null||targetNames is null||!sourceNames.Names.Contains(name)||!sourceNames.Names.Contains(arrayName)||targetNames.Names.Contains(name)||targetNames.Names.Contains(arrayName))return null;
            var sql=EnumSql(k,d);
            var reconstructed=new StringBuilder("-- PostgreSQL reviewed DDL export (no execution by DbCompare)\nBEGIN;\nSET LOCAL search_path TO pg_catalog;\nSET LOCAL lock_timeout='3s';\n").AppendLine(sql).AppendLine("COMMIT;").ToString();
            if(plan.Script!=reconstructed)return null;
            var targetNamespace=report.Target.Objects.Single(x=>x.Id==TypeNamespaceKey.Id);
            var expectedNamespace=targetNamespace with {Definition=ModelJson.Serialize(new TypeNamespaceDef(OrderNamespace(targetNames.Names.Add(name).Add(arrayName))))};
            var expectedInbound=report.Target.Objects.Single(x=>x.Id==EnumInboundKey.Id) with
                {Definition=ModelJson.Serialize(new EnumInboundDef(true,OrderInbound(inboundTarget.Enums.Add(inbound))))};
            return new(sql,d.Owner,[type,expectedNamespace,expectedInbound]);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }
}
