using System.Collections.Immutable;
using DbCompare.Core;

internal static class OrdinarySchemaReviewTests
{
    internal static void Run(Action<bool,string> check)
    {
        void Fail(Action act,string label){try{act();}catch(PlanBlockedException){check(true,label);return;}throw new Exception(label);}
        foreach(var engine in new[]{Engine.SqlServer,Engine.PostgreSql})
        {
            var schema=new ObjectKey(ObjectKind.Schema,"s","s");var parent=new ObjectKey(ObjectKind.Table,"s","p");var child=new ObjectKey(ObjectKind.Table,"s","c");
            var pcol=new ObjectKey(ObjectKind.Column,"s","id","p");var ccol=new ObjectKey(ObjectKind.Column,"s","parent_id","c");var pk=new ObjectKey(ObjectKind.Constraint,"s","pk_p","p");
            var backing=new ObjectKey(ObjectKind.Index,"s","pk_p","p");var fk=new ObjectKey(ObjectKind.Constraint,"s","fk_parent","c");
            OrdinarySchemaMember[] members=[new(OrdinarySchemaKind.Schema,schema,[]),new(OrdinarySchemaKind.Table,parent,[schema.Id]),new(OrdinarySchemaKind.Table,child,[schema.Id]),
                new(OrdinarySchemaKind.Column,pcol,[parent.Id]),new(OrdinarySchemaKind.Column,ccol,[child.Id]),new(OrdinarySchemaKind.PrimaryKey,pk,[pcol.Id]),
                new(OrdinarySchemaKind.BackingIndex,backing,[pk.Id]),new(OrdinarySchemaKind.ForeignKey,fk,[ccol.Id,backing.Id])];
            var source=CatalogSnapshot.Create(engine,members.Select(m=>new CatalogObject(m.Key,m.Kind.ToString(),true,null,m.Dependencies)),[]);
            var target=CatalogSnapshot.Create(engine,[source.Objects.Single(o=>o.Key==schema)],[]);
            var diffs=source.Objects.Where(o=>o.Key!=schema).Select(o=>new Difference(o.Id,o.Key,ChangeAction.Add,o.Definition,null,false,null,o.Dependencies,[])).ToImmutableArray();
            var report=new ComparisonReport(engine,source,target,diffs,[],SourceEndpoint:new("source","source_db"),TargetEndpoint:new("target","target_db"));
            var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[schema.Id],true,false,report.SourceEndpoint,report.TargetEndpoint);
            var graph=OrdinarySchemaGraph.Build(report,request,schema,members,true);
            OrdinarySchemaCommandStep[] steps=[new([parent.Id,pcol.Id],"CREATE TABLE p(id int);"),new([child.Id,ccol.Id],"CREATE TABLE c(parent_id int);"),new([pk.Id,backing.Id],"ALTER TABLE p ADD CONSTRAINT pk_p PRIMARY KEY(id);"),new([fk.Id],"ALTER TABLE c ADD CONSTRAINT fk_parent FOREIGN KEY(parent_id) REFERENCES p(id);")];
            var draft=new OrdinarySchemaProviderPreview(graph,steps.ToImmutableArray(),ModelJson.Hash("observed-native-evidence"),["No writes during review"]);
            var review=OrdinarySchemaReview.Bind(report,schema.Id,draft);
            check(review.Commands.Select(s=>s.Order).SequenceEqual([1,2,3,4])&&!review.CanApply&&!review.CanExport&&review.Ordered.Count(o=>o.State==OrdinarySchemaState.Equivalent)==1,engine+" exact grouped review distinguishes equivalent root and absent commands");
            if(engine==Engine.PostgreSql){var owner=OrdinarySchemaReview.Bind(report,schema.Id,draft with{RequiresTargetOwnerRead=true});check(owner.RequiresTargetOwnerRead&&owner.ReviewSha256!=review.ReviewSha256,"owner read requirement changes PostgreSQL reviewed digest");}
            else Fail(()=>OrdinarySchemaReview.Bind(report,schema.Id,draft with{RequiresTargetOwnerRead=true}),"SQL Server cannot declare PostgreSQL owner read scope");
            var executable=OrdinarySchemaReview.Bind(report,schema.Id,draft with{CanReviewExecution=true});
            check(!review.CanReviewExecution&&executable.CanReviewExecution&&executable.ReviewSha256!=review.ReviewSha256&&
                !executable.CanApply&&!executable.CanExport,engine+" scoped execution-review availability binds review hash without granting Apply");
            check(review.Commands[2].NodeIds.SequenceEqual([pk.Id,backing.Id])&&review.AddedDependencies.Length==7,engine+" backing index and embedded column dependencies explicit");
            var changed=draft with {Commands=draft.Commands.SetItem(0,steps[0] with{Sql=steps[0].Sql+" "})};
            check(OrdinarySchemaReview.Bind(report,schema.Id,changed).ReviewSha256!=review.ReviewSha256,engine+" exact command text bound to review digest");
            check(OrdinarySchemaReview.Bind(report,schema.Id,draft with{NativeEvidenceSha256=ModelJson.Hash("different")}).ReviewSha256!=review.ReviewSha256,engine+" native evidence bound to review digest");
            Fail(()=>OrdinarySchemaReview.Bind(report,schema.Id,draft with{Commands=draft.Commands.RemoveAt(0)}),engine+" rejects omitted table and column");
            Fail(()=>OrdinarySchemaReview.Bind(report,schema.Id,draft with{Commands=draft.Commands.Add(steps[0])}),engine+" rejects duplicate command coverage");
            Fail(()=>OrdinarySchemaReview.Bind(report,schema.Id,draft with{Commands=draft.Commands.Insert(0,new([schema.Id],"CREATE SCHEMA s;"))}),engine+" rejects recreating equivalent root");
            Fail(()=>OrdinarySchemaReview.Bind(report,schema.Id,draft with{Commands=draft.Commands.Insert(0,new(["unselected"],"unselected"))}),engine+" rejects unselected node");
            Fail(()=>OrdinarySchemaReview.Bind(report,schema.Id,draft with{Commands=draft.Commands.Reverse().ToImmutableArray()}),engine+" rejects foreign key before dependencies");
            Fail(()=>OrdinarySchemaReview.Bind(report,schema.Id,draft with{Commands=draft.Commands.SetItem(2,steps[2] with{NodeIds=[pk.Id]})}),engine+" rejects omitted backing index");
            Fail(()=>OrdinarySchemaReview.Bind(report,schema.Id,draft with{NativeEvidenceSha256="none"}),engine+" rejects absent provider proof digest");
            Fail(()=>OrdinarySchemaReview.Bind(report,child.Id,draft),engine+" rejects selecting table instead of schema root");
            Fail(()=>OrdinarySchemaReview.Bind(report with{TargetEndpoint=new("other","db")},schema.Id,draft),engine+" rejects changed endpoint");
            Fail(()=>OrdinarySchemaReview.Bind(report,schema.Id,draft with{Graph=graph with{ComparisonSha256=ModelJson.Hash("stale")}}),engine+" refuses fabricated comparison digest");
            Fail(()=>OrdinarySchemaReview.Bind(report,schema.Id,draft with{Graph=graph with{AddedDependencies=[]}}),engine+" refuses hidden dependencies");
            Fail(()=>OrdinarySchemaReview.Bind(report,schema.Id,draft with{Graph=graph with{AllowDestructive=true}}),engine+" rejects destructive graph");
        }
    }
}
