using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed record PostgreSqlUniqueExecution(string Sql,ObjectKey Table,string RequiredOwner,ImmutableArray<CatalogObject> Expected,ImmutableArray<string> ExpectedCoverage,ImmutableArray<string> RemovedCoverage);
public sealed record PostgreSqlPrimaryKeyExecution(string Sql,ObjectKey Table,string RequiredOwner,ImmutableArray<CatalogObject> Expected,ImmutableArray<string> ExpectedCoverage,ImmutableArray<string> RemovedCoverage);

public sealed partial class PostgreSqlAdapter
{
    // PK activates the DEFAULT replica identity. Only nonlogical WAL and no
    // publications (CheckEnvironmentEvidence) are eligible. No configuration
    // or identity flag is changed; a future logical replication setup must
    // review the new effective primary-key identity.
    internal const string PrimaryCreationEnvironmentEvidence="PostgreSQL 17 primary key creation observed with nonlogical WAL and origin role";
    internal const string UniqueEnvironmentEvidence="PostgreSQL 17 independent UNIQUE metadata observed";
    private static string UniqueTableEvidence(ObjectKey k)=>"PostgreSQL UNIQUE table outbound context: "+k.Id;
    private const string UniqueProofPrefix="PostgreSQL independent UNIQUE proof: ";
    private sealed record UniqueProof(string Id,string Column,string IndexName,string IndexSql);
    private sealed record UniqueCandidate(string Sql,ObjectKey Table,string Owner,ImmutableArray<CatalogObject> Expected,string Evidence,ImmutableArray<string> RemovedCoverage);
    internal static string? UniqueEvidence(ObjectKey k,string column,string indexName,string constraintSql,string indexSql)
    {
        if(k.Kind!=ObjectKind.Constraint||k.Parent is null||!PlainViewName(k.Schema)||!PlainViewName(k.Parent)||!PlainViewName(k.Name)||!PlainViewName(column)||indexName!=k.Name)return null;
        var canonical="CREATE UNIQUE INDEX "+indexName+" ON "+k.Schema+"."+k.Parent+" USING btree ("+column+")";
        if(constraintSql!="UNIQUE ("+column+")"||indexSql!=canonical)return null;
        return UniqueProofPrefix+ModelJson.Serialize(new UniqueProof(k.Id,column,indexName,canonical));
    }
    private static UniqueCandidate? TrySimpleUnique(ComparisonReport report,ObjectKey k,bool primary=false)
    {
        try
        {
            if(k.Kind!=ObjectKind.Constraint||k.Parent is null)return null;
            var a=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var b=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            if(!a.TryGetValue(k.Id,out var ck)||!ck.Supported||b.ContainsKey(k.Id))return null;
            var def=Parse<ConstraintDef>(ck.Definition);if(def.Type!=(primary?"p":"u")||!def.Valid)return null;
            var src=SafeTypeEnvironment(report.Source);var dst=SafeTypeEnvironment(report.Target);
            if(src is null||dst is null||src.ServerVersionNum is not (>=170000 and <180000)||dst.ServerVersionNum is not (>=170000 and <180000)||
                src.HasActiveEventTriggers!=false||dst.HasActiveEventTriggers!=false||src.ServerEncoding!="UTF8"||dst.ServerEncoding!="UTF8")return null;
            var tk=new ObjectKey(ObjectKind.Table,k.Schema,k.Parent);var sk=new ObjectKey(ObjectKind.Schema,k.Schema,k.Schema);
            foreach(var snap in new[]{report.Source,report.Target})
                if(!snap.CoverageLimits.Contains(UniqueEnvironmentEvidence,StringComparer.Ordinal)||!snap.CoverageLimits.Contains(CheckEnvironmentEvidence,StringComparer.Ordinal)||
                    !snap.CoverageLimits.Contains(DefaultEnvironmentEvidence,StringComparer.Ordinal)||!snap.CoverageLimits.Contains(ViewEnvironmentEvidence,StringComparer.Ordinal)||
                    !snap.CoverageLimits.Contains(ViewBaseEvidence(tk),StringComparer.Ordinal)||!snap.CoverageLimits.Contains(UniqueTableEvidence(tk),StringComparer.Ordinal))return null;
            // Existing FK reference evidence is not sufficient by itself.
            // A PK additionally needs observed nonlogical WAL on both endpoints.
            if(primary&&(!report.Source.CoverageLimits.Contains(PrimaryCreationEnvironmentEvidence,StringComparer.Ordinal)||
                !report.Target.CoverageLimits.Contains(PrimaryCreationEnvironmentEvidence,StringComparer.Ordinal)))return null;
            var prefix=primary?PrimaryReferenceProofPrefix:UniqueProofPrefix;
            UniqueProof[] Proofs(CatalogSnapshot snap)=>snap.CoverageLimits.Where(s=>s.StartsWith(prefix,StringComparison.Ordinal))
                .Select(s=>Parse<UniqueProof>(s[prefix.Length..])).Where(s=>s.Id==k.Id).ToArray();
            var matches=Proofs(report.Source);if(matches.Length!=1||Proofs(report.Target).Length!=0)return null;
            var proof=matches[0];var evidence=primary?ReferenceKeyEvidence(k,proof.Column,proof.IndexName,def.Sql,proof.IndexSql,"p"):UniqueEvidence(k,proof.Column,proof.IndexName,def.Sql,proof.IndexSql);
            if(evidence is null||!PlainViewName(proof.Column)||!report.Source.CoverageLimits.Contains(evidence,StringComparer.Ordinal))return null;
            if(src.MaxIdentifierLength is not >0||dst.MaxIdentifierLength is not >0||
                new[]{k.Schema,k.Name,k.Parent,proof.Column}.Any(n=>n.Length>src.MaxIdentifierLength||n.Length>dst.MaxIdentifierLength))return null;
            if(!a.TryGetValue(tk.Id,out var at)||!b.TryGetValue(tk.Id,out var bt)||!at.Supported||!bt.Supported||at.Definition!=bt.Definition||
                !a.TryGetValue(sk.Id,out var ah)||!b.TryGetValue(sk.Id,out var bh)||!ah.Supported||!bh.Supported||ah.Definition!=bh.Definition)return null;
            var table=Parse<TableDef>(at.Definition);
            if(table.Kind!="r"||table.Persistence!="p"||table.Partition||table.Rls||table.ForceRls||table.Inheritance||table.Options is not null||table.Tablespace is not null||table.AccessMethod!="heap"||table.ReplicaIdentity!="d")return null;
            var ap=new ObjectKey(ObjectKind.Permission,k.Schema,"Table:"+tk.Name);var sp=new ObjectKey(ObjectKind.Permission,k.Schema,"Schema:"+sk.Name);
            if(!a.TryGetValue(ap.Id,out var pa)||!b.TryGetValue(ap.Id,out var pb)||pa.Definition!=pb.Definition||
                !a.TryGetValue(sp.Id,out var qa)||!b.TryGetValue(sp.Id,out var qb)||qa.Definition!=qb.Definition)return null;
            var owner=Parse<PermissionDef>(pa.Definition).Owner;
            var ownerSource=OwnerRole(report.Source,owner);var ownerTarget=OwnerRole(report.Target,owner);
            if(ownerSource is null||ownerTarget is null||ownerSource!=ownerTarget)return null;
            bool Child(CatalogObject o)=>o.Key.Schema==k.Schema&&o.Key.Parent==k.Parent;
            var ac=a.Values.Where(o=>Child(o)&&o.Key.Kind==ObjectKind.Column).ToDictionary(o=>o.Id,StringComparer.Ordinal);
            var bc=b.Values.Where(o=>Child(o)&&o.Key.Kind==ObjectKind.Column).ToDictionary(o=>o.Id,StringComparer.Ordinal);
            if(ac.Count==0||ac.Count!=bc.Count||ac.Values.Any(o=>!o.Supported||!bc.TryGetValue(o.Id,out var c)||!c.Supported||o.Definition!=c.Definition||!o.Dependencies.SequenceEqual(c.Dependencies)))return null;
            var removed=ImmutableArray.CreateBuilder<string>();
            var tableMarker=CheckTableEvidence(tk);
            if(!report.Target.CoverageLimits.Contains(tableMarker,StringComparer.Ordinal)||report.Source.CoverageLimits.Contains(tableMarker,StringComparer.Ordinal))return null;
            removed.Add(tableMarker);
            foreach(var o in ac.Values)
            {
                var c=Parse<ColumnDef>(o.Definition);
                if(!OrdinaryDefaultColumn(c)||c.Default is not null||!o.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([tk.Id]))return null;
                var marker=IndependentDefaultColumnEvidence(o.Key);
                // Only the selected UNIQUE and its backing index may turn
                // the previously independent heap into a constrained one.
                if(!report.Target.CoverageLimits.Contains(marker,StringComparer.Ordinal)||report.Source.CoverageLimits.Contains(marker,StringComparer.Ordinal))return null;
                removed.Add(marker);
            }
            var col=new ObjectKey(ObjectKind.Column,k.Schema,proof.Column,k.Parent);
            if(!ac.TryGetValue(col.Id,out var selected)||!Parse<ColumnDef>(selected.Definition).NotNull||
                !ck.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([tk.Id,col.Id]))return null;
            foreach(var snap in new[]{report.Source,report.Target})
                if(snap.Objects.Any(o=>Child(o)&&(o.Key.Kind is ObjectKind.Index or ObjectKind.Trigger or ObjectKind.Policy or ObjectKind.Permission||
                        o.Key.Kind==ObjectKind.Constraint&&o.Id!=k.Id))||
                    snap.Objects.Any(o=>o.Key.Kind==ObjectKind.Constraint&&o.Id!=k.Id&&(o.Dependencies.Contains(tk.Id,StringComparer.Ordinal)||o.Dependencies.Contains(col.Id,StringComparer.Ordinal))))return null;
            // Implicit constraint backing index is not exposed as a separate
            // selectable DDL object. Verify its exact catalogue definition,
            // ownership, namespace and proof entry as part of this selection.
            var ae=IndexEvidence(report.Source);var be=IndexEvidence(report.Target);var an=RelationNames(report.Source);var bn=RelationNames(report.Target);
            if(ae is null||be is null||an is null||bn is null||!an.Names.Contains(new RelationNamespaceName(k.Schema,proof.IndexName,"i"))||
                bn.Names.Any(n=>n.Schema==k.Schema&&n.Name==proof.IndexName))return null;
            var sourceIndexes=ae.Indexes.Where(x=>x.Schema==tk.Schema&&x.Table==tk.Name).ToArray();
            if(sourceIndexes.Length!=1||be.Indexes.Any(x=>x.Schema==tk.Schema&&x.Table==tk.Name))return null;
            var ix=sourceIndexes[0];
            if(ix.Name!=proof.IndexName||ix.Owner!=owner||ix.Ordinary!=false||!ix.Keys.SequenceEqual([proof.Column],StringComparer.Ordinal))return null;
            var expectedProof=b[IndexProofKey.Id] with{Definition=ModelJson.Serialize(be with{Indexes=OrderIndexProof(be.Indexes.Add(ix))})};
            var expectedNames=b[RelationNamespaceKey.Id] with{Definition=ModelJson.Serialize(bn with{Names=OrderRelationNamespace(bn.Names.Add(new RelationNamespaceName(k.Schema,proof.IndexName,"i")))})};
            // CREATE uses the default tablespace, which was independently
            // verified as pg_default on both endpoints.
            return new("SET LOCAL default_tablespace = '';\nALTER TABLE "+Name(tk)+" ADD CONSTRAINT "+Q(k.Name)+(primary?" PRIMARY KEY (":" UNIQUE (")+Q(proof.Column)+");",
                tk,owner,[ck,expectedProof,expectedNames],evidence,removed.ToImmutable());
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }
    private static bool IsUniqueChange(PlanChange change,ComparisonReport report,bool primary=false)
    {
        if(change.Key.Kind!=ObjectKind.Constraint||change.Action!=ChangeAction.Add)return false;
        try
        {
            var c=report.Source.Objects.SingleOrDefault(x=>x.Id==change.Id);
            return c is not null&&Parse<ConstraintDef>(c.Definition).Type==(primary?"p":"u");
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException){return false;}
    }
    public static bool IsUniqueScope(ExportPlan plan,ComparisonReport report)=>plan.Engine==Engine.PostgreSql&&plan.Changes.Length==1&&IsUniqueChange(plan.Changes[0],report);
    public static bool IsPrimaryKeyScope(ExportPlan plan,ComparisonReport report)=>plan.Engine==Engine.PostgreSql&&plan.Changes.Length==1&&IsUniqueChange(plan.Changes[0],report,true);
    public static string? ExplainConstraintApply(ExportPlan plan,ComparisonReport report)=>plan.Changes.Any(c=>IsUniqueChange(c,report))?
        ExplainUniqueApply(plan,report):plan.Changes.Any(c=>IsUniqueChange(c,report,true))?
        ExplainPrimaryKeyApply(plan,report):plan.Changes.Any(c=>IsForeignKeyChange(c,report))?ExplainForeignKeyApply(plan,report):ExplainCheckApply(plan,report);
    public static string? ExplainUniqueApply(ExportPlan plan,ComparisonReport report)
    {
        if(PrepareUniqueApply(plan,report) is not null)return null;
        return "pg_unique_proof: Only one new independent validated UNIQUE on an existing NOT NULL integer column, with exact ordinary backing index, equivalent heap, owner, namespace and dependencies proven, may apply automatically.";
    }
    public static string? ExplainPrimaryKeyApply(ExportPlan plan,ComparisonReport report)=>PreparePrimaryKeyApply(plan,report) is not null?null:
        "pg_primary_key_proof: Only one new ordinary PRIMARY KEY on an existing NOT NULL integer column may apply automatically with exact backing index, ownership, namespace and dependencies, DEFAULT replica identity, no publications and nonlogical WAL on both endpoints.";
    public static PostgreSqlPrimaryKeyExecution? PreparePrimaryKeyApply(ExportPlan plan,ComparisonReport report)
    {
        var spec=PrepareKeyApply(plan,report,true);
        return spec is null?null:new(spec.Sql,spec.Table,spec.RequiredOwner,spec.Expected,spec.ExpectedCoverage,spec.RemovedCoverage);
    }
    public static PostgreSqlUniqueExecution? PrepareUniqueApply(ExportPlan plan,ComparisonReport report)=>PrepareKeyApply(plan,report,false);
    private static PostgreSqlUniqueExecution? PrepareKeyApply(ExportPlan plan,ComparisonReport report,bool primary)
    {
        if(!(primary?IsPrimaryKeyScope(plan,report):IsUniqueScope(plan,report))||report.Engine!=Engine.PostgreSql||plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||
            plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||plan.Requested.Length!=1||plan.Included.Length!=1||!plan.AddedDependencies.IsEmpty)return null;
        var d=plan.Changes[0];if(d.Id!=d.Key.Id||plan.Requested[0]!=d.Id||plan.Included[0]!=d.Id||d.Risks.Contains(Risk.PossibleDataLoss))return null;
        var candidate=TrySimpleUnique(report,d.Key,primary);var actual=report.Differences.SingleOrDefault(x=>x.Id==d.Id);
        if(candidate is null||actual is null||!actual.ExportSupported||actual.Action!=ChangeAction.Add||actual.SourceDefinition!=candidate.Expected[0].Definition||actual.TargetDefinition is not null)return null;
        if(plan.Script!=new StringBuilder(DdlExportHeader).AppendLine(candidate.Sql).AppendLine("COMMIT;").ToString())return null;
        return new(candidate.Sql,candidate.Table,candidate.Owner,candidate.Expected,[candidate.Evidence],candidate.RemovedCoverage);
    }
}
