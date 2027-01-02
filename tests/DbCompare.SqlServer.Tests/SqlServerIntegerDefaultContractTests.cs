using System.Collections.Immutable;
using System.Text.Json.Nodes;
using DbCompare.Core;
using DbCompare.SqlServer;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using static DbCompare.SqlServer.SqlServerIntegerDefaultContract;

internal static class SqlServerIntegerDefaultContractTests
{
    internal static int Run()
    {
        int n=0;
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);n++;}
        foreach(var (expr,type,value) in new (string,OrdinaryIntegerType,long)[]
        {
            ("((0))",OrdinaryIntegerType.Int,0),("((-7))",OrdinaryIntegerType.Int,-7),("((+42))",OrdinaryIntegerType.Int,42),
            ("(-2147483648.)",OrdinaryIntegerType.Int,int.MinValue),("((2147483647))",OrdinaryIntegerType.Int,int.MaxValue),
            ("((-9223372036854775808.))",OrdinaryIntegerType.BigInt,long.MinValue),("((9223372036854775807.))",OrdinaryIntegerType.BigInt,long.MaxValue),
            ("((-2147483649.))",OrdinaryIntegerType.BigInt,-2147483649),("((2147483648.))",OrdinaryIntegerType.BigInt,2147483648),
            ("((-9223372036854775808))",OrdinaryIntegerType.BigInt,long.MinValue),("(+0)",OrdinaryIntegerType.BigInt,0)
        })
        {
            var literal=Parse(expr,type);
            Check(literal?.Value==value&&literal.Type==type&&literal.ObservedDefinitionSha256==ModelJson.Hash(expr)&&
                literal.Sql=="("+value.ToString(System.Globalization.CultureInfo.InvariantCulture)+")","exact typed signed/zero/boundary "+expr);
        }
        foreach(var expr in new[]{"(-2147483649.)","(2147483648.)","(1.0)","(1.)","(1e1)","(0x01)","(NULL)","('1')","(1+2)",
            "(-(-1))","(ABS(-1))","(CAST(1 AS int))","(7/* hidden */)","(7)--","(7); DROP TABLE dbo.other;","(7) FOR [probe] WITH VALUES",
            "(((7))) FOR [probe]","(7)\n","(01)"})
            Check(Parse(expr,OrdinaryIntegerType.Int) is null,"reject non-signed-int or out-of-range "+expr.Replace("\n","\\n"));
        foreach(var expr in new[]{"((-9223372036854775809.))","((9223372036854775808.))","(9999999999999999999999999)"})
            Check(Parse(expr,OrdinaryIntegerType.BigInt) is null,"reject bigint overflow "+expr);
        Check(Parse("(0)",OrdinaryIntegerType.SmallInt) is null,"other families remain outside eligible int/bigint draft");
        var table=new ObjectKey(ObjectKind.Table,"dbo","it]ems");
        var schema=new ObjectKey(ObjectKind.Schema,"dbo","dbo");
        var column=new ObjectKey(ObjectKind.Column,"dbo","new]n",table.Name);
        var seed=new ObjectKey(ObjectKind.Column,"dbo","seed",table.Name);
        var constraint=new ObjectKey(ObjectKind.Constraint,"dbo","df]new",table.Name);
        var other=new ObjectKey(ObjectKind.Table,"dbo","other");
        CatalogObject Obj(ObjectKey k,string def,params string[] deps)=>new(k,def,true,null,deps.ToImmutableArray());
        JsonObject Column(ObjectKey k,string type,int ordinal,bool nullable,string? expression)
        {
            var j=new JsonObject{["name"]=k.Name,["typeSchema"]="sys",["typeName"]=type,["ordinal"]=ordinal,
                ["max_length"]=type=="int"?4:8,["precision"]=type=="int"?10:19,["scale"]=0,["is_nullable"]=nullable,
                ["defaultDefinition"]=expression,["generated_always_type"]=0,["xml_collection_id"]=0,["is_ansi_padded"]=false};
            foreach(var flag in new[]{"is_identity","is_computed","is_sparse","is_hidden","is_rowguidcol","is_filestream","is_column_set","is_masked","is_sensitive","has_user_statistics","has_legacy_default","has_bound_rule"})j[flag]=false;
            foreach(var field in new[]{"encryption_type","collation_name","computedDefinition","identitySeed","identityIncrement","identityNotForReplication"})j[field]=null;
            return j;
        }
        JsonObject Parent(JsonObject[] columns,JsonObject? def)
        {
            var j=new JsonObject{["objectType"]="USER_TABLE",["temporal_type"]=0,["ledger_type"]=0,["text_in_row_limit"]=0,["durability"]=0,
                ["uses_ansi_nulls"]=true,["lock_escalation_desc"]="TABLE",["databaseCollation"]="Latin1_General_100_CI_AS",["defaultTableFilegroup"]="PRIMARY",
                ["columns"]=new JsonArray(columns.Select(c=>c.DeepClone()).ToArray()),["children"]=def is null?null:new JsonArray(def.DeepClone()),["indexes"]=null};
            foreach(var flag in new[]{"has_explicit_owner","has_security_policy","is_memory_optimized","is_filetable","is_external","is_node","is_edge","is_dropped_ledger_table","has_change_tracking","has_fulltext_index","has_extended_properties","is_replicated","is_merge_published","is_sync_tran_subscribed","has_replication_filter","is_tracked_by_cdc","large_value_types_out_of_row","is_remote_data_archive_enabled"})j[flag]=false;
            return j;
        }
        var ns=Obj(schema,"{\"owner\":\"dbo\"}");
        var unrelated=Obj(other,"target unrelated",schema.Id);
        CatalogSnapshot Snap(params CatalogObject[] objects)=>CatalogSnapshot.Create(Engine.SqlServer,objects,["SQL Server catalog major version: 16","coverage incomplete"]);
        (CatalogSnapshot, CatalogSnapshot) Fixture(Operation op,string expr="((-7))",string type="int",bool existingNullable=true)
        {
            bool existing=op==Operation.ExistingColumn,nullable=existing?existingNullable:op==Operation.AppendNullable;
            var sc=Column(column,type,existing?1:2,nullable,expr);
            var old=existing?Column(column,type,1,nullable,null):Column(seed,"bigint",1,false,null);
            var d=new JsonObject{["name"]=constraint.Name,["type_desc"]="DEFAULT_CONSTRAINT",["constraintColumn"]=column.Name,["definition"]=expr};
            var srcCols=existing?new[]{sc}:new[]{old,sc};
            var source=new List<CatalogObject>{ns,Obj(table,Parent(srcCols,d).ToJsonString()),Obj(column,sc.ToJsonString(),table.Id),Obj(constraint,d.ToJsonString(),table.Id)};
            var oldKey=existing?column:seed;
            var oldObj=Obj(oldKey,old.ToJsonString(),table.Id);
            if(!existing)source.Add(oldObj);
            return(Snap(source.ToArray()),Snap(ns,Obj(table,Parent([old],null).ToJsonString()),oldObj,unrelated));
        }
        ComparisonReport Report(Operation op,CatalogSnapshot a,CatalogSnapshot b)
        {
            var selected=op==Operation.ExistingColumn?constraint:column;
            var o=a.Objects.Single(o=>o.Key==selected);
            return new(Engine.SqlServer,a,b,[new(o.Id,o.Key,ChangeAction.Add,o.Definition,null,false,null,[],[])],[],
                SourceEndpoint:new("source","db"),TargetEndpoint:new("target","db"));
        }
        SelectionRequest Request(ComparisonReport r)=>new(r.SourceFingerprint,r.TargetFingerprint,[r.Differences[0].Id],SourceEndpoint:r.SourceEndpoint,TargetEndpoint:r.TargetEndpoint);
        foreach(var op in Enum.GetValues<Operation>())
        {
            var (a,b)=Fixture(op);
            var p=Analyze(a,b,column,constraint,op);
            var effect=op switch{Operation.ExistingColumn=>HistoricalEffect.PreserveExistingValues,
                Operation.AppendNullable=>HistoricalEffect.NewColumnNull,_=>HistoricalEffect.NewColumnLiteral};
            Check(p is {CanApply:false}&&p.Historical==effect&&p.RequiresExistingRowsConfirmation==(op==Operation.AppendRequired)&&
                p.HistoricalNewValue==(op==Operation.AppendRequired?-7L:null),"distinct historical effect "+op);
            var expected=p!;
            Check(!expected.Sql.Contains("WITH VALUES",StringComparison.Ordinal)&&expected.Sql.Contains("DEFAULT (-7)",StringComparison.Ordinal)&&
                expected.ExpectedTarget.Objects.Single(o=>o.Key==other).Definition==unrelated.Definition&&
                expected.ExpectedTarget.CoverageLimits.SequenceEqual(b.CoverageLimits)&&
                expected.ExpectedTarget.Objects.Single(o=>o.Key==table).Definition==a.Objects.Single(o=>o.Key==table).Definition,
                "safe typed SQL and exact unrelated/logical target preservation "+op);
            var parsed=new TSql160Parser(true).Parse(new StringReader(expected.Sql),out var errors);
            Check(errors.Count==0&&parsed is TSqlScript{Batches:[var batch]}&&batch.Statements.Count==1,"escaped names remain a single typed statement "+op);
            Check(Analyze(a,b,column,constraint,op,withValues:true) is null,"WITH VALUES cannot be inferred from catalog "+op);
            var r=Report(op,a,b);var req=Request(r);var review=Bind(r,req,column,constraint,op);
            Check(review is {CanApply:false}&&Bind(r,req,column,constraint,op)?.ReviewSha256==review.ReviewSha256,
                "closed deterministic report binding "+op);
            Check(Bind(r,req with{TargetFingerprint="stale"},column,constraint,op) is null&&
                Bind(r,req with{AllowDestructive=true},column,constraint,op) is null&&
                Bind(r,req with{ObjectIds=[column.Id,constraint.Id]},column,constraint,op) is null,"stale/destructive/partial multi-selection refused "+op);
            var rows=ImmutableArray.Create(new Row(9),new Row(1),new Row(9));
            var after=rows.Reverse().Select(x=>x with{New=expected.HistoricalNewValue}).ToImmutableArray();
            Check(HistoricalRowsMatch(expected,rows,after),"historical bounded multiset preserved "+op);
            Check(!HistoricalRowsMatch(expected,rows,after.SetItem(0,after[0] with{Old=1}))&&
                !HistoricalRowsMatch(expected,rows,after.SetItem(0,after[0] with{New=100}))&&
                !HistoricalRowsMatch(expected,rows,after.RemoveAt(0)),"same count but changed row multiplicity/value, or missing row refused "+op);
            var alias=Obj(new(ObjectKind.Constraint,"dbo",constraint.Name.ToUpperInvariant(),"other"),"collision",other.Id);
            Check(Analyze(a,Snap(b.Objects.Append(alias).ToArray()),column,constraint,op) is null,"schema-wide name alias collision blocked "+op);
            Check(Analyze(Snap(a.Objects.Select(o=>o.Key==table?o with{Dependencies=[schema.Id]}:o).ToArray()),b,column,constraint,op) is null,"unexpected top-level dependency cannot be assumed equivalent "+op);
            var dependency=Obj(new(ObjectKind.View,"dbo","outside"),"external",table.Id);
            Check(Analyze(Snap(a.Objects.Append(dependency).ToArray()),b,column,constraint,op) is null,"incident observed external dependency refused "+op);
            // Atomically change raw child definition without changing nested
            // parent, proving independently observed metadata cannot diverge.
            Check(Analyze(Snap(a.Objects.Select(o=>o.Key==constraint?o with{Definition="{}"}:o).ToArray()),b,column,constraint,op) is null,"nested/standalone constraint mismatch refused "+op);
        }
        var (bigSource,bigTarget)=Fixture(Operation.AppendRequired,"((-9223372036854775808.))","bigint");
        var big=Analyze(bigSource,bigTarget,column,constraint,Operation.AppendRequired);
        Check(big is {HistoricalNewValue:long.MinValue}&&big.Sql.Contains("bigint NOT NULL",StringComparison.Ordinal)&&
            HistoricalRowsMatch(big,[new Row(9)],[new Row(9,long.MinValue)]),"bigint minimum effect exact, no int narrowing");
        var (zeroSource,zeroTarget)=Fixture(Operation.AppendNullable,"((0))","bigint");
        var zero=Analyze(zeroSource,zeroTarget,column,constraint,Operation.AppendNullable);
        Check(zero is {HistoricalNewValue:null,Literal.Value:0}&&HistoricalRowsMatch(zero,[new Row(9)],[new Row(9)])&&
            !HistoricalRowsMatch(zero,[new Row(9)],[new Row(9,0)]),"zero default never implies historical backfill for nullable append");
        var (existingSource,existingTarget)=Fixture(Operation.ExistingColumn,"((0))");
        var existing=Analyze(existingSource,existingTarget,column,constraint,Operation.ExistingColumn)!;
        Check(HistoricalRowsMatch(existing,[new Row(null),new Row(5)],[new Row(5),new Row(null)]),"existing nullable history remains exact including NULL");
        Check(!HistoricalRowsMatch(existing,[new Row(null),new Row(5)],[new Row(0),new Row(5)]),"existing historical NULL must not be filled");
        Check(!HistoricalRowsMatch(existing,[new Row((long)int.MaxValue+1)],[new Row((long)int.MaxValue+1)]),"out-of-type historical value refused");
        Check(!HistoricalRowsMatch(existing with{Historical=HistoricalEffect.NewColumnLiteral},[new Row(5)],[new Row(5)]),"forged effect inconsistent with operation refused");
        // Native draft replacement is a distinct future-only operation.
        var (oldSource,_)=Fixture(Operation.ExistingColumn,"((7))");
        var replacementTarget=Snap(oldSource.Objects.Append(unrelated).ToArray());
        var replacement=SqlServerIntegerDefaultNative.Describe(existingSource,replacementTarget,column,constraint,Operation.ExistingColumn,true);
        Check(replacement is {CanApply:false,Replacement:true,ExistingRowsEffect:false,Commands.Length:2,OldLiteral.Value:7,Proposal.Literal.Value:0}&&
            replacement.Commands[0].Contains("DROP CONSTRAINT")&&replacement.Commands[1].Contains("DEFAULT (0)")&&
            HistoricalRowsMatch(replacement.Proposal,[new Row(null),new Row(9)],[new Row(9),new Row(null)]),
            "same-type signed/zero replacement remains future-only exact closed proposal");
        Check(SqlServerIntegerDefaultNative.Describe(existingSource,replacementTarget,column,constraint,Operation.AppendRequired,true)is null,
            "replacement must not be interpreted as historical required append");
        var (oldBig,_2)=Fixture(Operation.ExistingColumn,"((7))","bigint");
        var (newBig,_3)=Fixture(Operation.ExistingColumn,"((-9223372036854775808.))","bigint");
        var bigReplacement=SqlServerIntegerDefaultNative.Describe(newBig,oldBig,column,constraint,Operation.ExistingColumn,true);
        Check(bigReplacement is {OldLiteral.Value:7,Proposal.Literal.Value:long.MinValue,ExistingRowsEffect:false}&&
            bigReplacement.Proposal.ExpectedTarget.Objects.Single(o=>o.Key==constraint).Definition==newBig.Objects.Single(o=>o.Key==constraint).Definition,
            "bigint replacement exact new definition and signed boundary");
        Check(SqlServerIntegerDefaultNative.Describe(existingSource,oldBig,column,constraint,Operation.ExistingColumn,true)is null,
            "same-type replacement cannot narrow or convert column");
        Check(SqlServerIntegerDefaultNative.Describe(existingSource,existingSource,column,constraint,Operation.ExistingColumn,true)is null,
            "unchanged literal is not replacement");
        var dep=Obj(new(ObjectKind.View,"dbo","outside"),"external",constraint.Id);
        Check(SqlServerIntegerDefaultNative.Describe(existingSource,Snap(replacementTarget.Objects.Append(dep).ToArray()),column,constraint,Operation.ExistingColumn,true)is null,
            "temporary structural normalization cannot hide old constraint dependency");
        var (requiredSource,requiredTarget)=Fixture(Operation.AppendRequired,"((0))");
        var required=SqlServerIntegerDefaultNative.Describe(requiredSource,requiredTarget,column,constraint,Operation.AppendRequired)!;
        var rr=Report(Operation.AppendRequired,requiredSource,requiredTarget);
        var q= Request(rr);
        var baseCol=new SqlServerIntegerDefaultNative.NativeColumn(1,127,127,8,19,0,false);
        var newNativeCol=new SqlServerIntegerDefaultNative.NativeColumn(2,56,56,4,10,0,false);
        SqlServerIntegerDefaultNative.Observation Observation(CatalogSnapshot catalog,bool sourceSide,bool present)
        {
            var oid=sourceSide?101:202;
            var identity=new ObservedSqlDatabase(sourceSide?"src":"dst","db",5,sourceSide?"172.20.0.2":"172.20.0.3",1433);
            var physical=new DropObservation(identity,true,ImmutableDictionary<string,DropPhysicalObject>.Empty.Add(table.Id,
                new(table,1,oid,"U","2027-01-01T00:00:00")));
            var stats=new SqlServerWideningStatistics.Observation(oid,table.Schema,table.Name,[new(null,null,null,null,null,null,null)]);
            var shape=new SqlServerIntegerDefaultNative.Shape(oid,1,"2027-01-01T00:00:00",present?2:1,baseCol,
                present?newNativeCol:null,present?303:null,present?"2027-01-01T00:00:00":null,present?"((0))":null);
            return new(catalog,physical,stats,shape,ModelJson.Hash("security"),ModelJson.Hash("counter"),
                present? [new Row(-7,0),new Row(-7,0),new Row(9,0)]:[new Row(-7),new Row(-7),new Row(9)]);
        }
        var ra=Observation(requiredSource,true,true);var rb=Observation(requiredTarget,false,false);
        var native=SqlServerIntegerDefaultNative.Bind(rr,q,required,ra,rb);
        Check(native is {CanApply:false,EffectSha256:not null}&&SqlServerIntegerDefaultNative.Consent(native,native.EffectSha256,true)&&
            !SqlServerIntegerDefaultNative.Consent(native,null,false)&&!SqlServerIntegerDefaultNative.Consent(native,"wrong",true),
            "native required review binds exact historical effect consent");
        Check(SqlServerIntegerDefaultNative.Bind(rr,q,required,ra,rb with{Shape=rb.Shape with{HighWater=2}}) is null&&
            SqlServerIntegerDefaultNative.Bind(rr,q,required,ra with{Shape=ra.Shape with{Column=newNativeCol with{UserType=57}}},rb) is null,
            "native high water/alias type cannot match reviewed shape");
        var committed=Observation(required.Proposal.ExpectedTarget,false,true);
        Check(SqlServerIntegerDefaultNative.After(native!,committed)&&
            !SqlServerIntegerDefaultNative.After(native!,committed with{Rows=[new Row(-7,0),new Row(9,0),new Row(9,0)]})&&
            !SqlServerIntegerDefaultNative.After(native!,committed with{Rows=[new Row(-7,1),new Row(-7,0),new Row(9,0)]}),
            "native postcondition rejects changed multiplicity or new required value");
        Check(!SqlServerIntegerDefaultNative.After(native!,committed with{SecuritySha256=ModelJson.Hash("changed ACL")})&&
            !SqlServerIntegerDefaultNative.After(native!,committed with{CountersSha256=ModelJson.Hash("changed counter")})&&
            !SqlServerIntegerDefaultNative.After(native!,committed with{Shape=committed.Shape with{Definition="((+0))"}}),
            "native postcondition rejects ACL/counter/deparser drift");
        Check(SqlServerIntegerDefaultNative.SameBefore(rb,rb,table)&&!SqlServerIntegerDefaultNative.SameBefore(rb,rb with{Rows=[new Row(99)]},table),
            "native rollback/locked witness requires exact prior rows");
        var routeTarget=Snap(requiredTarget.Objects.Where(x=>x.Key!=other).ToArray());
        var state=SqlServerAdapter.CatalogOnly(requiredSource,routeTarget,"Server=fixture-src;Database=db","Server=fixture-dst;Database=db",ra.Physical,rb.Physical);
        var nativeDiff=state.Report.Differences.Single(d=>d.Id==column.Id);
        var routeRequest=new SelectionRequest(state.Report.SourceFingerprint,state.Report.TargetFingerprint,[column.Id],SourceEndpoint:state.Report.SourceEndpoint,TargetEndpoint:state.Report.TargetEndpoint);
        Check(SqlServerIntegerDefaultNative.NativeGatePassed&&nativeDiff.SelectionGranularity==SqlServerIntegerDefaultReview.DraftLabel&&nativeDiff.ExportSupported&&
            !state.Report.Differences.Any(d=>d.Id==constraint.Id||d.Id==table.Id),"signed required DEFAULT owns only selected column, hides independent child until atomic review");
        var webPlan=SqlServerAdapter.PlanCatalog(state,routeRequest);
        Check(SqlServerIntegerDefaultReview.IsScope(webPlan)&&webPlan.Script.Contains(required.Sql)&&webPlan.Script.Contains("Application-only review")&&
            SqlServerIntegerDefaultReview.Prepare(webPlan,state.Report) is null,"admitted family still requires real native bound review; unqualified synthetic adapter plan cannot prepare writer");
        var fake=webPlan with{Changes=webPlan.Changes.Select(d=>d with{SelectionGranularity=SqlServerIntegerDefaultReview.ApplyLabel}).ToImmutableArray()};
        var forgedLegacy=webPlan with{Changes=webPlan.Changes.Select(d=>d with{SelectionGranularity=SqlServerAddRequiredDefaultApply.Granularity}).ToImmutableArray()};
        Check(SqlServerIntegerDefaultReview.Prepare(fake,state.Report) is null&&SqlServerIntegerDefaultReview.OwnsSelection(forgedLegacy,state.Report)&&
            SqlServerIntegerDefaultReview.Prepare(forgedLegacy,state.Report) is null,"forged admitted or previous required DEFAULT label cannot enter another writer");
        var oldRequired=Fixture(Operation.AppendRequired,"((7))");
        var oldNullable=Fixture(Operation.AppendNullable,"((7))","bigint");
        var positiveReplace=Fixture(Operation.ExistingColumn,"((9))","bigint");
        Check(SqlServerIntegerDefaultReview.Candidates(oldRequired.Item1,oldRequired.Item2).Count==0&&
            SqlServerIntegerDefaultReview.Candidates(oldNullable.Item1,oldNullable.Item2).Count==0&&
            SqlServerIntegerDefaultReview.Candidates(positiveReplace.Item1,oldBig).Count==0,
            "previous qualified positive required/nullable and named bigint replacement routes remain unchanged");
        Check(SqlServerIntegerDefaultReview.Candidates(existingSource,existingTarget).Count==0&&
            SqlServerIntegerDefaultReview.Candidates(existingSource,replacementTarget).TryGetValue(constraint.Id,out var replacementScope)&&replacementScope.Replacement,
            "existing generic future SET remains available, new signed replacement is separate future-only route");
        var exec=new SqlServerIntegerDefaultExecution(new SqlServerIntegerDefaultReview.Bound(webPlan,native!));
        Check(exec.HistoricalRows==3&&exec.EffectSha256==native!.EffectSha256&&exec.Literal=="0"&&exec.Operation=="AppendRequired"&&
            exec.Effect!.Contains("3 linhas históricas")&&exec.Accepts(exec.Effect,true)&&!exec.Accepts(exec.Effect,false)&&!exec.Accepts("wrong",true),
            "exact native historical count, literal as text, effect digest and specific confirmation");
        Console.WriteLine("Total: "+n);return 0;
    }
}
