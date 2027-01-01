using System.Collections.Immutable;
using DbCompare.Core;

internal static class OrdinaryTableScopeReviewTests
{
    internal static void Run(Action<bool,string> check)
    {
        foreach(var engine in new[]{Engine.SqlServer,Engine.PostgreSql})
        foreach(bool identity in new[]{false,true})
        {
            var pg=engine==Engine.PostgreSql;var label=engine+"/identity="+identity;
            var schema=new ObjectKey(ObjectKind.Schema,"lab","lab");var table=new ObjectKey(ObjectKind.Table,"lab","new_table");
            var other=new ObjectKey(ObjectKind.Table,"lab","unrelated");var otherCol=new ObjectKey(ObjectKind.Column,"lab","id",other.Name);
            var id=new ObjectKey(ObjectKind.Column,"lab","id",table.Name);var val=new ObjectKey(ObjectKind.Column,"lab","amount",table.Name);
            var seq=new ObjectKey(ObjectKind.Sequence,"lab","allocator");
            ObjectKey Con(string n)=>new(ObjectKind.Constraint,"lab",n,table.Name);
            ObjectKey Ix(string n)=>new(ObjectKind.Index,"lab",n,table.Name);
            ObjectKey Perm(ObjectKey k)=>new(ObjectKind.Permission,k.Schema,k.Kind+":"+k.Name,k.Parent);
            var allocator=pg?new OrdinaryTableIdentity(OrdinaryIdentityMode.PostgreSqlByDefault,9,-1,1,99,2,false,seq):new OrdinaryTableIdentity(OrdinaryIdentityMode.SqlServer,-9,-1);
            var spec=new OrdinaryTableSpec(engine,table,[new(id,1,OrdinaryIntegerType.Int,false,Identity:identity?allocator:null),
                new(val,2,OrdinaryIntegerType.SmallInt,true,Default:new(pg?null:Con("df_amount"),7))],
                [new(Con("pk_new"),true,[id.Id],Ix("pk_new"))],[new(Ix("ix_new"),[val.Id,id.Id])],
                [new(Con("ck_amount"),val.Id,OrdinaryIntegerComparison.GreaterOrEqual,0)]);
            CatalogObject Obj(ObjectKey k,bool supported,params string[] deps)=>new(k,"raw:"+k.Id,supported,supported?null:"inventory-only",deps.ToImmutableArray());
            var common=new List<CatalogObject>{Obj(schema,true),Obj(other,true,schema.Id),Obj(otherCol,true,other.Id)};
            if(pg)common.AddRange([Obj(Perm(schema),false,schema.Id),Obj(Perm(other),false,other.Id)]);
            var left=new List<CatalogObject>(common);
            var members=OrdinaryTableContract.Members(spec);
            foreach(var m in members.Where(m=>m.Key!=schema))
                left.Add(Obj(m.Key,!(pg&&identity&&m.Key==id),
                    m.Kind==OrdinarySchemaKind.BackingIndex?[table.Id]:m.Dependencies.ToArray()));
            if(pg)
            {
                left.Add(Obj(Perm(table),false,table.Id));
                if(identity)left.AddRange([Obj(seq,false,schema.Id),Obj(Perm(seq),false,seq.Id)]);
            }
            var source=CatalogSnapshot.Create(engine,left,["native metadata unknown"]);
            var target=CatalogSnapshot.Create(engine,common,["native metadata unknown"]);
            var se=new EndpointIdentity("source:99","db");var te=new EndpointIdentity("target:99","db");
            ComparisonReport Report(CatalogSnapshot a,CatalogSnapshot b)
            {
                var l=a.Objects.ToDictionary(o=>o.Id);var r=b.Objects.ToDictionary(o=>o.Id);
                var differences=l.Values.Where(o=>!r.ContainsKey(o.Id)||r[o.Id].Definition!=o.Definition)
                    .Select(o=>new Difference(o.Id,o.Key,r.ContainsKey(o.Id)?ChangeAction.Change:ChangeAction.Add,o.Definition,r.GetValueOrDefault(o.Id)?.Definition,o.Supported,o.UnsupportedReason,
                        o.Id==table.Id?o.Dependencies.AddRange(members.Where(m=>m.Key!=schema&&m.Key!=table).Select(m=>m.Key.Id)):o.Dependencies,
                        o.Supported?[]:[Risk.Unsupported])).ToImmutableArray();
                return new(engine,a,b,differences,[],SourceEndpoint:se,TargetEndpoint:te);
            }
            var report=Report(source,target);
            SelectionRequest Request(ComparisonReport r)=>new(r.SourceFingerprint,r.TargetFingerprint,[table.Id],SourceEndpoint:r.SourceEndpoint,TargetEndpoint:r.TargetEndpoint);
            OrdinaryTableScopedReview Bind(ComparisonReport r,OrdinaryTableSpec? s=null)=>OrdinaryTableScopeReview.Bind(r,Request(r),s??spec);
            void Block(string code,Action action,string name)
            {
                try{action();check(false,label+" "+name);}
                catch(PlanBlockedException e){check(e.Code==code,label+" "+name);}
            }
            var bound=Bind(report);
            check(!bound.CanApply&&bound.Components.Count(o=>o.State==OrdinarySchemaState.Equivalent)==(pg?2:1)&&
                bound.Components.All(o=>o.Key!=other&&o.Key!=otherCol)&&bound.Requested.SequenceEqual([table.Id]),
                label+" exact new table within unrelated existing schema");
            check(pg&&identity?bound.OrdinaryGraph.IsEmpty&&bound.Components.Any(c=>c.Key==seq&&!c.CatalogSupported)&&bound.Components.Any(c=>c.Key==id&&!c.CatalogSupported):
                bound.OrdinaryGraph.Length==members.Length&&bound.OrdinaryGraph.Any(n=>n.Key==schema&&n.State==OrdinarySchemaState.Equivalent),
                label+" ordinary graph only where supported; no identity support fabricated");
            check(pg?bound.AtomicComponents.Length==(identity?3:2)&&bound.AtomicComponents.All(c=>c.RequiresNativeEvidence)&&
                bound.AtomicComponents.Single(c=>c.Kind==OrdinaryTableAtomicKind.PostgreSqlKeyBackingIndex).ObservedDefinitionSha256 is null:
                bound.AtomicComponents.IsEmpty,label+" inline and backing ownership remains separate native evidence");
            check(Bind(report with{Differences=report.Differences.Reverse().ToImmutableArray()},spec with{Columns=spec.Columns.Reverse().ToImmutableArray()}).ReviewSha256==bound.ReviewSha256,
                label+" canonical review across enumeration order");
            check(OrdinaryTableScopeReview.Bind(report,Request(report) with{IncludeDependencies=true},spec).ReviewSha256!=bound.ReviewSha256,label+" dependency consent bound");
            check(Bind(report with{SourceEndpoint=new("new-source","db")}).ReviewSha256!=bound.ReviewSha256,label+" endpoints bound");
            check(Bind(report,spec with{Checks=[spec.Checks[0] with{Value=1}]}).ReviewSha256!=bound.ReviewSha256,label+" typed parameters bound independently of catalog hash");
            var withDiff=report with{Differences=report.Differences.Select(d=>d.Id==table.Id?d with{SourceDefinition="different reviewed definition"}:d).ToImmutableArray()};
            check(Bind(withDiff).ReviewSha256!=bound.ReviewSha256,label+" compared definitions bound");
            Block("ordinary_table_scope_selection",()=>OrdinaryTableScopeReview.Bind(report,Request(report) with{ObjectIds=[id.Id]},spec),"partial column request blocked");
            Block("ordinary_table_scope_selection",()=>OrdinaryTableScopeReview.Bind(report,Request(report) with{ObjectIds=[table.Id,other.Id]},spec),"extra table request blocked");
            Block("ordinary_table_scope_selection",()=>OrdinaryTableScopeReview.Bind(report,Request(report) with{ObjectIds=[table.Id,table.Id]},spec),"duplicate request blocked");
            Block("ordinary_table_scope_selection",()=>OrdinaryTableScopeReview.Bind(report,Request(report) with{AllowDestructive=true},spec),"destructive request blocked");
            Block("stale_comparison",()=>OrdinaryTableScopeReview.Bind(report,Request(report) with{SourceFingerprint="stale"},spec),"stale source blocked");
            Block("endpoint_changed",()=>OrdinaryTableScopeReview.Bind(report,Request(report) with{TargetEndpoint=se},spec),"stale endpoint blocked");
            Block("ordinary_table_scope_endpoint",()=>Bind(report with{TargetEndpoint=se}),"same endpoint blocked");
            Block("ordinary_table_scope_schema",()=>Bind(Report(source,CatalogSnapshot.Create(engine,common.Where(o=>o.Key!=schema),[]))),"missing schema blocked");
            Block("ordinary_table_scope_schema",()=>Bind(Report(source,CatalogSnapshot.Create(engine,common.Select(o=>o.Key==schema?o with{Definition="different namespace"}:o),[]))),"changed schema blocked");
            var newChild=Obj(Con("unselected_child"),true,table.Id);
            Block("ordinary_table_scope_collision",()=>Bind(Report(CatalogSnapshot.Create(engine,left.Append(newChild),[]),target)),"unselected local child blocked");
            Block("ordinary_table_scope_collision",()=>Bind(Report(source,CatalogSnapshot.Create(engine,common.Append(Obj(table,true,schema.Id)),[]))),"existing selected table blocked");
            Block("ordinary_table_scope_collision",()=>Bind(Report(source,CatalogSnapshot.Create(engine,common.Append(Obj(val,true,table.Id)),[]))),"orphan target child blocked");
            Block("ordinary_table_scope_inventory",()=>Bind(Report(CatalogSnapshot.Create(engine,left.Where(o=>o.Key!=val),[]),target)),"missing observed column blocked");
            var ext=new ObjectKey(ObjectKind.Constraint,"lab","external_fk",other.Name);
            Block("ordinary_table_scope_collision",()=>Bind(Report(CatalogSnapshot.Create(engine,left.Append(Obj(ext,true,other.Id,table.Id)),[]),target)),"external incoming edge blocked");
            Block("ordinary_table_scope_dependency",()=>Bind(Report(CatalogSnapshot.Create(engine,left.Select(o=>o.Key==val?o with{Dependencies=[table.Id,other.Id]}:o),[]),target)),"unselected outbound edge blocked");
            Block("ordinary_table_scope_dependency",()=>Bind(Report(CatalogSnapshot.Create(engine,left.Select(o=>o.Key==Con("ck_amount")?o with{Dependencies=[table.Id,id.Id]}:o),[]),target)),"wrong local dependency blocked");
            var diffDependency=report with{Differences=report.Differences.Select(d=>d.Id==table.Id?d with{Dependencies=d.Dependencies.Add(other.Id)}:d).ToImmutableArray()};
            Block("ordinary_table_scope_selection",()=>Bind(diffDependency),"unselected comparison dependency blocked");
            var risk=report with{Differences=report.Differences.Select(d=>d.Id==table.Id?d with{Risks=[Risk.PossibleDataLoss]}:d).ToImmutableArray()};
            Block("ordinary_table_scope_selection",()=>Bind(risk),"data loss risk blocked");
            var conflict=new ObjectKey(ObjectKind.View,"lab",pg?table.Name:table.Name.ToUpperInvariant());
            Block("ordinary_table_scope_collision",()=>Bind(Report(source,CatalogSnapshot.Create(engine,common.Append(Obj(conflict,true,schema.Id)),[]))),"target relation namespace collision blocked");
            if(!pg)
            {
                var nativeSynonym=new ObjectKey(ObjectKind.Other,"lab",table.Name.ToUpperInvariant(),"SN");
                Block("ordinary_table_scope_collision",()=>Bind(Report(source,CatalogSnapshot.Create(engine,common.Append(Obj(nativeSynonym,false)),[]))),
                    "native SQL synonym occupies selected table namespace");
                var checkSynonym=new ObjectKey(ObjectKind.Other,"lab",Con("ck_amount").Name,"SN");
                Block("ordinary_table_scope_collision",()=>Bind(Report(source,CatalogSnapshot.Create(engine,common.Append(Obj(checkSynonym,false)),[]))),
                    "native SQL synonym occupies named constraint namespace");
                var unrelatedSynonym=new ObjectKey(ObjectKind.Other,"lab","unrelated_synonym","SN");
                check(Bind(Report(source,CatalogSnapshot.Create(engine,common.Append(Obj(unrelatedSynonym,false)),[]))).Components.All(c=>c.Key!=unrelatedSynonym),
                    label+" unrelated SQL synonym remains untouched");
            }
            if(pg)
            {
                Block("ordinary_table_scope_permission",()=>Bind(Report(CatalogSnapshot.Create(engine,left.Where(o=>o.Key!=Perm(table)),[]),target)),"missing table owner inventory blocked");
                Block("ordinary_table_scope_permission",()=>Bind(Report(source,CatalogSnapshot.Create(engine,common.Select(o=>o.Key==Perm(schema)?o with{Definition="changed ACL"}:o),[]))),"changed schema ACL blocked");
                var backingConflict=new ObjectKey(ObjectKind.Index,"lab","pk_new",other.Name);
                Block("ordinary_table_scope_collision",()=>Bind(Report(source,CatalogSnapshot.Create(engine,common.Append(Obj(backingConflict,true,other.Id)),[]))),"implicit backing index namespace collision blocked");
                if(identity)
                {
                    Block("ordinary_table_scope_atomic",()=>Bind(Report(CatalogSnapshot.Create(engine,left.Where(o=>o.Key!=seq),[]),target)),"missing native-only sequence blocked");
                    Block("ordinary_table_scope_atomic",()=>Bind(Report(CatalogSnapshot.Create(engine,left.Select(o=>o.Key==seq?o with{Supported=true}:o),[]),target)),"standalone sequence cannot substitute owned inventory");
                    Block("ordinary_table_scope_collision",()=>Bind(Report(source,CatalogSnapshot.Create(engine,common.Append(Obj(seq,false,schema.Id)),[]))),"target owned sequence collision blocked");
                }
            }
        }
    }
}
