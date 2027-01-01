using System.Collections.Immutable;
using DbCompare.Core;

internal static class OrdinarySchemaGraphPermutationTests
{
    internal static void Run(Action<bool,string> check)
    {
        foreach (var engine in new[] { Engine.SqlServer, Engine.PostgreSql })
        {
            var schema = new ObjectKey(ObjectKind.Schema,"s","s");
            var members = new List<OrdinarySchemaMember> { new(OrdinarySchemaKind.Schema,schema,[]) };
            var tables = Enumerable.Range(0,4).Select(i => new ObjectKey(ObjectKind.Table,"s","t"+i)).ToArray();
            var columns = tables.Select(t => new ObjectKey(ObjectKind.Column,"s","id",t.Name)).ToArray();
            for (var i=0;i<4;i++)
            {
                members.Add(new(OrdinarySchemaKind.Table,tables[i],[schema.Id]));
                members.Add(new(OrdinarySchemaKind.Column,columns[i],[tables[i].Id]));
            }
            var pk = new ObjectKey(ObjectKind.Constraint,"s","pk_t0","t0");
            var backing = new ObjectKey(ObjectKind.Index,"s","pk_t0","t0");
            members.Add(new(OrdinarySchemaKind.PrimaryKey,pk,[columns[0].Id]));
            members.Add(new(OrdinarySchemaKind.BackingIndex,backing,[pk.Id]));
            var fks = Enumerable.Range(1,3).Select(i => new ObjectKey(ObjectKind.Constraint,"s","fk_t"+i,"t"+i)).ToArray();
            for (var i=1;i<4;i++) members.Add(new(OrdinarySchemaKind.ForeignKey,fks[i-1],[columns[i].Id,columns[0].Id,pk.Id,backing.Id]));
            var objects = members.Select(m => new CatalogObject(m.Key,"definition:"+m.Key.Id,true,null,m.Dependencies)).ToArray();
            var source = CatalogSnapshot.Create(engine,objects,[]);
            ComparisonReport Report(IEnumerable<CatalogObject> targetObjects)
            {
                var target=CatalogSnapshot.Create(engine,targetObjects,[]);
                var map=target.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
                var differences=source.Objects.Where(o=>!map.TryGetValue(o.Id,out var b)||b.Definition!=o.Definition)
                    .Select(o=>new Difference(o.Id,o.Key,map.ContainsKey(o.Id)?ChangeAction.Change:ChangeAction.Add,o.Definition,map.TryGetValue(o.Id,out var b)?b.Definition:null,o.Supported,o.UnsupportedReason,o.Dependencies,[])).ToImmutableArray();
                return new(engine,source,target,differences,[],SourceEndpoint:new("source","db"),TargetEndpoint:new("target","db"));
            }
            SelectionRequest Request(ComparisonReport report)=>new(report.SourceFingerprint,report.TargetFingerprint,[schema.Id],true,false,report.SourceEndpoint,report.TargetEndpoint);
            var report=Report([objects.Single(o=>o.Id==schema.Id)]);
            var plan=OrdinarySchemaGraph.Build(report,Request(report),schema,members,true);
            check(plan.Ordered.Length==members.Count && !plan.CanApply && plan.Ordered.Single(n=>n.Id==schema.Id).State==OrdinarySchemaState.Equivalent && tables.All(t=>plan.Ordered.Single(n=>n.Id==t.Id).State==OrdinarySchemaState.Absent),engine+" four tables under equivalent namespace remain individually absent");
            var pos=plan.Ordered.Select((n,i)=>(n.Id,i)).ToDictionary(x=>x.Id,x=>x.i);
            check(fks.All(f=>pos[backing.Id]<pos[f.Id]&&pos[pk.Id]<pos[f.Id]) && plan.Ordered.Count(n=>n.Id==backing.Id)==1,engine+" three foreign keys share one earlier backing key");
            IEnumerable<int[]> Permute(int[] a, int start)
            {
                if(start==a.Length){yield return (int[])a.Clone();yield break;}
                for(var i=start;i<a.Length;i++)
                {
                    (a[start],a[i])=(a[i],a[start]);
                    foreach(var p in Permute(a,start+1)) yield return p;
                    (a[start],a[i])=(a[i],a[start]);
                }
            }
            var count=0;
            foreach(var permutation in Permute([0,1,2,3],0))
            {
                var ordered=new List<OrdinarySchemaMember>{members[0]};
                foreach(var i in permutation) ordered.AddRange(members.Where(m=>m.Key.Parent==tables[i].Name || m.Key==tables[i]).Reverse());
                var actual=OrdinarySchemaGraph.Build(report with { Differences=report.Differences.Reverse().ToImmutableArray() },Request(report),schema,ordered,true);
                check(actual.ReviewSha256==plan.ReviewSha256 && actual.Ordered.Select(n=>n.Id).SequenceEqual(plan.Ordered.Select(n=>n.Id)),engine+" table permutation preserves graph order and digest");
                count++;
            }
            check(count==24,engine+" all four-table permutations tested");
            var collision=Report([objects.Single(o=>o.Id==schema.Id),new CatalogObject(new(ObjectKind.View,"s","t3"),"conflict",true,null,[])]);
            void Reject(string code,Action action,string label)
            {
                try { action(); } catch(PlanBlockedException e) when(e.Code==code) { check(true,engine+" "+label); return; }
                throw new Exception(engine+" expected "+code+": "+label);
            }
            Reject("schema_graph_collision",()=>OrdinarySchemaGraph.Build(collision,Request(collision),schema,members,true),"rejects same-name table/view collision in fourth table");
            var contradiction=Report([objects.Single(o=>o.Id==schema.Id),objects.Single(o=>o.Id==fks[2].Id)]);
            check(OrdinarySchemaGraph.Inspect(contradiction,schema,members,true).Single(n=>n.Id==fks[2].Id).State==OrdinarySchemaState.Collision,engine+" present foreign key with missing table and backing key is contradictory");
            Reject("schema_graph_collision",()=>OrdinarySchemaGraph.Build(contradiction,Request(contradiction),schema,members,true),"rejects contradictory foreign key evidence");
            var steps=tables.Select((t,i)=>new OrdinarySchemaCommandStep([t.Id,columns[i].Id],"table "+i)).ToList();
            steps.Add(new([pk.Id,backing.Id],"key"));
            steps.AddRange(fks.Select(f=>new OrdinarySchemaCommandStep([f.Id],"fk "+f.Id)));
            var draft=new OrdinarySchemaProviderPreview(plan,steps.ToImmutableArray(),ModelJson.Hash("synthetic evidence"),[]);
            var review=OrdinarySchemaReview.Bind(report,schema.Id,draft);
            check(review.Commands.Length==8 && !review.CanApply && !review.CanExport,engine+" complete four-table review stays closed");
            void ReviewReject(OrdinarySchemaProviderPreview invalid,string label)
            {
                try { OrdinarySchemaReview.Bind(report,schema.Id,invalid); } catch(PlanBlockedException) { check(true,engine+" "+label); return; }
                throw new Exception(engine+" expected review refusal: "+label);
            }
            ReviewReject(draft with { Commands=draft.Commands.RemoveAt(7) },"review rejects omitted third foreign key");
            ReviewReject(draft with { Commands=draft.Commands.Add(steps[5]) },"review rejects duplicate foreign key");
            ReviewReject(draft with { Commands=draft.Commands.Insert(4,steps[7]).RemoveAt(8) },"review rejects foreign key before shared key");
        }
    }
}
