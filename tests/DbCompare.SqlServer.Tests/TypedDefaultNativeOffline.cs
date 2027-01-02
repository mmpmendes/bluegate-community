using System.Collections.Immutable;
using System.Text.Json.Nodes;
using DbCompare.Core;
using DbCompare.SqlServer;
using static DbCompare.SqlServer.SqlServerTypedDefaultNative;

internal static class TypedDefaultNativeOffline
{
    internal static int Run()
    {
        int n=0;
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);n++;}
        var table=new ObjectKey(ObjectKind.Table,"dbo","items");var schema=new ObjectKey(ObjectKind.Schema,"dbo","dbo");
        var seed=new ObjectKey(ObjectKind.Column,"dbo","seed",table.Name);var column=new ObjectKey(ObjectKind.Column,"dbo","n",table.Name);
        var constraint=new ObjectKey(ObjectKind.Constraint,"dbo","DF_items",table.Name);
        var other=new ObjectKey(ObjectKind.Table,"dbo","other");
        const string coll="Latin1_General_100_CI_AS_SC";
        CatalogObject Obj(ObjectKey key,string def,params string[] deps)=>new(key,def,true,null,deps.ToImmutableArray());
        CatalogSnapshot Snap(params CatalogObject[] objects)=>CatalogSnapshot.Create(Engine.SqlServer,objects,["SQL Server catalog major version: 16","coverage limited"]);
        JsonObject Column(ObjectKey k,int ordinal,string type,int bytes,int precision,int scale,bool nullable,string? collation=null,string? def=null)
        {
            var j=new JsonObject{["name"]=k.Name,["ordinal"]=ordinal,["typeSchema"]="sys",["typeName"]=type,["max_length"]=bytes,["precision"]=precision,
                ["scale"]=scale,["is_nullable"]=nullable,["is_ansi_padded"]=true,["collation_name"]=collation,["defaultDefinition"]=def,["generated_always_type"]=0,["xml_collection_id"]=0};
            foreach(var f in new[]{"is_identity","is_computed","is_sparse","is_hidden","is_rowguidcol","is_filestream","is_column_set","is_masked","is_sensitive","has_user_statistics","has_legacy_default","has_bound_rule"})j[f]=false;
            foreach(var f in new[]{"encryption_type","computedDefinition","identitySeed","identityIncrement","identityNotForReplication"})j[f]=null;
            return j;
        }
        JsonObject Parent(JsonObject[] cols,JsonObject? def)
        {
            var j=new JsonObject{["objectType"]="USER_TABLE",["temporal_type"]=0,["ledger_type"]=0,["text_in_row_limit"]=0,["durability"]=0,
                ["uses_ansi_nulls"]=true,["lock_escalation_desc"]="TABLE",["databaseCollation"]=coll,["defaultTableFilegroup"]="PRIMARY",
                ["columns"]=new JsonArray(cols.Select(c=>c.DeepClone()).ToArray()),["children"]=def is null?null:new JsonArray(def.DeepClone()),["indexes"]=null};
            foreach(var f in new[]{"has_explicit_owner","has_security_policy","is_memory_optimized","is_filetable","is_external","is_node","is_edge","is_dropped_ledger_table","has_change_tracking","has_fulltext_index",
                "has_extended_properties","is_replicated","is_merge_published","is_sync_tran_subscribed","has_replication_filter","is_tracked_by_cdc","large_value_types_out_of_row","is_remote_data_archive_enabled"})j[f]=false;
            return j;
        }
        var ns=Obj(schema,"{\"owner\":\"dbo\"}");var old=Column(seed,1,"bigint",8,19,0,false);var oldObject=Obj(seed,old.ToJsonString(),table.Id);
        var unrelated=Obj(other,"target-only");
        CatalogSnapshot target=Snap(ns,oldObject,Obj(table,Parent([old],null).ToJsonString()),unrelated);
        CatalogSnapshot Source(string type,int bytes,int precision,int scale,bool required,string expression,string? collation=null)
        {
            var c=Column(column,2,type,bytes,precision,scale,!required,collation,expression);
            var d=new JsonObject{["name"]=constraint.Name,["type_desc"]="DEFAULT_CONSTRAINT",["constraintColumn"]=column.Name,["definition"]=expression};
            return Snap(ns,oldObject,Obj(table,Parent([old,c],d).ToJsonString()),Obj(column,c.ToJsonString(),table.Id),Obj(constraint,d.ToJsonString(),table.Id));
        }
        var cases=new (string Type,int Bytes,int Precision,int Scale,string Literal,string? Collation,NativeScalarKind Kind)[]
        {
            ("tinyint",1,3,0,"(255)",null,NativeScalarKind.TinyInt),
            ("smallint",2,5,0,"(-32768)",null,NativeScalarKind.SmallInt),
            ("char",4,0,0,"('A''B ')",coll,NativeScalarKind.Char),
            ("varchar",8,0,0,"('A SCI')","Latin1_General_100_CI_AS_SC_UTF8",NativeScalarKind.VarChar),
            ("nchar",12,0,0,"(N'Å漢𝄞  ')",coll,NativeScalarKind.NChar),
            ("binary",4,0,0,"(0x00AF00FF)",null,NativeScalarKind.Binary),
            ("numeric",9,12,3,"(-123.450)",null,NativeScalarKind.Numeric),
            ("bit",1,1,0,"((1))",null,NativeScalarKind.Bit),
            ("uniqueidentifier",16,0,0,"('ffffffff-ffff-ffff-ffff-ffffffffffff')",null,NativeScalarKind.UniqueIdentifier),
            ("nvarchar",16,0,0,"(N'Å漢𝄞 ')",coll,NativeScalarKind.NVarChar),
            ("varbinary",8,0,0,"(0x00AF)",null,NativeScalarKind.VarBinary),
            ("decimal",17,38,4,"((-9999999999999999999999999999999999.9999))",null,NativeScalarKind.Decimal),
            ("date",3,10,0,"('20240229')",null,NativeScalarKind.Date),
            ("time",5,16,7,"('23:59:59.9999999')",null,NativeScalarKind.Time),
            ("datetime2",7,23,3,"('2024-02-29T12:30:41.123')",null,NativeScalarKind.DateTime2),
            ("datetimeoffset",10,33,6,"('2024-02-29T12:30:41.123456+05:30')",null,NativeScalarKind.DateTimeOffset)
        };
        foreach(var c in cases)foreach(bool required in new[]{true,false})
        {
            var source=Source(c.Type,c.Bytes,c.Precision,c.Scale,required,c.Literal,c.Collation);
            var p=Describe(source,target,column,constraint,required);
            Check(p is {CanApply:false}&&p.Effect.Column.Type.Kind==c.Kind&&p.Effect.RequiresHistoricalConfirmation==required&&p.Effect.Commands.Length==1&&OperationAllowed(p)&&WebQualified(p)&&
                p.ExpectedTarget.Objects.Single(o=>o.Key==other).Definition==unrelated.Definition,
                "exact native shape and typed append descriptor "+c.Type+"/required="+required);
            var fresh=Describe(source,target,column,constraint,required)!;
            Check(SqlServerTypedDefaultReview.SameProposal(p!,fresh),"exact Web proposal comparison preserves all raw scalar fields "+c.Type+"/required="+required);

        }
        var bitProposal=Describe(Source("bit",1,1,0,true,"((1))"),target,column,constraint,true)!;
        bool defaultByteSerializationThrows=false;
        try{_=ModelJson.Serialize(bitProposal);}catch(InvalidOperationException){defaultByteSerializationThrows=true;}
        Check(defaultByteSerializationThrows&&bitProposal.Effect.Literal.Value.Bytes.IsDefault,
            "legacy whole Proposal JSON fails for default ImmutableArray native bit cell");
        var bitLiteral=bitProposal.Effect.Literal;
        Check(SqlServerTypedDefaultReview.SameProposal(bitProposal,Describe(Source("bit",1,1,0,true,"((1))"),target,column,constraint,true)!)&&
            !SqlServerTypedDefaultReview.SameProposal(bitProposal,bitProposal with{Effect=bitProposal.Effect with{Literal=bitLiteral with{Value=bitLiteral.Value with{Bytes=[]}}}})&&
            !SqlServerTypedDefaultReview.SameProposal(bitProposal,bitProposal with{Effect=bitProposal.Effect with{Literal=bitLiteral with{Value=bitLiteral.Value with{Text="0"}}}})&&
            !SqlServerTypedDefaultReview.SameProposal(bitProposal,bitProposal with{Effect=bitProposal.Effect with{Literal=bitLiteral with{ObservedDefinitionSha256=ModelJson.Hash("changed")}}})&&
            !SqlServerTypedDefaultReview.SameProposal(bitProposal,bitProposal with{ExpectedTarget=target})&&
            !SqlServerTypedDefaultReview.SameProposal(bitProposal,bitProposal with{ExpectedSelected=bitProposal.ExpectedSelected.Reverse().ToImmutableArray()}),
            "exact Web proposal equality refuses absent/empty byte confusion, changed literal text/hash, catalog and ordered selected scope");
        var nullSource=Source("bit",1,1,0,false,"(NULL)");
        var nullProposal=Describe(nullSource,target,column,constraint,false)!;
        Check(SqlServerTypedDefaultReview.SameProposal(nullProposal,Describe(nullSource,target,column,constraint,false)!)&&
            !SqlServerTypedDefaultReview.SameProposal(bitProposal,nullProposal),"native NULL and non-byte literal re-derived without default-array exception");

        Check(Describe(Source("nvarchar",15,0,0,true,"(N'x')",coll),target,column,constraint,true)is null,"malformed Unicode native byte length refused");
        Check(Describe(Source("bit",1,1,0,true,"(ABS(-1))"),target,column,constraint,true)is null,"function expression cannot become typed literal");
        foreach(var codepageCollation in new[]{coll,"Latin1_General_100_CI_AS_SC_UTF8"})
        {
            var trailing=Source("varchar",8,0,0,true,"('ASCII ')",codepageCollation);
            var nullableTrailing=Source("varchar",8,0,0,false,"('ASCII ')",codepageCollation);
            Check(Describe(trailing,target,column,constraint,true)is null&&RefusesRequiredVarCharTrailingSpace(trailing.Objects.Single(x=>x.Key==column))&&
                Describe(nullableTrailing,target,column,constraint,false)is {} nspace&&nspace.Effect.Literal.Value.Bytes[^1]==0x20&&
                !RefusesRequiredVarCharTrailingSpace(nullableTrailing.Objects.Single(x=>x.Key==column))&&
                Describe(Source("varchar",8,0,0,true,"('A SCI')",codepageCollation),target,column,constraint,true)is {} clean&&OperationAllowed(clean),
                "exact native required VARCHAR trailing space refusal and unaffected nullable/internal space "+codepageCollation);
            var blocked=SqlServerAdapter.CatalogOnly(trailing,target,"Server=fixture-src;Database=dbcmp","Server=fixture-dst;Database=dbcmp");
            var forbidden=blocked.Report.Differences.Single(x=>x.Key==column);
            Check(!forbidden.ExportSupported&&forbidden.UnsupportedReason==SqlServerTypedLiteralDefault.RequiredVarCharTrailingSpaceReason&&
                !SqlServerTypedDefaultReview.Candidates(trailing,target).ContainsKey(column.Id),
                "actual comparison no dispatch and precise required VARCHAR historical byte reason "+codepageCollation);
            try
            {
                _=SqlServerAdapter.PlanCatalog(blocked,new SelectionRequest(blocked.Report.SourceFingerprint,blocked.Report.TargetFingerprint,[column.Id],false,false,blocked.Report.SourceEndpoint,blocked.Report.TargetEndpoint));
                throw new Exception("required trailing VARCHAR unexpectedly planned");
            }
            catch(PlanBlockedException){Check(true,"blocked required VARCHAR cannot enter generic preview "+codepageCollation);}
        }
        var unicode=Source("nvarchar",16,0,0,true,"(N'Å漢𝄞 ')",coll);
        var p0=Describe(unicode,target,column,constraint,true)!;
        Check(!OperationAllowed(p0 with{Effect=p0.Effect with{Operation=SqlServerTypedLiteralDefault.Operation.ExistingAdd}})&&
            !OperationAllowed(p0 with{Effect=p0.Effect with{Operation=SqlServerTypedLiteralDefault.Operation.ExistingReplace}})&&
            !OperationAllowed(p0 with{Effect=p0.Effect with{Historical=SqlServerTypedLiteralDefault.HistoricalEffect.AppendNull}})&&
            !OperationAllowed(Describe(Source("bigint",8,19,0,true,"(-7)"),target,column,constraint,true)!),
            "exact typed single operation allowlist excludes existing DEFAULT changes, mismatched history and signed legacy integer");
        Check(Describe(Source("bit",1,1,0,true,"(NULL)"),target,column,constraint,true)is null&&
            Describe(Source("nvarchar",16,0,0,false,"(NULL)",coll),target,column,constraint,false)is {} nullAppend&&OperationAllowed(nullAppend)&&WebQualified(nullAppend),
            "literal NULL only admits nullable historical append draft, gate closed");
        Check(Describe(unicode,Snap(target.Objects.Append(Obj(new(ObjectKind.Constraint,"dbo","df_ITEMS","other"),"collision",other.Id)).ToArray()),column,constraint,true)is null,"case-folded namespace collision refused");
        Check(Describe(Snap(unicode.Objects.Select(o=>o.Key==constraint?o with{Definition="{}"}:o).ToArray()),target,column,constraint,true)is null,"independently observed nested/standalone constraint mismatch refused");
        Observation Observe(CatalogSnapshot catalog,bool source,bool present,int codePage=1252)
        {
            int tid=source?101:202;var phys=new DropObservation(new(source?"src":"dst","dbcmp",5,source?"172.18.0.2":"172.18.0.3",1433),true,
                ImmutableDictionary<string,DropPhysicalObject>.Empty.Add(table.Id,new(table,1,tid,"U","2027-01-01T00:00:00")));
            var stats=new SqlServerWideningStatistics.Observation(tid,"dbo",table.Name,[new(null,null,null,null,null,null,null)]);
            var shape=new SqlServerAddNullableDefaultEvidence.Shape(tid,1,"2027-01-01T00:00:00",1,present?2:null,present?303:null,
                present?"2027-01-01T00:00:00":null,present?"(N'Å漢𝄞 ')":null);
            var bound=new SqlServerAddNullableDefaultEvidence.Bound(catalog,phys,stats,shape);
            var baseColumn=new NativeColumn(1,"seed",127,127,8,19,0,false,null,null,0);
            ImmutableArray<NativeColumn> cols=present?[baseColumn,new(2,"n",231,231,16,0,0,false,coll,codePage,303)]:[baseColumn];
            ImmutableArray<ImmutableArray<NativeScalarValue>> rows=present?
                [[NativeScalarValue.Integer(-7),p0.Effect.Literal.Value],[NativeScalarValue.Integer(-7),p0.Effect.Literal.Value],[NativeScalarValue.Integer(9),p0.Effect.Literal.Value]]:
                [[NativeScalarValue.Integer(-7)],[NativeScalarValue.Integer(-7)],[NativeScalarValue.Integer(9)]];
            var witness=NativeScalarWitness.Capture(present?p0.Effect.After:p0.Effect.Before,rows,new(10000,8L*1024*1024),projection:"sql_broad_default_native_rows_v1");
            return new(bound,present?2:1,cols,ModelJson.Hash("security"),ModelJson.Hash("counter"),witness,rows);
        }
        var report=new ComparisonReport(Engine.SqlServer,unicode,target,[new(column.Id,column,ChangeAction.Add,"raw",null,false,null,[],[])],[],
            SourceEndpoint:new("src","dbcmp"),TargetEndpoint:new("dst","dbcmp"));
        var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[column.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
        var a=Observe(unicode,true,true);var b=Observe(target,false,false);var review=Bind(report,request,p0,a,b);
        Check(review is {CanApply:false,Historical.ConfirmationSha256:not null}&&SqlServerTypedLiteralDefault.Consent(review.Historical,review.Historical.ConfirmationSha256,true)&&
            !SqlServerTypedLiteralDefault.Consent(review.Historical,null,false),"native reviewed exact required historical consent");
        Check(Bind(report,request,p0,a with{Columns=a.Columns.SetItem(1,a.Columns[1] with{UserType=167})},b)is null&&
            Bind(report,request,p0,a,b with{HighWater=2})is null,"native user type and high-water mismatch refused");
        var committed=Observe(p0.ExpectedTarget,false,true);
        Check(After(review!,committed)&&!After(review!,committed with{Columns=committed.Columns.SetItem(1,committed.Columns[1] with{CodePage=65001})}),
            "native codepage exact source/destination projected metadata required");
        Check(!After(review!,committed with{SecuritySha256=ModelJson.Hash("changed ACL")})&&
            !After(review!,committed with{CountersSha256=ModelJson.Hash("changed counter")}),"unrelated ACL/counter drift refused");
        Check(AfterFailure(review!,committed with{Columns=committed.Columns.SetItem(1,committed.Columns[1] with{CodePage=65001})})=="codepage"&&
            AfterFailure(review!,committed with{SecuritySha256=ModelJson.Hash("changed ACL")})=="permissions"&&
            AfterFailure(review!,committed with{CountersSha256=ModelJson.Hash("changed counter")})=="counters"&&
            AfterFailure(review!,committed with{Rows=committed.Rows.RemoveAt(0)})=="row_count"&&
            AfterFailure(review!,committed with{Rows=committed.Rows.SetItem(0,[NativeScalarValue.Integer(42),p0.Effect.Literal.Value])})=="old_tuple_bytes"&&
            AfterFailure(review!,committed with{Rows=committed.Rows.SetItem(0,[NativeScalarValue.Integer(-7),NativeScalarValue.NativeBytes([0x41,0])])})=="appended_native_value",
            "fixed post-ALTER diagnostics distinguish metadata/codepage, ACL/counters, old tuples and appended native value without evidence content");
        Check(!After(review!,committed with{Rows=committed.Rows.SetItem(0,[NativeScalarValue.Integer(-7),NativeScalarValue.Null])}),
            "required Unicode historical value cannot turn NULL");
        Check(Same(b,b,table)&&!Same(b,b with{HighWater=2},table),"rollback requires exact native high-water");
        var state=SqlServerAdapter.CatalogOnly(unicode,target,"Server=fixture-src;Database=dbcmp","Server=fixture-dst;Database=dbcmp",a.Bound.Physical,b.Bound.Physical);
        var diff=state.Report.Differences.Single(d=>d.Id==column.Id);
        Check(diff.ExportSupported&&diff.SelectionGranularity==SqlServerTypedDefaultReview.DraftLabel&&
            !state.Report.Differences.Any(d=>d.Id==constraint.Id||d.Id==table.Id),"actual adapter broad typed append owns column/parent/default atomically");
        var sel=new SelectionRequest(state.Report.SourceFingerprint,state.Report.TargetFingerprint,[column.Id],true,false,state.Report.SourceEndpoint,state.Report.TargetEndpoint);
        var plan=SqlServerAdapter.PlanCatalog(state,sel);
        Check(plan.Script.Contains("Application-only review")&&plan.Script.Contains(p0.Effect.Commands.Single())&&
            SqlServerTypedDefaultReview.Prepare(plan,state.Report)is null,"guarded actual adapter plan remains ineligible until native qualification");
        var forged=plan with{Changes=plan.Changes.Select(c=>c with{SelectionGranularity=SqlServerTypedDefaultReview.ApplyLabel}).ToImmutableArray()};
        var legacy=plan with{Changes=plan.Changes.Select(c=>c with{SelectionGranularity="Independent typed nullable-column addition"}).ToImmutableArray()};
        Check(SqlServerTypedDefaultReview.Prepare(forged,state.Report)is null&&SqlServerTypedDefaultReview.OwnsSelection(legacy,state.Report)&&
            SqlServerTypedDefaultReview.Prepare(legacy,state.Report)is null,"forged label or fallback cannot manufacture broad typed native review");
        Check(!SqlServerTypedDefaultReview.Candidates(Source("bigint",8,19,0,true,"((-7))"),target).ContainsKey(column.Id),
            "integer DEFAULT keeps its independent legacy or signed route");
        var nullableSource=Source("nvarchar",16,0,0,false,"(N'Å漢𝄞 ')",coll);
        var noFill=Describe(nullableSource,target,column,constraint,false)!;
        var withValues=DescribeWithValues(nullableSource,target,column,constraint)!;
        Check(withValues is {CanApply:false}&&WithValuesNativeScope(withValues)&&!OperationAllowed(withValues)&&!WebQualified(withValues)&&
            withValues.Effect.Commands.Single().EndsWith(" WITH VALUES;")&&
            withValues.ExpectedTarget.Fingerprint==noFill.ExpectedTarget.Fingerprint&&withValues.Effect.EffectIdentitySha256!=noFill.Effect.EffectIdentitySha256,
            "explicit native only descriptor differs from ordinary nullable historical NULL, same target catalogue");
        Check(DescribeWithValues(Source("int",4,10,0,false,"(-7)"),target,column,constraint) is {} signed&&WithValuesNativeScope(signed)&&
            DescribeWithValues(Source("nvarchar",16,0,0,false,"(NULL)",coll),target,column,constraint) is null&&
            DescribeWithValues(Source("nvarchar",16,0,0,true,"(N'x')",coll),target,column,constraint) is null&&
            DescribeWithValues(Source("nvarchar",800,0,0,false,"(N'x')",coll),target,column,constraint) is {} large&&!WithValuesNativeScope(large),
            "explicit operation supports finite signed recut but bars null literal, required shape and unproved larger physical width");
        var rr=report with{Source=nullableSource};
        var wr=request with{SourceFingerprint=rr.SourceFingerprint};
        Observation NullableSide(CatalogSnapshot snap,bool source)
        {
            var present=Observe(snap,source,true);var nativeCols=present.Columns.SetItem(1,present.Columns[1] with{Nullable=true});
            var rows=present.Rows;
            return present with{Columns=nativeCols,RowsWitness=NativeScalarWitness.Capture(withValues.Effect.After,rows,new(10000,8L*1024*1024),projection:"sql_broad_default_native_rows_v1")};
        }
        var na=NullableSide(nullableSource,true);
        var sa=new SqlServerNullableWithValuesClosed.Side(na,new(101,1,13,14,1000));
        var sb=new SqlServerNullableWithValuesClosed.Side(b,new(202,1,23,24,2000));
        var closed=SqlServerNullableWithValuesClosed.Bind(rr,wr,withValues,sa,sb);
        Check(closed is {CanApply:false,HistoricalRows:3}&&SqlServerNullableWithValuesClosed.Consent(closed,closed.HistoricalFillConfirmationSha256,true)&&
            Bind(rr,wr,withValues,na,b) is null&&BindWithValues(rr,wr,noFill,na,b) is null&&
            SqlServerNullableWithValuesClosed.Bind(rr,wr,withValues,sa,sb with{Physical=sb.Physical with{ObjectId=999}}) is null,
            "separate explicit native binder binds exact historical rows and layout; ordinary binder cannot accept new intent");
        Check(!SqlServerNullableWithValuesClosed.Consent(closed!,closed!.Native.Historical.ConfirmationSha256,true)&&
            !SqlServerNullableWithValuesClosed.Consent(closed,closed.HistoricalFillConfirmationSha256,false)&&
            !SqlServerNullableWithValuesClosed.Consent(closed with{Target=sb with{Physical=sb.Physical with{Allocation=2001}}},closed.HistoricalFillConfirmationSha256,true),
            "typed effect alone is insufficient, exact layout and explicit fill consent required");
        var ordinary=SqlServerAdapter.CatalogOnly(nullableSource,target,"Server=fixture-src;Database=dbcmp","Server=fixture-dst;Database=dbcmp",na.Bound.Physical,b.Bound.Physical);
        var ordinaryRequest=new SelectionRequest(ordinary.Report.SourceFingerprint,ordinary.Report.TargetFingerprint,[column.Id],SourceEndpoint:ordinary.Report.SourceEndpoint,TargetEndpoint:ordinary.Report.TargetEndpoint);
        var ordinaryPlan=SqlServerAdapter.PlanCatalog(ordinary,ordinaryRequest);
        Check(ordinaryPlan.Script.Contains(noFill.Effect.Commands.Single())&&!ordinaryPlan.Script.Contains(" WITH VALUES")&&
            SqlServerTypedDefaultReview.Candidates(nullableSource,target)[column.Id].Effect.Historical==SqlServerTypedLiteralDefault.HistoricalEffect.AppendNull,
            "actual comparison/ordinary preview still emits nullable historical NULL without WITH VALUES");
        var oldHash=ModelJson.Hash(ModelJson.Serialize(new {ordinaryPlan.Engine,ordinaryPlan.SourceEndpoint,ordinaryPlan.TargetEndpoint,
            ordinaryPlan.SourceFingerprint,ordinaryPlan.TargetFingerprint,ordinaryPlan.Requested,ordinaryPlan.Included,ordinaryPlan.AddedDependencies,
            ordinaryPlan.NotSelected,ordinaryPlan.Warnings,ordinaryPlan.Changes,ordinaryPlan.DependenciesAllowed,ordinaryPlan.DestructiveAllowed,ordinaryPlan.ScriptSha256}));
        Check(ordinaryPlan.PlanSha256==oldHash&&ordinaryPlan.HistoricalDefaultIntent is null&&
            !ModelJson.Serialize(ordinaryPlan).Contains("historicalDefaultIntent")&&!ModelJson.Serialize(ordinaryPlan).Contains("historicalDefaultRows"),
            "ordinary nullable default preserves exact previous plan hash and JSON shape when no new intent requested");
        var explicitRequest=ordinaryRequest with{HistoricalDefaultIntent=HistoricalDefaultIntents.FillNewNullableRowsWithDefault};
        var explicitPlan=SqlServerAdapter.PlanCatalog(ordinary,explicitRequest);
        Check(SqlServerNullableWithValuesReview.CanChoose(ordinary.Report,column.Id)&&
            explicitPlan.HistoricalDefaultIntent==HistoricalDefaultIntents.FillNewNullableRowsWithDefault&&
            explicitPlan.Changes.Single().SelectionGranularity==SqlServerNullableWithValuesReview.DraftLabel&&
            explicitPlan.Script.Contains(withValues.Effect.Commands.Single())&&explicitPlan.Script.Contains("Application-only review")&&
            explicitPlan.PlanSha256!=ordinaryPlan.PlanSha256&&SqlServerNullableWithValuesReview.Prepare(explicitPlan,ordinary.Report) is null&&
            SqlServerNullableWithValuesReview.GateReady==(SqlServerNullableWithValuesClosed.NativeGatePassed&&SqlServerNullableWithValuesReview.WebQualified),
            "explicit pre-preview intent creates a guarded plan without native capability; admission still requires both gates and actual evidence; ordinary mode stays NULL");
        var observed=explicitPlan with{HistoricalDefaultRows=3,HistoricalDefaultEffectSha256=closed!.HistoricalFillConfirmationSha256};
        Check(observed.PlanSha256!=explicitPlan.PlanSha256&&(observed with{HistoricalDefaultRows=4}).PlanSha256!=observed.PlanSha256&&
            (observed with{HistoricalDefaultEffectSha256=ModelJson.Hash("other")}).PlanSha256!=observed.PlanSha256&&
            (observed with{HistoricalDefaultIntent=null}).PlanSha256!=observed.PlanSha256,
            "mode, actual historical count and effect digest independently enter plan hash");
        bool Blocked(SelectionRequest q){try{SqlServerAdapter.PlanCatalog(ordinary,q);return false;}catch(PlanBlockedException){return true;}}
        Check(Blocked(explicitRequest with{IncludeDependencies=true})&&Blocked(explicitRequest with{AllowDestructive=true})&&
            Blocked(explicitRequest with{ObjectIds=[column.Id,column.Id]})&&Blocked(explicitRequest with{ObjectIds=[table.Id]})&&
            Blocked(explicitRequest with{HistoricalDefaultIntent=HistoricalDefaultIntents.PreserveNewNullableRowsAsNull})&&
            Blocked(explicitRequest with{HistoricalDefaultIntent="unknown"}),
            "unsupported intent, duplicate/parent or mixed policy selections fail closed, never ordinary fallback");
        Check(!SqlServerNullableWithValuesReview.CanChoose(state.Report,column.Id)&&
            SqlServerNullableWithValuesReview.Prepare(observed with{Changes=observed.Changes.Select(c=>c with{SelectionGranularity=SqlServerNullableWithValuesReview.ApplyLabel}).ToImmutableArray()},ordinary.Report) is null,
            "required source cannot choose nullable historical fill; forged evidence and admitted label cannot dispatch");
        Console.WriteLine("Total: "+n);return 0;
    }
}
