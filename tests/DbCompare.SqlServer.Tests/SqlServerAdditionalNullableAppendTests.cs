using System.Collections.Immutable;
using System.Text.Json.Nodes;
using DbCompare.Core;
using DbCompare.SqlServer;

internal static class SqlServerAdditionalNullableAppendTests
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
        int n=0;
        void Check(bool b,string label){if(!b)throw new Exception(label);n++;Console.WriteLine("PASS "+label);}
        const string coll="Latin1_General_100_CI_AS_SC";
        var id=Col("id",1,"bigint",false,8,19,identity:true,seed:"10",increment:"1");
        var old=Col("old_n",2);
        var r=Col("r",3,"real",true,4,24);
        var f=Col("f",4,"float",true,8,53);
        var m=Col("m",5,"money",true,8,19,4);
        var sm=Col("sm",6,"smallmoney",true,4,10,4);
        var dt=Col("dt",7,"datetime",true,8,23,3);
        var sdt=Col("sdt",8,"smalldatetime",true,4,16,0);
        var v=Col("v",9,"varchar",true,-1,0,0,coll);
        var nv=Col("nv",10,"nvarchar",true,-1,0,0,coll);
        var bin=Col("b",11,"varbinary",true,-1,0);
        var suffix=new[]{r,f,m,sm,dt,sdt,v,nv,bin};
        var components=new[]{C("pk_old","PRIMARY_KEY_CONSTRAINT"),Ix("pk_old","id",true),Ix("ix_old","old_n")};
        var before=Snap([id,old],components);var source=Snap([id,old,..suffix],components);
        SqlServerAdditionalNullableAppend.Proposal? Project(CatalogSnapshot a,CatalogSnapshot b,params CatalogObject[] selected)=>
           SqlServerAdditionalNullableAppend.Project(a,b,Table,selected.Select(c=>c.Id).ToImmutableArray());
        var all=Project(source,before,suffix);
        Check(all is {CanApply:false}&&all.Added.Length==9&&all.Old.Length==2&&all.ExpectedTarget.Fingerprint==source.Fingerprint&&
            all.OldComponents.Length==3&&!SqlServerAdditionalNullableAppend.NativeGatePassed,"closed multi-family suffix proposal retains prior identity and component graph");
        Check(all!.Sql.Contains("[r] real NULL")&&all.Sql.Contains("[f] float(53) NULL")&&all.Sql.Contains("[m] money NULL")&&
            all.Sql.Contains("[sm] smallmoney NULL")&&all.Sql.Contains("[dt] datetime NULL")&&all.Sql.Contains("[sdt] smalldatetime NULL")&&
            all.Sql.Contains("[v] varchar(max) COLLATE "+coll+" NULL")&&all.Sql.Contains("[nv] nvarchar(max) COLLATE "+coll+" NULL")&&all.Sql.Contains("[b] varbinary(max) NULL")&&
            !all.Sql.Contains("IDENTITY")&&!all.Sql.Contains("DEFAULT"),"exact additional native declarations no default, conversion or allocator SQL");
        var first=Project(source,before,r);
        Check(first is {Added.Length:1}&&first.ExpectedTarget.Fingerprint==Snap([id,old,r],components).Fingerprint,"first contiguous added suffix only");
        CatalogSnapshot RawUnicode(CatalogSnapshot snap)=>CatalogSnapshot.Create(snap.Engine,snap.Objects.Select(o=>o.Key==Table?
            o with{Definition=o.Definition.Replace("\\u0027","'",StringComparison.Ordinal).Replace("\\u00C5","Å",StringComparison.Ordinal).Replace("\\u6F22","漢",StringComparison.Ordinal)}:o),snap.CoverageLimits);
        var rawOld=Col("old_Å",1,"nvarchar",true,16,0,0,coll,def:"(N'Å漢 ')");
        var rawDefault=Change(C("df_Å","DEFAULT_CONSTRAINT"),j=>{j["constraintColumn"]=rawOld.Key.Name;j["definition"]="(N'Å漢 ')";});
        var rawTarget=RawUnicode(Snap([rawOld],[rawDefault]));var rawNew=Col("tail_漢",2,"real",true,4,24);var rawLater=Col("later",3,"float",true,8,53);
        var rawSource=RawUnicode(Snap([rawOld,rawNew,rawLater],[rawDefault]));var rawExpected=RawUnicode(Snap([rawOld,rawNew],[rawDefault]));
        Check(Project(rawSource,rawTarget,rawNew) is {} rawAdditional&&rawAdditional.ExpectedTarget.Fingerprint==rawExpected.Fingerprint&&
            rawAdditional.ExpectedSelected[0].Definition.Contains("N'Å漢 '")&&rawAdditional.ExpectedSelected[0].Definition.Contains("tail_漢"),
            "additional nullable raw root preserves exact prior DEFAULT literal and new Unicode identifier bytes");
        var rawReq=Change(rawNew,j=>j["is_nullable"]=false);var rawReqSource=RawUnicode(Snap([rawOld,rawReq],[rawDefault]));
        Check(SqlServerAdditionalNullableAppend.ProjectRequiredEmpty(rawReqSource,rawTarget,Table,[rawReq.Id]) is {} rawRequired&&
            rawRequired.ExpectedTarget.Fingerprint==rawReqSource.Fingerprint,"additional required projection preserves raw native JSON (native empty scope remains independent)");

        Check(Project(source,before,f) is null&&Project(source,before,r,m) is null&&Project(source,before,r,r) is null,"gap, skipped and duplicate selections reject");
        Check(Project(Snap([id,old,Change(r,j=>j["is_nullable"]=false)],components),before,r) is null&&
            Project(Snap([id,old,Change(r,j=>j["defaultDefinition"]="((0))")],components),before,r) is null&&
            Project(Snap([id,old,Change(r,j=>j["ordinal"]=4)],components),before,r) is null,"nonnull, default and invalid ordinal blocked");
        Check(Project(Snap([Change(id,j=>j["identitySeed"]="11"),old,r],components),before,r) is null&&
            Project(Snap([id,old,r],[components[0],components[1],Change(components[2],j=>j["fill_factor"]=20)]),before,r) is null,
            "existing identity and index drift blocked");
        Check(Project(source,Snap([id,old],components,marker:false),r) is null&&
            Project(source,Snap([id,old],components,"""[{"class_desc":"SCHEMA","objectName":"dbo"}]"""),r) is null,
            "missing context or explicit schema ACL unresolved");
        Check(Project(Snap([id,old,Change(v,j=>{j["ordinal"]=3;j["collation_name"]="Latin1; DROP TABLE";})],components),before,v) is null&&
            Project(Snap([id,old,Change(f,j=>{j["ordinal"]=3;j["precision"]=24;})],components),before,f) is null,"unsafe collation and invalid native metadata rejected");
        var native=all.Added.Select(c=>new SqlServerAdditionalScalar.NativeMetadata(16,c.Ordinal,c.SystemTypeId,c.SystemTypeId,c.CatalogBytes,c.Precision,c.Scale,c.Nullable,c.Collation,c.Collation is null?null:1252)).ToImmutableArray();
        var bound=SqlServerAdditionalNullableAppend.Bind(all,native);
        Check(bound is {CanApply:false}&&bound.NativeAdded.Length==9,"exact per-suffix native metadata and codepage bind");
        Check(SqlServerAdditionalNullableAppend.Bind(all,native.SetItem(6,native[6] with{CodePage=null})) is null&&
            SqlServerAdditionalNullableAppend.Bind(all,native.SetItem(0,native[0] with{UserTypeId=62})) is null&&
            SqlServerAdditionalNullableAppend.Bind(all,native.Reverse().ToImmutableArray()) is null,"stale, unavailable and reordered metadata rejected");
        byte[]?[][] oldRows=[[new byte[]{1},null],[new byte[]{1},null],[new byte[]{2},new byte[]{0}]];
        byte[]?[] Extended(byte[]?[] a)=>a.Concat(Enumerable.Repeat<byte[]?>(null,9)).ToArray();
        var after=oldRows.Reverse().Select(Extended).ToArray();
        bool Preserves(IEnumerable<IReadOnlyList<byte[]?>> a)=>SqlServerAdditionalNullableAppend.PreservesHistoricalRows(bound!,oldRows,a);
        Check(Preserves(after),"all historical suffix NULL, duplicate prior tuples preserved independent of order");
        Check(!Preserves(after.Take(2))&&!Preserves(after.Append(after[0])),"missing and additional historical rows reject");
        var mutated=after.Select(a=>a.ToArray()).ToArray();mutated[0][0]=[3];
        Check(!Preserves(mutated),"existing data mutation rejected");
        mutated=after.Select(a=>a.ToArray()).ToArray();mutated[0][10]=[];
        Check(!Preserves(mutated),"empty MAX is not historical NULL");
        Check(!SqlServerAdditionalNullableAppend.PreservesHistoricalRows(bound! with{BoundSha256=ModelJson.Hash("other")},oldRows,after),"bound digest substitution refused");
        Check(SqlServerAdditionalNullableAppend.Bind(all with{Sql="DROP TABLE dbo.bg_append_test;"},native) is null,"unreviewed command substitution rejected");
        var srcPhysical=Physical("src","172.18.0.2",101);var dstPhysical=Physical("dst","172.18.0.3",102);
        var state=SqlServerAdapter.CatalogOnly(source,before,"Server=fixture-src;Database=dbcmp","Server=fixture-dst;Database=dbcmp",srcPhysical,dstPhysical);
        var report=state.Report;var ids=suffix.Select(c=>c.Id).ToImmutableArray();
        Check(report.Differences.Count(d=>d.SelectionGranularity==SqlServerAdditionalAppendReview.DraftLabel)==9&&
            report.Differences.Where(d=>ids.Contains(d.Id)).All(d=>d.ExportSupported)&&!report.Differences.Any(d=>d.Id==Table.Id),
            "actual adapter owns exact additional suffix, not the parent or finite route");
        var req=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,ids,SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
        var plan=SqlServerAdapter.PlanCatalog(state,req);
        Check(plan.Script.Contains(all.Sql)&&plan.Script.Contains("Application-only review")&&SqlServerAdditionalAppendReview.Prepare(plan,report)is null,
            "actual application-only additional native suffix plan remains closed");
        bool Blocked(SelectionRequest q){try{SqlServerAdapter.PlanCatalog(state,q);return false;}catch(PlanBlockedException){return true;}}
        Check(Blocked(req with{ObjectIds=[r.Id]})&&Blocked(req with{ObjectIds=[m.Id]})&&Blocked(req with{AllowDestructive=true}),"partial, gapped or destructive subset native review refused");
        var fake=plan with{Changes=plan.Changes.Select(c=>c with{SelectionGranularity=SqlServerAdditionalAppendReview.ApplyLabel}).ToImmutableArray()};
        var oldLabel=plan with{Changes=plan.Changes.Select(c=>c with{SelectionGranularity=SqlServerAppendNullableColumns.DraftLabel}).ToImmutableArray()};
        Check(SqlServerAdditionalAppendReview.Prepare(fake,report)is null&&SqlServerAdditionalAppendReview.OwnsSelection(oldLabel,report)&&
            SqlServerAdditionalAppendReview.Prepare(oldLabel,report)is null,"forged admitted or finite label cannot fall through extra native suffix");
        Check(SqlServerAdditionalAppendReview.OwnsSelection(plan with{Included=[Table.Id]},report),"forged parent table selection cannot bypass additional route");
        var purePlain=Col("id",1,"int",false,4,10);
        var plainSuffix=suffix.Select((c,i)=>Change(c,j=>j["ordinal"]=i+2)).ToArray();
        var plain=Project(Snap([purePlain,..plainSuffix]),Snap([purePlain]),plainSuffix);
        Check(SqlServerAdditionalAppendReview.Admitted(all)&&plain is not null&&SqlServerAdditionalAppendReview.Admitted(plain)&&
            !SqlServerAdditionalNullableAppendNative.NativeGatePassed,"all native-qualified families recognized on either ordinary old heap, broad gate stays closed");
        var singletonSource=Snap([id,old,r],components);
        var singleton=Project(singletonSource,before,r)!;
        var subset=new[]{r,Change(v,j=>j["ordinal"]=4)};
        var subsetSource=Snap([id,old,..subset],components);
        var subsetProposal=Project(subsetSource,before,subset)!;
        var permuted=suffix.Reverse().Select((c,i)=>Change(c,j=>j["ordinal"]=i+3)).ToArray();
        var permutedSource=Snap([id,old,..permuted],components);
        var permutedProposal=Project(permutedSource,before,permuted)!;
        var repeated=new[]{r,Col("r2",4,"real",true,4,24)};
        var repeatedSource=Snap([id,old,..repeated],components);
        var repeatedProposal=Project(repeatedSource,before,repeated)!;
        var extraPrior=Col("prior",3,"bit",true,1,1);
        var variableBefore=Snap([id,old,extraPrior],components);
        var variableSuffix=Change(r,j=>j["ordinal"]=4);
        var variableSource=Snap([id,old,extraPrior,variableSuffix],components);
        var variableProposal=Project(variableSource,variableBefore,variableSuffix)!;
        bool Qualifies(SqlServerAdditionalNullableAppend.Proposal prop,CatalogSnapshot src,CatalogSnapshot dst)=>
            SqlServerAdditionalAppendReview.AdmittedScope(new(prop,src,dst,srcPhysical,dstPhysical));
        Check(Qualifies(singleton,singletonSource,before)&&Qualifies(subsetProposal,subsetSource,before)&&
            Qualifies(permutedProposal,permutedSource,before)&&Qualifies(repeatedProposal,repeatedSource,before)&&
            Qualifies(variableProposal,variableSource,variableBefore),
            "generalizable whole contiguous additional suffix: singleton, mixed subset, actual changed ordinal order, repeated family, variable finite old prefix");
        Check(!Qualifies(first!,source,before)&&SqlServerAdditionalNullableAppendNative.Describe(source,before,Table,[r.Id],srcPhysical,dstPhysical) is null&&
            !SqlServerAdditionalAppendReview.Admitted(all with{Added=all.Added.SetItem(6,all.Added[6] with{Collation="Latin1_General_100_BIN2"})})&&
            !SqlServerAdditionalAppendReview.Admitted(all with{Added=all.Added.Reverse().ToImmutableArray()})&&
            !Qualifies(all with{OldComponents=[]},source,before),
            "partial source selection, forged order, unproved collation and altered component inventory remain closed");
        // All MAX length/representation checks and dynamic per-column
        // codepage binding are retained even when a text MAX is first.
        var permutedNative=permutedProposal.Added.Select(c=>new SqlServerAdditionalScalar.NativeMetadata(16,c.Ordinal,c.SystemTypeId,c.SystemTypeId,c.CatalogBytes,c.Precision,c.Scale,c.Nullable,c.Collation,c.Collation is null?null:1252)).ToImmutableArray();
        Check(SqlServerAdditionalNullableAppend.Bind(permutedProposal,permutedNative) is not null&&
            SqlServerAdditionalNullableAppend.Bind(permutedProposal,permutedNative.Reverse().ToImmutableArray()) is null,
            "native metadata bound by actual ordinal, not previous fixture position");
        // Test-only registry simulation. Synthetic graph is not native proof;
        // actual qualification must obtain complete live source and target.
        var shape=new SqlServerAdditionalNullableAppendNative.Scope(all,source,before,srcPhysical,dstPhysical);
        var oldNative=ImmutableArray.Create(
            new SqlServerAppendNullableColumns.NativeColumn(1,id.Key.Name,127,127,8,19,0,null,false,true,0,10,1,"10",false),
            new SqlServerAppendNullableColumns.NativeColumn(2,old.Key.Name,56,56,4,10,0,null,true,false,0,null,null,null,null));
        var nt=new SqlServerAppendNullableColumns.NativeTable(102,1,"synthetic",2,1,oldNative,[],[],[],[],[]);
        var witness=SqlServerAppendNullableColumns.CanonicalRows([],2)!;
        var reviewNative=new SqlServerAdditionalNullableAppendNative.Review(shape,bound!,
            new(new(source,srcPhysical,nt),native,witness,[]),new(new(before,dstPhysical,nt),[],witness,[]));
        var opaque=new SqlServerAdditionalAppendReview.Bound(fake,reviewNative);
        var exec=new SqlServerAdditionalAppendExecution(opaque);
        Check(!exec.Admitted&&!exec.MatchesFreshPlan(fake),"detached additional bound proposal cannot dispatch");
        var registry=(System.Runtime.CompilerServices.ConditionalWeakTable<ExportPlan,SqlServerAdditionalAppendReview.Bound>)
            typeof(SqlServerAdditionalAppendReview).GetField("Qualified",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!.GetValue(null)!;
        registry.Add(fake,opaque);
        try
        {
            Check(exec.Admitted&&exec.MatchesFreshPlan(fake)&&!SqlServerAdditionalNullableAppendNative.NativeGatePassed,
                "registered exact synthetic narrow profile passes same Web dispatch predicate, broad native flag closed");
            Check(!new SqlServerAdditionalAppendExecution(new(fake,reviewNative)).Admitted&&!exec.MatchesFreshPlan(fake with{}),
                "copied execution or plan not accepted");
            var wrong=fake with{Script="synthetic wrong codepage"};
            var unsafeReview=reviewNative with{Source=reviewNative.Source with{Added=native.SetItem(6,native[6] with{CodePage=65001})}};
            var denied=new SqlServerAdditionalAppendReview.Bound(wrong,unsafeReview);registry.Add(wrong,denied);
            try{Check(!new SqlServerAdditionalAppendExecution(denied).Admitted,"registered but unproved native codepage/digest rejected");}
            finally{registry.Remove(wrong);}
            Check(opaque.Consume()&&!opaque.Consume()&&!exec.Admitted&&!exec.MatchesFreshPlan(fake),"consumed extra append cannot replay");
        }
        finally{registry.Remove(fake);}
        var finite=Col("finite",3,"nvarchar",true,16,0,0,coll);
        var finiteState=SqlServerAdapter.CatalogOnly(Snap([id,old,finite],components),before,"Server=fixture-src;Database=dbcmp","Server=fixture-dst;Database=dbcmp",srcPhysical,dstPhysical);
        Check(finiteState.Report.Differences.Single(d=>d.Id==finite.Id).SelectionGranularity==SqlServerAppendNullableColumns.DraftLabel&&
            !SqlServerAdditionalAppendReview.OwnsDifference(finiteState.Report,finite.Id),"existing admitted finite nullable append route preserved");
        // Additional required-empty review is a distinct, closed contract.
        var requiredSuffix=plainSuffix.Select(c=>Change(c,j=>j["is_nullable"]=false)).ToArray();
        var requiredSource=Snap([purePlain,..requiredSuffix]);var requiredBefore=Snap([purePlain]);
        var requiredIds=requiredSuffix.Select(c=>c.Id).ToImmutableArray();
        var required=SqlServerAdditionalRequiredEmptyAppend.Describe(requiredSource,requiredBefore,Table,requiredIds,srcPhysical,dstPhysical);
        Check(required is {CanApply:false}&&SqlServerAdditionalRequiredEmptyAppend.NativeGatePassed&&
            required.Proposal.Added.All(c=>!c.Nullable)&&required.Proposal.Sql.Contains("real NOT NULL")&&required.Proposal.Sql.Contains("varbinary(max) NOT NULL")&&
            !required.Proposal.Sql.Contains("DEFAULT")&&required.Proposal.ExpectedTarget.Fingerprint==requiredSource.Fingerprint,
            "closed additional required suffix emits only exact ordered native NOT NULL declarations");
        Check(Project(requiredSource,requiredBefore,requiredSuffix) is null&&!SqlServerAdditionalAppendReview.Admitted(required!.Proposal)&&
            SqlServerAdditionalRequiredEmptyAppend.Describe(Snap([purePlain,..plainSuffix]),requiredBefore,Table,requiredIds,srcPhysical,dstPhysical) is null,
            "independent required operation cannot enter qualified nullable path or accept a nullable declaration");
        Check(SqlServerAdditionalRequiredEmptyAppend.Describe(requiredSource,requiredBefore,Table,[requiredIds[0]],srcPhysical,dstPhysical) is null&&
            SqlServerAdditionalRequiredEmptyAppend.Describe(requiredSource,requiredBefore,Table,requiredIds,srcPhysical,srcPhysical) is null,
            "required additional scope needs complete suffix and distinct actual identities");
        var reqMeta=required!.Proposal.Added.Select(c=>new SqlServerAdditionalScalar.NativeMetadata(16,c.Ordinal,c.SystemTypeId,c.SystemTypeId,c.CatalogBytes,c.Precision,c.Scale,c.Nullable,c.Collation,c.Collation is null?null:1252)).ToImmutableArray();
        Check(SqlServerAdditionalNullableAppend.BindRequiredEmpty(required.Proposal,reqMeta) is {CanApply:false}&&
            SqlServerAdditionalNullableAppend.Bind(required.Proposal,reqMeta) is null&&
            SqlServerAdditionalNullableAppend.BindRequiredEmpty(required.Proposal,reqMeta.SetItem(0,reqMeta[0] with{Nullable=true})) is null,
            "required metadata and native nullability bound separately from nullable witness");
        Check(SqlServerAdditionalRequiredEmptyAppend.Empty(0)&&!SqlServerAdditionalRequiredEmptyAppend.Empty(1)&&!SqlServerAdditionalRequiredEmptyAppend.Empty(null),
            "complete native count exactly zero required");
        var heap=new SqlServerAppendNullableColumns.NativePartition(0,1,13,14,0);
        var original=new SqlServerAdditionalRequiredEmptyAppend.Unit(100,1,14,1);
        var lob=new SqlServerAdditionalRequiredEmptyAppend.Unit(101,2,13,1);
        var layout=new SqlServerAdditionalRequiredEmptyAppend.Layout(heap,1,[original]);
        var overflow=new SqlServerAdditionalRequiredEmptyAppend.Unit(102,3,14,1);
        var maxLayout=layout with{Units=[original,lob,overflow],LobFilegroup=1};
        Check(layout.EmptyAfter(layout,false)&&layout.EmptyAfter(maxLayout,true)&&!layout.EmptyAfter(maxLayout,false)&&!layout.EmptyAfter(layout,true),
            "fixed layout preserves all allocation identities, observed triple MAX requires exactly new LOB plus ROW_OVERFLOW");
        Check(!layout.EmptyAfter(maxLayout with{Units=[original with{Id=99},lob,overflow]},true)&&
            !layout.EmptyAfter(maxLayout with{Units=[original,lob with{Container=14},overflow]},true)&&
            !layout.EmptyAfter(maxLayout with{Units=[original,lob,overflow with{Container=13}]},true)&&
            !layout.EmptyAfter(maxLayout with{Units=[original,lob]},true)&&
            !layout.EmptyAfter(maxLayout with{Units=[original,lob,overflow with{Id=101}]},true)&&
            !layout.EmptyAfter(maxLayout with{Units=[original,lob,overflow with{Filegroup=2}]},true)&&
            !layout.EmptyAfter(maxLayout with{LobFilegroup=0},true)&&
            !layout.EmptyAfter(maxLayout with{Heap=heap with{HobtId=15}},true),
            "unexpected replacement, one-LOB-only, wrong LOB/overflow container, duplicate ID, filegroup or partition drift fail closed");
        var maxSuffix=new[]{Col("mv",3,"varchar",false,-1,0,0,coll),Col("mn",4,"nvarchar",false,-1,0,0,coll),Col("mb",5,"varbinary",false,-1,0)};
        var maxBefore=Snap([purePlain,old]);var maxSource=Snap([purePlain,old,..maxSuffix]);
        var maxScope=SqlServerAdditionalRequiredEmptyAppend.Describe(maxSource,maxBefore,Table,maxSuffix.Select(x=>x.Id).ToImmutableArray(),srcPhysical,dstPhysical)!;
        var maxMeta=maxScope.Proposal.Added.Select(c=>new SqlServerAdditionalScalar.NativeMetadata(16,c.Ordinal,c.SystemTypeId,c.SystemTypeId,c.CatalogBytes,c.Precision,c.Scale,c.Nullable,c.Collation,c.Collation is null?null:1252)).ToImmutableArray();
        Check(SqlServerAdditionalRequiredEmptyAppend.ObservedMaxEffectScope(maxScope.Proposal)&&
            SqlServerAdditionalRequiredEmptyAppend.ExactMaxNativeLayout(maxScope.Proposal,maxLayout,maxMeta)&&
            !SqlServerAdditionalRequiredEmptyAppend.ExactMaxNativeLayout(maxScope.Proposal,maxLayout,maxMeta.SetItem(0,maxMeta[0] with{CodePage=65001}))&&
            !SqlServerAdditionalRequiredEmptyAppend.ExactMaxNativeLayout(maxScope.Proposal,maxLayout with{Units=[original,lob]},maxMeta),
            "exact observed three MAX types/order/CP1252/two-int prefix and actual source native LOB/overflow layout only");
        Check(!SqlServerAdditionalRequiredEmptyAppend.ObservedMaxEffectScope(required.Proposal)&&
            !SqlServerAdditionalRequiredEmptyAppend.ObservedMaxEffectScope(maxScope.Proposal with{Added=[maxScope.Proposal.Added[0]]})&&
            !SqlServerAdditionalRequiredEmptyAppend.ObservedMaxEffectScope(maxScope.Proposal with{Added=maxScope.Proposal.Added.Reverse().ToImmutableArray()})&&
            !SqlServerAdditionalRequiredEmptyAppend.ObservedMaxEffectScope(maxScope.Proposal with{Added=maxScope.Proposal.Added.SetItem(0,maxScope.Proposal.Added[0] with{Collation="Latin1_General_100_CI_AS_SC_UTF8"})})&&
            !SqlServerAdditionalRequiredEmptyAppend.ObservedMaxEffectScope(maxScope.Proposal with{Old=[maxScope.Proposal.Old[0]]}),
            "unproven singleton, mixed finite/MAX, ordering, collation and old-prefix effect cannot be inferred");
        var requiredState=SqlServerAdapter.CatalogOnly(requiredSource,requiredBefore,"Server=fixture-src;Database=dbcmp","Server=fixture-dst;Database=dbcmp",srcPhysical,dstPhysical);
        var requiredReport=requiredState.Report;
        var requiredRequest=new SelectionRequest(requiredReport.SourceFingerprint,requiredReport.TargetFingerprint,requiredIds,
            SourceEndpoint:requiredReport.SourceEndpoint,TargetEndpoint:requiredReport.TargetEndpoint);
        var requiredPlan=SqlServerAdapter.PlanCatalog(requiredState,requiredRequest);
        Check(requiredReport.Differences.Where(d=>requiredIds.Contains(d.Id)).All(d=>d.SelectionGranularity==SqlServerAdditionalRequiredEmptyAppendReview.DraftLabel&&d.ExportSupported)&&
            !requiredReport.Differences.Any(d=>d.Id==Table.Id)&&requiredPlan.Script.Contains(required.Proposal.Sql)&&requiredPlan.Script.Contains("Application-only review")&&
            SqlServerAdditionalRequiredEmptyAppendReview.Prepare(requiredPlan,requiredReport) is null,
            "actual adapter owns exact required additional group as guarded application-only plan");
        Check(SqlServerAdditionalRequiredEmptyAppendReview.WebQualified&&!SqlServerAdditionalRequiredEmptyAppendReview.MaxLayoutNativeQualified&&
            !SqlServerAdditionalRequiredEmptyAppendReview.MaxLayoutWebQualified&&SqlServerAdditionalRequiredEmptyAppend.NativeGatePassed,
            "finite native/Web gate qualified; separate MAX layout native/Web gates remain closed");
        var forgedRequired=requiredPlan with{Changes=requiredPlan.Changes.Select(c=>c with{SelectionGranularity=SqlServerAdditionalRequiredEmptyAppendReview.ApplyLabel}).ToImmutableArray()};
        var wrongRoute=requiredPlan with{Changes=requiredPlan.Changes.Select(c=>c with{SelectionGranularity=SqlServerRequiredEmptyAppendReview.ApplyLabel}).ToImmutableArray()};
        Check(SqlServerAdditionalRequiredEmptyAppendReview.Prepare(forgedRequired,requiredReport) is null&&
            SqlServerAdditionalRequiredEmptyAppendReview.OwnsSelection(wrongRoute,requiredReport)&&SqlServerAdditionalRequiredEmptyAppendReview.Prepare(wrongRoute,requiredReport) is null&&
            SqlServerAdditionalRequiredEmptyAppendReview.OwnsSelection(requiredPlan with{Included=[Table.Id]},requiredReport)&&
            !SqlServerRequiredEmptyAppendReview.OwnsDifference(requiredReport,requiredIds[0])&&!SqlServerAdditionalAppendReview.OwnsDifference(requiredReport,requiredIds[0]),
            "forged admitted, finite, parent or nullable route cannot bypass extra required ownership");
        bool RequiredBlocked(SelectionRequest q){try{SqlServerAdapter.PlanCatalog(requiredState,q);return false;}catch(PlanBlockedException){return true;}}
        Check(RequiredBlocked(requiredRequest with{ObjectIds=[requiredIds[0]]})&&RequiredBlocked(requiredRequest with{ObjectIds=[requiredIds[1]]})&&
            RequiredBlocked(requiredRequest with{AllowDestructive=true}),"partial/gapped or destructive extra required review blocked");
        Console.WriteLine("Total: "+n);return 0;
    }
}
