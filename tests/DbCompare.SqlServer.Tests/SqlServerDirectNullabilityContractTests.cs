using System.Collections.Immutable;
using System.Text.Json.Nodes;
using DbCompare.Core;
using DbCompare.SqlServer;
using static DbCompare.SqlServer.SqlServerDirectNullabilityContract;

internal static class SqlServerDirectNullabilityContractTests
{
    internal static int Run()
    {
        int n=0;
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);n++;}
        var table=new ObjectKey(ObjectKind.Table,"dbo","t]able");
        var schema=new ObjectKey(ObjectKind.Schema,"dbo","dbo");
        var selected=new ObjectKey(ObjectKind.Column,"dbo","n]ame",table.Name);
        var id=new ObjectKey(ObjectKind.Column,"dbo","id",table.Name);
        var data=new ObjectKey(ObjectKind.Column,"dbo","payload",table.Name);
        var pk=new ObjectKey(ObjectKind.Constraint,"dbo","pk_t",table.Name);
        var pkIndex=new ObjectKey(ObjectKind.Index,"dbo","pk_t",table.Name);
        var df=new ObjectKey(ObjectKind.Constraint,"dbo","df_n",table.Name);
        var ck=new ObjectKey(ObjectKind.Constraint,"dbo","ck_payload",table.Name);
        var other=new ObjectKey(ObjectKind.Table,"dbo","unrelated");
        CatalogObject Obj(ObjectKey k,string def,params string[] deps)=>new(k,def,true,null,deps.ToImmutableArray());
        var ns=Obj(schema,"{\"owner\":\"dbo\"}");
        var unrelated=Obj(other,"target-only");
        const string collation="Latin1_General_100_CI_AS";
        JsonObject Column(ObjectKey k,int ordinal,bool nullable,string type="int",int bytes=4,int precision=10,int scale=0,string? coll=null,string? def=null)
        {
            var j=new JsonObject{["name"]=k.Name,["ordinal"]=ordinal,["typeSchema"]="sys",["typeName"]=type,["max_length"]=bytes,["precision"]=precision,
                ["scale"]=scale,["is_nullable"]=nullable,["is_ansi_padded"]=true,["collation_name"]=coll,["defaultDefinition"]=def,
                ["generated_always_type"]=0,["xml_collection_id"]=0};
            foreach(var f in new[]{"is_identity","is_computed","is_sparse","is_hidden","is_rowguidcol","is_filestream","is_column_set","is_masked","is_sensitive","has_user_statistics","has_legacy_default","has_bound_rule"})j[f]=false;
            foreach(var f in new[]{"encryption_type","computedDefinition","identitySeed","identityIncrement","identityNotForReplication"})j[f]=null;
            return j;
        }
        JsonObject Constraint(ObjectKey k,string type,string? col=null,string? definition=null)=>new(){
            ["name"]=k.Name,["type_desc"]=type,["constraintColumn"]=col,["definition"]=definition,["check_disabled"]=false,
            ["check_not_trusted"]=false,["check_not_for_replication"]=false,["check_uses_database_collation"]=false};
        JsonObject Index(string keyColumn)
        {
            var j=new JsonObject{["name"]=pkIndex.Name,["type_desc"]="NONCLUSTERED",["is_disabled"]=false,["has_filter"]=false,["filter_definition"]=null,
                ["serverDefaultFillFactor"]=0,["defaultFilegroup"]="PRIMARY",["is_hypothetical"]=false,["is_padded"]=false,["fill_factor"]=0,
                ["ignore_dup_key"]=false,["allow_row_locks"]=true,["allow_page_locks"]=true,["optimize_for_sequential_key"]=false,
                ["stats_no_recompute"]=false,["stats_incremental"]=false,["partitionCount"]=1,["compressed"]=false,
                ["is_primary_key"]=true,["is_unique_constraint"]=false,["is_unique"]=true,
                ["columns"]=new JsonArray(new JsonObject{["name"]=keyColumn,["key_ordinal"]=1,["partition_ordinal"]=0,["is_included_column"]=false,["is_descending_key"]=false})};
            return j;
        }
        JsonObject Parent(JsonObject[] cols,JsonObject[] constraints,JsonObject[] indexes)
        {
            var j=new JsonObject{["objectType"]="USER_TABLE",["temporal_type"]=0,["ledger_type"]=0,["text_in_row_limit"]=0,["durability"]=0,
                ["uses_ansi_nulls"]=true,["lock_escalation_desc"]="TABLE",["databaseCollation"]=collation,["defaultTableFilegroup"]="PRIMARY",
                ["columns"]=new JsonArray(cols.Select(c=>c.DeepClone()).ToArray()),
                ["children"]=new JsonArray(constraints.Select(c=>c.DeepClone()).ToArray()),["indexes"]=new JsonArray(indexes.Select(c=>c.DeepClone()).ToArray())};
            foreach(var f in new[]{"has_explicit_owner","has_security_policy","is_memory_optimized","is_filetable","is_external","is_node","is_edge","is_dropped_ledger_table","has_change_tracking","has_fulltext_index",
                "has_extended_properties","is_replicated","is_merge_published","is_sync_tran_subscribed","has_replication_filter","is_tracked_by_cdc","large_value_types_out_of_row","is_remote_data_archive_enabled"})j[f]=false;
            return j;
        }
        JsonObject Permission(string cls,string? sch,string? obj,string? col,string perm,string state="GRANT")=>new(){
            ["class_desc"]=cls,["objectSchema"]=sch,["objectName"]=obj,["columnName"]=col,["permission_name"]=perm,["state_desc"]=state,["grantee"]="writer",["grantor"]="dbo"};
        var pkey=new ObjectKey(ObjectKind.Permission,"dbo","database_permissions");
        var users=new ObjectKey(ObjectKind.Principal,"dbo","database_principals");
        var principal=Obj(users,"[{\"name\":\"writer\",\"roles\":null},{\"name\":\"dbo\",\"roles\":null}]");
        CatalogObject Permissions(bool explicitAcl)=>Obj(pkey,new JsonArray(
            (explicitAcl?new[]{Permission("DATABASE",null,null,null,"CONNECT"),Permission("SCHEMA",null,"dbo",null,"ALTER"),
                Permission("OBJECT_OR_COLUMN","dbo",table.Name,selected.Name,"SELECT"),Permission("OBJECT_OR_COLUMN","dbo",table.Name,null,"UPDATE"),
                Permission("OBJECT_OR_COLUMN","dbo",table.Name,data.Name,"SELECT","DENY")}:
                new[]{Permission("DATABASE",null,null,null,"CONNECT")}).Cast<JsonNode>().ToArray()).ToJsonString());
        CatalogSnapshot Snap(params CatalogObject[] objects)=>CatalogSnapshot.Create(Engine.SqlServer,objects,["SQL Server catalog major version: 16","global coverage incomplete"]);
        CatalogSnapshot Side(bool nullable,bool explicitAcl,bool source,int typeCase=0,bool affectedPk=false,bool identity=false,bool affectedCheck=false,bool wrongDefault=false)
        {
            var value=typeCase switch
            {
                1=>Column(selected,2,nullable,"varchar",12,0,0,collation),
                2=>Column(selected,2,nullable,"nvarchar",24,0,0,collation),
                3=>Column(selected,2,nullable,"varbinary",12,0,0),
                4=>Column(selected,2,nullable,"decimal",17,38,2),
                5=>Column(selected,2,nullable,"datetimeoffset",10,34,7),
                6=>Column(selected,2,nullable,"numeric",17,38,6),
                7=>Column(selected,2,nullable,"time",5,16,7),
                8=>Column(selected,2,nullable,"datetime2",8,27,7),
                9=>Column(selected,2,nullable,"date",3,10,0),
                10=>Column(selected,2,nullable,"bit",1,1,0),
                11=>Column(selected,2,nullable,"uniqueidentifier",16,0,0),
                12=>Column(selected,2,nullable,"char",4,0,0,collation),
                13=>Column(selected,2,nullable,"nchar",4,0,0,collation),
                14=>Column(selected,2,nullable,"binary",3,0,0),
                15=>Column(selected,2,nullable,"tinyint",1,3,0),
                16=>Column(selected,2,nullable,"smallint",2,5,0),
                17=>Column(selected,2,nullable,"bigint",8,19,0),
                _=>Column(selected,2,nullable,def:"((-7))")
            };
            if(identity){value["is_identity"]=true;value["identitySeed"]="1";value["identityIncrement"]="1";value["identityNotForReplication"]=false;}
            var idCol=Column(id,1,false);var payload=Column(data,3,true);
            var children=new List<(ObjectKey,JsonObject)>{(pk,Constraint(pk,"PRIMARY_KEY_CONSTRAINT")),
                (ck,Constraint(ck,"CHECK_CONSTRAINT",affectedCheck?selected.Name:data.Name,affectedCheck?"([n]]ame]>=(0))":"([payload]>=(0))"))};
            if(typeCase==0)children.Add((df,Constraint(df,"DEFAULT_CONSTRAINT",selected.Name,wrongDefault?"((1))":"((-7))")));
            var index=Index(affectedPk?selected.Name:id.Name);
            var all=new List<CatalogObject>{ns,Permissions(explicitAcl),principal,Obj(table,Parent([idCol,value,payload],children.Select(x=>x.Item2).ToArray(),[index]).ToJsonString()),
                Obj(id,idCol.ToJsonString(),table.Id),Obj(selected,value.ToJsonString(),table.Id),Obj(data,payload.ToJsonString(),table.Id),Obj(pkIndex,index.ToJsonString(),table.Id)};
            all.AddRange(children.Select(x=>Obj(x.Item1,x.Item2.ToJsonString(),table.Id)));
            if(!source)all.Add(unrelated);
            return Snap(all.ToArray());
        }
        NativeScalarValue I(long v)=>NativeScalarValue.Integer(v);
        ImmutableArray<NativeScalarValue> R(NativeScalarValue a,NativeScalarValue b,NativeScalarValue c)=>[a,b,c];
        var source=Side(false,false,true);var target=Side(true,true,false);
        var tighten=Analyze(source,target,selected);
        Check(tighten is {CanApply:false,Direction:Direction.Tighten,RequiresNoHistoricalNulls:true,PreservesAllValues:true,TargetAcl.Profile:AclProfile.ExplicitAssignments}&&
            tighten.Before.Length==3&&tighten.After.Length==3&&tighten.PreservedComponents.ToHashSet().SetEquals([id,data,pk,pkIndex,ck,df]),
            "multi-column direct tightening preserves named DEFAULT, CHECK and unaffected PK backing index; explicit ACL observed");
        var p=tighten!;
        Check(p.Sql=="ALTER TABLE [dbo].[t]]able] ALTER COLUMN [n]]ame] int NOT NULL;"&&!p.Sql.Contains("DEFAULT")&&!p.Sql.Contains("UPDATE"),
            "only direct nonfill ALTER, no default evaluation or rebuild");
        Check(p.ExpectedTarget.Objects.Single(o=>o.Key==pkey).Definition==target.Objects.Single(o=>o.Key==pkey).Definition&&
            p.ExpectedTarget.Objects.Single(o=>o.Key==users).Definition==target.Objects.Single(o=>o.Key==users).Definition&&
            p.ExpectedTarget.Objects.Single(o=>o.Key==other).Definition==unrelated.Definition&&
            p.ExpectedTarget.Objects.Single(o=>o.Key==table).Definition==source.Objects.Single(o=>o.Key==table).Definition,
            "exact expected target retains native security and all unrelated objects");
        var row1=R(I(1),I(-7),NativeScalarValue.Null);var row2=R(I(2),I(0),I(3));var row3=R(I(3),I(-7),I(4));
        Check(HistoricalRows(p,[row1,row2,row3],[row2,row3,row1])is {CanApply:false},"complete tuple witness preserves signed values, unselected NULL and reordering");
        Check(HistoricalRows(p,[row1,row2,row3],[R(I(1),I(0),NativeScalarValue.Null),R(I(2),I(-7),I(3)),row3])is null,
            "independent column multisets identical but tuple swap refused");
        Check(HistoricalRows(p,[R(I(1),NativeScalarValue.Null,I(9))],[R(I(1),I(-7),I(9))])is null,
            "historical NULL cannot become DEFAULT in direct tightening");
        Check(HistoricalRows(p,[row1],[R(I(1),I(-7),I(9))])is null&&HistoricalRows(p,[row1,row1],[row1])is null,
            "unselected value change and duplicate loss refused");
        Check(HistoricalRows(p,Enumerable.Repeat(row1,10001),Enumerable.Repeat(row1,10001))is null,"bounded full tuple witness never samples");
        var relax=Analyze(Side(true,false,true),Side(false,false,false),selected);
        Check(relax is {Direction:Direction.Relax,RequiresNoHistoricalNulls:false,TargetAcl.Profile:AclProfile.Ordinary}&&
            HistoricalRows(relax,[row1,row2],[row2,row1])is not null&&HistoricalRows(relax,[row1],[R(I(1),NativeScalarValue.Null,NativeScalarValue.Null)])is null,
            "direct relaxation permits future NULL only; no historical mutation");
        for(int type=1;type<=17;type++)
        {
            var finite=Analyze(Side(false,false,true,type),Side(true,false,false,type),selected);
            Check(finite is {CanApply:false,Before.Length:3}&&finite.Before[1].Type==finite.After[1].Type,"finite native direct nullability "+type);
            var token=type switch
            {
                1 or 3=>NativeScalarValue.NativeBytes([0xff,0x20]),
                2=>NativeScalarValue.NativeBytes([0x3d,0xd8,0,0xde,0x20,0]),
                4=>NativeScalarValue.ExactNumeric("-99999999999999999999999999999999999999",2),
                5=>new NativeScalarValue(NativeScalarValueKind.Temporal,"2027-01-01T12:00:00.1234567+05:00"),
                6=>NativeScalarValue.ExactNumeric("99999999999999999999999999999999999999",6),
                7=>new NativeScalarValue(NativeScalarValueKind.Temporal,"23:59:59.9999999"),
                8=>new NativeScalarValue(NativeScalarValueKind.Temporal,"0001-01-01T00:00:00.0000000"),
                9=>new NativeScalarValue(NativeScalarValueKind.Temporal,"2024-02-29"),
                10=>NativeScalarValue.Boolean(true),
                11=>new NativeScalarValue(NativeScalarValueKind.Guid,"ffffffff-ffff-ffff-ffff-ffffffffffff"),
                12=>NativeScalarValue.NativeBytes([0x61,0x20,0x20,0x20]),
                13=>NativeScalarValue.NativeBytes([0x61,0,0x20,0]),
                14=>NativeScalarValue.NativeBytes([0xff,0,0]),
                15=>I(255),16=>I(short.MinValue),_=>I(long.MinValue)
            };
            var nativeRow=R(I(1),token,I(9));
            Check(HistoricalRows(finite!,[nativeRow],[nativeRow]) is not null&&
                HistoricalRows(finite!,[R(I(1),NativeScalarValue.Null,I(9))],[nativeRow]) is null,
                "finite typed exact value retained; NULL not silently converted "+type);
        }
        Check(Analyze(Side(false,false,true,affectedPk:true),Side(true,true,false,affectedPk:true),selected)is null,"selected PK rejected");
        Check(Analyze(Side(false,false,true,identity:true),Side(true,true,false,identity:true),selected)is null,"identity selected rejected");
        Check(Analyze(Side(false,false,true,affectedCheck:true),Side(true,true,false,affectedCheck:true),selected)is null,"selected CHECK dependency rejected");
        Check(Analyze(Side(false,false,true,wrongDefault:true),target,selected)is null,"default mismatch not silently filled or recreated");
        Check(Analyze(Side(false,false,true,1),target,selected)is null,"simultaneous type change rejected");
        Check(Analyze(Snap(source.Objects.Where(o=>o.Key!=pkey).ToArray()),target,selected)is null,"missing logical ACL inventory rejected");
        Check(Analyze(Snap(source.Objects.Append(Obj(new(ObjectKind.View,"dbo","consumer"),"unknown",table.Id)).ToArray()),target,selected)is null,
            "unmodelled incident module rejected");
        var report=new ComparisonReport(Engine.SqlServer,source,target,[new(selected.Id,selected,ChangeAction.Change,source.Objects.Single(o=>o.Key==selected).Definition,target.Objects.Single(o=>o.Key==selected).Definition,false,null,[],[])],[],
            SourceEndpoint:new("source","dbcmp"),TargetEndpoint:new("target","dbcmp"));
        var req=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[selected.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
        SqlServerAdapter.PermissionRow P(int cls,int major,int minor,string permission,string state="G")=>new(new(cls,major,minor),10,1,"XX",permission,state);
        NativeAclObservation Observation(string host,string address,int oid,bool explicitAcl,bool owner,string fingerprint,string login)
        {
            var physical=new DropObservation(new(host,"dbcmp",5,address,1433),true,ImmutableDictionary<string,DropPhysicalObject>.Empty.Add(table.Id,
                new(table,1,oid,"U","2027-01-01T00:00:00")));
            ImmutableArray<SqlServerAdapter.PermissionRow> rows=explicitAcl?
                [P(0,0,0,"CONNECT"),P(3,1,0,"ALTER"),P(1,oid,2,"SELECT"),P(1,oid,0,"UPDATE"),P(1,oid,3,"SELECT","D")]:
                [P(0,0,0,"CONNECT")];
            return new(fingerprint,physical,new(true,true),rows,ModelJson.Hash(host+"security"),ModelJson.Hash(login),true,owner);
        }
        var a=Observation("src","172.16.0.2",101,false,false,source.Fingerprint,"reader");
        var b=Observation("dst","172.16.0.3",102,true,true,target.Fingerprint,"owner");
        var review=Bind(report,req,selected,a,b);
        Check(review is {CanApply:false}&&Bind(report,req,selected,a,b)?.ReviewSha256==review.ReviewSha256,"closed exact ACL native/physical review");
        Check(Bind(report,req,selected,a,b with{ActualOwnerReference=false})is null,"explicit ACL requires independent actual owner reference");
        Check(Bind(report,req,selected,a,b with{Visibility=new(true,false)})is null&&
            Bind(report,req,selected,a,b with{Rows=b.Rows.SetItem(2,P(1,102,1,"SELECT"))})is null,"missing native security visibility and wrong column ACL rejected");
        Check(Bind(report,req with{TargetFingerprint="stale"},selected,a,b)is null&&Bind(report,req with{AllowDestructive=true},selected,a,b)is null,
            "stale/destructive review refused");
        Check(Bind(report with{Differences=[report.Differences[0] with{SourceDefinition="unbound SQL"}]},req,selected,a,b)is null,
            "review refuses unrelated compared SQL or stale source definition");
        var access=new EffectiveAccess(true,false,false,false,false,true,true,true);
        var writer=b with{ActualOwnerReference=false,PrincipalIdentitySha256=ModelJson.Hash("writer"),Access=access};
        Check(WriterMatches(review!,writer),"actual separate non-owner writer with effective legitimate permissions and exact native ACL");
        Check(!WriterMatches(review!,writer with{Access=access with{Update=false}})&&!WriterMatches(review!,writer with{Access=access with{Alter=false}})&&
            !WriterMatches(review!,writer with{PrincipalIdentitySha256=a.PrincipalIdentitySha256})&&
            !WriterMatches(review!,writer with{Access=access with{DbOwner=true}}),"no permission inference, elevation or reader reuse");
        Check(WriterMatches(review!,writer with{Rows=writer.Rows.Reverse().ToImmutableArray()}),"permission row enumeration order does not change native assignment multiset");
        Check(!WriterMatches(review!,writer with{SecurityInventorySha256=ModelJson.Hash("changed roles")})&&
            !WriterMatches(review!,writer with{Rows=writer.Rows.SetItem(1,writer.Rows[1] with{GrantorId=11})}),
            "changed role/security or native grantor refused despite identical logical scopes");
        var post=writer with{CatalogFingerprint=p.ExpectedTarget.Fingerprint,Physical=writer.Physical with
        {Objects=writer.Physical.Objects.SetItem(table.Id,writer.Physical.Objects[table.Id] with{Modified="2027-01-01T00:00:01"})}};
        Check(WriterMatches(review!,post,true)&&!WriterMatches(review!,post with{Physical=post.Physical with
            {Objects=post.Physical.Objects.SetItem(table.Id,post.Physical.Objects[table.Id] with{ObjectId=999})}},true),
            "permitted selected table modification timestamp only, physical replacement refused");
        var relaxSource=Side(true,false,true);var relaxTarget=Side(false,false,false);
        var rr=report with{Source=relaxSource,Target=relaxTarget,Differences=[report.Differences[0] with
        {SourceDefinition=relaxSource.Objects.Single(o=>o.Key==selected).Definition,TargetDefinition=relaxTarget.Objects.Single(o=>o.Key==selected).Definition}]};
        var qr=req with{SourceFingerprint=rr.SourceFingerprint,TargetFingerprint=rr.TargetFingerprint};
        var ar=Observation("src","172.16.0.2",101,false,false,relaxSource.Fingerprint,"reader");
        var br=Observation("dst","172.16.0.3",102,false,false,relaxTarget.Fingerprint,"reader");
        var relaxation=Bind(rr,qr,selected,ar,br);
        Check(relaxation is not null&&WriterMatches(relaxation,br with{Access=access with{Update=false},PrincipalIdentitySha256=ModelJson.Hash("writer")}),
            "relaxation requires effective ALTER and SELECT, not inferred additional UPDATE privilege");
        string Inventory(bool nullable,string other="[]",bool drift=false)=>ModelJson.Serialize(new[]{
            "[{\"object_id\":102}]",
            new JsonArray(new JsonObject{["is_nullable"]=false},new JsonObject{["is_nullable"]=nullable},
                new JsonObject{["is_nullable"]=true,["drift"]=drift}).ToJsonString(),other,"[]","[]","[]","[]","[]"});
        Check(!SqlServerNativeDirectNullability.NativeGatePassed&&SqlServerNativeDirectNullability.PhysicalAfter(p,Inventory(true),Inventory(false)),
            "closed exact native selected nullable flag projection");
        Check(!SqlServerNativeDirectNullability.PhysicalAfter(p,Inventory(true),Inventory(false,other:"[{}]"))&&
            !SqlServerNativeDirectNullability.PhysicalAfter(p,Inventory(true),Inventory(false,drift:true))&&
            !SqlServerNativeDirectNullability.PhysicalAfter(p,Inventory(true),Inventory(true)),
            "native component physical or unrelated column drift refused");
        string WithStats(bool nullable,params object[] rows)
        {
            var inv=System.Text.Json.JsonSerializer.Deserialize<string[]>(Inventory(nullable))!;
            inv[7]=ModelJson.Serialize(rows);
            return ModelJson.Serialize(inv);
        }
        object Stat(int id,int col,bool automatic=true,bool user=false,bool indexed=false,bool filtered=false,bool noRecompute=false)=>
            new {stats_id=id,name="s"+id,auto_created=automatic,user_created=user,no_recompute=noRecompute,has_filter=filtered,
                index_backed=indexed,stats_columns=new[]{new {stats_column_id=1,column_id=col}}};
        var ownStat=Stat(4,2);var indexStat=Stat(2,3,false,false,true);var otherStat=Stat(5,3);
        Check(SqlServerNativeDirectNullability.PhysicalAfterExistingFill(p,WithStats(true,ownStat,indexStat,otherStat),WithStats(false,indexStat,otherStat))&&
            !SqlServerNativeDirectNullability.PhysicalAfter(p,WithStats(true,ownStat,indexStat,otherStat),WithStats(false,indexStat,otherStat)),
            "existing DEFAULT fill alone allows native drop of selected automatic single-column statistics");
        Check(!SqlServerNativeDirectNullability.PhysicalAfterExistingFill(p,WithStats(true,ownStat,indexStat,otherStat),WithStats(false,indexStat))&&
            !SqlServerNativeDirectNullability.PhysicalAfterExistingFill(p,WithStats(true,ownStat,indexStat),WithStats(false,ownStat))&&
            !SqlServerNativeDirectNullability.PhysicalAfterExistingFill(p,WithStats(true,Stat(4,2,false,true)),WithStats(false))&&
            !SqlServerNativeDirectNullability.PhysicalAfterExistingFill(p,WithStats(true,Stat(4,2,true,false,false,true)),WithStats(false))&&
            !SqlServerNativeDirectNullability.PhysicalAfterExistingFill(p,WithStats(true,Stat(4,2,true,false,false,false,true)),WithStats(false)),
            "unrelated, index-backed, user-created, filtered or no-recompute statistics preserved");
        Check(!SqlServerNativeDirectNullability.PhysicalAfterExistingFill(p,WithStats(true,ownStat),WithStats(false,Stat(6,2)))&&
            !SqlServerNativeDirectNullability.PhysicalAfterExistingFill(p,WithStats(true,new {stats_id=4,name="s4",auto_created=true}),WithStats(false))&&
            !SqlServerNativeDirectNullability.PhysicalAfterExistingFill(p,WithStats(true,ownStat),WithStats(true)),
            "new, incompletely observed statistics and missing nullability change refused");
        var noAuto=WithStats(true,indexStat,otherStat);var updatedAuto=WithStats(true,indexStat,ownStat,otherStat);
        Check(SqlServerNativeDirectNullability.PhysicalAfterExistingFillUpdate(p,noAuto,updatedAuto)&&
            SqlServerNativeDirectNullability.PhysicalAfterExistingFill(p,updatedAuto,WithStats(false,indexStat,otherStat)),
            "fill UPDATE may create the selected automatic statistic which ALTER natively invalidates");
        Check(!SqlServerNativeDirectNullability.PhysicalAfterExistingFillUpdate(p,noAuto,WithStats(true,indexStat,otherStat,Stat(7,3)))&&
            !SqlServerNativeDirectNullability.PhysicalAfterExistingFillUpdate(p,noAuto,WithStats(true,indexStat))&&
            !SqlServerNativeDirectNullability.PhysicalAfterExistingFillUpdate(p,noAuto,WithStats(true,indexStat,otherStat,ownStat,Stat(7,2))),
            "fill UPDATE refuses new unrelated statistics, deletion or multiple new statistics");
        Check(SqlServerNativeDirectNullability.PhysicalAfterExistingFillRollback(p,noAuto,updatedAuto,updatedAuto)&&
            SqlServerNativeDirectNullability.PhysicalAfterExistingFillRollback(p,noAuto,updatedAuto,noAuto)&&
            !SqlServerNativeDirectNullability.PhysicalAfterExistingFillRollback(p,noAuto,updatedAuto,WithStats(true,indexStat,otherStat,Stat(8,2))),
            "rollback permits only exact optimizer statistic already observed inside the fill transaction");
        var nr=R(I(1),I(-7),I(9));var n2=R(I(2),NativeScalarValue.Null,I(8));
        Check(SqlServerNativeDirectNullability.SameRows(p.Before,[nr,n2,nr],[nr,nr,n2])&&
            !SqlServerNativeDirectNullability.SameRows(p.Before,[nr,n2],[nr,R(I(2),I(-7),I(8))]),
            "native rollback retains full tuple, duplicates and incompatible NULL exactly");
        var fill=SqlServerNativeExistingDefaultFill.Analyze(source,target,selected);
        Check(fill is {CanApply:false}&&SqlServerNativeExistingDefaultFill.NativeGatePassed&&fill.Literal.Value==-7&&
            fill.Update.Contains("SET [n]]ame] = DEFAULT WHERE [n]]ame] IS NULL;"),"separate closed existing DEFAULT fill proposal, exact signed literal and typed UPDATE");
        var input=ImmutableArray.Create(R(I(1),NativeScalarValue.Null,I(9)),R(I(2),I(4),I(8)),R(I(1),NativeScalarValue.Null,I(9)));
        var effect=SqlServerNativeExistingDefaultFill.DescribeEffect(fill!,input);var filled=SqlServerNativeExistingDefaultFill.Filled(fill!,input);
        Check(effect is {Rows:3,NullCount:2}&&filled[0][1]==I(-7)&&filled[1].SequenceEqual(input[1])&&filled[2][1]==I(-7)&&
            SqlServerNativeDirectNullability.SameRows(fill!.Direct.After,filled,[filled[2],filled[0],filled[1]]),"exact reviewed effect fills only NULL, preserves duplicates and whole tuples");
        Check(SqlServerNativeExistingDefaultFill.DescribeEffect(fill!,[R(I(1),I(7),I(9))]) is null&&
            SqlServerNativeExistingDefaultFill.DescribeEffect(fill!,[]) is null&&SqlServerNativeExistingDefaultFill.Analyze(relaxSource,relaxTarget,selected) is null,
            "no NULL/no rows/relaxation are not silently delegated to fill");
        var aFill=new SqlServerNativeDirectNullability.Side(a,Inventory(false));var bFill=new SqlServerNativeDirectNullability.Side(b,Inventory(true));
        var boundFill=BindForFill(report,req,selected,a,b)!;
        var local=new SqlServerNativeDirectNullability.Review(boundFill,aFill,bFill,source,target);
        var assoc=new SqlServerNativeExistingDefaultFill.Association(5,102,2,"df_n","((-7))","a","b");
        var prepared=new SqlServerNativeExistingDefaultFill.Review(fill!,local,assoc,assoc,input,effect!,"reviewhash");
        Check(SqlServerNativeExistingDefaultFill.Accepts(prepared,new("reviewhash",2,true,true,true,true))&&
            !SqlServerNativeExistingDefaultFill.Accepts(prepared,new("reviewhash",1,true,true,true,true))&&
            !SqlServerNativeExistingDefaultFill.Accepts(prepared,new("reviewhash",2,true,false,true,true))&&prepared.Consume()&&!prepared.Consume(),
            "exact affected NULL count, effect approval and one-use review");
        // Signed bigint default association uses only the separate closed fill
        // recognizer; it never broadens the previously admitted direct route.
        CatalogSnapshot Big(CatalogSnapshot snap)
        {
            string literal="((-9223372036854775808.))";
            JsonObject Wide(JsonObject j){j["typeName"]="bigint";j["max_length"]=8;j["precision"]=19;j["defaultDefinition"]=literal;return j;}
            return CatalogSnapshot.Create(Engine.SqlServer,snap.Objects.Select(o=>
            {
                if(o.Key==selected)return o with{Definition=Wide(JsonNode.Parse(o.Definition)!.AsObject()).ToJsonString()};
                if(o.Key==df){var j=JsonNode.Parse(o.Definition)!.AsObject();j["definition"]=literal;return o with{Definition=j.ToJsonString()};}
                if(o.Key==table){var j=JsonNode.Parse(o.Definition)!.AsObject();Wide(j["columns"]![1]!.AsObject());
                    j["children"]!.AsArray().Single(x=>x!["name"]!.GetValue<string>()==df.Name)!["definition"]=literal;return o with{Definition=j.ToJsonString()};}
                return o;
            }),snap.CoverageLimits);
        }
        Check(Analyze(Big(source),Big(target),selected) is null&&
            SqlServerNativeExistingDefaultFill.Analyze(Big(source),Big(target),selected)?.Literal.Value==long.MinValue,
            "full signed bigint literal accepted only in separate closed fill recognition");
        var indexHeap=new JsonArray(new JsonObject{["index_id"]=0,["type"]=0});
        var partHeap=new JsonArray(new JsonObject{["index_id"]=0,["partition_number"]=1,["partition_id"]=111L,["hobt_id"]=222L,["data_compression"]=0});
        Check(SqlServerNativeDirectNullability.ExactJsonArray("[]")&&SqlServerNativeDirectNullability.ExactJsonArray("[{}]")&&
            !SqlServerNativeDirectNullability.ExactJsonArray("")&&!SqlServerNativeDirectNullability.ExactJsonArray(" ")&&
            !SqlServerNativeDirectNullability.ExactJsonArray("[")&&!SqlServerNativeDirectNullability.ExactJsonArray("null")&&
            !SqlServerNativeDirectNullability.ExactJsonArray("{}"),"only explicit valid JSON arrays prove inventory; empty stream or malformed JSON never means empty inventory");
        Check(SqlServerNativeDirectNullability.EmptyHeapShape(indexHeap,partHeap)&&
            !SqlServerNativeDirectNullability.EmptyHeapShape(new JsonArray(new JsonObject{["index_id"]=1,["type"]=1}),partHeap)&&
            !SqlServerNativeDirectNullability.EmptyHeapShape(indexHeap,new JsonArray()),"unallocated candidate requires exact observed single ordinary heap and partition; actual no rows separately proven");
        Check(HistoricalRows(p,[],[]) is not null&&SqlServerNativeDirectNullability.SameRows(p.Before,[],[]),"complete empty row witness is exact, not missing data");
        // Real provider comparison and plan, not a fabricated admitted label.
        CatalogSnapshot Heap(CatalogSnapshot snap)
        {
            var c=snap.CoverageLimits.Add(SqlServerSimpleIndexApply.UniqueTableEvidence(table)).Add(SqlServerEmptySchemaApply.DboPrincipalEvidence);
            var objs=snap.Objects.Where(o=>o.Key.Kind is not (ObjectKind.Constraint or ObjectKind.Index)&&o.Key!=other).Select(o=>
            {
                if(o.Key!=table)return o;
                var j=JsonNode.Parse(o.Definition)!.AsObject();j["children"]=null;j["indexes"]=null;return o with{Definition=j.ToJsonString()};
            });
            return CatalogSnapshot.Create(Engine.SqlServer,objs,c);
        }
        var hs=Heap(Side(false,false,true,2));var ht=Heap(Side(true,false,false,2));
        var hp=SqlServerNativeNullabilityReview.Candidate(hs,ht,selected);
        Check(hp is {Before.Length:3,Direction:Direction.Tighten}&&!SqlServerNativeNullabilityReview.Admitted(hp),
            "ordinary multicolumn native direct nullability recognized without activating gate");
        var aclOnly=SqlServerNativeNullabilityReview.Candidate(hs,Heap(Side(true,true,false,2)),selected);
        var componentsOnly=SqlServerNativeNullabilityReview.Candidate(Side(false,false,true,2),Side(true,false,false,2),selected);
        var aclAndComponents=SqlServerNativeNullabilityReview.Candidate(source,target,selected);
        Check(aclOnly is not null&&SqlServerNativeNullabilityReview.RequiresOwnerReference(aclOnly)&&
            !SqlServerNativeNullabilityReview.HasComponents(aclOnly)&&componentsOnly is not null&&SqlServerNativeNullabilityReview.HasComponents(componentsOnly)&&
            !SqlServerNativeNullabilityReview.HasExplicitScope(componentsOnly)&&aclAndComponents is not null&&
            SqlServerNativeNullabilityReview.HasComponents(aclAndComponents)&&SqlServerNativeNullabilityReview.RequiresOwnerReference(aclAndComponents),
            "compatible components, explicit ACL and combined multi-column scope are separately recognized");
        Check(!SqlServerNativeNullabilityReview.ComponentNativeGatePassed&&!SqlServerNativeNullabilityReview.ExplicitAclNativeGatePassed&&
            !SqlServerNativeNullabilityReview.Admitted(aclOnly!)&&!SqlServerNativeNullabilityReview.Admitted(componentsOnly!)&&!SqlServerNativeNullabilityReview.Admitted(aclAndComponents!),
            "component and explicit ACL gates remain independently closed");
        Check(SqlServerNativeNullabilityReview.QualifiedFamilyProfile(NativeScalarKind.NVarChar,2,0,false)&&
            SqlServerNativeNullabilityReview.QualifiedFamilyProfile(NativeScalarKind.Decimal,3,2,false)&&
            SqlServerNativeNullabilityReview.QualifiedFamilyProfile(NativeScalarKind.Numeric,3,2,true)&&
            SqlServerNativeNullabilityReview.QualifiedFamilyProfile(NativeScalarKind.UniqueIdentifier,2,0,true)&&
            !SqlServerNativeNullabilityReview.QualifiedFamilyProfile(NativeScalarKind.NVarChar,2,1,false)&&
            !SqlServerNativeNullabilityReview.QualifiedFamilyProfile(NativeScalarKind.Numeric,3,2,false)&&
            !SqlServerNativeNullabilityReview.QualifiedFamilyProfile(NativeScalarKind.Int,0,0,false),
            "specific native-proven family/component/ACL profiles, not global gate");
        var intOrdinary=SqlServerNativeNullabilityReview.Candidate(Side(false,false,true),Side(true,false,false),selected);
        var intExplicit=SqlServerNativeNullabilityReview.Candidate(Side(false,true,true),Side(true,true,false),selected);
        Check(intOrdinary is not null&&intExplicit is not null&&SqlServerNativeNullabilityReview.Admitted(intOrdinary)&&
            SqlServerNativeNullabilityReview.Admitted(intExplicit)&&!SqlServerNativeNullabilityReview.Admitted(aclAndComponents!),
            "initial native INT tighten ordinary/explicit symmetric profiles admitted; asymmetric ACL remains outside proof");
        var varcharIndexed=SqlServerNativeNullabilityReview.Candidate(Side(true,false,true,1),Side(false,false,false,1),selected)!;
        var varcharCheckOnly=varcharIndexed with{PreservedComponents=[id,data,ck]};
        Check(SqlServerNativeNullabilityReview.Admitted(varcharCheckOnly)&&!SqlServerNativeNullabilityReview.Admitted(varcharIndexed)&&
            !SqlServerNativeNullabilityReview.Admitted(varcharCheckOnly with{Direction=Direction.Tighten})&&
            !SqlServerNativeNullabilityReview.Admitted(varcharCheckOnly with{TargetAcl=p.TargetAcl,SourceAcl=p.TargetAcl})&&
            !SqlServerNativeNullabilityReview.Admitted(relax!)&&
            !SqlServerNativeNullabilityReview.Admitted(intOrdinary! with{Before=intOrdinary.Before.RemoveAt(0)}),
            "only ordinary unindexed VARCHAR(12) relax with unrelated CHECK; unproved directions, ACL mix, indexing and width remain closed");
        var actualOwner=b with{Access=new EffectiveAccess(true,false,true,false,true,true,true,true)};
        Check(SqlServerNativeNullabilityReview.OwnerReferenceMatches(aclAndComponents!,actualOwner)&&
            !SqlServerNativeNullabilityReview.OwnerReferenceMatches(aclAndComponents!,actualOwner with{ActualOwnerReference=false})&&
            !SqlServerNativeNullabilityReview.OwnerReferenceMatches(aclAndComponents!,actualOwner with{Access=actualOwner.Access! with{Sysadmin=true}})&&
            !SqlServerNativeNullabilityReview.OwnerReferenceMatches(aclAndComponents!,actualOwner with{Access=actualOwner.Access! with{OriginalLogin=false}})&&
            !SqlServerNativeNullabilityReview.OwnerReferenceMatches(aclAndComponents!,actualOwner with{Visibility=new(true,false)}),
            "actual independent owner required; role, impersonation and incomplete metadata cannot substitute");
        Check(SqlServerNativeNullabilityReview.Candidate(Side(false,false,true,affectedPk:true),Side(true,true,false,affectedPk:true),selected)is null&&
            SqlServerNativeNullabilityReview.Candidate(Side(false,false,true,affectedCheck:true),Side(true,true,false,affectedCheck:true),selected)is null,
            "selected dependent key/index or CHECK still rejected");
        var broadTarget=CatalogSnapshot.Create(Engine.SqlServer,target.Objects.Where(o=>o.Key!=other),target.CoverageLimits);
        var broadState=SqlServerAdapter.CatalogOnly(source,broadTarget,"Server=fixture-src;Database=dbcmp","Server=fixture-dst;Database=dbcmp",a.Physical,b.Physical);
        var broadReport=broadState.Report;
        var broadReq=new SelectionRequest(broadReport.SourceFingerprint,broadReport.TargetFingerprint,[selected.Id],SourceEndpoint:broadReport.SourceEndpoint,TargetEndpoint:broadReport.TargetEndpoint);
        var broadPlan=SqlServerAdapter.PlanCatalog(broadState,broadReq);
        Check(broadReport.Differences.Single(d=>d.Id==selected.Id).SelectionGranularity==SqlServerNativeNullabilityReview.DraftLabel&&
            broadPlan.Script.Contains(p.Sql)&&!p.Sql.Contains("UPDATE")&&broadPlan.Warnings.Any(w=>w.Contains("actual non-sysadmin database owner"))&&
            broadPlan.Warnings.Any(w=>w.Contains("constraints/keys/indexes"))&&SqlServerNativeNullabilityReview.Prepare(broadPlan,broadReport)is null,
            "actual multicolumn component and ACL direct review remains closed with exact owner warning, no fill");
        var state=SqlServerAdapter.CatalogOnly(hs,ht,"Server=fixture-src;Database=dbcmp","Server=fixture-dst;Database=dbcmp",
            a.Physical,b.Physical);
        var d=state.Report.Differences.Single(x=>x.Id==selected.Id);
        Check(d.SelectionGranularity==SqlServerNativeNullabilityReview.DraftLabel&&d.ExportSupported&&!state.Report.Differences.Any(x=>x.Id==table.Id),
            "actual adapter owns selected direct nullability change and explains parent");
        var routeReq=new SelectionRequest(state.Report.SourceFingerprint,state.Report.TargetFingerprint,[selected.Id],SourceEndpoint:state.Report.SourceEndpoint,TargetEndpoint:state.Report.TargetEndpoint);
        var routePlan=SqlServerAdapter.PlanCatalog(state,routeReq);
        Check(routePlan.Script.Contains(hp!.Sql)&&routePlan.Script.Contains("Application-only review")&&
            SqlServerNativeNullabilityReview.Prepare(routePlan,state.Report)is null,"actual direct nullability draft remains nonexecutable without native opaque review");
        var forged=routePlan with{Changes=routePlan.Changes.Select(c=>c with{SelectionGranularity=SqlServerNativeNullabilityReview.ApplyLabel}).ToImmutableArray()};
        var oldLabel=routePlan with{Changes=routePlan.Changes.Select(c=>c with{SelectionGranularity="Independent reviewed integer nullability tightening"}).ToImmutableArray()};
        Check(SqlServerNativeNullabilityReview.Prepare(forged,state.Report)is null&&SqlServerNativeNullabilityReview.OwnsSelection(oldLabel,state.Report)&&
            SqlServerNativeNullabilityReview.Prepare(oldLabel,state.Report)is null,"forged admitted or legacy label cannot fall through direct route");
        // Offline registry simulation only: no native result is implied by
        // this synthetic evidence. Exercise the exact dispatch predicate (not
        // the global closed experimental flag) and the opaque identity/replay
        // checks without an application test hook or database writes.
        var ordinarySource=Side(false,false,true);var ordinaryTarget=Side(true,false,false);
        var ordinaryReport=report with{Source=ordinarySource,Target=ordinaryTarget,Differences=[report.Differences[0] with{
            SourceDefinition=ordinarySource.Objects.Single(o=>o.Key==selected).Definition,
            TargetDefinition=ordinaryTarget.Objects.Single(o=>o.Key==selected).Definition}]};
        var ordinaryReq=req with{SourceFingerprint=ordinaryReport.SourceFingerprint,TargetFingerprint=ordinaryReport.TargetFingerprint};
        var oa=Observation("src","172.16.0.2",101,false,false,ordinarySource.Fingerprint,"reader");
        var ob=Observation("dst","172.16.0.3",102,false,false,ordinaryTarget.Fingerprint,"reader");
        var ordinaryNative=Bind(ordinaryReport,ordinaryReq,selected,oa,ob)!;
        var nativeReview=new SqlServerNativeDirectNullability.Review(ordinaryNative,new(oa,Inventory(false)),new(ob,Inventory(true)),ordinarySource,ordinaryTarget);
        var syntheticPlan=forged with{SourceFingerprint=ordinaryReport.SourceFingerprint,TargetFingerprint=ordinaryReport.TargetFingerprint,Script=ordinaryNative.Proposal.Sql};
        var opaque=new SqlServerNativeNullabilityReview.Bound(syntheticPlan,nativeReview);
        var exec=new SqlServerNativeNullabilityExecution(opaque);
        Check(!exec.Admitted&&!exec.MatchesPlan(syntheticPlan),"detached synthetic native scope cannot dispatch despite admitted family");
        var registry=(System.Runtime.CompilerServices.ConditionalWeakTable<ExportPlan,SqlServerNativeNullabilityReview.Bound>)
            typeof(SqlServerNativeNullabilityReview).GetField("Qualified",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!.GetValue(null)!;
        registry.Add(syntheticPlan,opaque);
        try
        {
            Check(!SqlServerNativeDirectNullability.NativeGatePassed&&exec.Admitted&&exec.MatchesPlan(syntheticPlan),
                "offline registered narrow native INT scope passes exact dispatch gate while broad native gate stays closed");
            var detached=new SqlServerNativeNullabilityExecution(new(syntheticPlan,nativeReview));
            Check(!detached.Admitted&&!detached.MatchesPlan(syntheticPlan)&&!exec.MatchesPlan(syntheticPlan with{}),
                "copied bound scope and copied plan identity are not a reviewed execution");
            var unprovedPlan=syntheticPlan with{Script=relax!.Sql};
            var unprovedNative=nativeReview with{Contract=nativeReview.Contract with{Proposal=relax}};
            var unproved=new SqlServerNativeNullabilityReview.Bound(unprovedPlan,unprovedNative);
            registry.Add(unprovedPlan,unproved);
            try{Check(!new SqlServerNativeNullabilityExecution(unproved).Admitted,"registered but unproved native family/direction remains closed");}
            finally{registry.Remove(unprovedPlan);}
            Check(opaque.Consume()&&!opaque.Consume()&&!exec.Admitted&&!exec.MatchesPlan(syntheticPlan),"consumed bound native scope cannot replay dispatch");
        }
        finally{registry.Remove(syntheticPlan);}
        var relaxHs=Heap(Side(true,false,true,2));var relaxHt=Heap(Side(false,false,false,2));
        Check(SqlServerNativeNullabilityReview.Candidate(relaxHs,relaxHt,selected)is {Direction:Direction.Relax},"reverse exact native direct route recognized");
        var legacyS=Heap(Side(false,false,true,17));var legacyT=Heap(Side(true,false,false,17));
        Check(SqlServerNullabilityExport.Build(legacyS,legacyT,_=>"-- legacy logical recognition").ContainsKey(selected.Id)&&
            SqlServerNativeNullabilityReview.Candidate(legacyS,legacyT,selected)is null,
            "previously admitted ordinary bigint direct route remains unchanged");
        // SQL Server's actual built-in public database role has ID zero;
        // default system object grants may target that principal. The former
        // catalogue predicate >0 omitted its name, defeating otherwise exact
        // ACL recognition. The actual inventory query must retain its row.
        Check(SqlServerAdapter.DatabasePrincipalInventorySql.Contains("p.principal_id>=0",StringComparison.Ordinal)&&
            !SqlServerAdapter.DatabasePrincipalInventorySql.Contains("p.principal_id>0",StringComparison.Ordinal),
            "actual SQL principal inventory includes native public ID zero");
        CatalogSnapshot Public(CatalogSnapshot snap,bool includePrincipal)
        {
            return CatalogSnapshot.Create(Engine.SqlServer,snap.Objects.Select(o=>
            {
                if(o.Key==pkey)
                {
                    var arr=JsonNode.Parse(o.Definition)!.AsArray();
                    arr.Add(new JsonObject{["class_desc"]="OBJECT_OR_COLUMN",["objectSchema"]="sys",["objectName"]="database_principals",
                        ["columnName"]=null,["permission_name"]="SELECT",["state_desc"]="GRANT",["grantee"]="public",["grantor"]="dbo"});
                    return o with{Definition=arr.ToJsonString()};
                }
                if(o.Key==users&&includePrincipal)
                {
                    var arr=JsonNode.Parse(o.Definition)!.AsArray();arr.Add(new JsonObject{["name"]="public",["type_desc"]="DATABASE_ROLE",["roles"]=null});
                    return o with{Definition=arr.ToJsonString()};
                }
                return o;
            }),snap.CoverageLimits);
        }
        var publicSource=Public(source,true);var publicTarget=Public(target,true);
        Check(Analyze(Public(source,false),publicTarget,selected)is null&&Analyze(publicSource,Public(target,false),selected)is null,
            "missing named grant recipient remains rejected rather than inferred");
        Check(Analyze(publicSource,publicTarget,selected)is {CanApply:false,TargetAcl.Profile:AclProfile.ExplicitAssignments},
            "complete observed native public role resolves legitimate existing system ACL");
        var publicReport=report with{Source=publicSource,Target=publicTarget};
        var publicRequest=req with{SourceFingerprint=publicReport.SourceFingerprint,TargetFingerprint=publicReport.TargetFingerprint};
        var nativePublic=new SqlServerAdapter.PermissionRow(new SqlServerAdapter.PermissionTarget(1,-101,0),0,1,"SL","SELECT","G");
        var pa=a with{CatalogFingerprint=publicSource.Fingerprint,Rows=a.Rows.Add(nativePublic)};
        var pb=b with{CatalogFingerprint=publicTarget.Fingerprint,Rows=b.Rows.Add(nativePublic)};
        var publicReview=Bind(publicReport,publicRequest,selected,pa,pb);
        Check(nativePublic.Known&&publicReview is not null&&Bind(publicReport,publicRequest,selected,pa,pb with{Rows=b.Rows})is null,
            "actual numeric ID-zero/native negative system object grant remains counted and bound");
        var publicWriter=pb with{ActualOwnerReference=false,PrincipalIdentitySha256=ModelJson.Hash("writer"),Access=access};
        Check(WriterMatches(publicReview!,publicWriter)&&!WriterMatches(publicReview!,publicWriter with{Rows=publicWriter.Rows.SetItem(publicWriter.Rows.Length-1,nativePublic with{GrantorId=8})}),
            "raw public assignment/grantor still immutable with actual writer authorization");
        Console.WriteLine("Total: "+n);return 0;
    }
}
