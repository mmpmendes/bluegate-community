using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed record PostgreSqlCheckExecution(string Sql,ImmutableArray<ObjectKey> Tables,string RequiredOwner,ImmutableArray<CatalogObject> Expected,ImmutableArray<string> ExpectedCoverage);

public sealed partial class PostgreSqlAdapter
{
    internal const string CheckEnvironmentEvidence="PostgreSQL 17 CHECK metadata observed";
    private const string CheckProofPrefix="PostgreSQL independent CHECK proof: ";
    private static string CheckTableEvidence(ObjectKey k)=>"PostgreSQL independent CHECK table: "+k.Id;
    // A source-code gate, not a runtime activation or user override. Legacy
    // >= evidence bytes and automatic behavior remain unchanged.
    internal static bool AdditionalCheckComparisonsValidated=>true;
    internal static bool StrictCheckComparisonsValidated=>true;
    // A new independently qualified admission is required for signed int4
    // literals and inequality. Legacy positive evidence remains unchanged.
    internal static bool SignedCheckComparisonsValidated=>true;
    // Independently qualified ordinary inclusive range; legacy proof bytes
    // and automatic behavior remain unchanged.
    internal static bool RangeCheckComparisonsValidated=>true;
    private sealed record CheckProof(string Id,string Column,string CanonicalColumn,int Literal,
        [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Operator=null,
        [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? LiteralSql=null,
        [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? UpperInclusive=null);
    private sealed record CheckCandidate(string Sql,ObjectKey Table,string Owner,CatalogObject Constraint,string Evidence);
    private static string? CheckEvidence(ObjectKey k,string column,string canonical,string? expression,string definition,string op=">=")
    {
        if(op is not (">=" or "<=" or "=" or "<" or ">"))return null;
        var prefix=canonical+" "+op+" ";
        if(expression is null||!expression.StartsWith(prefix,StringComparison.Ordinal))return null;
        var literal=expression[prefix.Length..];
        if(!int.TryParse(literal,NumberStyles.None,CultureInfo.InvariantCulture,out var number)||number<0||
            number.ToString(CultureInfo.InvariantCulture)!=literal||definition!="CHECK ("+expression+")")return null;
        return CheckProofPrefix+ModelJson.Serialize(new CheckProof(k.Id,column,canonical,number,op==">="?null:op));
    }
    internal static string? RangeCheckEvidence(ObjectKey k,string column,string expression,string definition)
    {
        if(k.Kind!=ObjectKind.Constraint||k.Parent is null||!PlainViewName(k.Schema)||!PlainViewName(k.Parent)||
            !PlainViewName(k.Name)||!PlainViewName(column)||definition!="CHECK ("+expression+")")return null;
        var prefix=column+" >= ";var middle=" AND "+column+" <= ";
        if(!expression.StartsWith(prefix,StringComparison.Ordinal))return null;
        var bounds=expression[prefix.Length..].Split(middle,StringSplitOptions.None);
        if(bounds.Length!=2||!int.TryParse(bounds[0],NumberStyles.None,CultureInfo.InvariantCulture,out var lo)||
            !int.TryParse(bounds[1],NumberStyles.None,CultureInfo.InvariantCulture,out var hi)||lo<0||hi<lo||
            bounds[0]!=lo.ToString(CultureInfo.InvariantCulture)||bounds[1]!=hi.ToString(CultureInfo.InvariantCulture))return null;
        return CheckProofPrefix+ModelJson.Serialize(new CheckProof(k.Id,column,column,lo,UpperInclusive:hi));
    }
    private static CheckCandidate? TrySimpleCheck(ComparisonReport report,ObjectKey k)=>TrySimpleCheck(report,k,AdditionalCheckComparisonsValidated,StrictCheckComparisonsValidated,SignedCheckComparisonsValidated,RangeCheckComparisonsValidated);
    // Pure typed draft proposal for tests, not an approval/execution capability.
    internal static string? DescribeAdditionalCheckCandidate(ComparisonReport report,ObjectKey key)
    {
        var candidate=TrySimpleCheck(report,key,true,false);
        if(candidate is null)return null;
        var proof=Parse<CheckProof>(candidate.Evidence[CheckProofPrefix.Length..]);
        return proof.Operator is "<=" or "="?candidate.Sql:null;
    }
    internal static string? AdditionalCheckEvidence(ObjectKey key,PostgreSqlCheckComparisonObservation.Observation observation)
    {
        var candidate=PostgreSqlCheckComparisonObservation.Prove(observation);
        if(candidate is null||key.Kind!=ObjectKind.Constraint||key.Schema!=candidate.Schema||key.Parent!=candidate.Table||key.Name!=candidate.Constraint)return null;
        return CheckEvidence(key,candidate.Column,observation.CanonicalColumn,observation.Expression,observation.Definition,candidate.Operator);
    }
    // Strict comparisons remain independent from the <=/= gate. Neither
    // pure draft method grants product execution authority.
    internal static string? DescribeStrictCheckCandidate(ComparisonReport report,ObjectKey key)
    {
        var candidate=TrySimpleCheck(report,key,false,true);
        if(candidate is null)return null;
        var proof=Parse<CheckProof>(candidate.Evidence[CheckProofPrefix.Length..]);
        return proof.Operator is "<" or ">"?candidate.Sql:null;
    }
    internal static string? StrictCheckEvidence(ObjectKey key,PostgreSqlCheckComparisonObservation.Observation observation)
    {
        var candidate=PostgreSqlStrictCheckComparisonObservation.Prove(observation);
        if(candidate is null||key.Kind!=ObjectKind.Constraint||key.Schema!=candidate.Schema||key.Parent!=candidate.Table||key.Name!=candidate.Constraint)return null;
        return CheckEvidence(key,candidate.Column,observation.CanonicalColumn,observation.Expression,observation.Definition,candidate.Operator);
    }
    internal static string? SignedCheckEvidence(ObjectKey key,PostgreSqlCheckComparisonObservation.Observation observation)
    {
        var candidate=PostgreSqlSignedCheckComparisonObservation.Prove(observation);
        if(candidate is null||key.Kind!=ObjectKind.Constraint||key.Schema!=candidate.Schema||key.Parent!=candidate.Table||key.Name!=candidate.Constraint)return null;
        return CheckProofPrefix+ModelJson.Serialize(new CheckProof(key.Id,candidate.Column,observation.CanonicalColumn,
            candidate.Literal,candidate.Operator==">="?null:candidate.Operator,candidate.LiteralSql));
    }
    // Only a pure draft description, not an executable proof or gate override.
    internal static string? DescribeSignedCheckCandidate(ComparisonReport report,ObjectKey key)
    {
        var candidate=TrySimpleCheck(report,key,AdditionalCheckComparisonsValidated,StrictCheckComparisonsValidated,true);
        if(candidate is null)return null;
        var proof=Parse<CheckProof>(candidate.Evidence[CheckProofPrefix.Length..]);
        return proof.LiteralSql is not null?candidate.Sql:null;
    }
    private static CheckCandidate? TrySimpleCheck(ComparisonReport report,ObjectKey k,bool allowAdditionalComparisons,bool allowStrictComparisons)
        =>TrySimpleCheck(report,k,allowAdditionalComparisons,allowStrictComparisons,false);
    private static CheckCandidate? TrySimpleCheck(ComparisonReport report,ObjectKey k,bool allowAdditionalComparisons,bool allowStrictComparisons,bool allowSignedComparisons,bool allowRange=false)
    {
        try
        {
            if(k.Kind!=ObjectKind.Constraint||k.Parent is null)return null;
            var a=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var b=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            if(!a.TryGetValue(k.Id,out var ck)||!ck.Supported||b.ContainsKey(k.Id))return null;
            var src=SafeTypeEnvironment(report.Source);var dst=SafeTypeEnvironment(report.Target);
            if(src is null||dst is null||src.ServerVersionNum is not (>=170000 and <180000)||dst.ServerVersionNum is not (>=170000 and <180000)||
                src.HasActiveEventTriggers!=false||dst.HasActiveEventTriggers!=false)return null;
            var tk=new ObjectKey(ObjectKind.Table,k.Schema,k.Parent);var sk=new ObjectKey(ObjectKind.Schema,k.Schema,k.Schema);
            foreach(var snap in new[]{report.Source,report.Target})
                if(!snap.CoverageLimits.Contains(CheckEnvironmentEvidence,StringComparer.Ordinal)||!snap.CoverageLimits.Contains(CheckTableEvidence(tk),StringComparer.Ordinal))return null;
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
            if(ac.Count==0||ac.Count!=bc.Count||ac.Values.Any(o=>!o.Supported||!bc.TryGetValue(o.Id,out var c)||!c.Supported||o.Definition!=c.Definition))return null;
            foreach(var o in ac.Values)
            {
                var c=Parse<ColumnDef>(o.Definition);
                if(c.TypeSchema!="pg_catalog"||c.Type!="integer"||c.Default is not null||c.Identity!=""||c.Generated!=""||c.OwnedSequence||
                    c.Collation is not null||c.CollationSchema is not null||c.Options is not null||c.StatisticsTarget!=-1||!c.IsLocal||c.InheritanceCount!=0||c.Storage!=c.TypeStorage||c.Compression!="")return null;
            }
            // Metadata checks reject all indexes, FK, triggers, inheritance,
            // publications and unsafe table internals in both databases.
            foreach(var snap in new[]{report.Source,report.Target})
                if(snap.Objects.Any(o=>Child(o)&&o.Key.Kind is ObjectKind.Index or ObjectKind.Trigger or ObjectKind.Policy or ObjectKind.Permission)||
                    snap.Objects.Any(o=>o.Key.Kind==ObjectKind.Constraint&&o.Key.Parent!=k.Parent&&o.Dependencies.Contains(tk.Id,StringComparer.Ordinal)))return null;
            // Do not change a table with an additional/changed target CHECK;
            // additional source-only CHECKs remain independent and may be
            // selected individually or as an explicitly selected batch.
            var sourceChecks=a.Values.Where(o=>Child(o)&&o.Key.Kind==ObjectKind.Constraint).ToDictionary(o=>o.Id,StringComparer.Ordinal);
            var targetChecks=b.Values.Where(o=>Child(o)&&o.Key.Kind==ObjectKind.Constraint).ToArray();
            if(targetChecks.Any(o=>!o.Supported||!sourceChecks.TryGetValue(o.Id,out var left)||left.Definition!=o.Definition))return null;
            CheckProof? FindProof(CatalogSnapshot snap,string id)
            {
                var proofs=snap.CoverageLimits.Where(x=>x.StartsWith(CheckProofPrefix,StringComparison.Ordinal))
                    .Select(x=>Parse<CheckProof>(x[CheckProofPrefix.Length..])).Where(x=>x.Id==id).ToArray();
                if(proofs.Length!=1)return null;
                var p=proofs[0];
                if(p.UpperInclusive is int upper)
                    return allowRange&&p.Operator is null&&p.LiteralSql is null&&p.Literal>=0&&upper>=p.Literal&&
                        p.CanonicalColumn==p.Column&&PlainViewName(p.Column)?p:null;
                bool operatorAllowed=p.Operator is null||allowAdditionalComparisons&&(p.Operator is "<=" or "=")||
                    allowStrictComparisons&&(p.Operator is "<" or ">")||allowSignedComparisons&&p.Operator=="<>";
                if(!operatorAllowed)return null;
                if(p.LiteralSql is null)return p.Literal>=0&&p.Operator!="<>"?p:null;
                return allowSignedComparisons&&PostgreSqlSignedCheckComparisonObservation.TryLiteral(p.Operator??">=",p.LiteralSql,out var n)&&n==p.Literal?p:null;
            }
            if(sourceChecks.Values.Any(o=>!o.Supported||FindProof(report.Source,o.Id) is null)||
                targetChecks.Any(o=>FindProof(report.Source,o.Id)!=FindProof(report.Target,o.Id)))return null;
            var proof=FindProof(report.Source,k.Id);if(proof is null||FindProof(report.Target,k.Id) is not null)return null;
            var col=new ObjectKey(ObjectKind.Column,k.Schema,proof.Column,k.Parent);
            if(!ac.ContainsKey(col.Id)||(proof.CanonicalColumn!=proof.Column&&proof.CanonicalColumn!=Q(proof.Column)))return null;
            var def=Parse<ConstraintDef>(ck.Definition);
            // The interval scope is independently one constraint on a single
            // ordinary int4 column; never broaden a legacy multi-CHECK plan.
            if(sourceChecks.Values.Any(o=>FindProof(report.Source,o.Id)?.UpperInclusive is not null))
            {
                if(proof.UpperInclusive is not int upper||sourceChecks.Count!=1||targetChecks.Length!=0||ac.Count!=1||
                    src.ServerVersionNum!=170012||dst.ServerVersionNum!=170012||Parse<ColumnDef>(ac[col.Id].Definition) is not {Position:1,Storage:"p",TypeStorage:"p"}||!PlainViewName(k.Schema)||!PlainViewName(k.Parent)||!PlainViewName(k.Name))return null;
                var lo=proof.Literal.ToString(CultureInfo.InvariantCulture);var hi=upper.ToString(CultureInfo.InvariantCulture);
                var predicate=proof.Column+" >= "+lo+" AND "+proof.Column+" <= "+hi;
                var expected="CHECK ("+predicate+")";
                if(def.Type!="c"||!def.Valid||def.Sql!=expected||!ck.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([tk.Id,col.Id])||
                    RangeCheckEvidence(k,proof.Column,predicate,expected) is not { } exact||
                    !report.Source.CoverageLimits.Contains(exact,StringComparer.Ordinal))return null;
                return new("ALTER TABLE "+Name(tk)+" ADD CONSTRAINT "+Q(k.Name)+" CHECK ("+Q(proof.Column)+" >= "+lo+" AND "+Q(proof.Column)+" <= "+hi+");",tk,owner,ck,exact);
            }
            var literal=proof.LiteralSql??proof.Literal.ToString(CultureInfo.InvariantCulture);var op=proof.Operator??">=";
            if(def.Type!="c"||!def.Valid||def.Sql!="CHECK ("+proof.CanonicalColumn+" "+op+" "+literal+")"||
                !ck.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals(new[]{tk.Id,col.Id}))return null;
            var evidence=CheckProofPrefix+ModelJson.Serialize(proof);
            return new("ALTER TABLE "+Name(tk)+" ADD CONSTRAINT "+Q(k.Name)+" CHECK ("+Q(proof.Column)+" "+op+" "+literal+");",tk,owner,ck,evidence);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }
    public static string? ExplainCheckApply(ExportPlan plan,ComparisonReport report)
    {
        if(PrepareCheckApply(plan,report) is not null)return null;
        if(SignedCheckComparisonsValidated&&AdditionalCheckComparisonsValidated&&StrictCheckComparisonsValidated)
            return "pg_check_proof: Only explicitly selected independent validated integer-column >=, <=, =, <, > or <> int4 literal CHECK additions on equivalent ordinary writer-owned tables qualify. Independent single-column inclusive nonnegative ranges may also qualify. Other constraints remain manual.";
        if(StrictCheckComparisonsValidated)
        {
            var allowed=AdditionalCheckComparisonsValidated?">=, <=, =, < or >":">=, < or >";
            return "pg_check_proof: Only explicitly selected independent validated integer-column "+allowed+" nonnegative integer CHECK additions on equivalent ordinary writer-owned tables qualify. Other constraints remain manual.";
        }
        return AdditionalCheckComparisonsValidated
            ?"pg_check_proof: Only explicitly selected independent validated integer-column >=, <= or = nonnegative integer CHECK additions on equivalent ordinary writer-owned tables qualify. Other constraints remain manual."
            :"pg_check_proof: Only explicitly selected independent validated integer-column >= nonnegative integer CHECK additions on equivalent ordinary writer-owned tables qualify. Other constraints remain manual.";
    }
    public static PostgreSqlCheckExecution? PrepareCheckApply(ExportPlan plan,ComparisonReport report)
    {
        if(plan.Engine!=Engine.PostgreSql||report.Engine!=Engine.PostgreSql||plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||
            plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||plan.Changes.IsEmpty||!plan.AddedDependencies.IsEmpty||
            plan.Changes.Length!=plan.Included.Length||plan.Changes.Length!=plan.Requested.Length||
            !plan.Included.ToHashSet(StringComparer.Ordinal).SetEquals(plan.Requested))return null;
        var candidates=new List<CheckCandidate>();
        foreach(var d in plan.Changes.OrderBy(x=>x.Id,StringComparer.Ordinal))
        {
            if(d.Key.Kind!=ObjectKind.Constraint||d.Action!=ChangeAction.Add||d.Id!=d.Key.Id||!plan.Included.Contains(d.Id)||d.Risks.Contains(Risk.PossibleDataLoss))return null;
            var actual=report.Differences.SingleOrDefault(x=>x.Id==d.Id);
            var candidate=TrySimpleCheck(report,d.Key);
            if(candidate is null||actual is null||!actual.ExportSupported||actual.Action!=ChangeAction.Add||actual.SourceDefinition!=candidate.Constraint.Definition||actual.TargetDefinition is not null)return null;
            candidates.Add(candidate);
        }
        if(candidates.Any(c=>Parse<CheckProof>(c.Evidence[CheckProofPrefix.Length..]).UpperInclusive is not null)&&candidates.Count!=1)return null;
        if(candidates.Select(c=>c.Constraint.Id).Distinct().Count()!=candidates.Count||candidates.Select(c=>c.Owner).Distinct(StringComparer.Ordinal).Count()!=1)return null;
        var sql=new StringBuilder();foreach(var c in candidates)sql.AppendLine(c.Sql);
        if(plan.Script!=DdlExportHeader+sql.ToString()+"COMMIT;\n")return null;
        return new(sql.ToString(),candidates.Select(c=>c.Table).Distinct().OrderBy(t=>t.Schema,StringComparer.Ordinal).ThenBy(t=>t.Name,StringComparer.Ordinal).ToImmutableArray(),
            candidates[0].Owner,candidates.Select(c=>c.Constraint).ToImmutableArray(),candidates.Select(c=>c.Evidence).ToImmutableArray());
    }
}
