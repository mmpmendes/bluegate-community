using System.Collections.Immutable;
using System.Text.Json.Nodes;
using DbCompare.Core;
using DbCompare.SqlServer;
using K=DbCompare.SqlServer.SqlServerSchemaCompositionGraph.Kind;

internal static class OrdinarySchemaCompositionOffline
{
    static int passes;
    static void Check(bool good,string label){if(!good)throw new InvalidOperationException(label);passes++;Console.WriteLine("PASS "+label);}
    static CatalogObject[] Rewrite(CatalogObject[] group,Func<JsonObject,JsonObject> change)
    {
        // Match table's nested metadata and separate objects after a test edit.
        return group.Select(o=>{
            if(o.Key.Kind==ObjectKind.Table){
                var j=JsonNode.Parse(o.Definition)!.AsObject();
                foreach(var k in new[]{"columns","children","indexes"})
                    if(j[k] is JsonArray a)for(int i=0;i<a.Count;i++)a[i]=change(a[i]!.DeepClone().AsObject());
                return o with{Definition=j.ToJsonString()};
            }
            return o with{Definition=change(JsonNode.Parse(o.Definition)!.AsObject()).ToJsonString()};
        }).ToArray();
    }
    internal static int Run()
    {
        passes=0;var s=SchemaCompositionGraphOffline.Schema;
        CatalogSnapshot Snap(IEnumerable<CatalogObject> x)=>SchemaCompositionGraphOffline.Snap(x);
        var schema=new CatalogObject(s,"{\"owner\":\"ordinary_owner\"}",true,null,[]);
        // Distinct backing keys avoid native ambiguity.
        var parent=Rewrite(SchemaCompositionGraphOffline.Table("parent",true),j=>{
            if(j["name"]?.GetValue<string>() is "UQ_parent"&&j["columns"] is JsonArray a)a[0]!["name"]="code";
            return j;});
        var table=parent[0];var tj=JsonNode.Parse(table.Definition)!.AsObject();
        var code=SchemaCompositionGraphOffline.Column("code",false);code["ordinal"]=2;tj["columns"]!.AsArray().Add(code.DeepClone());
        parent[0]=table with{Definition=tj.ToJsonString()};
        parent=[..parent,new CatalogObject(new(ObjectKind.Column,s.Name,"code","parent"),code.ToJsonString(),true,null,[table.Id])];
        var child=SchemaCompositionGraphOffline.Table("child",false);
        var leaf=SchemaCompositionGraphOffline.Table("leaf",false);
        // Repoint the cloned FK to a distinct constraint name.
        leaf=Rewrite(leaf,j=>{if(j["name"]?.GetValue<string>()=="FK_child")j["name"]="FK_leaf";return j;})
            .Select(x=>x.Key.Name=="FK_child"?x with{Key=new(ObjectKind.Constraint,s.Name,"FK_leaf","leaf")}:x).ToArray();
        CatalogObject[] all=[schema,..parent,..child,..leaf];
        var p=SqlServerOrdinarySchemaComposition.Build(Snap(all),Snap([]),s);
        Check(p is not null&&!p.CanApply,"three-table non-dbo typed proposal remains closed");
        Check(p!.Commands.Count(c=>c.Kind==K.Table)==3&&p.Commands.Count(c=>c.Kind==K.ForeignKey)==2,"all three tables and two FKs represented");
        Check(p.Commands[0].Sql=="CREATE SCHEMA [sample] AUTHORIZATION [ordinary_owner];","exact legitimate owner identifier");
        Check(p.Commands.Count(c=>c.Kind==K.PrimaryKey)==1&&p.Commands.Count(c=>c.Kind==K.UniqueConstraint)==1&&
            p.Commands.Count(c=>c.Kind==K.Index)==1,"backing indexes not recreated independently");
        Check(p.Commands.SkipWhile(c=>c.Kind!=K.ForeignKey).All(c=>c.Kind==K.ForeignKey),"foreign keys after local graph");
        Check(p.Commands.Any(c=>c.Sql.Contains("[code] ASC"))&&p.Commands.Any(c=>c.Sql.Contains("WITH CHECK ADD CONSTRAINT")),"exact unique column and trusted foreign key");
        Check(SqlServerOrdinarySchemaComposition.Build(Snap(all.Reverse()),Snap([]),s)?.Digest==p.Digest,"deterministic order and review");
        var existing=SqlServerOrdinarySchemaComposition.Build(Snap(all),Snap([schema]),s);
        Check(existing is {ExistingNamespace:true}&&existing.Commands.All(c=>c.Kind!=K.Schema),"equivalent namespace not recreated");
        var existingTables=SqlServerOrdinarySchemaComposition.Build(Snap(all),Snap([schema,..parent]),s);
        Check(existingTables is {ExistingNamespace:true}&&existingTables.Commands.Count(c=>c.Kind==K.Table)==2&&
            existingTables.Commands.All(c=>c.Key.Name!="parent"&&c.Key.Parent!="parent"),"equivalent parent table, columns and indexes not recreated");
        Check(existingTables!.Commands.Count(c=>c.Kind==K.ForeignKey)==2&&existingTables.Commands.All(c=>c.Kind!=K.Schema),"new FKs can reference exact existing parent key");
        Check(SqlServerOrdinarySchemaComposition.Build(Snap(all),Snap([schema with{Definition="{\"owner\":\"wrong\"}"}]),s) is null,"target owner collision rejected");
        Check(SqlServerOrdinarySchemaComposition.Build(Snap(all),Snap([schema,parent[0]]),s) is null,"partial existing table rejected");
        Check(SqlServerOrdinarySchemaComposition.Build(Snap(all),Snap([schema,..parent,..SchemaCompositionGraphOffline.Table("unrelated",false)]),s) is null,"extra target member not silently dropped");
        Check(SqlServerOrdinarySchemaComposition.Build(Snap(all),Snap(all),s) is null,"no missing member rejected");
        Check(SqlServerOrdinarySchemaComposition.Build(Snap(all.Where(x=>x.Key.Name!="PK_parent"||x.Key.Kind!=ObjectKind.Index)),Snap([]),s) is null,"missing backing index rejected");
        var bad=all.Where(x=>x.Key.Parent!="parent"&&x.Key.Name!="parent").Concat(SchemaCompositionGraphOffline.Table("parent",true)).ToArray();
        Check(SqlServerOrdinarySchemaComposition.Build(Snap(bad),Snap([]),s) is null,"ambiguous native FK backing key rejected");
        Check(SqlServerSchemaCompositionGraph.Build(Snap(all),Snap([]),s) is null,"old dbo-only graph remains unchanged");
        // Composite source FK/key ordering is preserved, not inferred from set equality.
        var compositeParent=Rewrite(parent,j=>{
            if(j["name"]?.GetValue<string>()=="PK_parent"&&j["columns"] is JsonArray a)
            {
                var second=a[0]!.DeepClone().AsObject();second["name"]="code";second["key_ordinal"]=2;second["is_descending_key"]=true;a.Add(second);
            }
            return j;});
        var compositeChild=Rewrite(child,j=>{
            if(j["name"]?.GetValue<string>()=="FK_child"&&j["fkColumns"] is JsonArray a)
                a.Add(new JsonObject{["parentColumn"]="code",["referenceColumn"]="code"});
            return j;});
        var childTable=compositeChild[0];var childJson=JsonNode.Parse(childTable.Definition)!.AsObject();var childCode=SchemaCompositionGraphOffline.Column("code",true);
        childCode["ordinal"]=2;childJson["columns"]!.AsArray().Add(childCode.DeepClone());
        compositeChild[0]=childTable with{Definition=childJson.ToJsonString()};
        compositeChild=[..compositeChild,new CatalogObject(new(ObjectKind.Column,s.Name,"code","child"),childCode.ToJsonString(),true,null,[childTable.Id])];
        var composite=SqlServerOrdinarySchemaComposition.Build(Snap([schema,..compositeParent,..compositeChild]),Snap([]),s);
        Check(composite is not null&&composite.Commands.Any(c=>c.Sql.Contains("PRIMARY KEY NONCLUSTERED ([id] ASC, [code] DESC)"))&&
            composite.Commands.Any(c=>c.Sql.Contains("FOREIGN KEY ([id], [code]) REFERENCES [sample].[parent] ([id], [code])")),"composite key direction and referenced column order retained");
        var wrongFk=Rewrite(compositeChild,j=>{
            if(j["name"]?.GetValue<string>()=="FK_child"&&j["fkColumns"] is JsonArray a)
            {var first=a[0]!.DeepClone();var second=a[1]!.DeepClone();a[0]=second;a[1]=first;}
            return j;});
        Check(SqlServerOrdinarySchemaComposition.Build(Snap([schema,..compositeParent,..wrongFk]),Snap([]),s) is null,"wrong native FK key order rejects proposal");
        // Independent restored backup shape and existing row equality are both
        // necessary. These synthetic checks do not establish actual native proof.
        var existingProposal=existingTables!;
        var permission=new CatalogObject(new(ObjectKind.Permission,"dbo","database_permissions"),"[]",false,"inventory",[]);
        var existingCatalog=Snap([schema,..parent,permission]);
        var parentKey=parent[0].Key;
        SqlServerOrdinarySchemaComposition.Side NativeSide(string server,int db,string digest)
        {
            var physical=new DropObservation(new ObservedSqlDatabase(server,"dbcmp",db,server,1433),true,
                ImmutableDictionary<string,DropPhysicalObject>.Empty.Add(s.Id,new(s,5,0,"SCHEMA",null)).Add(parentKey.Id,new(parentKey,5,99,"U","2026-01-01T00:00:00.000")));
            var native=new SqlServerSchemaCompositionObservation.Side(existingCatalog,physical,5,null,
                [new("parent","U",99,0),new("PK_parent","PK",101,99),new("UQ_parent","UQ",102,99)],
                [new("parent",99,"id",1),new("parent",99,"code",2)],
                [new("parent",99,"PK_parent",2),new("parent",99,"UQ_parent",3),new("parent",99,"IX_parent",4)],
                "0102","0304",true);
            return new(native,new("ordinary_owner","0506",6),"0304",false,[new(parentKey,2,digest)]);
        }
        var rowDigest=new string('a',64);
        var targetSide=NativeSide("target",5,rowDigest);var sourceSide=NativeSide("source",5,rowDigest);
        var draft=new SqlServerOrdinarySchemaComposition.Draft(existingProposal,sourceSide,targetSide,Snap(all),new string('b',64));
        var asWriter=targetSide with {LoginSid=targetSide.Owner.Sid,WriterAuthorized=true};
        Check(SqlServerOrdinarySchemaComposition.Boundary(draft,asWriter,true),"unchanged pre-dispatch boundary accepted");
        SqlServerOrdinarySchemaComposition.Side ChangedPhysical(Func<DropPhysicalObject,DropPhysicalObject> modify)
        {
            var physical=asWriter.Native.Physical;
            return asWriter with{Native=asWriter.Native with{Physical=physical with{Objects=physical.Objects.SetItem(parentKey.Id,modify(physical.Objects[parentKey.Id]))}}};
        }
        Check(SqlServerOrdinarySchemaComposition.BoundaryFailure(draft,ChangedPhysical(x=>x with{Modified="new"}),true)=="physical_modified_Table",
              "native modification metadata differs without allowing it");
        Check(SqlServerOrdinarySchemaComposition.BoundaryFailure(draft,ChangedPhysical(x=>x with{ObjectId=x.ObjectId+1}),true)=="physical_identity_Table",
              "physical replacement remains distinct and rejected");
        Check(SqlServerOrdinarySchemaComposition.BoundaryFailure(draft,asWriter with{ExistingRows=[new(parentKey,2,new string('c',64))]},true)=="rows",
              "existing target row-change boundary rejected");
        var incoming=existingProposal.Commands.Single(c=>c.Kind==SqlServerSchemaCompositionGraph.Kind.ForeignKey&&c.Key.Parent=="child");
        Check(SqlServerOrdinarySchemaComposition.ExistingInboundParent(existingProposal,incoming)==parentKey.Id,
            "only typed inbound FK identifies the existing parent");
        Check(SqlServerOrdinarySchemaComposition.ExistingInboundParent(existingProposal,existingProposal.Commands.First(c=>c.Kind==SqlServerSchemaCompositionGraph.Kind.Table)) is null,
            "CREATE TABLE does not authorize existing parent version change");
        var changedDate=ChangedPhysical(x=>x with{Modified="2026-01-01T00:00:01.000"});
        Check(SqlServerOrdinarySchemaComposition.BoundaryFailure(draft,changedDate,true,acknowledgedParent:parentKey.Id) is null,
            "immediate reviewed inbound FK accepts only monotonic parent version");
        Check(SqlServerOrdinarySchemaComposition.BoundaryFailure(draft,ChangedPhysical(x=>x with{Modified="2025-01-01T00:00:00.000"}),true,acknowledgedParent:parentKey.Id)=="physical_modified_Table",
            "inbound FK cannot accept decreasing parent version");
        Check(SqlServerOrdinarySchemaComposition.BoundaryFailure(draft,ChangedPhysical(x=>x with{ObjectId=x.ObjectId+1,Modified="2026-01-01T00:00:01.000"}),true,acknowledgedParent:parentKey.Id)=="physical_identity_Table",
            "inbound FK cannot accept replaced parent identity");
        Check(SqlServerOrdinarySchemaComposition.BoundaryFailure(draft,asWriter,true,acknowledgedParent:parentKey.Id) is null,
            "equal parent version is allowed after the exact FK at native timestamp precision");
        Check(SqlServerOrdinarySchemaComposition.BoundaryFailure(draft,changedDate,true,acknowledgedParent:s.Id)=="physical_modified_Table",
            "an unrelated acknowledged identity cannot authorize parent modification");
        var unrelated=incoming with{Key=new(ObjectKind.Constraint,s.Name,"unreviewed_fk","child")};
        Check(SqlServerOrdinarySchemaComposition.ExistingInboundParent(existingProposal,unrelated) is null,
            "a foreign-key command outside the reviewed graph has no acknowledged parent");
        var changedRows=changedDate with{ExistingRows=[new(parentKey,2,new string('d',64))]};
        Check(SqlServerOrdinarySchemaComposition.BoundaryFailure(draft,changedRows,true,acknowledgedParent:parentKey.Id)=="rows",
            "acknowledging parent version cannot mask simultaneous changed rows");
        var catalog=changedDate.Native.Catalog;
        var aclDrift=CatalogSnapshot.Create(Engine.SqlServer,catalog.Objects.Select(o=>o.Id==permission.Id?o with{Definition="[{\"state_desc\":\"GRANT\"}]"}:o),catalog.CoverageLimits);
        var changedAcl=changedDate with{Native=changedDate.Native with{Catalog=aclDrift}};
        Check(SqlServerOrdinarySchemaComposition.BoundaryFailure(draft,changedAcl,true,acknowledgedParent:parentKey.Id)=="catalog_definition_Permission",
            "acknowledging parent version cannot mask simultaneous ACL metadata drift");
        var changedColumn=changedDate with{Native=changedDate.Native with{Columns=changedDate.Native.Columns.SetItem(0,changedDate.Native.Columns[0] with{ColumnId=9})}};
        Check(SqlServerOrdinarySchemaComposition.BoundaryFailure(draft,changedColumn,true,acknowledgedParent:parentKey.Id)=="existing_native_members",
            "acknowledging parent version cannot mask simultaneous native column identity drift");
        var bound=changedDate.Native.Physical.Objects;
        Check(SqlServerOrdinarySchemaComposition.BoundaryFailure(draft,changedDate,true,bound) is null&&
            SqlServerOrdinarySchemaComposition.BoundaryFailure(draft,ChangedPhysical(x=>x with{Modified="2026-01-01T00:00:02.000"}),true,bound)=="physical_modified_Table",
            "subsequent boundary requires exact newly bound version");
        var restored=NativeSide("restored",5,rowDigest);
        var recovery=SqlServerOrdinarySchemaComposition.BindRecovery(draft,restored);
        Check(recovery is not null&&recovery.ReviewSha256.Length==64,"restored logical baseline and existing row digest bound");
        Check(SqlServerOrdinarySchemaComposition.BindRecovery(draft,targetSide) is null,"same physical target cannot be backup");
        Check(SqlServerOrdinarySchemaComposition.BindRecovery(draft,NativeSide("restored",5,new string('b',64))) is null,"different restored selected rows rejected");
        Check(SqlServerOrdinarySchemaComposition.BindRecovery(draft,restored with{Owner=new("ordinary_owner","dead",6)}) is null,"changed restored owner identity rejected");
        var rejected=SqlServerOrdinarySchemaComposition.QualifyWithRecovery(recovery!,recovery!.ReviewSha256,true,false,true,"","","","",true,CancellationToken.None).GetAwaiter().GetResult();
        var replay=SqlServerOrdinarySchemaComposition.QualifyWithRecovery(recovery!,recovery.ReviewSha256,true,true,true,"","","","",true,CancellationToken.None).GetAwaiter().GetResult();
        Check(rejected.State=="rejected"&&replay.State=="rejected"&&replay.Acknowledged==0,"missing backup consent consumes opaque review before connection");
        var adapter=new SqlServerAdapter();
        Check(!adapter.OrdinarySchemaPreviewQualified&&!adapter.OrdinarySchemaExecutionQualified,"public variable reader/writer gates remain independently closed");
        Console.WriteLine($"Ordinary schema composition offline: {passes} checks passed.");return 0;
    }
}
