using System.Collections.Immutable;
using System.Text.Json.Nodes;
using DbCompare.Core;
using DbCompare.SqlServer;
using P=DbCompare.SqlServer.SqlServerMixedAdditionalSuffix;
using N=DbCompare.SqlServer.SqlServerMixedAdditionalSuffixNative;
using A=DbCompare.SqlServer.SqlServerAdditionalScalar;
using G=DbCompare.SqlServer.SqlServerAppendNullableColumns;
using M=DbCompare.SqlServer.SqlServerMixedMaxSuffixClosed;

internal static class MixedAdditionalSuffixOffline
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
    static CatalogObject Default(CatalogObject col,string text)=>new(new(ObjectKind.Constraint,"dbo","DF_"+col.Key.Name,Table.Name),
        new JsonObject{["name"]="DF_"+col.Key.Name,["type_desc"]="DEFAULT_CONSTRAINT",["constraintColumn"]=col.Key.Name,["definition"]=text}.ToJsonString(),true,null,[Table.Id]);
    internal static int Run()
    {
        int count=0;void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);count++;}
        const string utf8="Latin1_General_100_CI_AS_SC_UTF8";
        var id=Col("id",1,"int",false);var n=Col("n",2,"int");
        var fi=Col("tail_i",3,"int",false,def:"(-7)");
        var real=Col("tail_real",4,"real",false,4,24,def:"(-1.25)");
        var money=Col("tail_money",5,"money",true,8,19,4,def:"(12.3456)");
        var dt=Col("tail_plain",6,"datetime",true,8,23,3);
        var vc=Col("tail_vc",7,"varchar",false,8,0,0,utf8,def:"('A SCI')");
        var f=Col("tail_float",8,"float",true,8,53,def:"(2.125)");
        var sm=Col("tail_smallmoney",9,"smallmoney",false,4,10,4,def:"(-1.1250)");
        var sd=Col("tail_smdate",10,"smalldatetime",false,4,16,0,def:"('2024-02-29T12:30:00')");
        var suffix=new[]{fi,real,money,dt,vc,f,sm,sd};
        var defaults=suffix.Where(c=>JsonNode.Parse(c.Definition)?["defaultDefinition"] is not null)
            .Select(c=>Default(c,JsonNode.Parse(c.Definition)!["defaultDefinition"]!.GetValue<string>())).ToArray();
        var before=Snap([id,n]);var source=Snap([id,n,..suffix],defaults);
        var ids=suffix.Select(x=>x.Id).ToImmutableArray();
        var p=P.Project(source,before,Table,ids);
        Check(p is {CanApply:false}&&P.NativeGatePassed&&p.ExpectedTarget.Fingerprint==source.Fingerprint&&p.Added.Count(c=>c.Additional)==6&&
            p.Added.Count(c=>!c.Additional)==2&&p.Added.Count(c=>!c.Nullable)==5&&p.Sql.Contains("[tail_real] real NOT NULL")&&
            p.Sql.Contains("[tail_vc] varchar(8) COLLATE "+utf8+" NOT NULL")&&!p.Sql.Contains("WITH VALUES"),
            "mixed discriminated exact finite/extra whole suffix single atomic statement no gate");
        Check(P.Project(source,before,Table,ids.RemoveAt(0)) is null&&P.Project(source,before,Table,ids.Add(ids[0])) is null&&
            P.Project(source,before,Table,[ids[0]]) is null,"no gapped, partial or duplicate selection");
        Check(P.Project(Snap([id,n,..suffix],defaults[..^1]),before,Table,ids) is null&&
            P.Project(Snap([id,n,..suffix],defaults,permissions:"""[{"class_desc":"SCHEMA","objectName":"dbo"}]"""),before,Table,ids) is null,
            "incomplete DEFAULT association or explicit unreviewed ACL refused");
        var unsafeV=Change(vc,j=>j["defaultDefinition"]="('A ')");
        var unsafeSuffix=suffix.Select(c=>c.Key==vc.Key?unsafeV:c).ToArray();
        var unsafeDefaults=defaults.Select(c=>c.Key.Name=="DF_"+vc.Key.Name?Default(unsafeV,"('A ')"):c).ToArray();
        Check(P.Project(Snap([id,n,..unsafeSuffix],unsafeDefaults),before,Table,ids) is null,"required VARCHAR trailing space remains blocked, not normalized");
        var approximate=Change(real,j=>j["defaultDefinition"]="(0.1)");
        Check(P.Project(Snap([id,n,..suffix.Select(c=>c.Key==real.Key?approximate:c)],defaults.Select(c=>c.Key.Name=="DF_"+real.Key.Name?Default(approximate,"(0.1)"):c).ToArray()),before,Table,ids) is null,
            "approximate non-exact binary DEFAULT refused independently");
        var max=Col("bmax",4,"varbinary",true,-1,0,0);
        Check(P.Project(Snap([id,n,fi,max],[defaults[0]]),before,Table,[fi.Id,max.Id]) is null,"MAX mixed compound allocation not inferred from singleton reference");
        var plainFinite=Col("small",3,"smallint",true,2,5);
        var plainExtra=Col("r",4,"real",true,4,24);
        var plainText=Col("v",5,"varchar",true,8,0,0,utf8);
        var plain=P.Project(Snap([id,n,plainFinite,plainExtra,plainText]),before,Table,[plainFinite.Id,plainExtra.Id,plainText.Id]);
        Check(plain is {CanApply:false,HistoryRequired:false}&&plain.Added.All(x=>x.Constraint is null)&&!plain.Sql.Contains("DEFAULT")&&
            P.Project(Snap([id,n,plainFinite,Col("x",4,"int")]),before,Table,[plainFinite.Id,Col("x",4,"int").Id]) is null,
            "plain finite/additional suffix uses its own mixed contract; homogeneous groups excluded");
        var srcPhysical=Physical("src","172.18.0.2",101);var dstPhysical=Physical("dst","172.18.0.3",102);
        Check(N.Describe(source,before,Table,ids,srcPhysical,dstPhysical) is not null&&N.Describe(source,before,Table,ids,srcPhysical,srcPhysical) is null,
            "physical endpoint distinctness mandatory before native proof");
        var web=SqlServerAdapter.CatalogOnly(source,before,"Server=fixture-src;Database=dbcmp","Server=fixture-dst;Database=dbcmp",srcPhysical,dstPhysical);
        SelectionRequest Request(SqlServerAdapter.State st,params string[] selected)=>new(st.Report.SourceFingerprint,st.Report.TargetFingerprint,selected.ToImmutableArray(),false,false,st.Report.SourceEndpoint,st.Report.TargetEndpoint);
        bool Blocked(SqlServerAdapter.State st,SelectionRequest r){try{_=SqlServerAdapter.PlanCatalog(st,r);return false;}catch(PlanBlockedException){return true;}}
        var groups=SqlServerMixedAdditionalSuffixReview.Groups(source,before);
        Check(groups is [{Proposal:not null}]&&groups[0].Columns.Length==8&&groups[0].Defaults.Length==7&&
            web.Report.Differences.Where(x=>ids.Contains(x.Id)).Count()==8&&web.Report.Differences.Where(x=>ids.Contains(x.Id)).All(x=>x.ExportSupported&&x.SelectionGranularity==SqlServerMixedAdditionalSuffixReview.DraftLabel)&&
            !web.Report.Differences.Any(x=>x.Key==Table||defaults.Any(d=>d.Id==x.Id)),
            "actual comparison owns whole mixed suffix and folds every named DEFAULT into the typed group");
        var webPlan=SqlServerAdapter.PlanCatalog(web,Request(web,ids.Reverse().ToArray()));
        Check(webPlan.Changes.Length==8&&webPlan.Script.Contains("Application-only review")&&webPlan.Script.Contains(p!.Sql)&&
            SqlServerMixedAdditionalSuffixReview.WebQualified&&SqlServerMixedAdditionalSuffixReview.IsScope(webPlan)&&
            SqlServerMixedAdditionalSuffixReview.Prepare(webPlan,web.Report) is null,
            "actual mixed native guarded preview, qualified independent Web gate and no generic execution");
        Check(Blocked(web,Request(web,ids.Skip(1).ToArray()))&&Blocked(web,Request(web,ids[0]))&&Blocked(web,Request(web,defaults[0].Id))&&
            Blocked(web,Request(web,Table.Id))&&Blocked(web,Request(web,ids.ToArray()) with{HistoricalDefaultIntent=HistoricalDefaultIntents.FillNewNullableRowsWithDefault}),
            "gap, partial, DEFAULT-only, whole parent, and alternate historical intent cannot split group");
        var maxState=SqlServerAdapter.CatalogOnly(Snap([id,n,fi,max],[defaults[0]]),before,"Server=fixture-src;Database=dbcmp","Server=fixture-dst;Database=dbcmp",srcPhysical,dstPhysical);
        Check(SqlServerMixedAdditionalSuffixReview.Groups(maxState.Report.Source,before) is [{Proposal:null}]&&
            maxState.Report.Differences.Where(d=>d.Id==fi.Id||d.Id==max.Id).All(d=>!d.ExportSupported)&&
            Blocked(maxState,Request(maxState,fi.Id))&&Blocked(maxState,Request(maxState,fi.Id,max.Id)),
            "MAX compound is owned but unqualified; no finite singleton or mixed dispatch fallback");
        var plainState=SqlServerAdapter.CatalogOnly(Snap([id,n,plainFinite,plainExtra,plainText]),before,"Server=fixture-src;Database=dbcmp","Server=fixture-dst;Database=dbcmp",srcPhysical,dstPhysical);
        var plainPlan=SqlServerAdapter.PlanCatalog(plainState,Request(plainState,plainText.Id,plainExtra.Id,plainFinite.Id));
        Check(plainPlan.Script.Contains(plain!.Sql)&&plainPlan.Changes.Length==3&&SqlServerMixedAdditionalSuffixReview.Prepare(plainPlan,plainState.Report)is null&&
            SqlServerMixedAdditionalSuffixReview.Groups(Snap([id,n,plainFinite]),before).IsEmpty,
            "plain mixed complete group stays closed without affecting homogeneous finite lane");
        (G.Side Graph,ImmutableArray<N.NativeMeta> Meta,ImmutableArray<N.NativeDefault> Defs) Native(bool full)
        {
            var entries=full?p!.All:p!.Old;int tableId=full?101:102;var physical=full?srcPhysical:dstPhysical;
            var meta=entries.Select(c=>{
                var extra=c.Extra;var finite=c.FiniteShape;var type=extra?.SystemTypeId??finite!.SystemTypeId;
                var m=new A.NativeMetadata(16,c.Ordinal,type,type,extra?.CatalogBytes??finite!.Bytes,extra?.Precision??finite!.Precision,extra?.Scale??finite!.Scale,
                    c.Nullable,extra?.Collation??finite?.Spec.Collation?.Name,finite?.Spec.Collation is null?null:65001);
                return new N.NativeMeta(m,c.Constraint is null?0:1000+c.Ordinal,0);
            }).ToImmutableArray();
            var columns=entries.Zip(meta).Select(x=>new G.NativeColumn(x.First.Ordinal,x.First.Key.Name,x.Second.Column.SystemTypeId,x.Second.Column.UserTypeId,x.Second.Column.MaxLength,
                x.Second.Column.Precision,x.Second.Column.Scale,x.Second.Column.Collation,x.Second.Column.Nullable,false,x.Second.DefaultId,null,null,null,null)).ToImmutableArray();
            var defs=entries.Where(c=>c.Constraint is not null).Select(c=>new N.NativeDefault(1000+c.Ordinal,tableId,c.Ordinal,c.Constraint!.Key.Name,
                JsonNode.Parse(c.Constraint.Definition)!["definition"]!.GetValue<string>())).ToImmutableArray();
            var children=defs.Select(d=>new G.NativeChild(d.Id,d.Name,"D",tableId,"created","modified",d.Ordinal,null)).ToImmutableArray();
            var graph=new G.NativeTable(tableId,1,"created",entries.Length,1,columns,children,[new(0,null,0,false,false,false,1)],[new(0,1,13,14,0)],[],[]);
            return(new(full?source:before,physical,graph),meta,defs);
        }
        var a=Native(true);var b=Native(false);
        var af=N.BindColumns(a.Graph,p!,true,a.Meta,a.Defs);var bf=N.BindColumns(b.Graph,p!,false,b.Meta,b.Defs);
        Check(!af.IsDefault&&af.Length==10&&!bf.IsDefault&&bf.Length==2&&af.Count(x=>x.Extra is not null)==6,
            "complete independent observed shape/codepage/default parent/ordinal binds discriminated lanes");
        Check(N.BindColumns(a.Graph,p!,true,a.Meta.SetItem(6,a.Meta[6] with{Column=a.Meta[6].Column with{CodePage=1252}}),a.Defs).IsDefault&&
            N.BindColumns(a.Graph,p!,true,a.Meta.SetItem(3,a.Meta[3] with{DefaultId=99}),a.Defs).IsDefault&&
            N.BindColumns(a.Graph,p!,true,a.Meta,a.Defs.SetItem(0,a.Defs[0] with{TableId=999})).IsDefault&&
            N.BindColumns(a.Graph,p!,true,a.Meta,a.Defs.SetItem(0,a.Defs[0] with{Definition="(999)"})).IsDefault,
            "codepage, DEFAULT identity/parent and exact definition tampering rejected");
        P.Cell F(int value)=>new(NativeScalarValue.Integer(value),null);
        P.Cell NullFinite()=>new(NativeScalarValue.Null,null);
        var oldRows=ImmutableArray.Create<ImmutableArray<P.Cell>>([F(1),NullFinite()],[F(1),NullFinite()],[F(2),F(9)]);
        var effect=P.Review(p!,bf,af,oldRows);
        var after=oldRows.Select(row=>row.AddRange(p!.Added.Select(x=>x.Historical))).ToImmutableArray();
        Check(effect is {RequiredCells:15}&&effect.Before.Count==3&&P.Verify(effect,af,after.Reverse().ToImmutableArray()),
            "whole mixed tuple digest preserves duplicate rows, historical required literal and nullable NULL");
        Check(!P.Verify(effect!,af,after.RemoveAt(0))&&!P.Verify(effect!,af,after.SetItem(1,after[1].SetItem(0,F(9))))&&
            !P.Verify(effect!,af,after.SetItem(1,after[1].SetItem(3,new(null,A.Ieee(1.25f)))))&&
            !P.Verify(effect!,af,after.SetItem(1,after[1].SetItem(4,new(null,A.Cell.Money(8,123456))))),
            "lost duplicate, changed old tuple, extra IEEE/literal or nullable historical fill refused");
        Check(!P.Verify(effect!,af,after.SetItem(0,after[0].SetItem(2,new(null,A.Ieee(-7f)))))&&
            !P.Verify(effect!,af,after.SetItem(0,after[0].SetItem(3,new(NativeScalarValue.Integer(-1),null)))),
            "finite/additional lanes cannot be coerced or interchanged");
        var changed=after.SetItem(0,after[0].SetItem(0,F(2))).SetItem(2,after[2].SetItem(0,F(1)));
        Check(!P.Verify(effect!,af,changed),"same independent column bags must not hide a changed row association");
        var scope=N.Describe(source,before,Table,ids,srcPhysical,dstPhysical)! with{Proposal=p!};
        N.Side MakeSide((G.Side Graph,ImmutableArray<N.NativeMeta> Meta,ImmutableArray<N.NativeDefault> Defs) x,
            ImmutableArray<P.ColumnBinding> bindings,ImmutableArray<ImmutableArray<P.Cell>> values,int objectId)=>
            new(x.Graph,x.Meta,x.Defs,bindings,new(objectId,1,13,14,1000),ModelJson.Hash("acl/counters"),ModelJson.Hash("other layout"),
                ModelJson.Hash("other statistics"),P.CaptureRows(bindings,values)!,values);
        var sourceSide=MakeSide(a,af,after,101);var targetSide=MakeSide(b,bf,oldRows,102);
        var review=N.Bind(scope,sourceSide,targetSide);
        var consent=N.ExactConsent(review!);
        Check(review is not null&&N.Accepts(review,consent)&&!N.Accepts(review,consent with{RowCount=4})&&
            !N.Accepts(review,consent with{RequiredCells=14})&&!N.Accepts(review,consent with{EffectSha256="different"})&&
            !N.Accepts(review,consent with{HistoricalConfirmed=false})&&
            !N.Accepts(review,consent with{Backup=false})&&!N.Accepts(review,consent with{Maintenance=false}),
            "complete native mixed effect and row/cell count, physical observations and explicit reviewed confirmations bound");
        Check(N.Bind(scope,sourceSide,targetSide with{Layout=targetSide.Layout with{ObjectId=999}}) is null&&
            N.Bind(scope,sourceSide,targetSide with{Rows=targetSide.Rows with{Count=4}}) is null,
            "substituted native allocation identity or incomplete tuple witness cannot bind");
        const string unicodeColl="Latin1_General_100_CI_AS_SC";
        var maxSmall=Col("tail_n",3,"smallint",false,2,5,def:"(-7)");
        var maxV=Col("tail_vmax",4,"varchar",true,-1,0,0,utf8,def:"('A SCI')");
        var maxNv=Col("tail_nvmax",5,"nvarchar",true,-1,0,0,unicodeColl);
        var maxB=Col("tail_bmax",6,"varbinary",false,-1,0,0,def:"(0x00AF00FF)");
        var maxBit=Col("tail_bit",7,"bit",true,1,1);
        var maxCols=new[]{maxSmall,maxV,maxNv,maxB,maxBit};var maxIds=maxCols.Select(x=>x.Id).ToImmutableArray();
        var maxDefs=new[]{Default(maxSmall,"(-7)"),Default(maxV,"('A SCI')"),Default(maxB,"(0x00AF00FF)")};
        var maxSource=Snap([id,n,..maxCols],maxDefs);var closedMax=P.ProjectMax(maxSource,before,Table,maxIds.Reverse().ToImmutableArray());
        Check(closedMax is {CanApply:false}&&P.MaxProfile(closedMax)&&P.ExactProposal(closedMax)&&closedMax.ExpectedTarget.Fingerprint==maxSource.Fingerprint&&
            closedMax.Sql.Contains("varchar(max) COLLATE "+utf8+" NULL")&&closedMax.Sql.Contains("nvarchar(max) COLLATE "+unicodeColl+" NULL")&&
            closedMax.Sql.Contains("varbinary(max) NOT NULL")&&P.Project(maxSource,before,Table,maxIds) is null&&
            N.Describe(maxSource,before,Table,maxIds,srcPhysical,dstPhysical) is null&&N.DescribeMax(maxSource,before,Table,maxIds,srcPhysical,dstPhysical) is {Max:true}&&M.QualifiedReference is {Pattern:M.Pattern.OneLobAndRowOverflow},
            "exact large mixed MAX profile available only as closed descriptor, ordinary native/normal path remains unchanged");
        Check(P.ProjectMax(maxSource,before,Table,maxIds.RemoveAt(0)) is null&&P.ProjectMax(maxSource,before,Table,maxIds.Add(maxIds[0])) is null&&
            P.ProjectMax(source,before,Table,ids) is null&&P.ProjectMax(Snap([id,n,maxSmall,Change(maxV,j=>j["collation_name"]=unicodeColl),maxNv,maxB,maxBit],maxDefs),before,Table,maxIds) is null,
            "MAX profile rejects gaps, duplicate, non-MAX and unproved codepage declaration");
        var maxWeb=SqlServerAdapter.CatalogOnly(maxSource,before,"Server=fixture-src;Database=dbcmp","Server=fixture-dst;Database=dbcmp",srcPhysical,dstPhysical);
        var maxWebPlan=SqlServerAdapter.PlanCatalog(maxWeb,Request(maxWeb,maxIds.Reverse().ToArray()));
        Check(SqlServerMixedAdditionalSuffixReview.Groups(maxSource,before) is [{Proposal:null}]&&
            SqlServerMixedMaxSuffixReview.Groups(maxSource,before) is [{Proposal:not null}]&&
            maxWeb.Report.Differences.Where(x=>maxIds.Contains(x.Id)).Count()==5&&
            maxWeb.Report.Differences.Where(x=>maxIds.Contains(x.Id)).All(x=>x.ExportSupported&&x.SelectionGranularity==SqlServerMixedMaxSuffixReview.DraftLabel)&&
            !maxWeb.Report.Differences.Any(x=>x.Key==Table||maxDefs.Any(d=>d.Id==x.Id))&&
            maxWebPlan.Script.Contains(closedMax!.Sql)&&SqlServerMixedMaxSuffixReview.IsScope(maxWebPlan)&&
            SqlServerMixedMaxSuffixReview.Prepare(maxWebPlan,maxWeb.Report) is null&&SqlServerMixedMaxSuffixReview.GateReady==(M.NativeGatePassed&&M.WebGatePassed)&&
            SqlServerMixedAdditionalSuffixReview.Prepare(maxWebPlan,maxWeb.Report) is null,
            "complete MAX profile has separate guarded Web draft, exact gate state and no dispatch without actual review");
        Check(Blocked(maxWeb,Request(maxWeb,maxIds.Skip(1).ToArray()))&&Blocked(maxWeb,Request(maxWeb,maxIds[0]))&&
            Blocked(maxWeb,Request(maxWeb,maxDefs[0].Id))&&Blocked(maxWeb,Request(maxWeb,Table.Id))&&
            Blocked(maxWeb,Request(maxWeb,maxIds.ToArray()) with{HistoricalDefaultIntent=HistoricalDefaultIntents.FillNewNullableRowsWithDefault}),
            "MAX gap, singleton, DEFAULT, parent or alternate intent cannot split group");
        var maxMeta=closedMax!.All.Select(c=>{
            var ex=c.Extra;var finiteShape=c.FiniteShape;int code=ex?.SystemTypeId??finiteShape!.SystemTypeId;
            return new A.NativeMetadata(16,c.Ordinal,code,code,ex?.CatalogBytes??finiteShape!.Bytes,ex?.Precision??finiteShape!.Precision,ex?.Scale??finiteShape!.Scale,c.Nullable,
                ex?.Collation,ex?.Kind switch{A.Kind.VarCharMax=>65001,A.Kind.NVarCharMax=>1252,_=>(int?)null});
        }).ToImmutableArray();
        var vb=System.Text.Encoding.ASCII.GetBytes(new string('A',9000)+"Z");var nb=System.Text.Encoding.Unicode.GetBytes(new string('漢',4500)+"𝄞 ");var bb=System.Text.Encoding.ASCII.GetBytes(new string('X',9000)+"Y");
        P.Cell Raw(int index,byte[] bytes)=>new(null,M.CompleteBytes(closedMax!.Added[index].Extra!,bytes.LongLength,bytes)!);
        ImmutableArray<P.Cell> largeRow=[F(91),NullFinite(),F(42),Raw(1,vb),Raw(2,nb),Raw(3,bb),new(NativeScalarValue.Boolean(true),null)];
        var different=largeRow.SetItem(0,F(92)).SetItem(3,Raw(1,System.Text.Encoding.ASCII.GetBytes(new string('B',9000)+"Y")));
        var largeRows=ImmutableArray.Create(largeRow,largeRow,different);var bytes=M.BindBytes(closedMax,maxMeta,maxMeta.Take(2).ToImmutableArray(),largeRows,oldRows);
        Check(bytes is not null&&bytes.Source.Count==3&&bytes.Source.Bytes>8000*9&&bytes.Historical.RequiredCells==6&&
            bytes.Source.RowsSha256==M.BindBytes(closedMax,maxMeta,maxMeta.Take(2).ToImmutableArray(),largeRows.Reverse().ToImmutableArray(),oldRows)!.Source.RowsSha256&&
            bytes.Source.RowsSha256!=M.BindBytes(closedMax,maxMeta,maxMeta.Take(2).ToImmutableArray(),largeRows.RemoveAt(0),oldRows)!.Source.RowsSha256,
            "full native MAX bytes >8000 and duplicate complete row witness, exact historical required literals/nullable NULL");
        Check(M.BindBytes(closedMax,maxMeta,maxMeta.Take(2).ToImmutableArray(),[largeRow.SetItem(3,Raw(1,vb[..10]))],oldRows) is null,"short mixed MAX source does not silently enter exact large profile");
        var altered=vb.ToArray();altered[^1]=0;
        Check(bytes!.Source!=M.BindBytes(closedMax,maxMeta,maxMeta.Take(2).ToImmutableArray(),largeRows.SetItem(0,largeRow.SetItem(3,Raw(1,altered))),oldRows)!.Source&&
            M.CompleteBytes(closedMax.Added[1].Extra!,vb.LongLength,vb[..8000]) is null&&
            M.CompleteBytes(closedMax.Added[2].Extra!,nb.LongLength-1,nb[..^1]) is null&&M.CompleteBytes(closedMax.Added[3].Extra!,null,null) is null&&
            M.BindBytes(closedMax,maxMeta.SetItem(3,maxMeta[3] with{CodePage=1252}),maxMeta.Take(2).ToImmutableArray(),largeRows,oldRows) is null&&
            M.BindBytes(closedMax,maxMeta,maxMeta.Take(2).ToImmutableArray().SetItem(0,maxMeta[0] with{ColumnId=9}),largeRows,oldRows) is null,
            "MAX prefix/truncation, altered trailing byte, odd UTF16, illegal NULL or codepage/old metadata drift refused");
        var expectedMax=oldRows.Select(row=>row.AddRange(closedMax.Added.Select(x=>x.Historical))).ToImmutableArray();
        Check(P.Verify(bytes.Historical,bytes.All,expectedMax)&&!P.Verify(bytes.Historical,bytes.All,expectedMax.SetItem(0,expectedMax[0].SetItem(5,Raw(3,bb))))&&
            !P.Verify(bytes.Historical,bytes.All,expectedMax.SetItem(0,expectedMax[0].SetItem(3,Raw(1,vb)))),"exact small historical literal and nullable NULL, not source MAX data");
        var plainLayout=new M.Layout(102,1,13,14,0,[new(1000,1,14,1)]);
        var lobLayout=plainLayout with{LobFilegroup=1,Units=[new(1000,1,14,1),new(1001,2,13,1)]};
        var compoundLayout=lobLayout with{Units=lobLayout.Units.Add(new(1002,3,14,1))};
        Check(M.Classify(plainLayout,lobLayout) is {Pattern:M.Pattern.OneLob,Added.Length:1}&&M.Classify(plainLayout,compoundLayout) is {Pattern:M.Pattern.OneLobAndRowOverflow,Added.Length:2}&&
            M.Classify(plainLayout,plainLayout) is null&&M.Classify(plainLayout,compoundLayout with{Units=[new(999,1,14,1),new(1001,2,13,1),new(1002,3,14,1)]}) is null&&
            M.Classify(plainLayout,compoundLayout with{Units=compoundLayout.Units.SetItem(2,new(1002,3,13,1))}) is null&&
            M.Classify(plainLayout,compoundLayout with{Units=compoundLayout.Units.SetItem(1,new(1001,2,13,2))}) is null&&
            M.Classify(plainLayout,compoundLayout with{Hobt=99}) is null,"pure observation classifies only one LOB or one LOB+ROW_OVERFLOW addition preserving original heap/unit/FG and exact containers");
        var sourceLayout=compoundLayout with{ObjectId=101};var unproved=new M.ReferenceRule(M.Pattern.OneLobAndRowOverflow,ModelJson.Hash("synthetic not native reference"));
        var fabricated=new M.PhysicalReview(bytes,srcPhysical.Identity!,dstPhysical.Identity!,sourceLayout,plainLayout,unproved,ModelJson.Hash("synthetic"));
        var maxConsent=new M.Consent(fabricated.EffectSha256,bytes.Historical.EffectSha256,3,6,true,true,true,true,true);
        Check(!M.Accepts(fabricated,maxConsent)&&M.Observe(fabricated,maxConsent,plainLayout,compoundLayout) is null&&M.Warning(unproved) is null&&
            !M.RolledBack(fabricated,dstPhysical.Identity!,plainLayout),"no fabricated reference or consent can create MAX admission");
        var reviewed=M.Prepare(bytes,srcPhysical.Identity!,dstPhysical.Identity!,sourceLayout,plainLayout)!;
        var consentPhysical=new M.Consent(reviewed.EffectSha256,bytes.Historical.EffectSha256,3,6,true,true,true,true,true);
        Check(reviewed.Reference.Pattern==M.Pattern.OneLobAndRowOverflow&&M.Warning(reviewed.Reference)!.Contains("one LOB and one ROW_OVERFLOW")&&
            M.Accepts(reviewed,consentPhysical)==M.NativeGatePassed&&!M.Accepts(reviewed,consentPhysical with{PhysicalConfirmed=false})&&
            !M.Accepts(reviewed,consentPhysical with{EffectSha256="wrong"})&&M.Observe(reviewed,consentPhysical,plainLayout,lobLayout) is null,
            "exact actual reference pattern and separate physical consent; one LOB alone remains rejected");
        var observedPhysical=M.Observe(reviewed,consentPhysical,plainLayout,compoundLayout);
        Check((observedPhysical is not null)==M.NativeGatePassed&& (observedPhysical is null||M.Committed(observedPhysical,dstPhysical.Identity!,compoundLayout)&&
            !M.Committed(observedPhysical,dstPhysical.Identity!,compoundLayout with{Units=compoundLayout.Units.SetItem(2,new(1003,3,14,1))})),"native gate and exact fresh observed allocation IDs bind independent committed readback");
        Console.WriteLine("Total: "+count);return 0;
    }
}
