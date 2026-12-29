using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed record PostgreSqlIndexExecution(string Sql,ObjectKey Table,string RequiredOwner,ImmutableArray<CatalogObject> Expected);

public sealed partial class PostgreSqlAdapter
{
    private static readonly ObjectKey IndexProofKey=new(ObjectKind.Permission,"(engine)","PostgreSQL ordinary index evidence");
    private static readonly ObjectKey RelationNamespaceKey=new(ObjectKind.Permission,"(engine)","PostgreSQL relation namespaces");
    private sealed record OrdinaryIndexProof(string Schema,string Table,string Name,string Owner,ImmutableArray<string> Keys,bool? Ordinary);
    private sealed record OrdinaryIndexProofDef(bool? Observed,bool? DefaultTablespace,ImmutableArray<OrdinaryIndexProof> Indexes);
    private sealed record RelationNamespaceName(string Schema,string Name,string Kind);
    private sealed record RelationNamespaceDef(bool? Observed,ImmutableArray<RelationNamespaceName> Names);
    private sealed record OrdinaryIndexCandidate(string Sql,ObjectKey Table,string Owner,OrdinaryIndexProof Proof,OrdinaryIndexProofDef TargetProof,RelationNamespaceDef TargetNames);
    private static ImmutableArray<OrdinaryIndexProof> OrderIndexProof(IEnumerable<OrdinaryIndexProof> x)=>x.OrderBy(i=>i.Schema,StringComparer.Ordinal).ThenBy(i=>i.Table,StringComparer.Ordinal).ThenBy(i=>i.Name,StringComparer.Ordinal).ToImmutableArray();
    private static ImmutableArray<RelationNamespaceName> OrderRelationNamespace(IEnumerable<RelationNamespaceName> x)=>x.OrderBy(i=>i.Schema,StringComparer.Ordinal).ThenBy(i=>i.Name,StringComparer.Ordinal).ThenBy(i=>i.Kind,StringComparer.Ordinal).ToImmutableArray();
    private static OrdinaryIndexProofDef? IndexEvidence(CatalogSnapshot snapshot)
    {
        var item=snapshot.Objects.SingleOrDefault(o=>o.Id==IndexProofKey.Id);if(item is null)return null;
        var d=Parse<OrdinaryIndexProofDef>(item.Definition);
        return d.Observed==true&&d.DefaultTablespace==true&&!d.Indexes.IsDefault&&d.Indexes.All(x=>x is not null&&x.Ordinary is not null&&!x.Keys.IsDefault&&
            !string.IsNullOrEmpty(x.Schema)&&!string.IsNullOrEmpty(x.Table)&&!string.IsNullOrEmpty(x.Name)&&!string.IsNullOrEmpty(x.Owner))&&
            d.Indexes.Select(x=>(x.Schema,x.Table,x.Name)).Distinct().Count()==d.Indexes.Length&&d.Indexes.SequenceEqual(OrderIndexProof(d.Indexes))?d:null;
    }
    private static RelationNamespaceDef? RelationNames(CatalogSnapshot snapshot)
    {
        var item=snapshot.Objects.SingleOrDefault(o=>o.Id==RelationNamespaceKey.Id);if(item is null)return null;
        var d=Parse<RelationNamespaceDef>(item.Definition);
        return d.Observed==true&&!d.Names.IsDefault&&d.Names.All(x=>x is not null&&!string.IsNullOrEmpty(x.Schema)&&!string.IsNullOrEmpty(x.Name)&&!string.IsNullOrEmpty(x.Kind))&&
            d.Names.Select(x=>(x.Schema,x.Name)).Distinct().Count()==d.Names.Length&&d.Names.SequenceEqual(OrderRelationNamespace(d.Names))?d:null;
    }
    private static bool EqualIndexProof(OrdinaryIndexProof a,OrdinaryIndexProof b)=>a.Schema==b.Schema&&a.Table==b.Table&&a.Name==b.Name&&a.Owner==b.Owner&&a.Ordinary==b.Ordinary&&a.Keys.SequenceEqual(b.Keys);
    private static bool OrdinaryIntegerIndexColumn(ColumnDef c)=>
        c.TypeSchema=="pg_catalog"&&c.Type is ("smallint" or "integer" or "bigint")&&c.Identity==""&&c.Generated==""&&!c.OwnedSequence&&
        c.Collation is null&&c.CollationSchema is null&&c.Options is null&&c.StatisticsTarget==-1&&c.IsLocal&&c.InheritanceCount==0&&c.Storage==c.TypeStorage&&c.Compression=="";

