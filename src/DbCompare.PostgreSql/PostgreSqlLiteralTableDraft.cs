using System.Collections.Immutable;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Typed execution contract for a new, independent ordinary int4 table.
    // No execution entry point is exposed until native transaction qualification.
    internal sealed record LiteralTableDraft(string Sql, ObjectKey Table, string Owner, CatalogSnapshot Expected, bool WithCheck=false);
    internal static LiteralTableDraft? DescribeLiteralTableDraft(ExportPlan plan, ComparisonReport report, bool withCheck=false)
    {
        if (report.Engine != Engine.PostgreSql || plan.Engine != Engine.PostgreSql ||
            plan.Requested.Length != 1 || !plan.DependenciesAllowed || plan.DestructiveAllowed ||
            plan.Changes.Any(d => d.Action != ChangeAction.Add)) return null;
        try
        {
            var key = report.Differences.SingleOrDefault(d => d.Id == plan.Requested[0])?.Key;
            if (key is null || key.Kind != ObjectKind.Table || key.Parent is not null ||
                !PlainViewName(key.Schema) || !PlainViewName(key.Name) ||
                key.Schema.StartsWith("pg_", StringComparison.Ordinal) ||
                key.Schema is "public" or "information_schema") return null;
            var schema = new ObjectKey(ObjectKind.Schema, key.Schema, key.Schema);
            var a = report.Source.Objects.ToDictionary(o => o.Id, StringComparer.Ordinal);
            var b = report.Target.Objects.ToDictionary(o => o.Id, StringComparer.Ordinal);
            if (!a.TryGetValue(key.Id, out var table) || !table.Supported || b.ContainsKey(key.Id) ||
                !table.Dependencies.SequenceEqual([schema.Id]) ||
                Parse<TableDef>(table.Definition) != new TableDef("r","p",false,false,false,null,null,null,"heap",null,"d",false) ||
                !a.TryGetValue(schema.Id, out var sa) || !b.TryGetValue(schema.Id, out var sb) ||
                !sa.Supported || !sb.Supported || ModelJson.Serialize(sa) != ModelJson.Serialize(sb) ||
                Parse<SchemaDef>(sa.Definition).Kind != "schema") return null;
            var src = SafeTypeEnvironment(report.Source);
            var dst = SafeTypeEnvironment(report.Target);
            if (src is null || dst is null || src.ServerVersionNum is not (>=170000 and <180000) ||
                dst.ServerVersionNum is not (>=170000 and <180000) ||
                src.HasActiveEventTriggers != false || dst.HasActiveEventTriggers != false ||
                IndexEvidence(report.Source) is null || IndexEvidence(report.Target) is null) return null;
            var environments = new[]{SchemaEnvironmentEvidence, CheckEnvironmentEvidence, DefaultEnvironmentEvidence, ViewEnvironmentEvidence, UniqueEnvironmentEvidence};
            if (new[]{report.Source, report.Target}.Any(s => environments.Any(e => !s.CoverageLimits.Contains(e, StringComparer.Ordinal)))) return null;
            var schemaPermission = new ObjectKey(ObjectKind.Permission, key.Schema, "Schema:" + key.Schema);
            var tablePermission = new ObjectKey(ObjectKind.Permission, key.Schema, "Table:" + key.Name);
            if (!a.TryGetValue(schemaPermission.Id, out var ap) || !b.TryGetValue(schemaPermission.Id, out var bp) ||
                ModelJson.Serialize(ap) != ModelJson.Serialize(bp) ||
                !ap.Dependencies.SequenceEqual([schema.Id]) ||
                !a.TryGetValue(tablePermission.Id, out var tp) || b.ContainsKey(tp.Id) ||
                !tp.Dependencies.SequenceEqual([key.Id])) return null;
            var p = Parse<PermissionDef>(ap.Definition);
            if (p.Kind != "Schema" || p.Acl is not null ||
                Parse<PermissionDef>(tp.Definition) != new PermissionDef("Table",p.Owner,null) ||
                OwnerRole(report.Source,p.Owner) is not { } role ||
                OwnerRole(report.Target,p.Owner) != role) return null;
            var children = a.Values.Where(o => o.Key.Schema == key.Schema && o.Key.Parent == key.Name).ToArray();
            if (children.Length is < 1 or > 33 || children.Any(o => !o.Supported || !PlainViewName(o.Key.Name) ||
                o.Key.Kind is not (ObjectKind.Column or ObjectKind.Constraint))) return null;
            var checks=children.Where(o=>o.Key.Kind==ObjectKind.Constraint).ToArray();
            if(checks.Length!=(withCheck?1:0))return null;
            var columns = children.Where(o=>o.Key.Kind==ObjectKind.Column).Select(o => (Object:o,Definition:Parse<ColumnDef>(o.Definition))).OrderBy(x=>x.Definition.Position).ToArray();
            if(columns.Length is < 1 or > 32 || columns.Any(o=>!o.Object.Dependencies.SequenceEqual([key.Id])))return null;
            string? checkSql=null,checkProof=null;
            if(withCheck)
            {
                var check=checks[0];var definition=Parse<ConstraintDef>(check.Definition);
                if(definition.Type!="c"||!definition.Valid)return null;
                var proofMatches=report.Source.CoverageLimits.Where(e=>e.StartsWith(CheckProofPrefix,StringComparison.Ordinal))
                    .Select(e=>Parse<CheckProof>(e[CheckProofPrefix.Length..])).Where(e=>e.Id==check.Id).ToArray();
                if(proofMatches.Length!=1)return null;
                var proof=proofMatches[0];var checkedColumn=columns.SingleOrDefault(c=>c.Object.Key.Name==proof.Column).Object;
                // Restrict to the independently observed ordinary >= int4 grammar
                // and the exact deparsed bare identifier in the reviewed SQL.
                if(checkedColumn is null||proof.CanonicalColumn!=proof.Column||proof.Operator is not null||proof.LiteralSql is not null||proof.UpperInclusive is not null||proof.Literal<0||
                    !check.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([key.Id,checkedColumn.Id])||check.Dependencies.Length!=2)return null;
                var expression=proof.Column+" >= "+proof.Literal.ToString(System.Globalization.CultureInfo.InvariantCulture);
                checkProof=CheckEvidence(check.Key,proof.Column,proof.CanonicalColumn,expression,definition.Sql);
                if(checkProof is null||report.Source.CoverageLimits.Count(e=>e==checkProof)!=1||
                    report.Target.CoverageLimits.Any(e=>e.StartsWith(CheckProofPrefix,StringComparison.Ordinal)&&Parse<CheckProof>(e[CheckProofPrefix.Length..]).Id==check.Id))return null;
                checkSql="ALTER TABLE "+Name(key)+" ADD CONSTRAINT "+Q(check.Key.Name)+" CHECK ("+expression+");";
            }
            if (columns.Any(x=>!OrdinaryDefaultColumn(x.Definition)) ||
                !columns.Select(x=>x.Definition.Position).SequenceEqual(Enumerable.Range(1,columns.Length))) return null;
            var defaults = columns.Where(x=>x.Definition.Default is not null).ToArray();
            if(defaults.Length != 1 || ProvenIntegerLiteral(report.Source,defaults[0].Object.Key,defaults[0].Definition.Default) is null) return null;
            var created = children.Append(table).Append(tp).ToArray();
            var selected = created.Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
            if(a.Values.Any(o=>!selected.Contains(o.Id)&&o.Dependencies.Any(selected.Contains)) ||
               b.Values.Any(o=>selected.Contains(o.Id) || o.Key.Schema==key.Schema && o.Key.Parent==key.Name)) return null;
            var ids=children.Select(o=>o.Id).Append(key.Id).ToHashSet(StringComparer.Ordinal);
            if(!plan.Included.ToHashSet(StringComparer.Ordinal).SetEquals(ids) ||
                !plan.Changes.Select(c=>c.Id).ToHashSet(StringComparer.Ordinal).SetEquals(ids)) return null;
            var sourceTypes=NamespaceOf(report.Source);var targetTypes=NamespaceOf(report.Target);
            var sourceRelations=RelationNames(report.Source);var targetRelations=RelationNames(report.Target);
            var arrayName="_"+key.Name;
            var rowType=new TypeNamespaceName(key.Schema,key.Name);var arrayType=new TypeNamespaceName(key.Schema,arrayName);
            var relation=new RelationNamespaceName(key.Schema,key.Name,"r");
            if(sourceTypes is null||targetTypes is null||sourceRelations is null||targetRelations is null||
               !sourceTypes.Names.Contains(rowType)||!sourceTypes.Names.Contains(arrayType)||!sourceRelations.Names.Contains(relation)||
               targetTypes.Names.Any(n=>n.Schema==key.Schema&&(n.Name==key.Name||n.Name==arrayName))||
               targetRelations.Names.Any(n=>n.Schema==key.Schema&&(n.Name==key.Name||n.Name==arrayName))||
               new[]{key.Schema,key.Name,arrayName}.Concat(children.Select(o=>o.Key.Name)).Any(n=>n.Length>src.MaxIdentifierLength||n.Length>dst.MaxIdentifierLength))return null;
            var added=new[]{CheckTableEvidence(key),ViewBaseEvidence(key),UniqueTableEvidence(key)}
                .Concat(columns.Select(o=>IndependentDefaultColumnEvidence(o.Object.Key)))
                .Append(DefaultEvidence(defaults[0].Object.Key,defaults[0].Definition.Default)!).Concat(checkProof is null?[]:new[]{checkProof}).ToArray();
            if(added.Any(e=>!report.Source.CoverageLimits.Contains(e,StringComparer.Ordinal)||report.Target.CoverageLimits.Contains(e,StringComparer.Ordinal)))return null;
            // Reconstruct the exact SQL from the complete typed group, not from
            // a supplied script. Preserve ordinary review and explicit closure.
            var sql="CREATE TABLE "+Name(key)+" ("+string.Join(",\n  ",columns.Select(x=>ColumnSql(x.Object.Key,x.Definition)))+");";
            if(checkSql is not null)sql+=Environment.NewLine+checkSql;
            var request=new SelectionRequest(plan.SourceFingerprint,plan.TargetFingerprint,plan.Requested,plan.DependenciesAllowed,plan.DestructiveAllowed,plan.SourceEndpoint,plan.TargetEndpoint);
            var fresh=Plan(report,request);
            if(fresh.PlanSha256!=plan.PlanSha256 || plan.Script!=DdlExportHeader+sql+Environment.NewLine+"COMMIT;"+Environment.NewLine || fresh.Script!=plan.Script) return null;
            var types=b[TypeNamespaceKey.Id] with{Definition=ModelJson.Serialize(targetTypes with{Names=OrderNamespace(targetTypes.Names.Add(rowType).Add(arrayType))})};
            var relations=b[RelationNamespaceKey.Id] with{Definition=ModelJson.Serialize(targetRelations with{Names=OrderRelationNamespace(targetRelations.Names.Add(relation))})};
            var expected=CatalogSnapshot.Create(Engine.PostgreSql,b.Values.Where(x=>x.Id!=types.Id&&x.Id!=relations.Id).Concat(created).Append(types).Append(relations),
                report.Target.CoverageLimits.Where(e=>e!=EmptySchemaEvidence(schema.Id)).Concat(added));
            return new(sql,key,p.Owner,expected,withCheck);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or PlanBlockedException){return null;}
    }
}
