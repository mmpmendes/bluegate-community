using System.Collections.Immutable;
using System.Text.Json.Nodes;
using DbCompare.Core;
using DbCompare.SqlServer;

internal static class SqlServerAppendNullableColumnsOffline
{
    static readonly ObjectKey Table=new(ObjectKind.Table,"dbo","bg_append_test");
    static readonly ObjectKey Schema=new(ObjectKind.Schema,"dbo","dbo");
    static CatalogObject Col(string name,int ordinal,string type="int",bool nullable=true,int bytes=4,int precision=10,int scale=0,string? collation=null,
        bool identity=false,string? seed=null,string? increment=null,string? def=null)
    {
        var j=new JsonObject{["name"]=name,["ordinal"]=ordinal,["typeName"]=type,["typeSchema"]="sys",["max_length"]=bytes,["precision"]=precision,["scale"]=scale,
            ["is_nullable"]=nullable,["collation_name"]=collation,["is_identity"]=identity,["identitySeed"]=seed,["identityIncrement"]=increment,
            ["identityNotForReplication"]=identity?false:null,["defaultDefinition"]=def,["computedDefinition"]=null,["is_persisted"]=null,["encryption_type"]=null,
            ["generated_always_type"]=0,["xml_collection_id"]=0,["is_ansi_padded"]=type is "varchar" or "nvarchar" or "char" or "nchar" or "binary" or "varbinary"};
        foreach(var f in new[]{"has_bound_rule","has_legacy_default","is_computed","is_sparse","is_hidden","is_rowguidcol","is_filestream","is_column_set","is_masked","is_sensitive","has_user_statistics"})j[f]=false;
        return new(new(ObjectKind.Column,"dbo",name,Table.Name),j.ToJsonString(),true,null,[Table.Id]);
    }
    static CatalogObject C(string name,string type)=>new(new(ObjectKind.Constraint,"dbo",name,Table.Name),new JsonObject
        {["name"]=name,["type_desc"]=type,["definition"]=null}.ToJsonString(),true,null,[Table.Id]);
    static CatalogObject Ix(string name,string col,bool pk=false)
    {
        var j=new JsonObject{["name"]=name,["type_desc"]="NONCLUSTERED",["is_unique"]=pk,["is_primary_key"]=pk,["is_unique_constraint"]=false,
            ["is_disabled"]=false,["has_filter"]=false,["filter_definition"]=null,["is_hypothetical"]=false,["is_padded"]=false,["fill_factor"]=0,
            ["serverDefaultFillFactor"]=0,["ignore_dup_key"]=false,["allow_row_locks"]=true,["allow_page_locks"]=true,["optimize_for_sequential_key"]=false,
            ["stats_no_recompute"]=false,["stats_incremental"]=false,["defaultFilegroup"]="PRIMARY",["partitionCount"]=1,["compressed"]=false,
            ["columns"]=new JsonArray(new JsonObject{["name"]=col,["key_ordinal"]=1,["partition_ordinal"]=0,["is_included_column"]=false,["is_descending_key"]=false})};
        return new(new(ObjectKind.Index,"dbo",name,Table.Name),j.ToJsonString(),true,null,[Table.Id]);
    }
    static CatalogSnapshot Snap(CatalogObject[] cols,CatalogObject[]? components=null,string permissions="[]",bool marker=true)
    {
        components??=[];
        var parent=new JsonObject{["objectType"]="USER_TABLE",["databaseCollation"]="SQL_Latin1_General_CP1_CI_AS",["defaultTableFilegroup"]="PRIMARY",
            ["serverDefaultFillFactor"]=0,["temporal_type"]=0,["ledger_type"]=0,["text_in_row_limit"]=0,["uses_ansi_nulls"]=true,
            ["lock_escalation_desc"]="TABLE",["durability"]=0,["columns"]=new JsonArray(cols.Select(c=>JsonNode.Parse(c.Definition)).ToArray()),
            ["children"]=components.Any(c=>c.Key.Kind==ObjectKind.Constraint)?new JsonArray(components.Where(c=>c.Key.Kind==ObjectKind.Constraint).Select(c=>JsonNode.Parse(c.Definition)).ToArray()):null,
            ["indexes"]=components.Any(c=>c.Key.Kind==ObjectKind.Index)?new JsonArray(components.Where(c=>c.Key.Kind==ObjectKind.Index).Select(c=>JsonNode.Parse(c.Definition)).ToArray()):null};
        foreach(var f in new[]{"is_replicated","is_merge_published","is_sync_tran_subscribed","has_replication_filter","is_tracked_by_cdc","has_change_tracking","has_fulltext_index","has_extended_properties","large_value_types_out_of_row","is_remote_data_archive_enabled","has_explicit_owner","has_security_policy","is_memory_optimized","is_filetable","is_external","is_node","is_edge","is_dropped_ledger_table"})parent[f]=false;
        var coverage=new List<string>{"SQL Server catalog major version: 16",SqlServerEmptySchemaApply.DboPrincipalEvidence,SqlServerExtendedTableExport.ContextPrefix+
            new JsonObject{["databaseCollation"]="SQL_Latin1_General_CP1_CI_AS",["defaultTableFilegroup"]="PRIMARY",["serverDefaultFillFactor"]=0,["compatibilityLevel"]=160}.ToJsonString()};
        if(marker)coverage.Add(SqlServerSimpleIndexApply.UniqueTableEvidence(Table));
        return CatalogSnapshot.Create(Engine.SqlServer,[new(Table,parent.ToJsonString(),true,null,[]),new(Schema,"{\"owner\":\"dbo\"}",true,null,[]),
            new(new(ObjectKind.Permission,"dbo","database_permissions"),permissions,false,"inventory",[]),..cols,..components],coverage);
    }
    static DropObservation Physical(string server,string addr,int objectId=100,string modified="2026-01-01T00:00:00.000")=>
        new(new(server,"dbcmp",5,addr,1433),true,ImmutableDictionary<string,DropPhysicalObject>.Empty
            .Add(Schema.Id,new(Schema,1,0,"SCHEMA",null)).Add(Table.Id,new(Table,1,objectId,"U",modified)));
    static CatalogObject Change(CatalogObject c,Action<JsonObject> edit)
    {var j=JsonNode.Parse(c.Definition)!.AsObject();edit(j);return c with{Definition=j.ToJsonString()};}
    internal static int Run()
    {
        int checks=0;
        void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);checks++;Console.WriteLine("PASS "+label);}
        var left=Physical("src","10.0.0.2",101);var right=Physical("dst","10.0.0.3");
        SqlServerAppendNullableColumns.Scope? Describe(CatalogSnapshot a,CatalogSnapshot b,params CatalogObject[] selected)=>
            SqlServerAppendNullableColumns.Describe(a,b,Table,selected.Select(c=>c.Id).ToImmutableArray(),left,right);
        var id=Col("id",1,"bigint",false,8,19,identity:true,seed:"10",increment:"1");
        var n=Col("n",2);
        var tail=Col("tail",3);
        var unicode=Col("tail_unicode",4,"nvarchar",true,34,0,0,"Latin1_General_100_CI_AS_SC");
        var binary=Col("tail_bytes",5,"varbinary",true,12,0);
        var dc=Col("tail_decimal",6,"decimal",true,9,18,4);
        var dt=Col("tail_offset",7,"datetimeoffset",true,9,30,3);
        var guid=Col("tail_guid",8,"uniqueidentifier",true,16,0);
        var bit=Col("tail_bit",9,"bit",true,1,1);
        var components=new[]{C("pk_old","PRIMARY_KEY_CONSTRAINT"),Ix("pk_old","id",true),Ix("ix_n","n")};
        var before=Snap([id,n],components);var source=Snap([id,n,tail,unicode,binary,dc,dt,guid,bit],components);
        var one=Describe(source,before,tail);var multiple=Describe(source,before,bit,tail,dc,unicode,binary,dt,guid);
        Check(one is {Proposal.CanApply:false}&&one.Proposal.Added.Select(c=>c.Key).SequenceEqual([tail.Key])&&
            one.Proposal.ExpectedTarget.Fingerprint==Snap([id,n,tail],components).Fingerprint,"closed exact single prefix append despite additional source suffix");
        Check(multiple is {Proposal.CanApply:false}&&multiple.Proposal.Added.Length==7&&multiple.Proposal.Added.Select(c=>c.Ordinal).SequenceEqual(Enumerable.Range(3,7))&&
            multiple.Proposal.ExpectedTarget.Fingerprint==source.Fingerprint&&SqlServerAppendNullableColumns.NativeGatePassed&&!multiple.Proposal.CanApply,"admitted native scope still requires an opaque review; pure multi-column proposal preserves old identity/index graph");
        Check(multiple!.Proposal.Sql.Contains("[tail_unicode] nvarchar(17) COLLATE Latin1_General_100_CI_AS_SC NULL")&&
            multiple.Proposal.Sql.Contains("[tail_bytes] varbinary(12) NULL")&&multiple.Proposal.Sql.Contains("[tail_decimal] decimal(18,4) NULL")&&
            multiple.Proposal.Sql.Contains("[tail_offset] datetimeoffset(3) NULL")&&multiple.Proposal.Sql.Contains("[tail_guid] uniqueidentifier NULL")&&
            multiple.Proposal.Sql.Contains("[tail_bit] bit NULL")&&!multiple.Proposal.Sql.Contains("IDENTITY"),"exact finite native scalar DDL, no copying identity declaration or values");
        Check(Describe(source,before,unicode) is null&&Describe(source,before,tail,binary) is null&&Describe(source,before,tail,tail) is null,
            "skipped first suffix, gapped selection and duplicated selection rejected");
        CatalogSnapshot RawUnicode(CatalogSnapshot snap)=>CatalogSnapshot.Create(snap.Engine,snap.Objects.Select(o=>o.Key==Table?
            o with{Definition=o.Definition.Replace("\\u0027","'",StringComparison.Ordinal).Replace("\\u00C5","Å",StringComparison.Ordinal).Replace("\\u6F22","漢",StringComparison.Ordinal)}:o),snap.CoverageLimits);
        var oldText=Col("old_Å",1,"nvarchar",true,16,0,0,"Latin1_General_100_CI_AS_SC",def:"(N'Å漢 ')");
        var oldDefault=Change(C("df_Å","DEFAULT_CONSTRAINT"),j=>{j["constraintColumn"]=oldText.Key.Name;j["definition"]="(N'Å漢 ')";});
        var rawBefore=RawUnicode(Snap([oldText],[oldDefault]));var rawNew=Col("tail_漢",2);var rawLater=Col("tail_later",3);
        var rawSource=RawUnicode(Snap([oldText,rawNew,rawLater],[oldDefault]));var rawExpected=RawUnicode(Snap([oldText,rawNew],[oldDefault]));
        var rawFinite=Describe(rawSource,rawBefore,rawNew);
        Check(rawFinite is not null&&rawFinite.Proposal.ExpectedTarget.Fingerprint==rawExpected.Fingerprint&&
            rawFinite.Proposal.ExpectedSelected[0].Definition.Contains("N'Å漢 '")&&rawFinite.Proposal.ExpectedSelected[0].Definition.Contains("tail_漢")&&
            !rawFinite.Proposal.ExpectedSelected[0].Definition.Contains("tail_later"),
            "plain finite nullable native projection preserves old named DEFAULT and selected Unicode identifier raw JSON bytes");
        var rawReq=Change(rawNew,j=>j["is_nullable"]=false);var rawReqSource=RawUnicode(Snap([oldText,rawReq],[oldDefault]));
        Check(SqlServerAppendNullableColumns.ProjectRequiredEmpty(rawReqSource,rawBefore,Table,[rawReq.Id]) is {} rawRequired&&
            rawRequired.ExpectedTarget.Fingerprint==rawReqSource.Fingerprint,"finite required-empty projection preserves native raw JSON without changing deliberate empty gate");
        Check(SqlServerAppendNullableColumns.ProjectRawColumns(rawSource.Objects.Single(x=>x.Key==Table).Definition,rawBefore.Objects.Single(x=>x.Key==Table).Definition,2,1) is null&&
            SqlServerAppendNullableColumns.ProjectRawColumns(rawSource.Objects.Single(x=>x.Key==Table).Definition,rawBefore.Objects.Single(x=>x.Key==Table).Definition,1,3) is null,
            "raw column projection rejects changed old width or unavailable selected suffix");

        var middle=Col("middle",2);var moved=Change(n,j=>j["ordinal"]=3);
        Check(Describe(Snap([id,middle,moved],components),before,middle) is null,"middle insertion not represented as equivalent append");
        Check(Describe(Snap([id,n,Change(tail,j=>j["ordinal"]=4)],components),before,tail) is null,"native source ordinal gap rejected");
        Check(Describe(Snap([Change(id,j=>j["identitySeed"]="11"),n,tail],components),before,tail) is null,"unselected identity metadata mismatch rejected");
        Check(Describe(Snap([id,n,tail],[components[0],components[1],Change(components[2],j=>j["fill_factor"]=20)]),before,tail) is null,
            "unselected old index metadata drift rejected");
        Check(Describe(Snap([id,n,tail],[..components,C("fk_new","FOREIGN_KEY_CONSTRAINT")]),Snap([id,n],[..components,C("fk_new","FOREIGN_KEY_CONSTRAINT")]),tail) is null,
            "foreign metadata rejected even if definitions appear identical");
        Check(Describe(source,Snap([id,n],components,"[{\"class_desc\":\"SCHEMA\",\"objectName\":\"dbo\"}]"),tail) is null&&
            Describe(source,Snap([id,n],components,marker:false),tail) is null,"schema ACL or missing independence marker rejected");
        foreach(var bad in new[]{Change(tail,j=>j["defaultDefinition"]="((7))"),Change(tail,j=>j["is_nullable"]=false),
            Change(tail,j=>j["is_sparse"]=true),Change(tail,j=>j.Remove("identitySeed")),Change(tail,j=>j["typeSchema"]="custom"),
            Change(unicode,j=>j["max_length"]=33),Change(dc,j=>j["max_length"]=8),Change(dt,j=>j["precision"]=31)})
            Check(Describe(Snap([id,n,Change(bad,j=>j["ordinal"]=3)],components),before,bad) is null,"nonplain column or invalid native length/precision/scale rejected");
        var required=new[]{tail,unicode,binary,dc,dt,guid,bit}.Select(c=>Change(c,j=>j["is_nullable"]=false)).ToArray();
        var requiredSource=Snap([id,n,..required],components);
        var requiredScope=SqlServerRequiredEmptyAppend.Describe(requiredSource,before,Table,required.Select(c=>c.Id).ToImmutableArray(),left,right);
        Check(requiredScope is not null&&SqlServerRequiredEmptyAppend.NativeGatePassed&&!requiredScope.Structure.Proposal.CanApply&&
            requiredScope.Structure.Proposal.Added.All(c=>!c.Nullable)&&requiredScope.Structure.Proposal.ExpectedTarget.Fingerprint==requiredSource.Fingerprint&&
            requiredScope.Structure.Proposal.Sql.Contains("nvarchar(17) COLLATE Latin1_General_100_CI_AS_SC NOT NULL")&&
            requiredScope.Structure.Proposal.Sql.Contains("decimal(18,4) NOT NULL")&&
            !requiredScope.Structure.Proposal.Sql.Contains("DEFAULT"),"qualified empty required multi-family suffix, no default/fill or source row copy");
        Check(Describe(requiredSource,before,required) is null&&
            SqlServerRequiredEmptyAppend.Describe(source,before,Table,required.Select(c=>c.Id).ToImmutableArray(),left,right) is null,
            "old nullable and new required-empty recognizers disjoint");
        Check(SqlServerRequiredEmptyAppend.Describe(requiredSource,before,Table,[required[0].Id],left,right) is null&&
            SqlServerRequiredEmptyAppend.Describe(requiredSource,before,Table,required.Select(c=>c.Id).ToImmutableArray(),left,left) is null&&
            SqlServerRequiredEmptyAppend.Describe(Snap([id,n,Change(required[0],j=>j["defaultDefinition"]="((7))")],components),before,Table,[required[0].Id],left,right) is null,
            "partial suffix, same physical database, and explicit default are not required-empty operations");
        Check(SqlServerRequiredEmptyAppend.CompleteEmpty(0)&&!SqlServerRequiredEmptyAppend.CompleteEmpty(1)&&
            !SqlServerRequiredEmptyAppend.CompleteEmpty(null)&&!SqlServerRequiredEmptyAppend.CompleteEmpty(-1)&&!SqlServerRequiredEmptyAppend.CompleteEmpty(long.MaxValue),
            "only observed complete zero row count permits review/locked dispatch");
        var r1=SqlServerAppendNullableColumns.CanonicalRows([new byte[]?[]{[1],null},new byte[]?[]{[1],null},new byte[]?[]{[],[0]}],2);
        var r2=SqlServerAppendNullableColumns.CanonicalRows([new byte[]?[]{[],[0]},new byte[]?[]{[1],null},new byte[]?[]{[1],null}],2);
        var fewer=SqlServerAppendNullableColumns.CanonicalRows([new byte[]?[]{[],[0]},new byte[]?[]{[1],null}],2);
        var different=SqlServerAppendNullableColumns.CanonicalRows([new byte[]?[]{[],null},new byte[]?[]{[1],[0]},new byte[]?[]{[1],null}],2);
        Check(SqlServerAppendNullableColumns.SameRows(r1,r2)&&!SqlServerAppendNullableColumns.SameRows(r1,fewer)&&
            !SqlServerAppendNullableColumns.SameRows(r1,different),"exact whole tuple multiset retains duplicate, NULL, empty bytes and cell association");
        Check(SqlServerAppendNullableColumns.CanonicalRows(Enumerable.Repeat<IReadOnlyList<byte[]?>>(new byte[]?[]{null},10001),1)is null&&
            SqlServerAppendNullableColumns.CanonicalRows([new byte[]?[]{new byte[SqlServerAppendNullableColumns.MaximumBytes]}],1)is null,"bounded full-row witness fails closed on row/byte limit");

        // Pure native-shape controls (not a real native qualification).
        var simpleId=Col("id",1,nullable:false);var newCol=Col("tail",2);
        var a=Snap([simpleId,newCol]);var b=Snap([simpleId]);var simple=Describe(a,b,newCol)!;
        SqlServerAppendNullableColumns.NativeColumn NC(int ordinal,string name,bool nullable)=>new(ordinal,name,56,56,4,10,0,null,nullable,false,0,null,null,null,null);
        SqlServerAppendNullableColumns.NativeTable NT(int tid,int high,params SqlServerAppendNullableColumns.NativeColumn[] cols)=>new(tid,1,"2026-01-01T00:00:00.000",high,1,cols.ToImmutableArray(),[],
            [new(0,null,0,false,false,false,1)],[new(0,1,55,66,0)],[],[]);
        var srcSide=new SqlServerAppendNullableColumns.Side(a,left,NT(101,2,NC(1,"id",false),NC(2,"tail",true)));
        var beforeSide=new SqlServerAppendNullableColumns.Side(b,right,NT(100,1,NC(1,"id",false)));
        var review=new SqlServerAppendNullableColumns.Review(simple,srcSide,beforeSide);
        var post=new SqlServerAppendNullableColumns.Side(simple.Proposal.ExpectedTarget,Physical("dst","10.0.0.3",100,"2026-01-01T00:00:01.000"),NT(100,2,NC(1,"id",false),NC(2,"tail",true)));
        Check(SqlServerAppendNullableColumns.SameReview(review,srcSide,beforeSide)&&SqlServerAppendNullableColumns.MatchesAfter(review,post),"pure native identity/ordinal before and exact projected after predicate");
        Check(!SqlServerAppendNullableColumns.SameReview(review,srcSide,beforeSide with{Native=beforeSide.Native with{MaxColumnId=2}})&&
            !SqlServerAppendNullableColumns.MatchesAfter(review,post with{Native=post.Native with{MaxColumnId=3}}),"dropped trailing native high-water mismatch rejected");
        Check(!SqlServerAppendNullableColumns.MatchesAfter(review,post with{Physical=Physical("dst","10.0.0.3",900),Native=post.Native with{Id=900}})&&
            !SqlServerAppendNullableColumns.MatchesAfter(review,post with{Native=post.Native with{Partitions=[new(0,1,55,99,0)]}}),
            "replacement table or changed heap allocation never accepted as equivalent append");
        // Actual adapter comparison/plan ownership: a recognizably typed
        // logical suffix remains owned even when physical evidence is absent.
        SqlServerAdapter.State State(CatalogSnapshot a,CatalogSnapshot b,bool physical=true)=>
            SqlServerAdapter.CatalogOnly(a,b,"Server=fixture-src;Database=dbcmp","Server=fixture-dst;Database=dbcmp",physical?left:null,physical?right:null);
        SelectionRequest Request(ComparisonReport report,params string[] ids)=>new(report.SourceFingerprint,report.TargetFingerprint,ids.ToImmutableArray(),true,false,report.SourceEndpoint,report.TargetEndpoint);
        bool Blocked(Action action){try{action();return false;}catch(PlanBlockedException){return true;}}
        var requiredState=State(requiredSource,before);
        var requiredIds=required.Select(c=>c.Id).ToArray();
        Check(requiredState.Report.Differences.Where(d=>d.Key.Parent==Table.Name).Count()==required.Length&&
            requiredState.Report.Differences.Where(d=>d.Key.Parent==Table.Name).All(d=>d.ExportSupported&&d.SelectionGranularity==SqlServerRequiredEmptyAppendReview.DraftLabel)&&
            !requiredState.Report.Differences.Any(d=>d.Key==Table),"actual adapter owns exact required suffix without DEFAULT; independent route only");
        var requiredPlan=SqlServerAdapter.PlanCatalog(requiredState,Request(requiredState.Report,requiredIds.Reverse().ToArray()));
        Check(requiredPlan.Changes.Length==required.Length&&requiredPlan.Changes.All(c=>c.SelectionGranularity==SqlServerRequiredEmptyAppendReview.DraftLabel)&&
            requiredPlan.Script.Contains("Application-only review")&&requiredPlan.Script.Contains(requiredScope!.Structure.Proposal.Sql)&&
            requiredPlan.Warnings.Any(w=>w.Contains("genuinely empty"))&&SqlServerRequiredEmptyAppendReview.Prepare(requiredPlan,requiredState.Report)is null,
            "exact grouped required SQL guarded, target emptiness explained, unqualified draft cannot apply");
        Check(Blocked(()=>SqlServerAdapter.PlanCatalog(requiredState,Request(requiredState.Report,requiredIds[0])))&&
            Blocked(()=>SqlServerAdapter.PlanCatalog(requiredState,Request(requiredState.Report,requiredIds.Skip(1).ToArray()))),
            "partial or gapped required suffix blocked before any generic route");
        var requiredFake=requiredPlan with{Changes=requiredPlan.Changes.Select(c=>c with{SelectionGranularity=SqlServerRequiredEmptyAppendReview.ApplyLabel}).ToImmutableArray()};
        var requiredLegacy=requiredPlan with{Changes=requiredPlan.Changes.Select(c=>c with{SelectionGranularity="Independent typed nullable-column addition"}).ToImmutableArray()};
        Check(SqlServerRequiredEmptyAppendReview.Prepare(requiredFake,requiredState.Report)is null&&SqlServerRequiredEmptyAppendReview.OwnsSelection(requiredLegacy,requiredState.Report)&&
            SqlServerRequiredEmptyAppendReview.Prepare(requiredLegacy,requiredState.Report)is null&&
            SqlServerRequiredEmptyAppendReview.OwnsSelection(requiredPlan with{Included=[Table.Id]},requiredState.Report),
            "forged admitted, nullable or parent selection cannot bypass required-empty review");
        var requiredNoPhysical=State(requiredSource,before,false);
        Check(requiredNoPhysical.Report.Differences.Single(d=>d.Id==requiredIds[0]).SelectionGranularity==SqlServerRequiredEmptyAppendReview.DraftLabel&&
            Blocked(()=>SqlServerAdapter.PlanCatalog(requiredNoPhysical,Request(requiredNoPhysical.Report,requiredIds))),
            "lack of independent physical observation does not release scope ownership");
        var requiredOne=Change(newCol,j=>j["is_nullable"]=false);
        var requiredOneSource=Snap([simpleId,requiredOne]);
        var requiredOneScope=SqlServerRequiredEmptyAppend.Describe(requiredOneSource,b,Table,[requiredOne.Id],left,right)!;
        var requiredNativeShape=new SqlServerAppendNullableColumns.Review(requiredOneScope.Structure,
            new(requiredOneSource,left,NT(101,2,NC(1,"id",false),NC(2,"tail",false))),beforeSide);
        var zero=new SqlServerRequiredEmptyAppend.Review(requiredNativeShape,0);
        var nonzero=new SqlServerRequiredEmptyAppend.Review(requiredNativeShape,1);
        Check(SqlServerRequiredEmptyAppend.Digest(zero)!=SqlServerRequiredEmptyAppend.Digest(nonzero)&&
            SqlServerRequiredEmptyAppendReview.Admitted(zero)&&!zero.CanApply&&!SqlServerRequiredEmptyAppendReview.Admitted(nonzero),
            "exact zero count satisfies native predicate but is not execution authority; nonzero differs and is refused");
        var detached=new SqlServerRequiredEmptyAppendReview.Bound(requiredFake,zero);
        var execution=new SqlServerRequiredEmptyAppendExecution(detached);
        Check(!execution.Admitted&&!execution.MatchesFreshPlan(requiredFake)&&detached.Consume()&&!detached.Consume()&&!execution.Admitted,
            "detached zero-row evidence not authority, consumed scope cannot replay");
        var state=State(source,before);
        Check(state.Report.Differences.Where(d=>d.Key.Parent==Table.Name).Count()==7&&state.Report.Differences.Where(d=>d.Key.Parent==Table.Name).All(
            d=>d.ExportSupported&&d.SelectionGranularity==SqlServerAppendNullableColumns.DraftLabel)&&
            !state.Report.Differences.Any(d=>d.Key==Table),"adapter routes exact candidate suffix only through new closed selected column differences");
        var webPlan=SqlServerAdapter.PlanCatalog(state,Request(state.Report,unicode.Id,tail.Id));
        Check(webPlan.Changes.All(c=>c.SelectionGranularity==SqlServerAppendNullableColumns.DraftLabel)&&
            webPlan.Included.ToHashSet().SetEquals([tail.Id,unicode.Id])&&
            webPlan.Script.Contains("Application-only review")&&webPlan.Script.Contains("ADD [tail] int NULL, [tail_unicode]")&&
            SqlServerAppendNullableReview.IsScope(webPlan)&&SqlServerAppendNullableReview.Prepare(webPlan,state.Report) is null,
            "actual adapter prefix plan uses exact ordered grouped SQL and guarded closed artifact");
        var fakeAdmitted=webPlan with{Changes=webPlan.Changes.Select(c=>c with{SelectionGranularity=SqlServerAppendNullableReview.ApplyLabel}).ToImmutableArray()};
        var fakeLegacy=webPlan with{Changes=webPlan.Changes.Select(c=>c with{SelectionGranularity="Independent typed nullable-column addition"}).ToImmutableArray()};
        Check(SqlServerAppendNullableReview.Prepare(fakeAdmitted,state.Report) is null&&SqlServerAppendNullableReview.OwnsSelection(fakeLegacy,state.Report)&&
            SqlServerAppendNullableReview.Prepare(fakeLegacy,state.Report) is null,
            "forged admitted or legacy label cannot escape exact owned report scope or fabricate an opaque review");
        Check(Blocked(()=>SqlServerAdapter.PlanCatalog(state,Request(state.Report,unicode.Id)))&&
            Blocked(()=>SqlServerAdapter.PlanCatalog(state,Request(state.Report,tail.Id,binary.Id))),
            "actual adapter rejects skipped/gapped selected suffix before any generic fallback");
        var noPhysical=State(source,before,false);
        Check(noPhysical.Report.Differences.Single(d=>d.Id==tail.Id).SelectionGranularity==SqlServerAppendNullableColumns.DraftLabel&&
            Blocked(()=>SqlServerAdapter.PlanCatalog(noPhysical,Request(noPhysical.Report,tail.Id))),
            "missing physical evidence does not release logical owned suffix to prior generic route");
        // Outside the exact new recut, retain legacy manual/selectable routes,
        // but enforce actual equivalent ordinal before offering generic Apply.
        var legacy=State(Snap([id,n,tail,unicode],components,marker:false),Snap([id,n],components));
        var manual=SqlServerAdapter.PlanCatalog(legacy,Request(legacy.Report,tail.Id));
        var skipped=SqlServerAdapter.PlanCatalog(legacy,Request(legacy.Report,unicode.Id));
        Check(manual.Changes.All(c=>c.SelectionGranularity=="Independent typed nullable-column addition")&&
            !SqlServerAppendNullableReview.OwnsSelection(manual,legacy.Report)&&SqlServerAppendNullableReview.LegacyOrdinalProjection(legacy.Report,manual),
            "previous route outside exact new recut remains available with equivalent ordinal");
        Check(!SqlServerAppendNullableReview.LegacyOrdinalProjection(legacy.Report,skipped),
            "legacy manual export remains visible but non-equivalent ordinal is not generic Apply eligible");
        var held=new SqlServerAppendNullableReview.Bound(webPlan,review);
        Check(!held.Consumed&&held.Consume()&&held.Consumed&&!held.Consume(),"server-held opaque native review is consumed only once");
        // Independent closed multi-column default operation. Exact complete
        // native graph and literal/effect contracts, not synthetic permission
        // or actual engine qualification.
        CatalogObject Default(string name,CatalogObject c,string expr)=>Change(C(name,"DEFAULT_CONSTRAINT"),j=>
            {j["constraintColumn"]=c.Key.Name;j["definition"]=expr;});
        var da=Col("tail_default",3,def:"((-7))");
        var db=Col("tail_required_unicode",4,"nvarchar",false,24,0,0,"Latin1_General_100_CI_AS_SC",def:"(N'Å漢 ')");
        var dd=Col("tail_required_big",5,"bigint",false,8,19,def:"((-9223372036854775808.))");
        var dp=Col("tail_plain",6,"varbinary",true,8,0);
        var de=Col("tail_later",7,"bit",true,1,1,def:"((1))");
        var defs=new[]{Default("df_default",da,"((-7))"),Default("df_unicode",db,"(N'Å漢 ')"),Default("df_big",dd,"((-9223372036854775808.))"),Default("df_later",de,"((1))")};
        var mixed=Snap([id,n,da,db,dd,dp,de],[..components,..defs]);var requestIds=ImmutableArray.Create(dp.Id,dd.Id,db.Id,da.Id);
        var group=SqlServerMultiDefaultAppend.Project(mixed,before,Table,requestIds);
        Check(group is {CanApply:false}&&SqlServerMultiDefaultAppend.NativeGatePassed&&SqlServerMultiDefaultAppend.OperationAllowed(group)&&SqlServerMultiDefaultAppend.WebQualified(group)&&group.Added.Select(x=>x.Column.Key).SequenceEqual([da.Key,db.Key,dd.Key,dp.Key])&&
            group.ExpectedSelected.Length==8&&group.NewComponents.Length==3&&group.ExpectedTarget.Fingerprint==Snap([id,n,da,db,dd,dp],[..components,..defs.Take(3)]).Fingerprint,
            "closed mixed selected exact ordinal prefix with named constraints, unselected later DEFAULT excluded");
        // SQL FOR JSON emits character literals as actual raw Unicode and
        // apostrophes, whereas standalone child catalog objects use our
        // JsonNode serializer. The selected root must retain native spelling.
        CatalogSnapshot NativeRoot(CatalogSnapshot snap)=>CatalogSnapshot.Create(snap.Engine,snap.Objects.Select(o=>o.Key==Table?
            o with{Definition=o.Definition.Replace("\\u0027","'",StringComparison.Ordinal).Replace("\\u00C5","Å",StringComparison.Ordinal).Replace("\\u6F22","漢",StringComparison.Ordinal)}:o),snap.CoverageLimits);
        var nativeMixed=NativeRoot(mixed);var nativeExpected=NativeRoot(Snap([id,n,da,db,dd,dp],[..components,..defs.Take(3)]));
        var nativeGroup=SqlServerMultiDefaultAppend.Project(nativeMixed,before,Table,requestIds);
        var nativeRoot=nativeExpected.Objects.Single(x=>x.Key==Table);var oldRoot=group!.ExpectedTarget.Objects.Single(x=>x.Key==Table);
        var formerProjection=(JsonObject)JsonNode.Parse(nativeMixed.Objects.Single(x=>x.Key==Table).Definition)!;
        formerProjection["columns"]=new JsonArray(formerProjection["columns"]!.AsArray().Take(6).Select(x=>x?.DeepClone()).ToArray());
        var retained=group.NewComponents.Select(x=>x.Key.Name).Concat(components.Where(x=>x.Key.Kind==ObjectKind.Constraint).Select(x=>x.Key.Name)).ToHashSet(StringComparer.Ordinal);
        formerProjection["children"]=new JsonArray(formerProjection["children"]!.AsArray().Where(x=>retained.Contains(x!["name"]!.GetValue<string>())).Select(x=>x?.DeepClone()).ToArray());
        Check(formerProjection.ToJsonString()!=nativeRoot.Definition&&JsonNode.DeepEquals(formerProjection,JsonNode.Parse(nativeRoot.Definition)),
            "reproduced former JSON-node projection changes native root representation despite equal logical JSON");
        Check(nativeRoot.Definition.Contains("N'Å漢 '")&&nativeRoot.Definition!=oldRoot.Definition&&
            JsonNode.DeepEquals(JsonNode.Parse(nativeRoot.Definition),JsonNode.Parse(oldRoot.Definition))&&
            nativeGroup is not null&&nativeGroup.ExpectedTarget.Fingerprint==nativeExpected.Fingerprint&&
            nativeGroup.ExpectedSelected[0].Definition==nativeRoot.Definition&&
            SqlServerAppendNullableColumns.TableCatalogFailure(oldRoot,nativeRoot)=="graph_catalog_table_raw_representation",
            "native raw SQL JSON Unicode/apostrophes remain byte-exact in mixed selected table projection; former canonical root would fail fingerprint");
        Check(SqlServerAppendNullableColumns.TableCatalogFailure(nativeRoot,Change(nativeRoot,j=>j["columns"]![3]!["defaultDefinition"]="(N'changed')"))=="graph_catalog_table_columns_defaultdefinition"&&
            SqlServerAppendNullableColumns.TableCatalogFailure(nativeRoot,Change(nativeRoot,j=>j["children"]!.AsArray().RemoveAt(0)))=="graph_catalog_table_children_count"&&
            SqlServerAppendNullableColumns.TableCatalogFailure(nativeRoot,Change(nativeRoot,j=>j["databaseCollation"]="changed"))=="graph_catalog_table_root_metadata",
            "fixed table diagnostics distinguish raw representation, changed literal, child inventory and root metadata");

        Check(group!.Sql.Contains("[tail_default] int NULL CONSTRAINT [df_default] DEFAULT (-7)")&&
            group.Sql.Contains("[tail_required_unicode] nvarchar(12) COLLATE Latin1_General_100_CI_AS_SC NOT NULL CONSTRAINT [df_unicode] DEFAULT (N'Å漢 ')")&&
            group.Sql.Contains("[tail_plain] varbinary(8) NULL")&&!group.Sql.Contains("WITH VALUES")&&group.Sql.Count(c=>c==';')==1,
            "single typed ALTER ADD suffix, no implicit historical fill of nullable DEFAULT");
        Check(SqlServerMultiDefaultAppend.Project(mixed,before,Table,[db.Id,dd.Id]) is null&&
            SqlServerMultiDefaultAppend.Project(mixed,before,Table,[da.Id,dd.Id]) is null&&
            SqlServerMultiDefaultAppend.Project(mixed,before,Table,[da.Id,da.Id]) is null&&
            SqlServerMultiDefaultAppend.Project(mixed,before,Table,[da.Id]) is null,"gaps, skipped ordinal and duplicate/legacy single selections cannot become this group route");
        var trailing=Col(dd.Key.Name,5,"varchar",false,8,0,0,"Latin1_General_100_CI_AS_SC",def:"('ASCII ')");
        var trailingMixed=Snap([id,n,da,db,trailing,dp,de],[..components,defs[0],defs[1],Default("df_big",trailing,"('ASCII ')"),defs[3]]);
        Check(SqlServerMultiDefaultAppend.Project(trailingMixed,before,Table,requestIds)is null,
            "mixed suffix cannot append required VARCHAR trailing space under a historical exact-literal review");
        var trailingState=State(trailingMixed,before);
        Check(trailingState.Report.Differences.Single(x=>x.Id==trailing.Id) is {ExportSupported:false,UnsupportedReason:SqlServerTypedLiteralDefault.RequiredVarCharTrailingSpaceReason},
            "mixed required VARCHAR trailing space visible as specifically blocked");
        var cleanVarchar=Col(dd.Key.Name,5,"varchar",false,8,0,0,"Latin1_General_100_CI_AS_SC",def:"('A SCI')");
        Check(SqlServerMultiDefaultAppend.Project(Snap([id,n,da,db,cleanVarchar,dp,de],[..components,defs[0],defs[1],Default("df_big",cleanVarchar,"('A SCI')"),defs[3]]),before,Table,requestIds)is not null,
            "mixed required VARCHAR exact nontrailing bytes remain a closed logical candidate");
        var badDefault=Change(dd,j=>j["defaultDefinition"]="(ABS(7))");
        Check(SqlServerMultiDefaultAppend.Project(Snap([id,n,da,db,badDefault,dp,de],[..components,defs[0],defs[1],Default("df_big",badDefault,"(ABS(7))"),defs[3]]),before,Table,requestIds) is null,
            "arbitrary expression is not a typed literal even when named DEFAULT agrees");
        Check(SqlServerMultiDefaultAppend.Project(Snap([id,n,da,db,Change(dd,j=>j["ordinal"]=6),dp,de],[..components,..defs]),before,Table,requestIds) is null&&
            SqlServerMultiDefaultAppend.Project(Snap([id,n,da,db,dd,dp,de],[..components,..defs,C("unexpected","CHECK_CONSTRAINT")]),before,Table,requestIds) is null,
            "native ordinal gap and unmodeled new child rejected");
        Check(SqlServerMultiDefaultAppend.Project(mixed,Snap([id,Change(n,j=>j["is_nullable"]=false)],components),Table,requestIds) is null,
            "unselected old column metadata cannot silently change");
        var v1=ImmutableArray.Create(NativeScalarValue.Integer(10),NativeScalarValue.Null);
        var v2=ImmutableArray.Create(NativeScalarValue.Integer(11),NativeScalarValue.Integer(7));
        var values=ImmutableArray.Create(v1,v2,v1);
        var effect=SqlServerMultiDefaultAppend.ReviewRows(group,values);
        Check(effect is {RequiredHistoricalCells:6}&&effect.Before.RowCount==3&&effect.Effects.Length==4&&
            effect.Effects[0].ExistingRowsBecomeNull&&effect.Effects[0].LiteralValueSha256 is not null&&!effect.Effects[1].ExistingRowsBecomeNull&&
            effect.Effects[3].ExistingRowsBecomeNull&&effect.Effects[3].LiteralValueSha256 is null,"one exact effect with per-column value and historical cell count");
        var afterValues=values.Select(v=>v.AddRange(group.Added.Select(e=>e.Historical))).ToImmutableArray();
        Check(SqlServerMultiDefaultAppend.VerifyRows(effect!,[afterValues[2],afterValues[0],afterValues[1]])&&
            !SqlServerMultiDefaultAppend.VerifyRows(effect!,[afterValues[0],afterValues[1]])&&
            !SqlServerMultiDefaultAppend.VerifyRows(effect!,afterValues.SetItem(0,afterValues[0].SetItem(2,NativeScalarValue.Integer(-7)))),
            "whole ordered tuple and duplicates, nullable DEFAULT must remain NULL");
        Check(!SqlServerMultiDefaultAppend.VerifyRows(effect!,afterValues.SetItem(1,afterValues[1].SetItem(4,NativeScalarValue.Integer(1))))&&
            !SqlServerMultiDefaultAppend.VerifyRows(effect!,afterValues.SetItem(1,afterValues[1].SetItem(1,NativeScalarValue.Null))),
            "wrong required literal and unrelated old value refused");
        Check(SqlServerMultiDefaultAppend.HistoricalFailure(effect!,[afterValues[0],afterValues[1]])=="historical_row_count"&&
            SqlServerMultiDefaultAppend.HistoricalFailure(effect!,afterValues.SetItem(0,afterValues[0].RemoveAt(0)))=="historical_width"&&
            SqlServerMultiDefaultAppend.HistoricalFailure(effect!,afterValues.SetItem(1,afterValues[1].SetItem(1,NativeScalarValue.Null)))=="old_tuple_bytes"&&
            SqlServerMultiDefaultAppend.HistoricalFailure(effect!,afterValues.SetItem(0,afterValues[0].SetItem(2,NativeScalarValue.Integer(-7))))=="appended_native_value"&&
            SqlServerMultiDefaultAppend.HistoricalFailure(effect!,afterValues.SetItem(1,afterValues[1].SetItem(4,NativeScalarValue.Integer(1))))=="appended_native_value",
            "fixed group diagnostics distinguish missing rows/width, old tuple drift and new historical typed values");

        // Pure digest fixture only: the native read/safety and opaque Web
        // qualification are not fabricated. Reproduce the actual request
        // reconstruction that canonicalizes selection on preview then Apply.
        var digestState=State(mixed,before);var sortedIds=requestIds.Order(StringComparer.Ordinal).ToImmutableArray();
        var unsortedIds=sortedIds.Reverse().ToImmutableArray();
        var initialRequest=Request(digestState.Report,unsortedIds.ToArray());
        var digestPlan=SqlServerAdapter.PlanCatalog(digestState,initialRequest);
        var freshRequest=Request(digestState.Report,digestPlan.Requested.ToArray());
        var initialProposal=SqlServerMultiDefaultAppend.Project(mixed,before,Table,initialRequest.ObjectIds)!;
        var freshProposal=SqlServerMultiDefaultAppend.Project(mixed,before,Table,freshRequest.ObjectIds)!;
        var baseProof=new SqlServerMultiDefaultAppend.Side(beforeSide with{Catalog=before},[],ModelJson.Hash("acl"),ModelJson.Hash("allocation"),effect!.Before,values);
        var sourceProof=baseProof with{Native=srcSide with{Catalog=mixed}};
        string Proof(SqlServerMultiDefaultAppend.Proposal proposal,SelectionRequest request,SqlServerMultiDefaultAppend.Side targetProof,SqlServerMultiDefaultAppend.RowReview rowProof)=>
            SqlServerMultiDefaultAppend.ReviewDigest(proposal,digestState.Report,request,sourceProof,targetProof,rowProof);
        var originalDigest=Proof(initialProposal,initialRequest,baseProof,effect);
        Check(!initialRequest.ObjectIds.SequenceEqual(freshRequest.ObjectIds)&&freshRequest.ObjectIds.SequenceEqual(sortedIds)&&
            ModelJson.Serialize(initialRequest.ObjectIds)!=ModelJson.Serialize(freshRequest.ObjectIds)&&
            initialProposal.Digest==freshProposal.Digest&&initialProposal.Added.Select(x=>x.Column.Ordinal).SequenceEqual(freshProposal.Added.Select(x=>x.Column.Ordinal))&&
            originalDigest==Proof(freshProposal,freshRequest,baseProof,effect),
            "actual Web Plan canonicalizes arbitrary input ID order; fresh mixed digest retains exact canonical selection and native ordinal effects");
        Check(originalDigest!=Proof(initialProposal,initialRequest with{ObjectIds=initialRequest.ObjectIds.RemoveAt(0)},baseProof,effect)&&
            originalDigest!=Proof(initialProposal,initialRequest with{ObjectIds=initialRequest.ObjectIds.Add(initialRequest.ObjectIds[0])},baseProof,effect)&&
            originalDigest!=Proof(initialProposal,initialRequest,baseProof with{SecuritySha256=ModelJson.Hash("changed acl")},effect)&&
            originalDigest!=Proof(initialProposal,initialRequest,baseProof,effect with{ConfirmationSha256=ModelJson.Hash("changed effect")}),
            "canonical digest does not ignore missing/duplicate IDs, ACL evidence or historical confirmation");
        var consent=new SqlServerMultiDefaultAppend.Consent(effect!.ConfirmationSha256,3,6,true,true,true,true);
        Check(SqlServerMultiDefaultAppend.Accepts(effect,consent)&&!SqlServerMultiDefaultAppend.Accepts(effect,consent with{RequiredHistoricalCells=5})&&
            !SqlServerMultiDefaultAppend.Accepts(effect,consent with{HistoricalEffectConfirmed=false})&&
            !SqlServerMultiDefaultAppend.Accepts(effect with{RequiredHistoricalCells=5},consent with{RequiredHistoricalCells=5})&&
            !SqlServerMultiDefaultAppend.Accepts(effect,consent with{BackupConfirmed=false}),"single exact confirmation binds counts, per-column effects, full tuple witnesses and backup/maintenance");
        var allNullable=SqlServerMultiDefaultAppend.Project(Snap([id,n,da,Col("other",4,"bit",true,1,1,def:"((1))")],[..components,defs[0],Default("df_other",Col("other",4,"bit",true,1,1,def:"((1))"),"((1))")]),
            before,Table,[da.Id,new ObjectKey(ObjectKind.Column,"dbo","other",Table.Name).Id]);
        var nullableEffect=SqlServerMultiDefaultAppend.ReviewRows(allNullable!,values);
        Check(nullableEffect is {RequiredHistoricalCells:0}&&!nullableEffect.Proposal.RequiresHistoricalConfirmation&&
            SqlServerMultiDefaultAppend.Accepts(nullableEffect,new(nullableEffect.ConfirmationSha256,3,0,true,false,true,true)),
            "all nullable named DEFAULT suffix has no historical value confirmation, but exact standard consent");
        var mixedState=State(mixed,before);
        Check(mixedState.Report.Differences.Where(d=>d.Key.Parent==Table.Name).Count()==5&&
            mixedState.Report.Differences.Where(d=>d.Key.Parent==Table.Name).All(d=>d.Key.Kind==ObjectKind.Column&&d.ExportSupported&&
                d.SelectionGranularity==SqlServerMultiDefaultAppendReview.DraftLabel)&&
            !mixedState.Report.Differences.Any(d=>d.Key==Table||defs.Any(x=>x.Key==d.Key)),"actual adapter owns whole mixed default group; named child and table cannot leak as independent selection");
        var mixedPlan=SqlServerAdapter.PlanCatalog(mixedState,Request(mixedState.Report,requestIds.ToArray()));
        Check(SqlServerMultiDefaultAppendReview.IsScope(mixedPlan)&&mixedPlan.Script.Contains(group.Sql)&&mixedPlan.Script.Contains("Application-only review")&&
            SqlServerMultiDefaultAppendReview.Prepare(mixedPlan,mixedState.Report) is null,"actual mixed group preview retains exact typed SQL and closed gate/opaque witness");
        var fakeMixed=mixedPlan with{Changes=mixedPlan.Changes.Select(c=>c with{SelectionGranularity=SqlServerMultiDefaultAppendReview.ApplyLabel}).ToImmutableArray()};
        var fakeOld=mixedPlan with{Changes=mixedPlan.Changes.Select(c=>c with{SelectionGranularity="Independent typed nullable-column addition"}).ToImmutableArray()};
        Check(SqlServerMultiDefaultAppendReview.OwnsSelection(fakeOld,mixedState.Report)&&
            SqlServerMultiDefaultAppendReview.Prepare(fakeMixed,mixedState.Report) is null&&SqlServerMultiDefaultAppendReview.Prepare(fakeOld,mixedState.Report) is null,
            "forged admitted or old nullable label cannot bypass exact group category");
        Check(Blocked(()=>SqlServerAdapter.PlanCatalog(mixedState,Request(mixedState.Report,db.Id,dd.Id)))&&
            Blocked(()=>SqlServerAdapter.PlanCatalog(mixedState,Request(mixedState.Report,da.Id,dd.Id))),
            "actual mixed group selection rejects skipped or noncontiguous native suffix");
        Console.WriteLine($"Append nullable offline: {checks} checks passed.");return 0;
    }
}