    private static OrdinaryIndexCandidate? TryOrdinaryIndex(ComparisonReport report,ObjectKey k)
    {
        try
        {
            if(k.Kind!=ObjectKind.Index||k.Parent is null)return null;
            var a=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var b=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            if(!a.TryGetValue(k.Id,out var ix)||!ix.Supported||b.ContainsKey(k.Id))return null;
            var src=SafeTypeEnvironment(report.Source);var dst=SafeTypeEnvironment(report.Target);
            if(src is null||dst is null||src.ServerVersionNum is not (>=170000 and <180000)||dst.ServerVersionNum is not (>=170000 and <180000)||
                src.HasActiveEventTriggers!=false||dst.HasActiveEventTriggers!=false)return null;
            var tk=new ObjectKey(ObjectKind.Table,k.Schema,k.Parent);var sk=new ObjectKey(ObjectKind.Schema,k.Schema,k.Schema);
            if(!a.TryGetValue(tk.Id,out var at)||!b.TryGetValue(tk.Id,out var bt)||!at.Supported||!bt.Supported||at.Definition!=bt.Definition||
                !a.TryGetValue(sk.Id,out var ah)||!b.TryGetValue(sk.Id,out var bh)||!ah.Supported||!bh.Supported||ah.Definition!=bh.Definition)return null;
            var table=Parse<TableDef>(at.Definition);
            if(table.Kind!="r"||table.Persistence!="p"||table.Partition||table.Rls||table.ForceRls||table.Inheritance||table.Options is not null||table.Tablespace is not null||table.AccessMethod!="heap"||table.ReplicaIdentity!="d")return null;
            var ap=new ObjectKey(ObjectKind.Permission,k.Schema,"Table:"+tk.Name);
            var sp=new ObjectKey(ObjectKind.Permission,k.Schema,"Schema:"+sk.Name);
            if(!a.TryGetValue(ap.Id,out var pa)||!b.TryGetValue(ap.Id,out var pb)||pa.Definition!=pb.Definition||
                !a.TryGetValue(sp.Id,out var qa)||!b.TryGetValue(sp.Id,out var qb)||qa.Definition!=qb.Definition)return null;
            var owner=Parse<PermissionDef>(pa.Definition).Owner;
            var ownerSource=OwnerRole(report.Source,owner);var ownerTarget=OwnerRole(report.Target,owner);
            if(ownerSource is null||ownerTarget is null||ownerSource!=ownerTarget)return null;
            bool Child(CatalogObject o)=>o.Key.Schema==k.Schema&&o.Key.Parent==k.Parent;
            var sourceCols=a.Values.Where(o=>Child(o)&&o.Key.Kind==ObjectKind.Column).ToDictionary(o=>o.Id,StringComparer.Ordinal);
            var targetCols=b.Values.Where(o=>Child(o)&&o.Key.Kind==ObjectKind.Column).ToDictionary(o=>o.Id,StringComparer.Ordinal);
            if(sourceCols.Count==0||sourceCols.Count!=targetCols.Count||sourceCols.Values.Any(o=>!o.Supported||!targetCols.TryGetValue(o.Id,out var c)||!c.Supported||o.Definition!=c.Definition))return null;
            foreach(var o in sourceCols.Values)
            {
                var c=Parse<ColumnDef>(o.Definition);
                if(!OrdinaryIntegerIndexColumn(c)||c.Default is not null)return null;
            }
            foreach(var snap in new[]{report.Source,report.Target})
                if(snap.Objects.Any(o=>Child(o)&&o.Key.Kind is ObjectKind.Constraint or ObjectKind.Trigger or ObjectKind.Policy)||
                    snap.Objects.Any(o=>o.Key.Kind==ObjectKind.Constraint&&o.Dependencies.Contains(tk.Id,StringComparer.Ordinal)))return null;
            var ae=IndexEvidence(report.Source);var be=IndexEvidence(report.Target);var an=RelationNames(report.Source);var bn=RelationNames(report.Target);
            if(ae is null||be is null||an is null||bn is null||
                !an.Names.Contains(new RelationNamespaceName(k.Schema,k.Name,"i"))||bn.Names.Any(n=>n.Schema==k.Schema&&n.Name==k.Name))return null;
            var sourceIndexes=ae.Indexes.Where(x=>x.Schema==k.Schema&&x.Table==k.Parent).ToArray();var targetIndexes=be.Indexes.Where(x=>x.Schema==k.Schema&&x.Table==k.Parent).ToArray();
            var columnNames=sourceCols.Values.Select(o=>o.Key.Name).ToHashSet(StringComparer.Ordinal);
            bool Ordinary(OrdinaryIndexProof p)=>p.Ordinary==true&&p.Owner==owner&&!p.Keys.IsEmpty&&p.Keys.Distinct(StringComparer.Ordinal).Count()==p.Keys.Length&&p.Keys.All(columnNames.Contains);
            if(sourceIndexes.Any(x=>!Ordinary(x))||targetIndexes.Any(x=>!Ordinary(x)||!sourceIndexes.Any(y=>EqualIndexProof(x,y))))return null;
            foreach(var (objects,proofs) in new[]{(a,sourceIndexes),(b,targetIndexes)})
            {
                var visible=objects.Values.Where(o=>Child(o)&&o.Key.Kind==ObjectKind.Index).ToArray();
                if(visible.Length!=proofs.Length||visible.Any(o=>!o.Supported||!proofs.Any(p=>p.Name==o.Key.Name)))return null;
            }
            foreach(var p in targetIndexes)
            {
                var key=new ObjectKey(ObjectKind.Index,p.Schema,p.Name,p.Table);
                if(!a.TryGetValue(key.Id,out var left)||!b.TryGetValue(key.Id,out var right)||left.Definition!=right.Definition)return null;
            }
            var proof=sourceIndexes.SingleOrDefault(p=>p.Name==k.Name);if(proof is null||!Ordinary(proof))return null;
            var definition=Parse<IndexDef>(ix.Definition);
            if(!definition.Valid||definition.Method!="btree"||definition.Clustered||definition.ReplicaIdentity)return null;
            // Set local default_tablespace explicitly; catalogue proof verifies
            // pg_default is the database default on both endpoints.
            var sql="SET LOCAL default_tablespace = '';\nCREATE INDEX "+Q(k.Name)+" ON "+Name(tk)+" USING btree ("+string.Join(", ",proof.Keys.Select(Q))+");";
            return new(sql,tk,owner,proof,be,bn);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }
    public static string? ExplainIndexApply(ExportPlan plan,ComparisonReport report)
    {
        if(plan.Changes.Any(c=>IsStandaloneUniqueIndexChange(c,report)))return ExplainStandaloneUniqueIndexApply(plan,report);
        if(PrepareIndexApply(plan,report) is not null)return null;
        if(plan.Changes.Length!=1||plan.Changes[0].Key.Kind!=ObjectKind.Index||plan.Changes[0].Action!=ChangeAction.Add||plan.AddedDependencies.Length!=0)
            return "pg_index_scope: Automatic application requires a single new independent ordinary index.";
        return TryOrdinaryIndex(report,plan.Changes[0].Key) is null
            ?"pg_index_proof: Ordinary index, equivalent table and owner, namespace, dependencies or default tablespace are not fully proven."
            :"pg_index_sql: Exact approved index review could not be reconstructed.";
    }
    public static PostgreSqlIndexExecution? PrepareIndexApply(ExportPlan plan,ComparisonReport report)
    {
        if(plan.Engine!=Engine.PostgreSql||report.Engine!=Engine.PostgreSql||plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||
            plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||plan.Changes.Length!=1||plan.Included.Length!=1||
            plan.Requested.Length!=1||!plan.AddedDependencies.IsEmpty)return null;
        var d=plan.Changes[0];if(d.Key.Kind!=ObjectKind.Index||d.Action!=ChangeAction.Add||d.Id!=d.Key.Id||plan.Included[0]!=d.Id||plan.Requested[0]!=d.Id||d.Risks.Contains(Risk.PossibleDataLoss))return null;
        var actual=report.Differences.SingleOrDefault(x=>x.Id==d.Id);
        var sourceIndex=report.Source.Objects.SingleOrDefault(x=>x.Id==d.Id);
        if(actual is null||!actual.ExportSupported||actual.Action!=ChangeAction.Add||sourceIndex is null||actual.SourceDefinition!=sourceIndex.Definition||actual.TargetDefinition is not null)return null;
        var candidate=TryOrdinaryIndex(report,d.Key);if(candidate is null)return null;
        var exact=new StringBuilder(DdlExportHeader).AppendLine(candidate.Sql).AppendLine("COMMIT;").ToString();
        if(plan.Script!=exact)return null;
        var expectedProof=report.Target.Objects.Single(o=>o.Id==IndexProofKey.Id) with{Definition=ModelJson.Serialize(candidate.TargetProof with{Indexes=OrderIndexProof(candidate.TargetProof.Indexes.Add(candidate.Proof))})};
        var expectedNames=report.Target.Objects.Single(o=>o.Id==RelationNamespaceKey.Id) with{Definition=ModelJson.Serialize(candidate.TargetNames with{Names=OrderRelationNamespace(candidate.TargetNames.Names.Add(new RelationNamespaceName(d.Key.Schema,d.Key.Name,"i")))})};
        return new(candidate.Sql,candidate.Table,candidate.Owner,[report.Source.Objects.Single(o=>o.Id==d.Id),expectedProof,expectedNames]);
    }
}
