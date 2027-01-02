using System.Collections.Immutable;
using System.Text.Json.Nodes;
using DbCompare.Core;
using DbCompare.SqlServer;
using static DbCompare.SqlServer.SqlServerAdditionalDefaultNative;
using A=DbCompare.SqlServer.SqlServerAdditionalScalar;

internal static class AdditionalDefaultNativeOffline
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

        var cases=new (string Type,int Bytes,int Precision,int Scale,string Literal,string? Collation,A.Kind Kind)[]
        {
            ("real",4,24,0,"((-1.25))",null,A.Kind.Real),
            ("float",8,53,0,"((9007199254740992))",null,A.Kind.Float53),
            ("money",8,19,4,"((-922337203685477.5808))",null,A.Kind.Money),
            ("smallmoney",4,10,4,"((214748.3647))",null,A.Kind.SmallMoney),
            ("datetime",8,23,3,"('1753-01-01T00:00:00.010')",null,A.Kind.DateTime),
            ("smalldatetime",4,16,0,"('2079-06-06T23:59:00')",null,A.Kind.SmallDateTime),
            ("varchar",-1,0,0,"('ASCII '') ')",coll,A.Kind.VarCharMax),
            ("nvarchar",-1,0,0,"(N'Å漢𝄞 ')",coll,A.Kind.NVarCharMax),
            ("varbinary",-1,0,0,"(0x00AF)",null,A.Kind.VarBinaryMax)
        };
        A.NativeMetadata Meta(A.Shape a)=>new(16,a.Ordinal,a.SystemTypeId,a.SystemTypeId,a.CatalogBytes,a.Precision,a.Scale,a.Nullable,a.Collation,a.Collation is null?null:1252);
        foreach(var c in cases)foreach(bool required in new[]{true,false})
        {
            var source=Source(c.Type,c.Bytes,c.Precision,c.Scale,required,c.Literal,c.Collation);
            var proposal=Describe(source,target,column,constraint,required);
            Check(proposal is {CanApply:false}&&proposal.Literal.Shape.Kind==c.Kind&&proposal.Required==required&&
                proposal.ExpectedTarget.Objects.Single(o=>o.Key==other).Definition==unrelated.Definition&&
                (!required?proposal.Sql.Contains(" NULL CONSTRAINT"):proposal.Sql.Contains(" NOT NULL CONSTRAINT")),
                "exact additional native literal append "+c.Type+"/required="+required);
            var literal=proposal!.Literal;
            Check(SqlServerAdditionalLiteralDefault.MatchNative(literal,Meta(literal.Shape),literal.Value)&&
                !SqlServerAdditionalLiteralDefault.MatchNative(literal,Meta(literal.Shape) with{UserTypeId=999},literal.Value),
                "typed additional literal requires exact observed native shape "+c.Type);
        }
        bool Refused(string type,int bytes,int precision,int scale,string text,string? collation=null)=>
            Describe(Source(type,bytes,precision,scale,true,text,collation),target,column,constraint,true)is null;
        foreach(var bad in new[]{"(0.1)","(16777217)","(1E0)","(-0)","(1+2)","(ABS(-1))","(CAST(1 AS real))","(1); DROP TABLE dbo.items;","(1/*x*/)"})
            Check(Refused("real",4,24,0,bad),"reject nonexact/expressive REAL literal "+bad);
        Check(Refused("float",8,53,0,"(9007199254740993)")&&Refused("float",8,53,0,"(0.1)"),"FLOAT input exact binary rational, not conversion rounding");
        Check(Refused("money",8,19,4,"(922337203685477.5808)")&&Refused("smallmoney",4,10,4,"(-214748.3649)")&&
            Refused("money",8,19,4,"(0.00001)"),"money no overflow, fractional rounding or hidden conversion");
        Check(Refused("datetime",8,23,3,"('1752-12-31T23:59:59.990')")&&Refused("datetime",8,23,3,"('2024-01-01T00:00:00.003')")&&
            Refused("smalldatetime",4,16,0,"('2079-06-07T00:00:00')")&&Refused("smalldatetime",4,16,0,"('2024-01-01T12:01:01')"),"legacy temporal rejects native rounding or out-of-range date");
        Check(Refused("varchar",-1,0,0,"('漢')",coll)&&Refused("nvarchar",-1,0,0,"('ASCII')",coll)&&
            Refused("varbinary",-1,0,0,"(0xF)"),"MAX preserves literal bytes with native national semantics");
        var unicode=Source("nvarchar",-1,0,0,true,"(N'Å漢𝄞 ')",coll);
        var p0=Describe(unicode,target,column,constraint,true)!;
        A.Bound bound=A.Bind(p0.Literal.Shape,Meta(p0.Literal.Shape),p0.Literal.Representation,ModelJson.Hash("sql_additional_default_native_rows_v1"))!;
        var rowA=new Row(-7,p0.Literal.Value);var rowB=new Row(9,A.Cell.Raw(2,[0x41,0]));
        Check(CaptureRows([rowA,rowA,rowB],bound)==CaptureRows([rowB,rowA,rowA],bound)&&
            CaptureRows([rowA,rowB],bound)!=CaptureRows([rowB,rowA,rowA],bound),"paired full old seed/value multiset preserves duplicates");
        Check(CaptureRows([rowA,rowB],bound)!=CaptureRows([rowA with{Seed=9},rowB with{Seed=-7}],bound),
            "swapping added cells across old seed values is detected");
        Check(CaptureRows([new(-7,A.Cell.Raw(4,[0x41,0]))],bound)is null&&CaptureRows([new(-7,A.Cell.Null)],bound)is null,
            "incomplete MAX witness or unexpected NULL rejected");
        Observation Observe(CatalogSnapshot catalog,bool source,bool present)
        {
            int tid=source?101:202;var phys=new DropObservation(new(source?"src":"dst","dbcmp",5,source?"172.18.0.2":"172.18.0.3",1433),true,
                ImmutableDictionary<string,DropPhysicalObject>.Empty.Add(table.Id,new(table,1,tid,"U","2027-01-01T00:00:00")));
            var stats=new SqlServerWideningStatistics.Observation(tid,"dbo",table.Name,[new(null,null,null,null,null,null,null)]);
            var shape=new SqlServerAddNullableDefaultEvidence.Shape(tid,1,"2027-01-01T00:00:00",1,present?2:null,present?303:null,
                present?"2027-01-01T00:00:00":null,present?"(N'Å漢𝄞 ')":null);
            var native=new SqlServerAddNullableDefaultEvidence.Bound(catalog,phys,stats,shape);
            var seedColumn=new NativeColumn(1,"seed",127,127,8,19,0,false,null,null,0);
            ImmutableArray<NativeColumn> cols=present?[seedColumn,new(2,"n",231,231,-1,0,0,false,coll,1252,303)]:[seedColumn];
            ImmutableArray<Row> rows=present?[rowA,rowA,new(9,p0.Literal.Value)]:[new(-7),new(-7),new(9)];
            var witness=CaptureRows(rows,present?bound:null)!;
            return new(native,present?2:1,cols,ModelJson.Hash("acl"),ModelJson.Hash("counters"),present?bound:null,witness,rows);
        }
        var report=new ComparisonReport(Engine.SqlServer,unicode,target,[new(column.Id,column,ChangeAction.Add,"raw",null,false,null,[],[])],[],
            SourceEndpoint:new("src","dbcmp"),TargetEndpoint:new("dst","dbcmp"));
        var req=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[column.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
        var a=Observe(unicode,true,true);var b=Observe(target,false,false);var review=Bind(report,req,p0,a,b);
        Check(review is {CanApply:false,EffectSha256:not null}&&Consent(review,review.EffectSha256,true)&&!Consent(review,null,false),"required effect bound to exact prior rows and literal");
        var committed=Observe(p0.ExpectedTarget,false,true);
        Check(After(review!,committed)&&!After(review!,committed with{Rows=committed.Rows.SetItem(1,rowB)})&&
            !After(review!,committed with{SecuritySha256=ModelJson.Hash("changed")}),"native postcondition binds original tuples and ACL");
        Check(Bind(report,req,p0,a with{HighWater=3},b)is null&&Bind(report,req,p0,a,b with{Rows=[new(-7)]})is null&&
            Bind(report,req,p0 with{Literal=p0.Literal with{Value=A.Cell.Raw(2,[0x41,0])}},a,b)is null,
            "forged native literal, ordinal or target prior rows refused");
        var optional=Describe(Source("nvarchar",-1,0,0,false,"(N'Å漢𝄞 ')",coll),target,column,constraint,false)!;
        var optionalBound=A.Bind(optional.Literal.Shape,Meta(optional.Literal.Shape),optional.Literal.Representation,ModelJson.Hash("sql_additional_default_native_rows_v1"))!;
        var nulls=CaptureRows([new(-7,A.Cell.Null),new(-7,A.Cell.Null),new(9,A.Cell.Null)],optionalBound);
        Check(nulls is not null&&nulls!=CaptureRows([new(-7,optional.Literal.Value),new(-7,A.Cell.Null),new(9,A.Cell.Null)],optionalBound),
            "nullable additional DEFAULT historical NULL differs from future literal");
        foreach(var source in new[]{unicode,Source("nvarchar",-1,0,0,false,"(N'Å漢𝄞 ')",coll)})
        {
            var state=SqlServerAdapter.CatalogOnly(source,target,"Server=fixture-src;Database=dbcmp","Server=fixture-dst;Database=dbcmp",a.Bound.Physical,b.Bound.Physical);
            var diff=state.Report.Differences.Single(d=>d.Id==column.Id);
            Check(diff.ExportSupported&&diff.SelectionGranularity==SqlServerAdditionalDefaultReview.DraftLabel&&
                !state.Report.Differences.Any(d=>d.Id==constraint.Id||d.Id==table.Id),"actual adapter exact additional DEFAULT column/constraint group owned");
            var selection=new SelectionRequest(state.Report.SourceFingerprint,state.Report.TargetFingerprint,[column.Id],true,false,state.Report.SourceEndpoint,state.Report.TargetEndpoint);
            var plan=SqlServerAdapter.PlanCatalog(state,selection);
            var p=SqlServerAdditionalDefaultReview.Candidates(source,target)[column.Id];
            Check(plan.Script.Contains("Application-only review")&&plan.Script.Contains(p.Sql)&&
                SqlServerAdditionalDefaultReview.Prepare(plan,state.Report)is null&&SqlServerAdditionalDefaultReview.Admitted(p),
                "additional DEFAULT native-proven family requires opaque guarded application-only typed review");
            var forged=plan with{Changes=plan.Changes.Select(c=>c with{SelectionGranularity=SqlServerAdditionalDefaultReview.ApplyLabel}).ToImmutableArray()};
            var fallback=plan with{Changes=plan.Changes.Select(c=>c with{SelectionGranularity="Independent typed nullable-column addition"}).ToImmutableArray()};
            Check(SqlServerAdditionalDefaultReview.Prepare(forged,state.Report)is null&&SqlServerAdditionalDefaultReview.OwnsSelection(fallback,state.Report)&&
                SqlServerAdditionalDefaultReview.Prepare(fallback,state.Report)is null,"forged admitted or legacy fallback cannot manufacture opaque additional DEFAULT review");
        }
        var rounded=SqlServerAdapter.CatalogOnly(Source("real",4,24,0,true,"(0.1)"),target,"Server=fixture-src;Database=dbcmp","Server=fixture-dst;Database=dbcmp",a.Bound.Physical,b.Bound.Physical);
        Check(!rounded.Report.Differences.Single(d=>d.Id==column.Id).ExportSupported&&
            !SqlServerAdditionalDefaultReview.Candidates(Source("bigint",8,19,0,true,"((7))"),target).ContainsKey(column.Id)&&
            !SqlServerAdditionalDefaultReview.Candidates(Source("bit",1,1,0,true,"((1))"),target).ContainsKey(column.Id),
            "rounded additional literal has no generic route; integer and finite DEFAULT routes remain independent");
        Check(!SqlServerAdditionalLiteralDefault.NativeGatePassed&&!NativeGatePassed,"all additional DEFAULT execution gates remain closed");
        Console.WriteLine("Total: "+n);return 0;
    }
}
