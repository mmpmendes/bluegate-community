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
    private static bool OrdinaryDefaultColumn(ColumnDef c)=>c.Type=="integer"&&OrdinaryIntegerIndexColumn(c);
    // Source-only building block, not an execution eligibility decision. In particular,
    // this cannot prove destination emptiness, stable locking or complete postconditions.
    internal static string? ObserveNewIntegerDefaultSource(ComparisonReport report,ObjectKey k)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||report.Source.Engine!=Engine.PostgreSql||report.Target.Engine!=Engine.PostgreSql||
                k.Kind!=ObjectKind.Column||k.Parent is null||report.Target.Objects.Any(o=>o.Id==k.Id))return null;
            var column=report.Source.Objects.SingleOrDefault(o=>o.Id==k.Id);
            var table=new ObjectKey(ObjectKind.Table,k.Schema,k.Parent);
            if(column is null||!column.Supported||!column.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([table.Id]))return null;
            var c=Parse<ColumnDef>(column.Definition);
            var environment=SafeTypeEnvironment(report.Source);
            if(!OrdinaryDefaultColumn(c)||!c.NotNull||environment is null||environment.ServerVersionNum is not (>=170000 and <180000)||
                environment.HasActiveEventTriggers!=false||!report.Source.CoverageLimits.Contains(DefaultEnvironmentEvidence,StringComparer.Ordinal)||
                !report.Source.CoverageLimits.Contains(IndependentDefaultColumnEvidence(k),StringComparer.Ordinal))return null;
            return ProvenIntegerLiteral(report.Source,k,c.Default);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }

    private static string? ProvenIntegerLiteral(CatalogSnapshot snapshot,ObjectKey k,string? expression)
    {
        var evidence=DefaultEvidence(k,expression);
        if(evidence is null||!snapshot.CoverageLimits.Contains(evidence,StringComparer.Ordinal))return null;
        var proofs=snapshot.CoverageLimits.Where(x=>x.StartsWith(DefaultProofPrefix,StringComparison.Ordinal))
            .Select(s=>Parse<DefaultProof>(s[DefaultProofPrefix.Length..])).Where(s=>s.Id==k.Id).ToArray();
        if(proofs.Length!=1)return null;
        var literal=proofs[0].Literal.ToString(CultureInfo.InvariantCulture);
        return literal==expression?literal:null;
    }
    private sealed record IndependentColumnChange(ObjectKey Table,string Owner,CatalogObject Source,CatalogObject Target,ColumnDef SourceColumn,ColumnDef TargetColumn);
    private static IndependentColumnChange? ObserveIndependentColumnChange(ComparisonReport report,ObjectKey k)
    {
        if(k.Kind!=ObjectKind.Column||k.Parent is null)return null;
        var a=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var b=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        if(!a.TryGetValue(k.Id,out var ac)||!b.TryGetValue(k.Id,out var bc)||!ac.Supported||!bc.Supported)return null;
        var col=Parse<ColumnDef>(ac.Definition);var targetCol=Parse<ColumnDef>(bc.Definition);
        if(!OrdinaryDefaultColumn(col)||!OrdinaryDefaultColumn(targetCol)||
            !ac.Dependencies.SequenceEqual(bc.Dependencies))return null;
        var src=SafeTypeEnvironment(report.Source);var dst=SafeTypeEnvironment(report.Target);
        if(src is null||dst is null||src.ServerVersionNum is not (>=170000 and <180000)||dst.ServerVersionNum is not (>=170000 and <180000)||
            src.HasActiveEventTriggers!=false||dst.HasActiveEventTriggers!=false)return null;
        var tk=new ObjectKey(ObjectKind.Table,k.Schema,k.Parent);var sk=new ObjectKey(ObjectKind.Schema,k.Schema,k.Schema);
        if(!ac.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([tk.Id]))return null;
        foreach(var snap in new[]{report.Source,report.Target})
            if(!snap.CoverageLimits.Contains(CheckEnvironmentEvidence,StringComparer.Ordinal)||!snap.CoverageLimits.Contains(CheckTableEvidence(tk),StringComparer.Ordinal)||
                !snap.CoverageLimits.Contains(DefaultEnvironmentEvidence,StringComparer.Ordinal)||!snap.CoverageLimits.Contains(IndependentDefaultColumnEvidence(k),StringComparer.Ordinal))return null;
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
        return new(tk,owner,ac,bc,col,targetCol);
    }

    private static DefaultCandidate? TryIntegerDefault(ComparisonReport report,ObjectKey k)
    {
        try
        {
            var context=ObserveIndependentColumnChange(report,k);
            if(context is null||context.SourceColumn.Default is null||context.TargetColumn.Default is not null||
                (context.SourceColumn with{Default=null})!=context.TargetColumn)return null;

            var evidence=DefaultEvidence(k,context.SourceColumn.Default);
            var literal=ProvenIntegerLiteral(report.Source,k,context.SourceColumn.Default);
            if(evidence is null||literal is null||report.Target.CoverageLimits.Where(x=>x.StartsWith(DefaultProofPrefix,StringComparison.Ordinal))
                .Select(s=>Parse<DefaultProof>(s[DefaultProofPrefix.Length..])).Any(s=>s.Id==k.Id))return null;

            return new("ALTER TABLE "+Name(context.Table)+" ALTER COLUMN "+Q(k.Name)+" SET DEFAULT "+literal+";",context.Table,context.Owner,context.Source,evidence);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }
    // Review-only candidate. It is deliberately not connected to execution:
    // the snapshot does not yet observe atthasmissing/attmissingval.
    internal sealed record ExistingDefaultCandidate(string Sql,ObjectKey Table,string Owner,CatalogObject Column,string AddedEvidence,string RemovedEvidence);
    internal static ExistingDefaultCandidate? PrepareExistingDefaultCandidate(ExportPlan plan,ComparisonReport report)=>
        PrepareExistingDefaultCandidateCore(plan,report,requireSyntheticHistory:true);
    private static ExistingDefaultCandidate? PrepareExistingDefaultCandidateCore(ExportPlan plan,ComparisonReport report,bool requireSyntheticHistory)
    {
        try
        {
            var actual=ApprovedColumnChange(plan,report);
            if(actual is null)return null;
            var context=ObserveIndependentColumnChange(report,actual.Key);
            if(requireSyntheticHistory&&(MissingValueFor(report.Source,actual.Key) is null||MissingValueFor(report.Target,actual.Key) is null))return null;
            if(context is null||context.SourceColumn.Default is null||context.TargetColumn.Default is null||
                context.SourceColumn.Default==context.TargetColumn.Default||
                (context.SourceColumn with{Default=null})!=(context.TargetColumn with{Default=null}))return null;
            var added=DefaultEvidence(actual.Key,context.SourceColumn.Default);
            var removed=DefaultEvidence(actual.Key,context.TargetColumn.Default);
            if(added is null||removed is null)return null;
            bool UniqueProof(CatalogSnapshot snap,string evidence)
            {
                var proofs=snap.CoverageLimits.Where(x=>x.StartsWith(DefaultProofPrefix,StringComparison.Ordinal))
                    .Select(x=>(Text:x,Proof:Parse<DefaultProof>(x[DefaultProofPrefix.Length..])))
                    .Where(x=>x.Proof.Id==actual.Id).ToArray();
                return proofs.Length==1&&proofs[0].Text==evidence;
            }
            if(!UniqueProof(report.Source,added)||!UniqueProof(report.Target,removed))return null;
            var sql="ALTER TABLE "+Name(context.Table)+" ALTER COLUMN "+Q(actual.Key.Name)+" SET DEFAULT "+context.SourceColumn.Default+";";
            if(actual.SourceDefinition!=context.Source.Definition||actual.TargetDefinition!=context.Target.Definition||!MatchesColumnSql(plan,sql))return null;
            return new(sql,context.Table,context.Owner,context.Source,added,removed);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }

    public static string? ExplainDefaultApply(ExportPlan plan,ComparisonReport report)
    {
        if(PrepareDefaultApply(plan,report) is not null||PrepareDateCreateExecution(plan,report) is not null||PrepareExistingDefaultReplacementApply(plan,report) is not null||PrepareRemoveDefaultApply(plan,report) is not null)return null;
        if(PrepareRemoveDefaultExecutionDraft(plan,report) is not null)
            return "pg_remove_default_gate: DEFAULT removal has a scoped review but the eligible ordinary two-int4-column nullable scope and exact live protection are required. Existing rows remain unchanged; future omitted values may be NULL or fail NOT NULL. Export only.";
        if(PrepareExistingDefaultReplacementDraftExecution(plan,report) is not null)
            return "pg_existing_default_gate: Existing DEFAULT replacement has a scoped review, but the eligible ordinary two-int4-column nullable scope and exact live protection are required. Export only.";
        return DateFunctionDefaultValidated
            ?"pg_default_proof: Only a single independent nonnegative int4 DEFAULT addition, or an independent nullable date column with the exact pinned make_date of valid positive Gregorian literal components and no previous default, qualifies. Other column modifications remain manual."
            :"pg_default_proof: Only a single independent nonnegative int4 DEFAULT addition to an existing equivalent ordinary column with no previous default qualifies. Other column modifications remain manual.";
    }
    public static PostgreSqlDefaultExecution? PrepareDefaultApply(ExportPlan plan,ComparisonReport report)
    {
        var actual=ApprovedColumnChange(plan,report);
        if(actual is null)return null;
        var candidate=TryIntegerDefault(report,actual.Key);
        var target=report.Target.Objects.SingleOrDefault(x=>x.Id==actual.Id);
        if(candidate is null||target is null||actual.SourceDefinition!=candidate.Column.Definition||actual.TargetDefinition!=target.Definition||
            !MatchesColumnSql(plan,candidate.Sql))return null;
        return new(candidate.Sql,candidate.Table,candidate.Owner,[candidate.Column],[candidate.Evidence]);
    }

    private static Difference? ApprovedColumnChange(ExportPlan plan,ComparisonReport report)
    {
        if(plan.Engine!=Engine.PostgreSql||report.Engine!=Engine.PostgreSql||plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||
            plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||plan.Changes.Length!=1||plan.Included.Length!=1||plan.Requested.Length!=1||!plan.AddedDependencies.IsEmpty)return null;
        var d=plan.Changes[0];
        if(d.Key.Kind!=ObjectKind.Column||d.Action!=ChangeAction.Change||d.Id!=d.Key.Id||plan.Included[0]!=d.Id||plan.Requested[0]!=d.Id||d.Risks.Contains(Risk.PossibleDataLoss))return null;
        var actual=report.Differences.SingleOrDefault(x=>x.Id==d.Id);
        return actual is {ExportSupported:true,Action:ChangeAction.Change}?actual:null;
    }

    private static bool MatchesColumnSql(ExportPlan plan,string sql)=>plan.Script==DdlExportHeader+sql+"\nCOMMIT;\n";
}
