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
        Console.WriteLine($"Ordinary schema composition offline: {passes} checks passed.");return 0;
    }
}
