using System.Text.Json.Nodes;
using DbCompare.Core;
using DbCompare.SqlServer;

internal static class SqlServerNewTableComponentContractTests
{
    internal static int Run()
    {
        var table=new ObjectKey(ObjectKind.Table,"dbo","items");var n=0;
        void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);n++;}
        CatalogObject Column(string name,bool nullable=false,string? def=null)=>new(new(ObjectKind.Column,"dbo",name,"items"),new JsonObject{
            ["name"]=name,["typeSchema"]="sys",["typeName"]="int",["max_length"]=4,["precision"]=10,["scale"]=0,
            ["is_identity"]=false,["collation_name"]=null,["is_nullable"]=nullable,["defaultDefinition"]=def}.ToJsonString(),true,null,[table.Id]);
        CatalogObject Constraint(string name,string kind,string? definition,string column="a")=>new(new(ObjectKind.Constraint,"dbo",name,"items"),new JsonObject{
            ["name"]=name,["type_desc"]=kind,["constraintColumn"]=column,["definition"]=definition,["check_disabled"]=false,
            ["check_not_trusted"]=false,["check_not_for_replication"]=false,["check_uses_database_collation"]=false}.ToJsonString(),true,null,[table.Id]);
        var a=Column("a",false,"((-17))");var b=Column("b",false);var df=Constraint("DF_a","DEFAULT_CONSTRAINT","((-17))");
        var value=SqlServerNewTableComponentContract.Default(df,a);
        Check(value is {Value:-17,CanApply:false}&&value.Column==a.Key,"signed default is typed and closed");
        Check(SqlServerNewTableComponentContract.Default(Constraint("DF_a","DEFAULT_CONSTRAINT","(1+2)"),Column("a",false,"(1+2)")) is null,"default expression refused");
        Check(SqlServerNewTableComponentContract.Default(Constraint("DF_a","DEFAULT_CONSTRAINT","(1000001)"),Column("a",false,"(1000001)")) is null,"default bound enforced");
        Check(SqlServerNewTableComponentContract.Default(df,Column("a",false,"(3)")) is null,"default metadata disagreement refused");
        var injection="1 FOR [probe]; DROP TABLE [x]; --";
        Check(SqlServerNewTableComponentContract.Default(Constraint("DF_a","DEFAULT_CONSTRAINT",injection),Column("a",false,injection)) is null,"injected observed default refused");
        Check(SqlServerNewTableComponentContract.Default(df with{Dependencies=[]},a) is null,"default without observed parent dependency refused");
        var ck=Constraint("CK_a","CHECK_CONSTRAINT","([a]>=(0))");
        Check(SqlServerNewTableComponentContract.Check(ck,a) is {Form:SqlServerNewTableComponentContract.CheckForm.Comparison,Operand:0,Comparison:Microsoft.SqlServer.TransactSql.ScriptDom.BooleanComparisonType.GreaterThanOrEqualTo,CanApply:false},"observed simple CHECK typed and closed");
        Check(SqlServerNewTableComponentContract.Check(Constraint("CK_a","CHECK_CONSTRAINT","([a]+(2)<=(4))"),a) is {Form:SqlServerNewTableComponentContract.CheckForm.Arithmetic,Operand:4,ArithmeticOperand:2,CanApply:false},"arithmetic syntax classified without native admission");
        Check(SqlServerNewTableComponentContract.Check(Constraint("CK_a","CHECK_CONSTRAINT","([a]/(2)<=(4))"),a) is null,"division is outside qualified grammar");
        Check(SqlServerNewTableComponentContract.Check(Constraint("CK_a","CHECK_CONSTRAINT","([b]>=(0))"),a) is null,"unobserved column reference refused");
        Check(SqlServerNewTableComponentContract.Check(ck with{Supported=false},a) is null,"unsupported check refused");
        var ckJson=JsonNode.Parse(ck.Definition)!.AsObject();ckJson.Remove("check_not_trusted");
        Check(SqlServerNewTableComponentContract.Check(ck with{Definition=ckJson.ToJsonString()},a) is null,"missing trust metadata refused");
        Check(SqlServerNewTableComponentContract.Check(Constraint("CK_a","CHECK_CONSTRAINT","([a]>=(0)); DROP TABLE [x]; --"),a) is null,"injected observed CHECK refused");
        CatalogObject Index(bool pk=false,bool uq=false,bool unique=false,bool desc=false)=>new(new(ObjectKind.Index,"dbo","IX_ab","items"),new JsonObject{
            ["name"]="IX_ab",["type_desc"]="NONCLUSTERED",["is_disabled"]=false,["has_filter"]=false,["filter_definition"]=null,
            ["serverDefaultFillFactor"]=0,["defaultFilegroup"]="PRIMARY",["is_hypothetical"]=false,["is_padded"]=false,["fill_factor"]=0,
            ["ignore_dup_key"]=false,["allow_row_locks"]=true,["allow_page_locks"]=true,["optimize_for_sequential_key"]=false,
            ["stats_no_recompute"]=false,["stats_incremental"]=false,["partitionCount"]=1,["compressed"]=false,
            ["is_primary_key"]=pk,["is_unique_constraint"]=uq,["is_unique"]=unique,
            ["columns"]=new JsonArray(new JsonObject{["name"]="a",["key_ordinal"]=1,["partition_ordinal"]=0,["is_included_column"]=false,["is_descending_key"]=desc},
                new JsonObject{["name"]="b",["key_ordinal"]=2,["partition_ordinal"]=0,["is_included_column"]=false,["is_descending_key"]=false})}.ToJsonString(),true,null,[table.Id]);
        var ix=Index();var key=Constraint("IX_ab","PRIMARY_KEY_CONSTRAINT",null);
        Check(SqlServerNewTableComponentContract.Index(ix,null,[a,b]) is {Form:SqlServerNewTableComponentContract.IndexForm.OrdinaryIndex,CanApply:false,Columns.Length:2},"ordered two-column standalone index classified");
        Check(SqlServerNewTableComponentContract.Index(Index(pk:true,unique:true),key,[a,b]) is {Form:SqlServerNewTableComponentContract.IndexForm.PrimaryKey},"primary key name and backing index shape match");
        Check(SqlServerNewTableComponentContract.Index(Index(uq:true,unique:true),Constraint("IX_ab","UNIQUE_CONSTRAINT",null),[a,b]) is {Form:SqlServerNewTableComponentContract.IndexForm.UniqueConstraint},"unique key name and backing index shape match");
        Check(SqlServerNewTableComponentContract.Index(Index(pk:true,unique:true),key,[a,Column("b",true)]) is null,"nullable primary key refused");
        Check(SqlServerNewTableComponentContract.Index(Index(desc:true),null,[a,b]) is null,"descending index remains outside current common contract");
        Check(SqlServerNewTableComponentContract.Index(ix,null,[b,a]) is null,"key order disagreement refused");
        Check(SqlServerNewTableComponentContract.Index(Index(pk:true,unique:true),null,[a,b]) is null,"missing owning constraint refused");
        var ixJson=JsonNode.Parse(ix.Definition)!.AsObject();ixJson.Remove("stats_no_recompute");
        Check(SqlServerNewTableComponentContract.Index(ix with{Definition=ixJson.ToJsonString()},null,[a,b]) is null,"missing index options refused");
        Check(SqlServerNewTableComponentContract.Index(ix with{Dependencies=[]},null,[a,b]) is null,"missing index table dependency refused");
        Check(SqlServerNewTableComponentContract.Index(Index(uq:true,unique:true),key,[a,b]) is null,"constraint/index kind mismatch refused");
        // Independent typed identity inputs and catalog local inventory must
        // agree before mapping components to the shared table vocabulary.
        CatalogObject WithOrdinal(CatalogObject o,int ordinal)
        {
            var j=JsonNode.Parse(o.Definition)!.AsObject();j["ordinal"]=ordinal;
            foreach(var flag in new[]{"has_bound_rule","has_legacy_default","is_identity","is_computed","is_sparse","is_hidden","is_rowguidcol","is_filestream","is_column_set","is_masked","is_sensitive","has_user_statistics"})
                j[flag]=false;
            j["generated_always_type"]=0;j["xml_collection_id"]=0;j["is_ansi_padded"]=false;
            foreach(var field in new[]{"encryption_type","computedDefinition","identitySeed","identityIncrement","identityNotForReplication"})j[field]=null;
            return o with{Definition=j.ToJsonString()};
        }
        var identityColumn=WithOrdinal(Column("id"),1);var idJson=JsonNode.Parse(identityColumn.Definition)!.AsObject();
        idJson["typeName"]="bigint";idJson["max_length"]=8;idJson["precision"]=19;idJson["is_identity"]=true;
        idJson["identitySeed"]="-9223372036854775808";idJson["identityIncrement"]="7";idJson["identityNotForReplication"]=false;
        identityColumn=identityColumn with{Definition=idJson.ToJsonString()};
        var val=WithOrdinal(Column("a",false,"((7))"),2);
        var payload=WithOrdinal(Column("b",true),3);
        var basis=new OrdinaryTableSpec(Engine.SqlServer,table,[
            new(identityColumn.Key,1,OrdinaryIntegerType.BigInt,false,new(OrdinaryIdentityMode.SqlServer,long.MinValue,7)),
            new(val.Key,2,OrdinaryIntegerType.Int,false),new(payload.Key,3,OrdinaryIntegerType.Int,true)],[],[],[]);
        CatalogObject NewIndex(string name,bool primary,bool uniqueConstraint,bool unique,params string[] names)
        {
            var raw=Index(primary,uniqueConstraint,unique);var j=JsonNode.Parse(raw.Definition)!.AsObject();j["name"]=name;
            j["columns"]=new JsonArray(names.Select((c,i)=>(JsonNode)new JsonObject{
                ["name"]=c,["key_ordinal"]=i+1,["partition_ordinal"]=0,["is_included_column"]=false,["is_descending_key"]=false}).ToArray());
            return raw with{Key=new(ObjectKind.Index,"dbo",name,"items"),Definition=j.ToJsonString()};
        }
        var dfNew=Constraint("DF_a","DEFAULT_CONSTRAINT","((7))");
        var ckNew=Constraint("CK_a","CHECK_CONSTRAINT","([a]>=(0))");
        var pkNew=Constraint("PK_items","PRIMARY_KEY_CONSTRAINT",null);
        var uqNew=Constraint("UQ_items","UNIQUE_CONSTRAINT",null);
        var pkIx=NewIndex("PK_items",true,false,true,"id");
        var uqIx=NewIndex("UQ_items",false,true,true,"a","b");
        var normalIx=NewIndex("IX_payload",false,false,false,"b","id");
        var all=new[]{identityColumn,val,payload,dfNew,ckNew,pkNew,uqNew,pkIx,uqIx,normalIx};
        CatalogObject Parent(params CatalogObject[] children)
        {
            var j=new JsonObject{["objectType"]="USER_TABLE",["defaultTableFilegroup"]="PRIMARY",
                ["databaseCollation"]="Latin1_General_100_CI_AS",["temporal_type"]=0,["ledger_type"]=0,["text_in_row_limit"]=0,
                ["uses_ansi_nulls"]=true,["lock_escalation_desc"]="TABLE",["durability"]=0};
            foreach(var flag in new[]{"is_replicated","is_merge_published","is_sync_tran_subscribed","has_replication_filter","is_tracked_by_cdc","has_change_tracking","has_fulltext_index","has_extended_properties","large_value_types_out_of_row","is_remote_data_archive_enabled","has_explicit_owner","has_security_policy","is_memory_optimized","is_filetable","is_external","is_node","is_edge","is_dropped_ledger_table"})j[flag]=false;
            foreach(var (field,kind) in new[]{("columns",ObjectKind.Column),("children",ObjectKind.Constraint),("indexes",ObjectKind.Index)})
                j[field]=new JsonArray(children.Where(c=>c.Key.Kind==kind).Select(c=>JsonNode.Parse(c.Definition)).ToArray());
            return new(table,j.ToJsonString(),true,null,[new ObjectKey(ObjectKind.Schema,"dbo","dbo").Id]);
        }
        var projection=SqlServerNewTableComponentContract.Compose(Parent(all),all,basis);
        Check(projection is {CanApply:false,Spec.Columns.Length:3,Spec.Keys.Length:2,Spec.Indexes.Length:1,Spec.Checks.Length:1}
            &&projection.Spec.Columns[0].Identity?.Start==long.MinValue
            &&projection.Spec.Columns[1].Default is {Value:7}
            &&projection.Spec.Keys.Single(k=>k.Primary).ColumnIds.SequenceEqual([identityColumn.Id])
            &&projection.Spec.Indexes[0].ColumnIds.SequenceEqual([payload.Id,identityColumn.Id])
            &&projection.SpecSha256==OrdinaryTableContract.Digest(projection.Spec),"complete mixed table typed projection without Apply authorization");
        Check(projection is not null&&SqlServerNewTableComponentContract.Compose(Parent(all),all.Reverse().ToArray(),basis)?.ObservedSha256==projection.ObservedSha256,"inventory order normalizes but key order is preserved");
        Check(SqlServerNewTableComponentContract.Compose(Parent(all),all.Where(x=>x!=ckNew).ToArray(),basis) is null,"omitted observed constraint refused");
        Check(SqlServerNewTableComponentContract.Compose(Parent(all),all.Append(ckNew).ToArray(),basis) is null,"duplicate component refused");
        var badIdentity=basis with{Columns=basis.Columns.SetItem(0,basis.Columns[0] with{Identity=basis.Columns[0].Identity! with{Increment=8}})};
        Check(SqlServerNewTableComponentContract.Compose(Parent(all),all,badIdentity) is null,"native identity increment mismatch refused");
        var badOrdinal=basis with{Columns=basis.Columns.SetItem(1,basis.Columns[1] with{Ordinal=3}).SetItem(2,basis.Columns[2] with{Ordinal=2})};
        Check(SqlServerNewTableComponentContract.Compose(Parent(all),all,badOrdinal) is null,"catalog ordinal mismatch refused");
        var arithmetic=Constraint("CK_a","CHECK_CONSTRAINT","([a]+(2)<=(4))");
        var arithmeticScope=all.Select(x=>x==ckNew?arithmetic:x).ToArray();
        Check(SqlServerNewTableComponentContract.Compose(Parent(arithmeticScope),arithmeticScope,basis) is null,"arithmetic CHECK cannot be represented as a simple Core comparison");
        var noDefault=all.Where(x=>x!=dfNew).ToArray();
        Check(SqlServerNewTableComponentContract.Compose(Parent(noDefault),noDefault,basis) is null,"unresolved default dependency refused");
        var noBacking=all.Where(x=>x!=uqIx).ToArray();
        Check(SqlServerNewTableComponentContract.Compose(Parent(noBacking),noBacking,basis) is null,"key without observed backing index refused");
        var fk=Constraint("FK_out","FOREIGN_KEY_CONSTRAINT",null);
        var foreign=all.Append(fk).ToArray();
        Check(SqlServerNewTableComponentContract.Compose(Parent(foreign),foreign,basis) is null,"unresolved foreign component refused");
        var fg=JsonNode.Parse(normalIx.Definition)!.AsObject();fg["defaultFilegroup"]="OTHER";
        var altered=all.Select(x=>x==normalIx?x with{Definition=fg.ToJsonString()}:x).ToArray();
        Check(SqlServerNewTableComponentContract.Compose(Parent(altered),altered,basis) is null,"filegroup disagreement refused");
        var changedCheck=Constraint("CK_a","CHECK_CONSTRAINT","([a]>=((0)))");
        var changed=all.Select(x=>x==ckNew?changedCheck:x).ToArray();
        var changedProjection=SqlServerNewTableComponentContract.Compose(Parent(changed),changed,basis);
        Check(changedProjection is not null&&projection is not null&&changedProjection.SpecSha256==projection.SpecSha256&&
            changedProjection.ObservedSha256!=projection.ObservedSha256,"catalog definition bytes independently hash-bound");
        var specialColumn=JsonNode.Parse(payload.Definition)!.AsObject();specialColumn["is_computed"]=true;
        var computedScope=all.Select(x=>x==payload?x with{Definition=specialColumn.ToJsonString()}:x).ToArray();
        Check(SqlServerNewTableComponentContract.Compose(Parent(computedScope),computedScope,basis) is null,"nonordinary computed column refused");
        specialColumn.Remove("is_computed");
        computedScope=all.Select(x=>x==payload?x with{Definition=specialColumn.ToJsonString()}:x).ToArray();
        Check(SqlServerNewTableComponentContract.Compose(Parent(computedScope),computedScope,basis) is null,"incomplete column metadata refused");
        var nonordinaryTable=JsonNode.Parse(Parent(all).Definition)!.AsObject();nonordinaryTable["temporal_type"]=2;
        Check(SqlServerNewTableComponentContract.Compose(Parent(all) with{Definition=nonordinaryTable.ToJsonString()},all,basis) is null,"nonordinary temporal table refused");
        Console.WriteLine("Total: "+n);return 0;
    }
}
