using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed record PostgreSqlDefaultExecution(string Sql,ObjectKey Table,string RequiredOwner,ImmutableArray<CatalogObject> Expected,ImmutableArray<string> ExpectedCoverage);

public sealed partial class PostgreSqlAdapter
{
    internal const string DefaultEnvironmentEvidence="PostgreSQL 17 independent DEFAULT metadata observed";
    private static string IndependentDefaultColumnEvidence(ObjectKey k)=>"PostgreSQL independent DEFAULT column: "+k.Id;
    private const string DefaultProofPrefix="PostgreSQL independent integer DEFAULT proof: ";
    private sealed record DefaultProof(string Id,int Literal);
    private sealed record DefaultCandidate(string Sql,ObjectKey Table,string Owner,CatalogObject Column,string Evidence);
    private static string? DefaultEvidence(ObjectKey k,string? expression)
    {
        if(expression is null||!int.TryParse(expression,NumberStyles.None,CultureInfo.InvariantCulture,out var number)||number<0||
            number.ToString(CultureInfo.InvariantCulture)!=expression)return null;
        return DefaultProofPrefix+ModelJson.Serialize(new DefaultProof(k.Id,number));
    }
    private static bool OrdinaryDefaultColumn(ColumnDef c)=>c.TypeSchema=="pg_catalog"&&c.Type=="integer"&&c.Identity==""&&c.Generated==""&&!c.OwnedSequence&&
        c.Collation is null&&c.CollationSchema is null&&c.Options is null&&c.StatisticsTarget==-1&&c.IsLocal&&c.InheritanceCount==0&&c.Storage==c.TypeStorage&&c.Compression=="";
    private static DefaultCandidate? TryIntegerDefault(ComparisonReport report,ObjectKey k)
    {
        try
        {
            if(k.Kind!=ObjectKind.Column||k.Parent is null)return null;
            var a=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var b=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            if(!a.TryGetValue(k.Id,out var ac)||!b.TryGetValue(k.Id,out var bc)||!ac.Supported||!bc.Supported)return null;
            var col=Parse<ColumnDef>(ac.Definition);var targetCol=Parse<ColumnDef>(bc.Definition);
            if(!OrdinaryDefaultColumn(col)||!OrdinaryDefaultColumn(targetCol)||col.Default is null||targetCol.Default is not null||
                (col with{Default=null})!=targetCol||!ac.Dependencies.SequenceEqual(bc.Dependencies))return null;
            var evidence=DefaultEvidence(k,col.Default);if(evidence is null)return null;
            var src=SafeTypeEnvironment(report.Source);var dst=SafeTypeEnvironment(report.Target);
            if(src is null||dst is null||src.ServerVersionNum is not (>=170000 and <180000)||dst.ServerVersionNum is not (>=170000 and <180000)||
                src.HasActiveEventTriggers!=false||dst.HasActiveEventTriggers!=false)return null;
            var tk=new ObjectKey(ObjectKind.Table,k.Schema,k.Parent);var sk=new ObjectKey(ObjectKind.Schema,k.Schema,k.Schema);
            if(!ac.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([tk.Id]))return null;
            foreach(var snap in new[]{report.Source,report.Target})
                if(!snap.CoverageLimits.Contains(CheckEnvironmentEvidence,StringComparer.Ordinal)||!snap.CoverageLimits.Contains(CheckTableEvidence(tk),StringComparer.Ordinal)||
                    !snap.CoverageLimits.Contains(DefaultEnvironmentEvidence,StringComparer.Ordinal)||!snap.CoverageLimits.Contains(IndependentDefaultColumnEvidence(k),StringComparer.Ordinal))return null;
            // Catalogue evidence must identify exactly one primitive proven
            // DEFAULT on the source column and none on the destination.
            DefaultProof[] Proofs(CatalogSnapshot snap)=>snap.CoverageLimits.Where(x=>x.StartsWith(DefaultProofPrefix,StringComparison.Ordinal))
                .Select(x=>Parse<DefaultProof>(x[DefaultProofPrefix.Length..])).Where(x=>x.Id==k.Id).ToArray();
            if(Proofs(report.Source).Length!=1||!report.Source.CoverageLimits.Contains(evidence,StringComparer.Ordinal)||Proofs(report.Target).Length!=0)return null;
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
            var left=a.Values.Where(o=>Child(o)&&o.Key.Kind==ObjectKind.Column).ToDictionary(o=>o.Id,StringComparer.Ordinal);
            var right=b.Values.Where(o=>Child(o)&&o.Key.Kind==ObjectKind.Column).ToDictionary(o=>o.Id,StringComparer.Ordinal);
            if(left.Count==0||left.Count!=right.Count||left.Values.Any(o=>!o.Supported||!right.TryGetValue(o.Id,out var r)||!r.Supported||
                (o.Id!=k.Id&&(o.Definition!=r.Definition||!o.Dependencies.SequenceEqual(r.Dependencies)||Parse<ColumnDef>(o.Definition).Default is not null))||
                !OrdinaryDefaultColumn(Parse<ColumnDef>(o.Definition))))return null;
            foreach(var snap in new[]{report.Source,report.Target})
                if(snap.Objects.Any(o=>Child(o)&&o.Key.Kind is ObjectKind.Constraint or ObjectKind.Index or ObjectKind.Trigger or ObjectKind.Policy or ObjectKind.Permission)||
                    snap.Objects.Any(o=>o.Key.Kind==ObjectKind.Constraint&&o.Dependencies.Contains(tk.Id,StringComparer.Ordinal)))return null;
            var literal=Proofs(report.Source)[0].Literal.ToString(CultureInfo.InvariantCulture);
            if(literal!=col.Default)return null;
            return new("ALTER TABLE "+Name(tk)+" ALTER COLUMN "+Q(k.Name)+" SET DEFAULT "+literal+";",tk,owner,ac,evidence);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }
    public static string? ExplainDefaultApply(ExportPlan plan,ComparisonReport report)
    {
        if(PrepareDefaultApply(plan,report) is not null)return null;
        return "pg_default_proof: Only a single independent nonnegative int4 DEFAULT addition to an existing equivalent ordinary column with no previous default qualifies. Other column modifications remain manual.";
    }
    public static PostgreSqlDefaultExecution? PrepareDefaultApply(ExportPlan plan,ComparisonReport report)
    {
        if(plan.Engine!=Engine.PostgreSql||report.Engine!=Engine.PostgreSql||plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||
            plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||plan.Changes.Length!=1||plan.Included.Length!=1||plan.Requested.Length!=1||!plan.AddedDependencies.IsEmpty)return null;
        var d=plan.Changes[0];
        if(d.Key.Kind!=ObjectKind.Column||d.Action!=ChangeAction.Change||d.Id!=d.Key.Id||plan.Included[0]!=d.Id||plan.Requested[0]!=d.Id||d.Risks.Contains(Risk.PossibleDataLoss))return null;
        var actual=report.Differences.SingleOrDefault(x=>x.Id==d.Id);
        var candidate=TryIntegerDefault(report,d.Key);
        var target=report.Target.Objects.SingleOrDefault(x=>x.Id==d.Id);
        if(candidate is null||actual is null||target is null||!actual.ExportSupported||actual.Action!=ChangeAction.Change||actual.SourceDefinition!=candidate.Column.Definition||actual.TargetDefinition!=target.Definition)return null;
        if(plan.Script!=DdlExportHeader+candidate.Sql+"\nCOMMIT;\n")return null;
        return new(candidate.Sql,candidate.Table,candidate.Owner,[candidate.Column],[candidate.Evidence]);
    }
}
