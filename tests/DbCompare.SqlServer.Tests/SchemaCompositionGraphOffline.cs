using System.Text.Json.Nodes;
using DbCompare.Core;
using DbCompare.SqlServer;

internal static class SchemaCompositionGraphOffline
{
    internal static readonly ObjectKey Schema=new(ObjectKind.Schema,"sample","sample");
    private static void Check(bool value,string name) { if(!value)throw new Exception(name); Console.WriteLine("PASS "+name); }
    internal static JsonObject Column(string name,bool nullable)=>new()
    {
        ["name"]=name,["ordinal"]=1,["typeSchema"]="sys",["typeName"]="int",["max_length"]=4,["precision"]=10,["scale"]=0,["is_nullable"]=nullable,
        ["is_identity"]=false,["is_computed"]=false,["is_sparse"]=false,["is_hidden"]=false,["is_rowguidcol"]=false,["is_filestream"]=false,
        ["is_column_set"]=false,["is_masked"]=false,["is_sensitive"]=false,["has_user_statistics"]=false,["has_legacy_default"]=false,["has_bound_rule"]=false,
        ["generated_always_type"]=0,["xml_collection_id"]=0,["defaultDefinition"]=null,["identitySeed"]=null,["identityIncrement"]=null,
        ["identityNotForReplication"]=null,["computedDefinition"]=null,["collation_name"]=null,["encryption_type"]=null
    };
    private static JsonObject Index(string name,bool pk=false,bool uq=false,bool unique=true)=>new()
    {
        ["name"]=name,["type_desc"]="NONCLUSTERED",["is_unique"]=unique,["is_primary_key"]=pk,["is_unique_constraint"]=uq,["is_disabled"]=false,
        ["has_filter"]=false,["filter_definition"]=null,["is_hypothetical"]=false,["is_padded"]=false,["fill_factor"]=0,["serverDefaultFillFactor"]=0,
        ["ignore_dup_key"]=false,["allow_row_locks"]=true,["allow_page_locks"]=true,["optimize_for_sequential_key"]=false,["stats_no_recompute"]=false,
        ["stats_incremental"]=false,["defaultFilegroup"]="PRIMARY",["partitionCount"]=1,["compressed"]=false,
        ["columns"]=new JsonArray(new JsonObject{["name"]="id",["key_ordinal"]=1,["is_descending_key"]=false,["is_included_column"]=false,["partition_ordinal"]=0})
    };
    internal static CatalogObject[] Table(string name, bool parent)
    {
        var key=new ObjectKey(ObjectKind.Table,Schema.Name,name);var col=Column("id",!parent);
        var children=new JsonArray();var indexes=new JsonArray();
        if(parent)
        {
            children.Add(new JsonObject{["name"]="PK_parent",["type_desc"]="PRIMARY_KEY_CONSTRAINT",["definition"]=null});
            children.Add(new JsonObject{["name"]="UQ_parent",["type_desc"]="UNIQUE_CONSTRAINT",["definition"]=null});
            indexes.Add(Index("PK_parent",pk:true));indexes.Add(Index("UQ_parent",uq:true));indexes.Add(Index("IX_parent",unique:false));
        }
        else children.Add(new JsonObject{["name"]="FK_child",["type_desc"]="FOREIGN_KEY_CONSTRAINT",["definition"]=null,["is_disabled"]=false,
            ["is_not_trusted"]=false,["fk_not_for_replication"]=false,["delete_referential_action_desc"]="NO_ACTION",["update_referential_action_desc"]="NO_ACTION",
            ["referenceSchema"]=Schema.Name,["referenceTable"]="parent",["referenceIndex"]="PK_parent",
            ["fkColumns"]=new JsonArray(new JsonObject{["parentColumn"]="id",["referenceColumn"]="id"})});
        var root=new JsonObject{["objectType"]="USER_TABLE",["uses_ansi_nulls"]=true,["lock_escalation_desc"]="TABLE",["defaultTableFilegroup"]="PRIMARY",
            ["serverDefaultFillFactor"]=0,["columns"]=new JsonArray(col.DeepClone()),["children"]=children,["indexes"]=indexes};
        foreach(var p in new[]{"has_explicit_owner","has_security_policy","is_memory_optimized","is_filetable","is_external","is_node","is_edge","is_replicated","is_merge_published","is_sync_tran_subscribed","has_replication_filter","is_tracked_by_cdc","large_value_types_out_of_row","is_remote_data_archive_enabled","has_change_tracking","has_fulltext_index","has_extended_properties","is_dropped_ledger_table"})root[p]=false;
        foreach(var p in new[]{"temporal_type","ledger_type","text_in_row_limit","durability"})root[p]=0;
        var result=new List<CatalogObject>{new(key,root.ToJsonString(),true,null,[Schema.Id]),new(new(ObjectKind.Column,Schema.Name,"id",name),col.ToJsonString(),true,null,[key.Id])};
        foreach(var (a,kind) in new[]{(children,ObjectKind.Constraint),(indexes,ObjectKind.Index)})
            foreach(var o in a)result.Add(new(new(kind,Schema.Name,o!["name"]!.GetValue<string>(),name),o.ToJsonString(),true,null,[key.Id]));
        return result.ToArray();
    }
    internal static CatalogSnapshot Snap(IEnumerable<CatalogObject> objects)=>CatalogSnapshot.Create(Engine.SqlServer,objects,["SQL Server catalog major version: 16"]);
    internal static int Run()
    {
        var schema=new CatalogObject(Schema,"{\"owner\":\"dbo\"}",true,null,[]);var parent=Table("parent",true);var child=Table("child",false);
        CatalogObject[] items=[schema,..parent,..child];var target=Snap([]);var source=Snap(items);
        var plan=SqlServerSchemaCompositionGraph.Build(source,target,Schema);
        Check(plan is not null&&!plan.NativeQualified&&plan.Closure.Length==items.Length,"complete typed proposal remains closed");
        var nodes=plan!.Nodes;int At(SqlServerSchemaCompositionGraph.Kind kind)=>nodes.Select((n,i)=>(n,i)).First(x=>x.n.Kind==kind).i;
        Check(At(SqlServerSchemaCompositionGraph.Kind.Schema)<At(SqlServerSchemaCompositionGraph.Kind.Table)&&At(SqlServerSchemaCompositionGraph.Kind.Table)<At(SqlServerSchemaCompositionGraph.Kind.PrimaryKey)&&At(SqlServerSchemaCompositionGraph.Kind.PrimaryKey)<At(SqlServerSchemaCompositionGraph.Kind.Index)&&At(SqlServerSchemaCompositionGraph.Kind.Index)<At(SqlServerSchemaCompositionGraph.Kind.ForeignKey),"schema tables keys index FK order");
        Check(nodes.Count(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.BackingIndex)==2&&nodes.Count(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.Index)==1,"key backing indexes are evidence rather than standalone actions");
        var fk=nodes.Single(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.ForeignKey);
        Check(fk.Dependencies.Contains(nodes.Single(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.PrimaryKey).Key.Id),"FK binds exact in-group key");
        Check(SqlServerSchemaCompositionGraph.Build(Snap(items.Reverse()),target,Schema)?.ReviewSha256==plan.ReviewSha256,"stable order and review hash");
        Check(SqlServerSchemaCompositionGraph.Build(source,Snap([schema]),Schema) is null,"target namespace collision rejected");
        Check(SqlServerSchemaCompositionGraph.Build(Snap(items.Where(o=>o.Key.Name!="PK_parent"||o.Key.Kind!=ObjectKind.Index)),target,Schema) is null,"missing backing index rejected");
        var unknown=new CatalogObject(new(ObjectKind.View,"dbo","outside"),"{}",true,null,[parent[0].Id]);
        Check(SqlServerSchemaCompositionGraph.Build(Snap([..items,unknown]),target,Schema) is null,"external dependency rejected");
        var bad=items.ToArray();var fkIndex=System.Array.FindIndex(bad,o=>o.Key.Name=="FK_child");
        var fkJson=JsonNode.Parse(bad[fkIndex].Definition)!.AsObject();fkJson["is_not_trusted"]=true;bad[fkIndex]=bad[fkIndex] with{Definition=fkJson.ToJsonString()};
        var tableIndex=System.Array.FindIndex(bad,o=>o.Key.Kind==ObjectKind.Table&&o.Key.Name=="child");var table=JsonNode.Parse(bad[tableIndex].Definition)!.AsObject();table["children"]=new JsonArray(fkJson.DeepClone());bad[tableIndex]=bad[tableIndex] with{Definition=table.ToJsonString()};
        Check(SqlServerSchemaCompositionGraph.Build(Snap(bad),target,Schema) is null,"untrusted FK rejected");
        var incomplete=items.ToArray();tableIndex=System.Array.FindIndex(incomplete,o=>o.Key.Kind==ObjectKind.Table&&o.Key.Name=="parent");table=JsonNode.Parse(incomplete[tableIndex].Definition)!.AsObject();table.Remove("indexes");incomplete[tableIndex]=incomplete[tableIndex] with{Definition=table.ToJsonString()};
        Check(SqlServerSchemaCompositionGraph.Build(Snap(incomplete),target,Schema) is null,"incomplete metadata rejected");
        Check(SqlServerSchemaCompositionGraph.Build(Snap([..items,new CatalogObject(new(ObjectKind.Constraint,Schema.Name,"extra","parent"),"{}",true,null,[parent[0].Id])]),target,Schema) is null,"unaccounted child rejected");
        Check(typeof(SqlServerSchemaCompositionGraph.Proposal).GetProperties().All(p=>!p.Name.Contains("Sql",StringComparison.OrdinalIgnoreCase)&&p.Name!="Script"),"proposal carries no SQL or script");
        Check(fk.Dependencies.Length==6&&fk.Dependencies.All(plan.Closure.Contains),"FK binds both tables columns key and backing index");
        var wrongAction=items.ToArray();var wi=System.Array.FindIndex(wrongAction,o=>o.Key.Name=="FK_child");
        var wj=JsonNode.Parse(wrongAction[wi].Definition)!.AsObject();wj["delete_referential_action_desc"]="CASCADE";wrongAction[wi]=wrongAction[wi] with{Definition=wj.ToJsonString()};
        var wt=System.Array.FindIndex(wrongAction,o=>o.Key.Kind==ObjectKind.Table&&o.Key.Name=="child");var wr=JsonNode.Parse(wrongAction[wt].Definition)!.AsObject();wr["children"]=new JsonArray(wj.DeepClone());wrongAction[wt]=wrongAction[wt] with{Definition=wr.ToJsonString()};
        Check(SqlServerSchemaCompositionGraph.Build(Snap(wrongAction),target,Schema) is null,"cascade FK rejected");
        wj["delete_referential_action_desc"]="NO_ACTION";wj["referenceTable"]="child";wrongAction[wi]=wrongAction[wi] with{Definition=wj.ToJsonString()};wr["children"]=new JsonArray(wj.DeepClone());wrongAction[wt]=wrongAction[wt] with{Definition=wr.ToJsonString()};
        Check(SqlServerSchemaCompositionGraph.Build(Snap(wrongAction),target,Schema) is null,"self reference remains closed");
        wj["referenceTable"]="parent";wj["referenceIndex"]="missing";wrongAction[wi]=wrongAction[wi] with{Definition=wj.ToJsonString()};wr["children"]=new JsonArray(wj.DeepClone());wrongAction[wt]=wrongAction[wt] with{Definition=wr.ToJsonString()};
        Check(SqlServerSchemaCompositionGraph.Build(Snap(wrongAction),target,Schema) is null,"FK reference outside closure rejected");
        var uniqueIndex=items.ToArray();var ui=System.Array.FindIndex(uniqueIndex,o=>o.Key.Name=="IX_parent");var uj=JsonNode.Parse(uniqueIndex[ui].Definition)!.AsObject();uj["is_unique"]=true;uniqueIndex[ui]=uniqueIndex[ui] with{Definition=uj.ToJsonString()};
        var ut=System.Array.FindIndex(uniqueIndex,o=>o.Key.Kind==ObjectKind.Table&&o.Key.Name=="parent");var ur=JsonNode.Parse(uniqueIndex[ut].Definition)!.AsObject();ur["indexes"]![2]=uj.DeepClone();uniqueIndex[ut]=uniqueIndex[ut] with{Definition=ur.ToJsonString()};
        var ufi=System.Array.FindIndex(uniqueIndex,o=>o.Key.Name=="FK_child");var uf=JsonNode.Parse(uniqueIndex[ufi].Definition)!.AsObject();uf["referenceIndex"]="IX_parent";uniqueIndex[ufi]=uniqueIndex[ufi] with{Definition=uf.ToJsonString()};
        var uft=System.Array.FindIndex(uniqueIndex,o=>o.Key.Kind==ObjectKind.Table&&o.Key.Name=="child");var ufr=JsonNode.Parse(uniqueIndex[uft].Definition)!.AsObject();ufr["children"]=new JsonArray(uf.DeepClone());uniqueIndex[uft]=uniqueIndex[uft] with{Definition=ufr.ToJsonString()};
        var up=SqlServerSchemaCompositionGraph.Build(Snap(uniqueIndex),target,Schema);
        Check(up is not null&&up.Nodes.Single(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.ForeignKey).Dependencies.Contains(uniqueIndex[ui].Id),"FK can bind qualified standalone UNIQUE index");
        Check(up!.ReviewSha256!=plan.ReviewSha256,"changed metadata changes review hash");
        uj.Remove("is_hypothetical");uniqueIndex[ui]=uniqueIndex[ui] with{Definition=uj.ToJsonString()};ur["indexes"]![2]=uj.DeepClone();uniqueIndex[ut]=uniqueIndex[ut] with{Definition=ur.ToJsonString()};
        Check(SqlServerSchemaCompositionGraph.Build(Snap(uniqueIndex),target,Schema) is null,"index metadata incompleteness rejected");
        var colliding=items.ToArray();var ci=System.Array.FindIndex(colliding,o=>o.Key.Name=="FK_child");var cj=JsonNode.Parse(colliding[ci].Definition)!.AsObject();cj["name"]="pk_PARENT";
        colliding[ci]=colliding[ci] with{Key=new(ObjectKind.Constraint,Schema.Name,"pk_PARENT","child"),Definition=cj.ToJsonString()};
        var ct=System.Array.FindIndex(colliding,o=>o.Key.Kind==ObjectKind.Table&&o.Key.Name=="child");var cr=JsonNode.Parse(colliding[ct].Definition)!.AsObject();cr["children"]=new JsonArray(cj.DeepClone());colliding[ct]=colliding[ct] with{Definition=cr.ToJsonString()};
        Check(SqlServerSchemaCompositionGraph.Build(Snap(colliding),target,Schema) is null,"case insensitive schema constraint name collision rejected");
        Console.WriteLine("Schema composition graph offline: 20 checks passed.");return 0;
    }
}
