using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed record PostgreSqlViewExecution(string Sql,ObjectKey Table,string RequiredOwner,ImmutableArray<CatalogObject> Expected,ImmutableArray<string> ExpectedCoverage,ImmutableArray<string> RemovedCoverage);

public sealed partial class PostgreSqlAdapter
{
    internal const string ViewEnvironmentEvidence="PostgreSQL 17 independent direct view metadata observed";
    private static string ViewBaseEvidence(ObjectKey k)=>"PostgreSQL direct view base type context: "+k.Id;
    private const string ViewProofPrefix="PostgreSQL direct view proof: ";
    internal sealed record ViewColumnProof(string Name,int Position);
    private sealed record DirectViewProof(string Id,string Table,ImmutableArray<string> Columns,string ArrayName);
    private sealed record DirectViewCandidate(string Sql,ObjectKey Table,string Owner,ImmutableArray<CatalogObject> Expected,string Evidence,ImmutableArray<string> RemovedCoverage,ImmutableArray<string> Included);
    private static bool PlainViewName(string s)=>Regex.IsMatch(s,@"\A[a-z][a-z0-9_]*\z",RegexOptions.CultureInvariant)&&s.Length<=62;
    // PG17 stores an ordinary _RETURN SELECT as a QUERY with exactly one
    // relation, permission record, no quals and only plain VAR targets.
    // Reconstruct the entire node tree from independently observed native
    // relation/column identities; no partial match or arbitrary AST replay.
    private static string DirectViewAst(long oid,string table,ImmutableArray<ViewColumnProof> baseCols,ImmutableArray<ViewColumnProof> selected)
    {
        static string Num(long n)=>n.ToString(CultureInfo.InvariantCulture);
        var relation=Num(oid);var all=string.Join(" ",baseCols.Select(c=>"\""+c.Name+"\""));
        var bits=string.Join(" ",selected.Select(c=>c.Position+7).Order().Select(x=>Num(x)));
        var targets=selected.Select((c,i)=>"{TARGETENTRY :expr {VAR :varno 1 :varattno "+Num(c.Position)+" :vartype 23 :vartypmod -1 :varcollid 0 :varnullingrels (b) :varlevelsup 0 :varnosyn 1 :varattnosyn "+Num(c.Position)+" :location -1} :resno "+Num(i+1)+" :resname "+c.Name+" :ressortgroupref 0 :resorigtbl "+relation+" :resorigcol "+Num(c.Position)+" :resjunk false}");
        return "({QUERY :commandType 1 :querySource 0 :canSetTag true :utilityStmt <> :resultRelation 0 :hasAggs false :hasWindowFuncs false :hasTargetSRFs false :hasSubLinks false :hasDistinctOn false :hasRecursive false :hasModifyingCTE false :hasForUpdate false :hasRowSecurity false :isReturn false :cteList <> :rtable "+
            "({RANGETBLENTRY :alias <> :eref {ALIAS :aliasname "+table+" :colnames ("+all+")} :rtekind 0 :relid "+relation+" :inh true :relkind r :rellockmode 1 :perminfoindex 1 :tablesample <> :lateral false :inFromCl true :securityQuals <>}) :rteperminfos "+
            "({RTEPERMISSIONINFO :relid "+relation+" :inh true :requiredPerms 2 :checkAsUser 0 :selectedCols (b "+bits+") :insertedCols (b) :updatedCols (b)}) :jointree {FROMEXPR :fromlist ({RANGETBLREF :rtindex 1}) :quals <>} :mergeActionList <> :mergeTargetRelation 0 :mergeJoinCondition <> :targetList ("+
            string.Join(" ",targets)+") :override 0 :onConflict <> :returningList <> :groupClause <> :groupDistinct false :groupingSets <> :havingQual <> :windowClause <> :distinctClause <> :sortClause <> :limitOffset <> :limitCount <> :limitOption 0 :rowMarks <> :setOperations <> :constraintDeps <> :withCheckOptions <> :stmt_location -1 :stmt_len -1})";
    }
    private static string CanonicalViewQuery(string schema,string table,IEnumerable<string> columns)=>
        " SELECT "+string.Join(",\n    ",columns)+"\n   FROM "+schema+"."+table+";";
    internal static string? ViewEvidence(ObjectKey view,ObjectKey table,long oid,string arrayName,string ast,string definition,ImmutableArray<ViewColumnProof> baseCols,ImmutableArray<ViewColumnProof> selected)
    {
        if(view.Schema!=table.Schema||!PlainViewName(view.Schema)||!PlainViewName(view.Name)||!PlainViewName(table.Name)||arrayName!="_"+view.Name||oid<=0||
            baseCols.IsDefaultOrEmpty||selected.IsDefaultOrEmpty||baseCols.Length>64||selected.Length>baseCols.Length||
            baseCols.Any(c=>!PlainViewName(c.Name)||c.Position<=0)||!baseCols.Select(c=>c.Position).SequenceEqual(Enumerable.Range(1,baseCols.Length))||
            baseCols.Select(c=>c.Name).Distinct(StringComparer.Ordinal).Count()!=baseCols.Length||
            selected.Select(c=>c.Name).Distinct(StringComparer.Ordinal).Count()!=selected.Length||selected.Any(c=>!baseCols.Contains(c)))return null;
        if(ast!=DirectViewAst(oid,table.Name,baseCols,selected)||definition!=CanonicalViewQuery(view.Schema,table.Name,selected.Select(c=>c.Name)))return null;
        return ViewProofPrefix+ModelJson.Serialize(new DirectViewProof(view.Id,table.Name,selected.Select(c=>c.Name).ToImmutableArray(),arrayName));
    }
    private static DirectViewCandidate? TryDirectView(ComparisonReport report,ObjectKey k)
    {
        try
        {
            if(k.Kind!=ObjectKind.View||k.Parent is not null||!PlainViewName(k.Schema)||!PlainViewName(k.Name))return null;
            var a=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var b=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            if(!a.TryGetValue(k.Id,out var view)||!view.Supported||b.ContainsKey(k.Id))return null;
            var src=SafeTypeEnvironment(report.Source);var dst=SafeTypeEnvironment(report.Target);
            if(src is null||dst is null||src.ServerVersionNum is not (>=170000 and <180000)||dst.ServerVersionNum is not (>=170000 and <180000)||
                src.HasActiveEventTriggers!=false||dst.HasActiveEventTriggers!=false||src.ServerEncoding!="UTF8"||dst.ServerEncoding!="UTF8"||
                src.MaxIdentifierLength is not >0||dst.MaxIdentifierLength is not >0)return null;
            foreach(var snap in new[]{report.Source,report.Target})
                if(!snap.CoverageLimits.Contains(ViewEnvironmentEvidence,StringComparer.Ordinal)||!snap.CoverageLimits.Contains(DefaultEnvironmentEvidence,StringComparer.Ordinal)||
                    !snap.CoverageLimits.Contains(CheckEnvironmentEvidence,StringComparer.Ordinal))return null;
            DirectViewProof[] Proofs(CatalogSnapshot snap)=>snap.CoverageLimits.Where(s=>s.StartsWith(ViewProofPrefix,StringComparison.Ordinal))
                .Select(s=>Parse<DirectViewProof>(s[ViewProofPrefix.Length..])).Where(s=>s.Id==k.Id).ToArray();
            var matches=Proofs(report.Source);if(matches.Length!=1||Proofs(report.Target).Length!=0)return null;
            var proof=matches[0];
            if(!PlainViewName(proof.Table)||proof.ArrayName!="_"+k.Name||proof.Columns.IsDefaultOrEmpty||proof.Columns.Any(c=>!PlainViewName(c))||
                proof.Columns.Distinct(StringComparer.Ordinal).Count()!=proof.Columns.Length||new[]{k.Schema,k.Name,proof.Table,proof.ArrayName}.Concat(proof.Columns).Any(n=>n.Length>src.MaxIdentifierLength||n.Length>dst.MaxIdentifierLength))return null;
            var tk=new ObjectKey(ObjectKind.Table,k.Schema,proof.Table);var sk=new ObjectKey(ObjectKind.Schema,k.Schema,k.Schema);
            if(!report.Source.CoverageLimits.Contains(CheckTableEvidence(tk),StringComparer.Ordinal)||!report.Target.CoverageLimits.Contains(CheckTableEvidence(tk),StringComparer.Ordinal)||!report.Source.CoverageLimits.Contains(ViewBaseEvidence(tk),StringComparer.Ordinal)||!report.Target.CoverageLimits.Contains(ViewBaseEvidence(tk),StringComparer.Ordinal))return null;
            if(!a.TryGetValue(tk.Id,out var at)||!b.TryGetValue(tk.Id,out var bt)||!at.Supported||!bt.Supported||at.Definition!=bt.Definition||
                !a.TryGetValue(sk.Id,out var ah)||!b.TryGetValue(sk.Id,out var bh)||!ah.Supported||!bh.Supported||ah.Definition!=bh.Definition)return null;
            var table=Parse<TableDef>(at.Definition);
            if(table.Kind!="r"||table.Persistence!="p"||table.Partition||table.Rls||table.ForceRls||table.Inheritance||table.Options is not null||table.Tablespace is not null||table.AccessMethod!="heap"||table.ReplicaIdentity!="d")return null;
            var ap=new ObjectKey(ObjectKind.Permission,k.Schema,"Table:"+tk.Name);var sp=new ObjectKey(ObjectKind.Permission,k.Schema,"Schema:"+sk.Name);var vp=new ObjectKey(ObjectKind.Permission,k.Schema,"View:"+k.Name);
            if(!a.TryGetValue(ap.Id,out var pa)||!b.TryGetValue(ap.Id,out var pb)||pa.Definition!=pb.Definition||
                !a.TryGetValue(sp.Id,out var qa)||!b.TryGetValue(sp.Id,out var qb)||qa.Definition!=qb.Definition||
                !a.TryGetValue(vp.Id,out var permission)||b.ContainsKey(vp.Id))return null;
            var owner=Parse<PermissionDef>(pa.Definition).Owner;var vpDef=Parse<PermissionDef>(permission.Definition);
            var ownerSource=OwnerRole(report.Source,owner);var ownerTarget=OwnerRole(report.Target,owner);
            if(vpDef.Kind!="View"||vpDef.Owner!=owner||vpDef.Acl is not null||ownerSource is null||ownerTarget is null||ownerSource!=ownerTarget)return null;
            bool Child(CatalogObject o,ObjectKey p)=>o.Key.Schema==p.Schema&&o.Key.Parent==p.Name;
            var ac=a.Values.Where(o=>Child(o,tk)&&o.Key.Kind==ObjectKind.Column).ToDictionary(o=>o.Id,StringComparer.Ordinal);
            var bc=b.Values.Where(o=>Child(o,tk)&&o.Key.Kind==ObjectKind.Column).ToDictionary(o=>o.Id,StringComparer.Ordinal);
            if(ac.Count==0||ac.Count>64||ac.Count!=bc.Count||ac.Values.Any(o=>!o.Supported||!bc.TryGetValue(o.Id,out var c)||!c.Supported||o.Definition!=c.Definition||!o.Dependencies.SequenceEqual(c.Dependencies)))return null;
            var removed=ImmutableArray.CreateBuilder<string>();
            foreach(var o in ac.Values)
            {
                var c=Parse<ColumnDef>(o.Definition);
                if(!PlainViewName(o.Key.Name)||!OrdinaryDefaultColumn(c)||c.Default is not null||!o.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([tk.Id]))return null;
                var marker=IndependentDefaultColumnEvidence(o.Key);
                // Before the view exists each table column must be proven
                // independent, with no hidden outside dependents. Creation
                // removes precisely these DEFAULT eligibility markers.
                if(!report.Target.CoverageLimits.Contains(marker,StringComparer.Ordinal)||report.Source.CoverageLimits.Contains(marker,StringComparer.Ordinal))return null;
                removed.Add(marker);
            }
            foreach(var snap in new[]{report.Source,report.Target})
                if(snap.Objects.Any(o=>Child(o,tk)&&o.Key.Kind is ObjectKind.Constraint or ObjectKind.Index or ObjectKind.Trigger or ObjectKind.Policy or ObjectKind.Permission)||
                    snap.Objects.Any(o=>o.Key.Kind==ObjectKind.Constraint&&o.Dependencies.Contains(tk.Id,StringComparer.Ordinal)))return null;
            var def=Parse<ViewDef>(view.Definition);
            if(def.Kind!="v"||def.Options is not null||def.Sql!=CanonicalViewQuery(k.Schema,tk.Name,proof.Columns))return null;
            var projected=proof.Columns.Select(n=>new ObjectKey(ObjectKind.Column,k.Schema,n,tk.Name)).ToArray();
            if(projected.Any(c=>!ac.ContainsKey(c.Id))||!view.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals(projected.Select(c=>c.Id).Append(sk.Id)))return null;
            var outputs=a.Values.Where(o=>Child(o,k)&&o.Key.Kind==ObjectKind.Column).OrderBy(o=>Parse<ColumnDef>(o.Definition).Position).ToArray();
            if(outputs.Length!=proof.Columns.Length||!outputs.Select(o=>o.Key.Name).SequenceEqual(proof.Columns,StringComparer.Ordinal)||
                a.Values.Any(o=>Child(o,k)&&o.Key.Kind!=ObjectKind.Column)||b.Values.Any(o=>Child(o,k)))return null;
            for(int i=0;i<outputs.Length;i++)
            {
                var c=Parse<ColumnDef>(outputs[i].Definition);
                if(c.Position!=i+1||!OrdinaryDefaultColumn(c)||c.Default is not null||c.NotNull||
                    !outputs[i].Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([k.Id]))return null;
            }
            var st=NamespaceOf(report.Source);var dt=NamespaceOf(report.Target);var sr=RelationNames(report.Source);var dr=RelationNames(report.Target);
            var rowType=new TypeNamespaceName(k.Schema,k.Name);var arrayType=new TypeNamespaceName(k.Schema,proof.ArrayName);
            var relation=new RelationNamespaceName(k.Schema,k.Name,"v");
            if(st is null||dt is null||sr is null||dr is null||!st.Names.Contains(rowType)||!st.Names.Contains(arrayType)||dt.Names.Contains(rowType)||dt.Names.Contains(arrayType)||
                !sr.Names.Contains(relation)||dr.Names.Any(n=>n.Schema==k.Schema&&n.Name==k.Name))return null;
            var expectedTypes=b[TypeNamespaceKey.Id] with{Definition=ModelJson.Serialize(dt with{Names=OrderNamespace(dt.Names.Add(rowType).Add(arrayType))})};
            var expectedRelations=b[RelationNamespaceKey.Id] with{Definition=ModelJson.Serialize(dr with{Names=OrderRelationNamespace(dr.Names.Add(relation))})};
            var evidence=ViewProofPrefix+ModelJson.Serialize(proof);
            if(!report.Source.CoverageLimits.Contains(evidence,StringComparer.Ordinal))return null;
            return new("CREATE VIEW "+Name(k)+" AS SELECT "+string.Join(", ",proof.Columns.Select(Q))+" FROM "+Name(tk)+";",tk,owner,
                [view,permission,..outputs,expectedTypes,expectedRelations],evidence,removed.ToImmutable(),[k.Id,..outputs.Select(o=>o.Id)]);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }
    public static string? ExplainViewApply(ExportPlan plan,ComparisonReport report)
    {
        if(PrepareViewApply(plan,report) is not null)return null;
        return "pg_view_proof: Only one new independent direct integer projection view, with exact parsed SELECT, equivalent existing heap, output columns, owner, privileges, namespaces and dependencies proven, may apply automatically.";
    }
    public static PostgreSqlViewExecution? PrepareViewApply(ExportPlan plan,ComparisonReport report)
    {
        if(plan.Engine!=Engine.PostgreSql||report.Engine!=Engine.PostgreSql||plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||
            plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||plan.Requested.Length!=1||plan.Changes.Length<2||
            plan.Changes.Any(c=>c.Action!=ChangeAction.Add||c.Risks.Contains(Risk.PossibleDataLoss)))return null;
        var views=plan.Changes.Where(c=>c.Key.Kind==ObjectKind.View).ToArray();if(views.Length!=1)return null;
        var d=views[0];if(d.Id!=d.Key.Id||plan.Requested[0]!=d.Id)return null;
        var candidate=TryDirectView(report,d.Key);if(candidate is null)return null;
        if(!candidate.Included.ToHashSet(StringComparer.Ordinal).SetEquals(plan.Included)||candidate.Included.Length!=plan.Changes.Length||
            !candidate.Included.ToHashSet(StringComparer.Ordinal).SetEquals(plan.Changes.Select(c=>c.Id))||
            !candidate.Included.Where(id=>id!=d.Id).ToHashSet(StringComparer.Ordinal).SetEquals(plan.AddedDependencies))return null;
        foreach(var c in plan.Changes)
        {
            var actual=report.Differences.SingleOrDefault(x=>x.Id==c.Id);
            var expected=candidate.Expected.SingleOrDefault(x=>x.Id==c.Id);
            if(actual is null||expected is null||!actual.ExportSupported||actual.Action!=ChangeAction.Add||c.Id!=c.Key.Id||
                actual.SourceDefinition!=expected.Definition||actual.TargetDefinition is not null||c.Key.Kind is not (ObjectKind.View or ObjectKind.Column))return null;
        }
        if(plan.Script!=DdlExportHeader+candidate.Sql+"\nCOMMIT;\n")return null;
        return new(candidate.Sql,candidate.Table,candidate.Owner,candidate.Expected,[candidate.Evidence],candidate.RemovedCoverage);
    }
}
