using System.Collections.Immutable;
using System.Text.Json.Nodes;
using DbCompare.Core;
using DbCompare.SqlServer;
using static DbCompare.SqlServer.SqlServerAdditionalExistingDefaultFill;
using N=DbCompare.SqlServer.SqlServerAdditionalDefaultNative;
using A=DbCompare.SqlServer.SqlServerAdditionalScalar;

internal static class AdditionalFillNativeOffline
{
    internal static int Run()
    {
        int n=0;
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);n++;}
        var table=new ObjectKey(ObjectKind.Table,"dbo","items");var schema=new ObjectKey(ObjectKind.Schema,"dbo","dbo");
        var seed=new ObjectKey(ObjectKind.Column,"dbo","seed",table.Name);var column=new ObjectKey(ObjectKind.Column,"dbo","n",table.Name);
        var constraint=new ObjectKey(ObjectKind.Constraint,"dbo","DF_items",table.Name);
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

        CatalogSnapshot Source(string type,int bytes,int precision,int scale,bool required,string expression,string? collation=null)
        {
            var c=Column(column,2,type,bytes,precision,scale,!required,collation,expression);
            var d=new JsonObject{["name"]=constraint.Name,["type_desc"]="DEFAULT_CONSTRAINT",["constraintColumn"]=column.Name,["definition"]=expression};
            return Snap(ns,oldObject,Obj(table,Parent([old,c],d).ToJsonString()),Obj(column,c.ToJsonString(),table.Id),Obj(constraint,d.ToJsonString(),table.Id));
        }


        var cases=new (string Type,int Bytes,int Precision,int Scale,string Literal,string? Collation,A.Kind Kind)[]
        {
            ("real",4,24,0,"((-1.25))",null,A.Kind.Real),("float",8,53,0,"((9007199254740992))",null,A.Kind.Float53),
            ("money",8,19,4,"((-922337203685477.5808))",null,A.Kind.Money),("smallmoney",4,10,4,"((214748.3647))",null,A.Kind.SmallMoney),
            ("datetime",8,23,3,"('1753-01-01T00:00:00.010')",null,A.Kind.DateTime),("smalldatetime",4,16,0,"('2079-06-06T23:59:00')",null,A.Kind.SmallDateTime),
            ("varchar",-1,0,0,"('ASCII '') ')",coll,A.Kind.VarCharMax),("nvarchar",-1,0,0,"(N'Å漢𝄞 ')",coll,A.Kind.NVarCharMax),
            ("varbinary",-1,0,0,"(0x00AF)",null,A.Kind.VarBinaryMax)
        };
        foreach(var c in cases)
        {
            var source=Source(c.Type,c.Bytes,c.Precision,c.Scale,true,c.Literal,c.Collation);
            var target=Source(c.Type,c.Bytes,c.Precision,c.Scale,false,c.Literal,c.Collation);
            var p=Analyze(source,target,column);
            Check(p is {CanApply:false}&&p.Before.Literal.Shape.Kind==c.Kind&&p.Before.Literal.Shape.Nullable&&!p.After.Literal.Shape.Nullable&&
                p.Update=="UPDATE [dbo].[items] SET [n] = DEFAULT WHERE [n] IS NULL;"&&p.Tighten.EndsWith(" NOT NULL;",StringComparison.Ordinal)&&
                p.ExpectedTarget.Fingerprint==source.Fingerprint,"exact existing additional native historical fill "+c.Type);
            Check(Analyze(target,source,column)is null&&Analyze(source,source,column)is null,"no relax or already-required fill "+c.Type);
        }
        bool Refused(string type,int bytes,int precision,int scale,string text,string? collation=null)=>
            Analyze(Source(type,bytes,precision,scale,true,text,collation),Source(type,bytes,precision,scale,false,text,collation),column)is null;
        Check(Refused("real",4,24,0,"(0.1)")&&Refused("float",8,53,0,"(9007199254740993)")&&
            Refused("money",8,19,4,"(ABS(-7))")&&Refused("smalldatetime",4,16,0,"('2024-01-01T00:00:01')"),
            "rounded or arbitrary additional DEFAULT cannot enter fill");
        Check(Refused("nvarchar",-1,0,0,"(NULL)",coll)&&Refused("int",4,10,0,"((7))")&&
            Refused("varchar",-1,0,0,"('漢')",coll),"NULL and unqualified cross-family/default inputs refused");
        var src=Source("nvarchar",-1,0,0,true,"(N'Å漢𝄞 ')",coll);
        var dst=Source("nvarchar",-1,0,0,false,"(N'Å漢𝄞 ')",coll);
        var p0=Analyze(src,dst,column)!;
        Check(Analyze(src,Source("nvarchar",-1,0,0,false,"(N'x')",coll),column)is null&&
            Analyze(src,Source("nvarchar",-1,0,0,false,"(N'Å漢𝄞 ')", "Latin1_General_100_BIN2"),column)is null,
            "exact existing DEFAULT and collation remain unchanged");
        Check(Analyze(src,Snap(dst.Objects.Append(Obj(new(ObjectKind.View,"dbo","consumer"),"external",table.Id)).ToArray()),column)is null,
            "incident dependency cannot enter independent heap fill");
        var cellKeep=A.Cell.Raw(2,[0x41,0]);
        Side Observe(CatalogSnapshot catalog,bool source,bool post)
        {
            int tid=source?101:202;int def=source?303:304;
            string original="2027-01-01T00:00:00";
            var phys=new DropObservation(new(source?"src":"dst","dbcmp",5,source?"172.18.0.2":"172.18.0.3",1433),true,
                ImmutableDictionary<string,DropPhysicalObject>.Empty.Add(table.Id,new(table,1,tid,"U",!source&&post?"2027-01-01T00:00:01":original)));
            var stats=new SqlServerWideningStatistics.Observation(tid,"dbo",table.Name,[new(null,null,null,null,null,null,null)]);
            var shape=new SqlServerAddNullableDefaultEvidence.Shape(tid,1,original,1,2,def,original,"(N'Å漢𝄞 ')");
            var bound=new SqlServerAddNullableDefaultEvidence.Bound(catalog,phys,stats,shape);
            var lit=source||post?p0.After.Literal:p0.Before.Literal;
            var native=new A.NativeMetadata(16,2,231,231,-1,0,0,lit.Shape.Nullable,coll,1252);
            var added=A.Bind(lit.Shape,native,lit.Representation,ModelJson.Hash("sql_additional_default_native_rows_v1"))!;
            ImmutableArray<N.NativeColumn> cols=[new(1,"seed",127,127,8,19,0,false,null,null,0),new(2,"n",231,231,-1,0,0,lit.Shape.Nullable,coll,1252,def)];
            ImmutableArray<N.Row> rows=source?[new(100,cellKeep),new(101,p0.After.Literal.Value)]:
                post?[new(-7,p0.Before.Literal.Value),new(-7,p0.Before.Literal.Value),new(9,cellKeep),new(9,cellKeep)]:
                [new(-7,A.Cell.Null),new(-7,A.Cell.Null),new(9,cellKeep),new(9,cellKeep)];
            var witness=N.CaptureRows(rows,added)!;
            var layout=new Layout(new(0,1,150,151,0),post?[new(199,1,151,1),new(200,2,150,1),new(300,3,151,1)]:[new(199,1,151,1),new(200,2,150,1)]);
            return new(new(bound,2,cols,ModelJson.Hash("acl"),ModelJson.Hash("counters"),added,witness,rows),
                new(def,tid,2,constraint.Name,"(N'Å漢𝄞 ')",original,original),layout.Digest,layout,ModelJson.Hash("unrelated layouts"),ModelJson.Hash("unrelated stats"));
        }
        var a=Observe(src,true,false);var b=Observe(dst,false,false);var expected=Observe(p0.ExpectedTarget,false,true);
        var report=new ComparisonReport(Engine.SqlServer,src,dst,[new(column.Id,column,ChangeAction.Change,"raw","prior",false,null,[],[])],[],
            SourceEndpoint:new("src","dbcmp"),TargetEndpoint:new("dst","dbcmp"));
        var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[column.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
        var review=Bind(report,request,p0,a,b);
        Check(review is {CanApply:false,Effect.NullCount:2,Effect.Rows:4}&&review.Effect.Tightened==expected.Native.RowsWitness,
            "exact duplicate rows, selected NULL count and expected historical effect bound");
        Check(review!.Effect.Physical is {Kind:OverflowEffect,Filegroup:1}&&review.Effect.Physical.OriginalLayoutSha256==b.LayoutSha256,
            "MAX physical effect binds exact original allocation layout and filegroup into reviewed digest");
        Side LayoutSide(Side side,Layout physical)=>side with{PhysicalLayout=physical,LayoutSha256=physical.Digest};
        var shape=expected.PhysicalLayout;var units=shape.Units;
        Check(LayoutAfter(review,expected)&&!LayoutAfter(review,LayoutSide(expected,b.PhysicalLayout))&&
            !LayoutAfter(review,LayoutSide(expected,shape with{Units=units.SetItem(0,units[0] with{Id=198})}))&&
            !LayoutAfter(review,LayoutSide(expected,shape with{Units=units.SetItem(1,units[1] with{Id=201})}))&&
            !LayoutAfter(review,LayoutSide(expected,shape with{Units=units.SetItem(2,units[2] with{Filegroup=2})}))&&
            !LayoutAfter(review,LayoutSide(expected,shape with{Units=units.SetItem(2,units[2] with{Container=150})}))&&
            !LayoutAfter(review,LayoutSide(expected,shape with{Units=units.Add(new(301,3,151,1))}))&&
            !LayoutAfter(review,expected with{UnrelatedLayoutSha256=ModelJson.Hash("changed unrelated layout")})&&
            !LayoutAfter(review,expected with{UnrelatedStatisticsSha256=ModelJson.Hash("changed unrelated statistic")}),
            "only one new ROW_OVERFLOW in original HOBT and filegroup, exact prior IN_ROW and LOB and unrelated allocations");
        Check(!Same(expected,LayoutSide(expected,shape with{Units=units.SetItem(2,units[2] with{Id=301})}))&&
            !Same(b,expected)&&Bind(report,request,p0,a,LayoutSide(b,shape)) is null,
            "commit readback must match actual newly allocated ID, rollback exact original IDs; no preexisting overflow in reviewed effect");
        var finite=Analyze(Source("real",4,24,0,true,"(-1.25)"),Source("real",4,24,0,true,"(-1.25)"),column);
        Check(finite is null,"non-MAX no-op never enters fill");
        var finiteProposal=Analyze(Source("real",4,24,0,true,"(-1.25)"),Source("real",4,24,0,false,"(-1.25)"),column)!;
        var finiteReview=new Review(finiteProposal,a,b,review.Effect with{Physical=null},review.Digest);
        Check(LayoutAfter(finiteReview,b)&&!LayoutAfter(finiteReview,expected)&&
            Accepts(finiteReview,new(finiteReview.Digest,2,true,true,true,true))&&!Accepts(finiteReview,new(finiteReview.Digest,2,true,true,true,true,true)),
            "non-MAX strictly unchanged allocation layout and no physical consent");
        var filled=Filled(p0,b.Native.Rows);Check(filled[2]==b.Native.Rows[2]&&filled[3]==b.Native.Rows[3]&&
            N.CaptureRows(filled,a.Native.Added)==expected.Native.RowsWitness,"historical fill changes only NULL cells and preserves tuple pairing");
        var consent=new Approval(review!.Digest,2,true,true,true,true,true);
        Check(Accepts(review,consent)&&!Accepts(review,consent with{NullCount=3})&&!Accepts(review,consent with{HistoricalEffectConfirmed=false})&&
            !Accepts(review,consent with{PhysicalEffectConfirmed=false})&&!Accepts(review,consent with{BackupConfirmed=false})&&!Accepts(review,consent with{Digest="wrong"}),"explicit exact historical consent including backup/maintenance");
        Check(Post(review,expected)&&!Post(review,expected with{Association=expected.Association with{DefaultId=999}})&&
            !Post(review,expected with{LayoutSha256=ModelJson.Hash("new layout")})&&
            !Post(review,expected with{Native=expected.Native with{Rows=expected.Native.Rows.SetItem(3,new(9,p0.After.Literal.Value))}})&&
            !Post(review,expected with{Native=expected.Native with{SecuritySha256=ModelJson.Hash("permission changed")}}),
            "exact postconditions preserve default association, heap identity, non-NULL data and raw ACL");
        Check(Bind(report,request,p0,a,b with{Native=b.Native with{Rows=[new(-7,A.Cell.Null)]}})is null&&
            Bind(report,request with{TargetFingerprint="stale"},p0,a,b)is null&&
            Bind(report,request,p0 with{Before=p0.Before with{Literal=p0.Before.Literal with{Value=cellKeep}}},a,b)is null,
            "forged literal/stale rows or catalog cannot bind historical effect");
        Check(Same(b,b)&&!Same(b,b with{LayoutSha256=ModelJson.Hash("replacement")}),"rollback verifies exact native layout and rows");
        var oldStats=b.Native.Bound.Statistics;
        var auto=oldStats with{Rows=[new(2,"_WA_Sys_n",true,false,1,2,"n",false,false,false)]};
        var another=auto with{Rows=[auto.Rows[0] with{StatisticsId=3,StatisticsName="different"}]};
        var unrelatedStats=auto with{Rows=[auto.Rows[0] with{ColumnId=1,ColumnName="seed"}]};
        var userStats=auto with{Rows=[auto.Rows[0] with{UserCreated=true,AutoCreated=false}]};
        var filtered=auto with{Rows=[auto.Rows[0] with{HasFilter=true}]};
        var unknown=auto with{Rows=[auto.Rows[0] with{NoRecompute=null}]};
        var index=auto with{Rows=[auto.Rows[0] with{IndexBacked=true}]};
        Check(SqlServerAdditionalFillStatistics.Valid(oldStats,table,column)&&SqlServerAdditionalFillStatistics.Valid(auto,table,column)&&
            !SqlServerAdditionalFillStatistics.Valid(unrelatedStats,table,column)&&!SqlServerAdditionalFillStatistics.Valid(userStats,table,column)&&
            !SqlServerAdditionalFillStatistics.Valid(filtered,table,column)&&!SqlServerAdditionalFillStatistics.Valid(unknown,table,column)&&
            !SqlServerAdditionalFillStatistics.Valid(index,table,column)&&!SqlServerAdditionalFillStatistics.Valid(auto with{Rows=[auto.Rows[0],another.Rows[0]]},table,column),
            "only complete automatic selected-column statistic on independent heap admitted for closed fill");
        Check(SqlServerAdditionalFillStatistics.Updated(oldStats,auto,table,column)&&!SqlServerAdditionalFillStatistics.Updated(auto,another,table,column)&&
            !SqlServerAdditionalFillStatistics.Updated(auto,oldStats,table,column)&&SqlServerAdditionalFillStatistics.Tightened(auto,oldStats,table,column)&&
            !SqlServerAdditionalFillStatistics.Tightened(oldStats,auto,table,column)&&SqlServerAdditionalFillStatistics.RolledBack(oldStats,auto,oldStats,table,column)&&
            SqlServerAdditionalFillStatistics.RolledBack(oldStats,auto,auto,table,column)&&!SqlServerAdditionalFillStatistics.RolledBack(oldStats,auto,another,table,column),
            "only exact observed selected automatic-statistic transition and rollback residue accepted");
        var changedStats=b with{Native=b.Native with{Bound=b.Native.Bound with{Statistics=auto}}};
        var fresh=Bind(report,request,p0,a,changedStats);
        Check(fresh is not null&&fresh.Digest!=review.Digest&&FreshAfterRollback(review,fresh)&&!Same(b,changedStats)&&
            !N.ValidObservedSide(changedStats.Native,p0.Before,true)&&N.ValidObservedSide(changedStats.Native,p0.Before,true,additionalFill:true),
            "fresh review binds exact new statistic; append DEFAULT observation remains stats-free");
        var candidate=SqlServerNativeFillReview.Describe(report,column);
        Check(candidate is {Additional:not null,Admitted:true}&&candidate.Column==column&&candidate.Table==table&&candidate.Update==p0.Update&&candidate.Tighten==p0.Tighten,
            "ordinary Web dispatcher recognizes native-proven additional fill, opaque review still required");
        var promoted=SqlServerNativeFillReview.Promote(report);
        var plan=SqlServerNativeFillReview.Plan(promoted,request);
        Check(SqlServerNativeFillReview.IsScope(plan)&&SqlServerNativeFillReview.Prepare(plan,promoted)is null&&
            plan.Warnings.Contains(OverflowWarning)&&!plan.Script.Split('\n').Any(line=>line.TrimStart().StartsWith("UPDATE",StringComparison.Ordinal)),
            "closed Web draft cannot dispatch writes or provide an executable script");
        Check(PostFailure(review,expected with{LayoutSha256=ModelJson.Hash("changed layout")})=="allocation_layout"&&
            PostFailure(review,expected with{Association=expected.Association with{DefaultId=42}})=="default_association"&&
            PostFailure(review,expected with{Native=expected.Native with{SecuritySha256=ModelJson.Hash("changed ACL")}})=="permissions"&&
            PostFailure(review,expected with{Native=expected.Native with{CountersSha256=ModelJson.Hash("changed counter")}})=="counters",
            "fixed post-ALTER diagnostics distinguish layout, DEFAULT, ACL and counters without evidence content");
        Check(BeforeFailure(b,b with{LayoutSha256=ModelJson.Hash("changed layout")},table,column,true,true)=="allocation_layout"&&
            BeforeFailure(b,b with{Native=b.Native with{SecuritySha256=ModelJson.Hash("changed ACL")}},table,column,true,true)=="permissions"&&
            BeforeFailure(b,b with{Native=b.Native with{RowsWitness=b.Native.RowsWitness with{Digest=ModelJson.Hash("changed rows")}}},table,column,false,false)=="complete_rows",
            "fixed before/update diagnostics distinguish layout, ACL and exact complete row data");
        Check(!NativeGatePassed&&WebQualified(p0),"closed native qualifier and independent native-proven Web family admission");
        Console.WriteLine("Total: "+n);return 0;
    }
}
