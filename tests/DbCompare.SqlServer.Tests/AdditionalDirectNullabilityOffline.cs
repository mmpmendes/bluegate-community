using System.Collections.Immutable;
using System.Text.Json.Nodes;
using DbCompare.Core;
using DbCompare.SqlServer;
using D=DbCompare.SqlServer.SqlServerAdditionalDirectNullability;
using N=DbCompare.SqlServer.SqlServerAppendNullableColumns;
using A=DbCompare.SqlServer.SqlServerAdditionalScalar;

internal static class AdditionalDirectNullabilityOffline
{
    internal static int Run()
    {
        int n=0;
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);n++;}
        var table=new ObjectKey(ObjectKind.Table,"dbo","items");var schema=new ObjectKey(ObjectKind.Schema,"dbo","dbo");
        var seed=new ObjectKey(ObjectKind.Column,"dbo","seed",table.Name);var column=new ObjectKey(ObjectKind.Column,"dbo","n",table.Name);
        
        var other=new ObjectKey(ObjectKind.Table,"dbo","other");
        const string coll="Latin1_General_100_CI_AS_SC";
        CatalogObject Obj(ObjectKey key,string def,params string[] deps)=>new(key,def,true,null,deps.ToImmutableArray());
        CatalogSnapshot Snap(params CatalogObject[] objects)=>CatalogSnapshot.Create(Engine.SqlServer,objects,["SQL Server catalog major version: 16","coverage limited"]);
        JsonObject Column(ObjectKey k,int ordinal,string type,int bytes,int precision,int scale,bool nullable,string? collation=null,string? def=null)
        {
            var j=new JsonObject{["name"]=k.Name,["ordinal"]=ordinal,["typeSchema"]="sys",["typeName"]=type,["max_length"]=bytes,["precision"]=precision,
                ["scale"]=scale,["is_nullable"]=nullable,["is_ansi_padded"]=true,["collation_name"]=collation,["defaultDefinition"]=def,["generated_always_type"]=0,["xml_collection_id"]=0};
            foreach(var f in new[]{"is_identity","is_computed","is_sparse","is_hidden","is_rowguidcol","is_filestream","is_column_set","is_masked","is_sensitive","has_user_statistics","has_legacy_default","has_bound_rule"})j[f]=false;
            foreach(var f in new[]{"encryption_type","computedDefinition","identitySeed","identityIncrement","identityNotForReplication"})j[f]=null;
            return j;
        }
        JsonObject Parent(JsonObject[] cols,JsonObject? def)
        {
            var j=new JsonObject{["objectType"]="USER_TABLE",["temporal_type"]=0,["ledger_type"]=0,["text_in_row_limit"]=0,["durability"]=0,
                ["uses_ansi_nulls"]=true,["lock_escalation_desc"]="TABLE",["databaseCollation"]=coll,["defaultTableFilegroup"]="PRIMARY",
                ["columns"]=new JsonArray(cols.Select(c=>c.DeepClone()).ToArray()),["children"]=def is null?null:new JsonArray(def.DeepClone()),["indexes"]=null};
            foreach(var f in new[]{"has_explicit_owner","has_security_policy","is_memory_optimized","is_filetable","is_external","is_node","is_edge","is_dropped_ledger_table","has_change_tracking","has_fulltext_index",
                "has_extended_properties","is_replicated","is_merge_published","is_sync_tran_subscribed","has_replication_filter","is_tracked_by_cdc","large_value_types_out_of_row","is_remote_data_archive_enabled"})j[f]=false;
            return j;
        }
        var ns=Obj(schema,"{\"owner\":\"dbo\"}");var old=Column(seed,1,"bigint",8,19,0,false);var oldObject=Obj(seed,old.ToJsonString(),table.Id);
        var unrelated=Obj(other,"target-only");

        CatalogSnapshot Shape(string type,int bytes,int precision,int scale,bool nullable,string? collation=null,bool source=true,string? def=null)
        {
            var c=Column(column,2,type,bytes,precision,scale,nullable,collation,def);
            var all=new List<CatalogObject>{ns,oldObject,Obj(table,Parent([old,c],null).ToJsonString()),Obj(column,c.ToJsonString(),table.Id)};
            if(!source)all.Add(unrelated);return Snap(all.ToArray());
        }
        var cases=new(string Type,int Bytes,int Precision,int Scale,string? Collation,A.Kind Kind)[]{
            ("real",4,24,0,null,A.Kind.Real),("float",8,53,0,null,A.Kind.Float53),("money",8,19,4,null,A.Kind.Money),("smallmoney",4,10,4,null,A.Kind.SmallMoney),
            ("datetime",8,23,3,null,A.Kind.DateTime),("smalldatetime",4,16,0,null,A.Kind.SmallDateTime),("varchar",-1,0,0,coll,A.Kind.VarCharMax),("nvarchar",-1,0,0,coll,A.Kind.NVarCharMax),("varbinary",-1,0,0,null,A.Kind.VarBinaryMax)
        };
        foreach(var c in cases)
        foreach(bool tightening in new[]{true,false})
        {
            var src=Shape(c.Type,c.Bytes,c.Precision,c.Scale,!tightening,c.Collation);var dst=Shape(c.Type,c.Bytes,c.Precision,c.Scale,tightening,c.Collation,false);
            var p=D.Analyze(src,dst,column);
            Check(p is {CanApply:false}&&p.Tighten==tightening&&p.Before.Kind==c.Kind&&p.Sql=="ALTER TABLE [dbo].[items] ALTER COLUMN [n] "+A.Declaration(p.After)+(tightening?" NOT NULL;":" NULL;")&&
                p.ExpectedTarget.Objects.Any(o=>o.Key==other)&&!p.Sql.Contains("UPDATE",StringComparison.Ordinal),"exact same-type direct additional native "+c.Type+" tightening="+tightening);
            Check(D.Analyze(src,Shape(c.Type,c.Bytes,c.Precision,c.Scale,tightening,c.Collation,false,"(NULL)"),column)is null&&D.Analyze(src,src,column)is null,
                "changed default or unchanged nullability refused "+c.Type);
            var proposal=p!;
            D.Side Observe(CatalogSnapshot catalog,bool source,bool after)
            {
                int tid=source?101:202;string created="2027-01-01T00:00:00";var shape=source||after?proposal.After:proposal.Before;
                var physical=new DropObservation(new(source?"src":"dst","dbcmp",5,source?"172.18.0.2":"172.18.0.3",1433),true,
                    ImmutableDictionary<string,DropPhysicalObject>.Empty.Add(table.Id,new(table,1,tid,"U",!source&&after?"2027-01-01T00:00:01":created)));
                var native=new N.NativeTable(tid,1,created,2,1,
                    [new(1,"seed",127,127,8,19,0,null,false,false,0,null,null,null,null),new(2,"n",shape.SystemTypeId,shape.SystemTypeId,shape.CatalogBytes,shape.Precision,shape.Scale,shape.Collation,shape.Nullable,false,0,null,null,null,null)],
                    [],[new(0,null,0,false,false,false,1)],[new(0,1,tid+3L,tid+4L,0)],[],[]);
                var meta=new A.NativeMetadata(16,2,shape.SystemTypeId,shape.SystemTypeId,shape.CatalogBytes,shape.Precision,shape.Scale,shape.Nullable,shape.Collation,shape.Collation is null?null:1252);
                var bound=A.Bind(shape,meta,shape.IsMax?A.Representation.MaxCompleteBytes:A.Representation.NativeStorageBytes,ModelJson.Hash("sql_additional_direct_complete_native_bytes_v1"))!;
                byte[] payload=new byte[shape.IsMax?9002:shape.CatalogBytes];payload[^1]=1;var seedBytes=new byte[8];
                var rows=N.CanonicalRows(new IReadOnlyList<byte[]?>[]{new byte[]?[]{seedBytes,payload},new byte[]?[]{seedBytes,payload}},2)!;
                ImmutableArray<D.Allocation> units=shape.IsMax?[new(tid+10L,1,tid+4L,1),new(tid+11L,2,tid+3L,1)]:[new(tid+10L,1,tid+4L,1)];
                if(!source&&after&&proposal.PhysicalEffectRequired)units=units.Add(new(tid+12L,3,tid+4L,1));
                var layout=new D.DirectLayout(native.Partitions[0],units);
                return new(new(catalog,physical,native),bound,layout.Digest,ModelJson.Hash("security"),ModelJson.Hash("counters"),rows,0,ModelJson.Hash("reader"),layout,ModelJson.Hash("other allocation"),ModelJson.Hash("other stats"));
            }
            var a=Observe(src,true,false);var b=Observe(dst,false,false);var after=Observe(proposal.ExpectedTarget,false,true);
            var report=new ComparisonReport(Engine.SqlServer,src,dst,[new(column.Id,column,ChangeAction.Change,"raw","prior",false,null,[],[])],[],SourceEndpoint:new("src","dbcmp"),TargetEndpoint:new("dst","dbcmp"));
            var selection=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[column.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
            var r=D.Bind(report,selection,proposal,a,b);
            Check(r is {CanApply:false}&&D.Accepts(r,new(r.Digest,true,true,true,proposal.PhysicalEffectRequired))&&!D.Accepts(r,new(r.Digest,true,false,true,proposal.PhysicalEffectRequired))&&!D.Accepts(r,new(r.Digest,true,true,true,!proposal.PhysicalEffectRequired))&&D.Post(r,after),"closed native direct witness, exact approval and preserved tuple/physical identities "+c.Type);
            D.Side LayoutSide(D.Side value,D.DirectLayout layout)=>value with{PhysicalLayout=layout,Layout=layout.Digest};
            var units=after.PhysicalLayout.Units;var prior=b.PhysicalLayout;
            Check((r!.Physical is not null)==proposal.PhysicalEffectRequired&&D.LayoutAfter(r,after)&&
                !D.LayoutAfter(r,after with{UnrelatedLayoutSha256=ModelJson.Hash("changed unrelated allocation")})&&
                !D.LayoutAfter(r,after with{UnrelatedStatisticsSha256=ModelJson.Hash("changed unrelated statistic")}),
                "precise direct-only reviewed allocation effect or strict unchanged layout, unrelated identities retained "+c.Type);
            if(proposal.PhysicalEffectRequired)
            {
                Check(r.Physical is {Kind:D.OverflowEffect,Filegroup:1}&&r.Physical.OriginalLayoutSha256==b.Layout&&
                    !D.LayoutAfter(r,LayoutSide(after,prior))&&
                    !D.LayoutAfter(r,LayoutSide(after,after.PhysicalLayout with{Units=units.SetItem(0,units[0] with{Id=201})}))&&
                    !D.LayoutAfter(r,LayoutSide(after,after.PhysicalLayout with{Units=units.SetItem(1,units[1] with{Id=203})}))&&
                    !D.LayoutAfter(r,LayoutSide(after,after.PhysicalLayout with{Units=units.SetItem(2,units[2] with{Filegroup=2})}))&&
                    !D.LayoutAfter(r,LayoutSide(after,after.PhysicalLayout with{Units=units.SetItem(2,units[2] with{Container=prior.Heap.PartitionId})}))&&
                    !D.LayoutAfter(r,LayoutSide(after,after.PhysicalLayout with{Units=units.Add(new(400,3,prior.Heap.HobtId,1))})),
                    "direct MAX tighten only one new type3 in original HOBT and filegroup, original IN_ROW and LOB exact "+c.Type);
                Check(!D.Same(after,LayoutSide(after,after.PhysicalLayout with{Units=units.SetItem(2,units[2] with{Id=400})}))&&
                    !D.Same(b,after)&&D.Bind(report,selection,proposal,a,LayoutSide(b,after.PhysicalLayout)) is null,
                    "direct commit binds actual newly allocated ID, rollback original exact; preexisting overflow cannot enter this reviewed addition "+c.Type);
            }
            else Check(!D.LayoutAfter(r,LayoutSide(after,after.PhysicalLayout with{Units=units.Add(new(400,3,prior.Heap.HobtId,1))})),
                "direct relax and non-MAX reject extra physical allocation "+c.Type);
            // The closed normal Web route takes precedence over any
            // broad but unproved finite/MAX direct recognizer. An ordinary
            // detached or relabelled plan never creates a writer handle.
            var state=SqlServerAdapter.CatalogOnly(src,dst,"Server=fixture-src;Database=dbcmp","Server=fixture-dst;Database=dbcmp",a.Graph.Physical,b.Graph.Physical);
            var routed=state.Report;var req=new SelectionRequest(routed.SourceFingerprint,routed.TargetFingerprint,[column.Id],SourceEndpoint:routed.SourceEndpoint,TargetEndpoint:routed.TargetEndpoint);
            var delta=routed.Differences.Single(x=>x.Key==column);
            var plan=SqlServerAdapter.PlanCatalog(state,req);
            Check(delta.SelectionGranularity==SqlServerAdditionalDirectNullReview.DraftLabel&&plan.Script.Contains(proposal.Sql,StringComparison.Ordinal)&&plan.Script.Contains("Application-only review",StringComparison.Ordinal)&&plan.Warnings.Any(x=>x.Contains("ROW_OVERFLOW",StringComparison.Ordinal))==proposal.PhysicalEffectRequired&&
                SqlServerAdditionalDirectNullReview.IsScope(plan)&&SqlServerNativeNullabilityReview.IsScope(plan)&&SqlServerNativeNullabilityReview.OwnsSelection(plan,routed)&&
                !SqlServerNativeFillReview.OwnsSelection(plan,routed)&&SqlServerNativeNullabilityReview.Prepare(plan,routed)is null,
                "additional direct Web route owns exact guarded draft, not legacy or historical fill "+c.Type);
            var forged=plan with{Changes=plan.Changes.Select(x=>x with{SelectionGranularity=SqlServerAdditionalDirectNullReview.ApplyLabel}).ToImmutableArray()};
            var relabelled=plan with{Changes=plan.Changes.Select(x=>x with{SelectionGranularity=null}).ToImmutableArray()};
            var detached=SqlServerNativeNullabilityExecution.Additional(new(forged,r!));
            Check(SqlServerAdditionalDirectNullReview.WebQualified(proposal)==!proposal.Before.IsMax&&detached.PhysicalEffectRequired==proposal.PhysicalEffectRequired&&!detached.Admitted&&!detached.MatchesPlan(forged)&&SqlServerNativeNullabilityReview.Prepare(forged,routed)is null&&
                SqlServerNativeNullabilityReview.OwnsSelection(relabelled,routed)&&SqlServerNativeNullabilityReview.Prepare(relabelled,routed)is null,
                "closed opaque Web admission cannot be bypassed by detached candidate or relabelled generic plan "+c.Type);
            Check(D.Bind(report,selection,proposal,a,b with{SelectedNulls=1})is null&&D.Bind(report,selection with{TargetFingerprint="stale"},proposal,a,b)is null&&
                !D.Post(r!,after with{Layout=ModelJson.Hash("changed")})&&!D.Post(r!,after with{Security=ModelJson.Hash("changed")})&&!D.Post(r!,after with{Counters=ModelJson.Hash("changed")})&&
                !D.Post(r!,after with{Graph=after.Graph with{Native=after.Graph.Native with{Partitions=[new(0,1,999,999,0)]}}})&&!D.Post(r!,after with{Rows=N.CanonicalRows(new IReadOnlyList<byte[]?>[]{new byte[]?[]{new byte[8],[0]}},2)!}),
                "NULL incompatible, stale review, data, physical or ACL/counter changes rejected "+c.Type);
            Check(D.PostFailure(r!,after with{Layout=ModelJson.Hash("changed")})=="allocation_layout"&&D.PostFailure(r!,after with{Security=ModelJson.Hash("changed")})=="permissions"&&D.PostFailure(r!,after with{Counters=ModelJson.Hash("changed")})=="counters","fixed direct postcondition diagnostic categories, no evidence content "+c.Type);
        }
        Check(!D.NativeGatePassed,"additional direct native gate stays closed");Console.WriteLine("Total: "+n);return 0;
    }
}
