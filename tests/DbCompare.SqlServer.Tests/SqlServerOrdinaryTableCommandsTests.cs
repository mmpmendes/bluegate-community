using System.Text.Json.Nodes;
using System.Collections.Immutable;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using DbCompare.Core;
using DbCompare.SqlServer;

internal static class SqlServerOrdinaryTableCommandsTests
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
        CatalogObject Index(bool pk=false,bool uq=false,bool unique=false,bool desc=false)=>new(new(ObjectKind.Index,"dbo","IX_ab","items"),new JsonObject{
            ["name"]="IX_ab",["type_desc"]="NONCLUSTERED",["is_disabled"]=false,["has_filter"]=false,["filter_definition"]=null,
            ["serverDefaultFillFactor"]=0,["defaultFilegroup"]="PRIMARY",["is_hypothetical"]=false,["is_padded"]=false,["fill_factor"]=0,
            ["ignore_dup_key"]=false,["allow_row_locks"]=true,["allow_page_locks"]=true,["optimize_for_sequential_key"]=false,
            ["stats_no_recompute"]=false,["stats_incremental"]=false,["partitionCount"]=1,["compressed"]=false,
            ["is_primary_key"]=pk,["is_unique_constraint"]=uq,["is_unique"]=unique,
            ["columns"]=new JsonArray(new JsonObject{["name"]="a",["key_ordinal"]=1,["partition_ordinal"]=0,["is_included_column"]=false,["is_descending_key"]=desc},
                new JsonObject{["name"]="b",["key_ordinal"]=2,["partition_ordinal"]=0,["is_included_column"]=false,["is_descending_key"]=false})}.ToJsonString(),true,null,[table.Id]);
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
        var val=WithOrdinal(Column("a",false,"((-7))"),2);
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
        var dfNew=Constraint("DF_a","DEFAULT_CONSTRAINT","((-7))");
        var ckNew=Constraint("CK_a","CHECK_CONSTRAINT","([a]>=(-9))");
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

        var schema=new ObjectKey(ObjectKind.Schema,"dbo","dbo");
        var other=new ObjectKey(ObjectKind.Table,"dbo","other");
        CatalogObject Obj(ObjectKey k,string def,params string[] deps)=>new(k,def,true,null,deps.ToImmutableArray());
        var common=new[]{Obj(schema,"{\"owner\":\"dbo\"}"),Obj(other,"target-only",schema.Id)};
        var left=all.Prepend(Parent(all)).Append(common[0]).ToArray();
        ComparisonReport Report(CatalogObject[] source,CatalogObject[] target)
        {
            var l=CatalogSnapshot.Create(Engine.SqlServer,source,["left coverage"]);
            var r=CatalogSnapshot.Create(Engine.SqlServer,target,["right coverage"]);
            var diffs=l.Objects.Where(o=>!r.Objects.Any(x=>x.Id==o.Id)).Select(o=>
                new Difference(o.Id,o.Key,ChangeAction.Add,o.Definition,null,true,null,o.Dependencies,[])).ToImmutableArray();
            return new(Engine.SqlServer,l,r,diffs,[],SourceEndpoint:new("source","db"),TargetEndpoint:new("target","db"));
        }
        SelectionRequest Request(ComparisonReport r)=>new(r.SourceFingerprint,r.TargetFingerprint,[table.Id],SourceEndpoint:r.SourceEndpoint,TargetEndpoint:r.TargetEndpoint);
        var report=Report(left,common);
        var comp=SqlServerNewTableComponentContract.Compose(Parent(all),all,basis)!;
        var review=OrdinaryTableScopeReview.Bind(report,Request(report),comp.Spec);
        var plan=SqlServerOrdinaryTableCommands.Build(report,Request(report),comp,review);
        Check(plan is {CanApply:false,Commands.Length:2},"closed three-column mixed plan");
        var commands=plan!.Commands;
        Check(commands[0].Sql==
            "CREATE TABLE [dbo].[items] (\n    [id] bigint IDENTITY(-9223372036854775808, 7) NOT NULL,\n    [a] int NOT NULL CONSTRAINT [DF_a] DEFAULT (-7) CONSTRAINT [CK_a] CHECK ([a] >= -9),\n    [b] int NULL,\n    CONSTRAINT [PK_items] PRIMARY KEY NONCLUSTERED ([id] ASC) ON [PRIMARY],\n    CONSTRAINT [UQ_items] UNIQUE NONCLUSTERED ([a] ASC, [b] ASC) ON [PRIMARY]\n) ON [PRIMARY];" ||
            commands[0].Sql==
            "CREATE TABLE [dbo].[items] (\n    [id] bigint IDENTITY(-9223372036854775808, 7) NOT NULL,\n    [a] int NOT NULL CONSTRAINT [DF_a] DEFAULT (-7) CONSTRAINT [CK_a] CHECK ([a] >= -9),\n    [b] int NULL,\n    CONSTRAINT [UQ_items] UNIQUE NONCLUSTERED ([a] ASC, [b] ASC) ON [PRIMARY],\n    CONSTRAINT [PK_items] PRIMARY KEY NONCLUSTERED ([id] ASC) ON [PRIMARY]\n) ON [PRIMARY];","exact typed create SQL");
        Check(commands[1].Sql=="CREATE NONCLUSTERED INDEX [IX_payload] ON [dbo].[items] ([b] ASC, [id] ASC) ON [PRIMARY];","ordered standalone index");
        Check(commands[0].Components.Length==10&&commands[1].Components.SequenceEqual([normalIx.Id])&&
            commands.SelectMany(c=>c.Components).Order().SequenceEqual(comp.Observed.Select(o=>o.Id).Order()),"exact once no missing or extra bound members");
        Check(commands[0].DependsOn.SequenceEqual([schema.Id])&&commands[1].DependsOn.ToHashSet().SetEquals([table.Id,payload.Id,identityColumn.Id]),"dependency ordered groups");
        foreach(var command in commands)
        {
            var parsed=new TSql160Parser(true).Parse(new StringReader(command.Sql),out var errors);
            Check(errors.Count==0&&parsed is TSqlScript {Batches:[var batch]}&&batch.Statements.Count==1,"one syntactically typed statement per command");
        }
        Check(plan.ExpectedTarget.Objects.Length==common.Length+comp.Observed.Length&&
            ModelJson.Serialize(plan.ExpectedTarget.Objects.Single(o=>o.Key==other))==ModelJson.Serialize(common[1])&&
            ModelJson.Serialize(plan.ExpectedTarget.Objects.Single(o=>o.Key==schema))==ModelJson.Serialize(common[0])&&
            plan.ExpectedTarget.Objects.Single(o=>o.Key==table).Definition==Parent(all).Definition&&
            plan.ExpectedTarget.CoverageLimits.SequenceEqual(report.Target.CoverageLimits),"logical projection retains exact original target and source definitions");
        Check(SqlServerOrdinaryTableCommands.Build(report,Request(report),comp,review)?.PlanSha256==plan.PlanSha256,"deterministic hash");
        Check(SqlServerOrdinaryTableCommands.Build(report,Request(report),comp,review with{ReviewSha256="forged"}) is null,"forged review rejected");
        var forged=comp.Spec with{Checks=[comp.Spec.Checks[0] with{Value=3}]};
        Check(SqlServerOrdinaryTableCommands.Build(report,Request(report),comp with{Spec=forged,SpecSha256=OrdinaryTableContract.Digest(forged)},OrdinaryTableScopeReview.Bind(report,Request(report),forged)) is null,"forged rehashed typed CHECK refused");
        Check(SqlServerOrdinaryTableCommands.Build(report,Request(report),comp with{Observed=comp.Observed.RemoveAt(0)},review) is null,"truncated source evidence refused");
        Check(SqlServerOrdinaryTableCommands.Build(report,Request(report) with{TargetFingerprint="stale"},comp,review) is null,"stale fingerprint refused");
        Check(SqlServerOrdinaryTableCommands.Build(report,Request(report) with{ObjectIds=[table.Id,other.Id]},comp,review) is null,"extra selection refused");
        var collision=Report(left,common.Append(Obj(new(ObjectKind.View,"dbo","ITEMS"),"view",schema.Id)).ToArray());
        Check(SqlServerOrdinaryTableCommands.Build(collision,Request(collision),comp,review) is null,"case-insensitive namespace collision refused");
        var wrongOwner=common.Select(o=>o.Key==schema?o with{Definition="{\"owner\":\"not_dbo\"}"}:o).ToArray();
        var ownerReport=Report(left.Select(o=>o.Key==schema?wrongOwner[0]:o).ToArray(),wrongOwner);
        Check(SqlServerOrdinaryTableCommands.Build(ownerReport,Request(ownerReport),comp,OrdinaryTableScopeReview.Bind(ownerReport,Request(ownerReport),comp.Spec)) is null,"unsupported ownership refused");
        var arithmetic=Constraint("CK_a","CHECK_CONSTRAINT","([a]+(2)<=(4))");
        var changed=all.Select(o=>o==ckNew?arithmetic:o).ToArray();
        var arithmeticReport=Report(changed.Prepend(Parent(changed)).Append(common[0]).ToArray(),common);
        Check(SqlServerOrdinaryTableCommands.Build(arithmeticReport,Request(arithmeticReport),comp,review) is null,"arithmetic observed source cannot reuse simple CHECK");
        // Add two ordinary columns; an identifier containing ']' and SQL-like
        // text must be quoted, not interpreted as command syntax.
        var tricky=WithOrdinal(Column("x]; DROP TABLE z; --",true),4);
        var fifth=WithOrdinal(Column("c",false),5);
        var wider=all.Append(tricky).Append(fifth).ToArray();
        var widerBasis=basis with{Columns=basis.Columns.Add(new(tricky.Key,4,OrdinaryIntegerType.Int,true)).Add(new(fifth.Key,5,OrdinaryIntegerType.Int,false))};
        var widerComp=SqlServerNewTableComponentContract.Compose(Parent(wider),wider,widerBasis)!;
        var widerReport=Report(wider.Prepend(Parent(wider)).Append(common[0]).ToArray(),common);
        var widerPlan=SqlServerOrdinaryTableCommands.Build(widerReport,Request(widerReport),widerComp,OrdinaryTableScopeReview.Bind(widerReport,Request(widerReport),widerComp.Spec));
        Check(widerPlan is {Commands.Length:2}&&widerPlan.Commands[0].Sql.Contains("[x]]; DROP TABLE z; --] int NULL")&&widerPlan.ExpectedTarget.Objects.Length==plan.ExpectedTarget.Objects.Length+2,"five-column mixed plan exact escaped identifier");
        var wideParsed=new TSql160Parser(true).Parse(new StringReader(widerPlan!.Commands[0].Sql),out var wideErrors);
        Check(wideErrors.Count==0&&wideParsed is TSqlScript {Batches:[var wideBatch]}&&wideBatch.Statements is [CreateTableStatement wideTable]&&wideTable.Definition.ColumnDefinitions.Count==5,"hostile identifier contained within single statement");
        var swapped=widerComp.Spec with{Columns=widerComp.Spec.Columns.SetItem(4,widerComp.Spec.Columns[4] with{Ordinal=4})};
        Check(SqlServerOrdinaryTableCommands.Build(widerReport,Request(widerReport),widerComp with{Spec=swapped},review) is null,"duplicate ordinal refused");
        Console.WriteLine("Total: "+n);return 0;
    }
}
