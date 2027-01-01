using System.Collections.Immutable;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Existing empty schema projection: unchanged namespace, no CREATE SCHEMA.
    internal static ComposedSchemaClosedDraft? BindExistingEmptyComposedSchemaDraft(ComparisonReport report,ComposedSchemaScope? scope,IdentityEnvironment? targetScope,EndpointIdentity targetEndpoint)
    {
        if(scope is null||targetScope is null||report.Engine!=Engine.PostgreSql||
            report.Source.Engine!=Engine.PostgreSql||report.Target.Engine!=Engine.PostgreSql)return null;
        try
        {
            if(scope.Heaps.Length is <2 or >32)return null;
            var first=scope.Heaps[0].Witness;
            var witnesses=scope.Heaps.Select(h=>h.Witness).ToArray();
            if(targetScope.NamespaceOid<=0||targetScope.Owner!=scope.Environment.Owner||
                !ValidIdentityDatabase(targetScope.Database)||first.NamespaceOid!=scope.Environment.NamespaceOid||
                first.SystemId!=scope.Environment.Database.Cluster||first.DatabaseOid!=scope.Environment.Database.Oid||first.Database!=scope.Environment.Database.Name||
                first.SystemId==targetScope.Database.Cluster&&first.DatabaseOid==targetScope.Database.Oid||
                report.SourceEndpoint!=new EndpointIdentity(first.Host+":"+first.Port,first.Database)||
                report.TargetEndpoint!=targetEndpoint||report.SourceEndpoint==targetEndpoint||targetScope.Database.Name!=targetEndpoint.Database||
                !PlainViewName(first.Schema)||first.Schema.StartsWith("pg_",StringComparison.Ordinal)||first.Schema is "public" or "information_schema"||
                !witnesses.Select(w=>w.Table).SequenceEqual(witnesses.Select(w=>w.Table).Order(StringComparer.Ordinal))||
                witnesses.Select(w=>w.Table).Distinct(StringComparer.Ordinal).Count()!=witnesses.Length||
                witnesses.Select(w=>w.TableOid).Distinct().Count()!=witnesses.Length||
                witnesses.SelectMany(w=>new[]{w.RowTypeOid,w.ArrayTypeOid}).Distinct().Count()!=2*witnesses.Length||
                witnesses.Any(w=>!ValidSchemaWitness(w)||w.Schema!=first.Schema||w.Host!=first.Host||w.Port!=first.Port||w.Database!=first.Database||
                    w.SystemId!=first.SystemId||w.DatabaseOid!=first.DatabaseOid||w.NamespaceOid!=first.NamespaceOid||
                    !PlainViewName(w.Table)||!PlainViewName(w.Column)||w.ArrayName!="_"+w.Table))return null;
            var sk=new ObjectKey(ObjectKind.Schema,first.Schema,first.Schema);
            var src=SafeTypeEnvironment(report.Source);var dst=SafeTypeEnvironment(report.Target);
            if(src is null||dst is null||src.ServerVersionNum!=170012||dst.ServerVersionNum!=170012||src.HasActiveEventTriggers!=false||dst.HasActiveEventTriggers!=false)return null;
            var environments=new[]{SchemaEnvironmentEvidence,CheckEnvironmentEvidence,DefaultEnvironmentEvidence,ViewEnvironmentEvidence,UniqueEnvironmentEvidence,SingleTableSchemaEnvironmentEvidence};
            if(new[]{report.Source,report.Target}.Any(x=>environments.Any(e=>!x.CoverageLimits.Contains(e,StringComparer.Ordinal))))return null;
            var a=report.Source.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);var b=report.Target.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
            if(!a.TryGetValue(sk.Id,out var schema)||!schema.Supported||Parse<SchemaDef>(schema.Definition).Kind!="schema"||!schema.Dependencies.IsEmpty)return null;
            var sp=new ObjectKey(ObjectKind.Permission,sk.Name,"Schema:"+sk.Name);
            if(!a.TryGetValue(sp.Id,out var schemaPermission)||!schemaPermission.Dependencies.SequenceEqual([sk.Id]))return null;
            if(!b.TryGetValue(sk.Id,out var oldSchema)||!b.TryGetValue(sp.Id,out var oldPermission)||
                !oldSchema.Supported||oldSchema.Definition!=schema.Definition||!oldSchema.Dependencies.SequenceEqual(schema.Dependencies)||oldPermission.Id!=schemaPermission.Id||oldPermission.Definition!=schemaPermission.Definition||
                !oldPermission.Dependencies.SequenceEqual(schemaPermission.Dependencies)||
                !b.Values.Where(o=>o.Key.Schema==sk.Name).Select(o=>o.Id).ToHashSet(StringComparer.Ordinal).SetEquals([sk.Id,sp.Id])||
                report.Target.CoverageLimits.Count(e=>e==EmptySchemaEvidence(sk.Id))!=1)return null;
            var owner=scope.Environment.Owner;
            if(Parse<PermissionDef>(schemaPermission.Definition)!=new PermissionDef("Schema",owner,null)||
                !NoReservedRoleName(report.Source,sk.Name)||!NoReservedRoleName(report.Target,sk.Name))return null;
            var sourceRole=OwnerRole(report.Source,owner);var targetRole=OwnerRole(report.Target,owner);
            if(sourceRole is null||targetRole is null||sourceRole!=targetRole)return null;
            var created=new List<CatalogObject>{schema,schemaPermission};var coverage=new List<string>();
            var typeNames=new List<TypeNamespaceName>();var relationNames=new List<RelationNamespaceName>();var tables=new List<ObjectKey>();
            var commandById=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var heap in scope.Heaps)
            {
                var w=heap.Witness;
                var tk=new ObjectKey(ObjectKind.Table,sk.Name,w.Table);var ck=new ObjectKey(ObjectKind.Column,sk.Name,w.Column,w.Table);
                var tp=new ObjectKey(ObjectKind.Permission,sk.Name,"Table:"+w.Table);
                if(!a.TryGetValue(tk.Id,out var table)||!table.Supported||!table.Dependencies.SequenceEqual([sk.Id])||
                    !a.TryGetValue(ck.Id,out var column)||!column.Supported||!column.Dependencies.SequenceEqual([tk.Id])||
                    !a.TryGetValue(tp.Id,out var tablePermission)||!tablePermission.Dependencies.SequenceEqual([tk.Id]))return null;
                var c=Parse<ColumnDef>(column.Definition);var t=Parse<TableDef>(table.Definition);
                if(c.Position!=1||!OrdinaryDefaultColumn(c)||c.Default is not null||c.NotNull!=heap.NotNull||
                    t!=new TableDef("r","p",false,false,false,null,null,null,"heap",null,"d",false)||
                    Parse<PermissionDef>(tablePermission.Definition)!=new PermissionDef("Table",owner,null))return null;
                if(new[]{sk.Name,tk.Name,ck.Name,w.ArrayName}.Any(n=>n.Length>src.MaxIdentifierLength||n.Length>dst.MaxIdentifierLength))return null;
                created.AddRange([table,column,tablePermission]);tables.Add(tk);
                typeNames.Add(new(sk.Name,w.Table));typeNames.Add(new(sk.Name,w.ArrayName));relationNames.Add(new(sk.Name,w.Table,"r"));
                coverage.AddRange([CheckTableEvidence(tk),IndependentDefaultColumnEvidence(ck),ViewBaseEvidence(tk),UniqueTableEvidence(tk)]);
                commandById.Add(tk.Id,"CREATE TABLE "+Name(tk)+" ("+Q(ck.Name)+" integer"+(heap.NotNull?" NOT NULL":"")+") USING heap TABLESPACE pg_default;");
            }
            var ids=created.Select(x=>x.Id).ToHashSet(StringComparer.Ordinal);
            if(ids.Count!=2+3*scope.Heaps.Length||!a.Values.Where(o=>o.Key.Schema==sk.Name).Select(o=>o.Id).ToHashSet(StringComparer.Ordinal).SetEquals(ids)||
                a.Values.Any(o=>!ids.Contains(o.Id)&&o.Dependencies.Any(ids.Contains)))return null;
            var sn=NamespaceOf(report.Source);var tn=NamespaceOf(report.Target);var sr=RelationNames(report.Source);var tr=RelationNames(report.Target);
            if(sn is null||tn is null||sr is null||tr is null||!sn.Names.Where(n=>n.Schema==sk.Name).ToHashSet().SetEquals(typeNames)||
                !sr.Names.Where(n=>n.Schema==sk.Name).ToHashSet().SetEquals(relationNames)||tn.Names.Any(n=>n.Schema==sk.Name)||tr.Names.Any(n=>n.Schema==sk.Name)||
                IndexEvidence(report.Source) is null||IndexEvidence(report.Target) is null)return null;
            if(coverage.Any(e=>!report.Source.CoverageLimits.Contains(e,StringComparer.Ordinal)||report.Target.CoverageLimits.Contains(e,StringComparer.Ordinal))||
                report.Source.CoverageLimits.Contains(EmptySchemaEvidence(sk.Id),StringComparer.Ordinal)||
                report.Source.CoverageLimits.Where(e=>e.StartsWith(SingleTableSchemaPrefix,StringComparison.Ordinal)).Select(e=>Parse<SingleTableSchemaProof>(e[SingleTableSchemaPrefix.Length..])).Any(e=>e.Schema==sk.Name))return null;
            var expectedTypes=b[TypeNamespaceKey.Id] with{Definition=ModelJson.Serialize(tn with{Names=OrderNamespace(tn.Names.AddRange(typeNames))})};
            var expectedRelations=b[RelationNamespaceKey.Id] with{Definition=ModelJson.Serialize(tr with{Names=OrderRelationNamespace(tr.Names.AddRange(relationNames))})};
            var expected=CatalogSnapshot.Create(Engine.PostgreSql,b.Values.Where(x=>x.Id!=expectedTypes.Id&&x.Id!=expectedRelations.Id).Concat(created.Where(x=>x.Id!=sk.Id&&x.Id!=sp.Id)).Append(expectedTypes).Append(expectedRelations),report.Target.CoverageLimits.Where(e=>e!=EmptySchemaEvidence(sk.Id)).Concat(coverage));
            var typed=created.Where(x=>x.Key.Kind!=ObjectKind.Permission).Select(x=>new OrdinarySchemaMember(x.Key.Kind switch
            {ObjectKind.Schema=>OrdinarySchemaKind.Schema,ObjectKind.Table=>OrdinarySchemaKind.Table,ObjectKind.Column=>OrdinarySchemaKind.Column,_=>throw new InvalidOperationException()},x.Key,x.Dependencies));
            var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[sk.Id],true,false,report.SourceEndpoint,report.TargetEndpoint);
            var graph=OrdinarySchemaGraph.Build(report,request,sk,typed,wholeSchema:true);
            if(graph.Ordered.Any(n=>n.State!=(n.Id==sk.Id?OrdinarySchemaState.Equivalent:OrdinarySchemaState.Absent))||graph.Ordered.Length!=1+2*scope.Heaps.Length)return null;
            var commands=graph.Ordered.Where(n=>commandById.ContainsKey(n.Id)).Select(n=>commandById[n.Id]).ToImmutableArray();
            var digest=ModelJson.Hash(ModelJson.Serialize(new{Version=1,Scope=scope,Target=targetScope,report.SourceEndpoint,report.TargetEndpoint,report.SourceFingerprint,report.TargetFingerprint,Expected=expected.Fingerprint,Graph=graph.ReviewSha256,Commands=commands}));
            return new(commands,owner,sk,tables.ToImmutableArray(),report.SourceFingerprint,report.TargetFingerprint,expected,graph,digest);
        }
        catch(Exception e) when(e is PlanBlockedException or JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or FormatException){return null;}
    }
}
