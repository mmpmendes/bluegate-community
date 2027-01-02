using System.Collections.Immutable;
using System.Data.SqlTypes;
using System.Text.Json.Nodes;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using DbCompare.Core;
using DbCompare.SqlServer;
using static DbCompare.SqlServer.SqlServerClosedWideningContract;

internal static class SqlServerClosedWideningContractTests
{
    internal static int Run()
    {
        int n=0;
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);n++;}
        var table=new ObjectKey(ObjectKind.Table,"dbo","w]iden");
        var schema=new ObjectKey(ObjectKind.Schema,"dbo","dbo");
        var column=new ObjectKey(ObjectKind.Column,"dbo","n]ame",table.Name);
        var other=new ObjectKey(ObjectKind.Table,"dbo","other");
        var permission=new ObjectKey(ObjectKind.Permission,"","database_permissions");
        CatalogObject Obj(ObjectKey key,string definition,params string[] deps)=>new(key,definition,true,null,deps.ToImmutableArray());
        var ns=Obj(schema,"{\"owner\":\"dbo\"}");
        var acl=Obj(permission,"[]");
        var unrelated=Obj(other,"unrelated target object",schema.Id);
        var marker=SqlServerSimpleIndexApply.UniqueTableEvidence(table);
        CatalogSnapshot Snap(params CatalogObject[] objects)=>CatalogSnapshot.Create(Engine.SqlServer,objects,["SQL Server catalog major version: 16",marker,"incomplete global coverage"]);
        JsonObject Column(string type,int bytes,int precision,int scale,bool nullable=true,string? coll=null)
        {
            var j=new JsonObject{["name"]=column.Name,["typeSchema"]="sys",["typeName"]=type,["ordinal"]=1,["max_length"]=bytes,["precision"]=precision,
                ["scale"]=scale,["is_nullable"]=nullable,["generated_always_type"]=0,["xml_collection_id"]=0,["is_ansi_padded"]=true,
                ["collation_name"]=coll};
            foreach(var flag in new[]{"is_identity","is_computed","is_sparse","is_hidden","is_rowguidcol","is_filestream","is_column_set","is_masked","is_sensitive","has_user_statistics","has_legacy_default","has_bound_rule"})j[flag]=false;
            foreach(var field in new[]{"defaultDefinition","encryption_type","computedDefinition","identitySeed","identityIncrement","identityNotForReplication"})j[field]=null;
            return j;
        }
        JsonObject Parent(JsonObject c)
        {
            var j=new JsonObject{["objectType"]="USER_TABLE",["temporal_type"]=0,["ledger_type"]=0,["text_in_row_limit"]=0,["durability"]=0,["uses_ansi_nulls"]=true,
                ["lock_escalation_desc"]="TABLE",["databaseCollation"]="Latin1_General_100_CI_AS",["defaultTableFilegroup"]="PRIMARY",
                ["columns"]=new JsonArray(c.DeepClone()),["children"]=null,["indexes"]=null};
            foreach(var flag in new[]{"has_explicit_owner","has_security_policy","is_memory_optimized","is_filetable","is_external","is_node","is_edge","is_dropped_ledger_table",
                "has_change_tracking","has_fulltext_index","has_extended_properties","is_replicated","is_merge_published","is_sync_tran_subscribed","has_replication_filter",
                "is_tracked_by_cdc","large_value_types_out_of_row","is_remote_data_archive_enabled"})j[flag]=false;
            return j;
        }
        (CatalogSnapshot source,CatalogSnapshot target) Pair(JsonObject before,JsonObject after)=>
            (Snap(ns,acl,Obj(table,Parent(after).ToJsonString()),Obj(column,after.ToJsonString(),table.Id)),
             Snap(ns,acl,Obj(table,Parent(before).ToJsonString()),Obj(column,before.ToJsonString(),table.Id),unrelated));
        Proposal? Candidate(JsonObject before,JsonObject after){var(a,b)=Pair(before,after);return Analyze(a,b,column);}
        const string collation="Latin1_General_100_CI_AS";
        var varchar=Candidate(Column("varchar",8,0,0,coll:collation),Column("varchar",8000,0,0,coll:collation));
        var nvarchar=Candidate(Column("nvarchar",8,0,0,coll:collation),Column("nvarchar",8000,0,0,coll:collation));
        var binary=Candidate(Column("varbinary",8,0,0),Column("varbinary",8000,0,0));
        foreach(var (p,type) in new[]{(varchar,"varchar(8000)"),(nvarchar,"nvarchar(4000)"),(binary,"varbinary(8000)")})
        {
            Check(p is {CanApply:false,RequiresNativePhysicalProof:true,Rewrite:RewriteClass.MetadataOnlyCandidate,Before.RowFormat:RowFormat.ExactBytes}&&
                p.Sql.Contains(type,StringComparison.Ordinal)&&p.ChangedMetadata.SequenceEqual(["max_length"]),"finite exact declared length and closed rewrite class "+type);
            var parsed=new TSql160Parser(true).Parse(new StringReader(p!.Sql),out var errors);
            Check(errors.Count==0&&parsed is TSqlScript{Batches:[var batch]}&&batch.Statements is [AlterTableAlterColumnStatement],"single escaped typed ALTER "+type);
        }
        Check(varchar!.Before.Column.Type.Length==8&&nvarchar!.Before.Column.Type.Length==4,"native Unicode declared units distinct from byte capacity");
        byte[] odd=[255,32,32],empty=[],zero=[0,0],utf16=[0x3d,0xd8,0x00,0xde,0x20,0x00];
        Check(HistoricalRows(varchar,[odd,null,empty,odd],[empty,odd,odd,DBNull.Value]) is {CanApply:false},"varchar byte/trailing spaces, NULL and duplicate rows preserved");
        Check(HistoricalRows(varchar,[odd,null],[new byte[]{255,32},null]) is null&&HistoricalRows(varchar,[empty,null],[empty,empty]) is null,"byte truncation and NULL/empty substitution refused");
        Check(HistoricalRows(nvarchar!,[utf16,zero],[zero,utf16]) is not null&&HistoricalRows(nvarchar!,[odd],[odd]) is null,"Unicode native UTF16 units and odd bytes validation");
        Check(HistoricalRows(binary!,[zero,empty],[empty,zero]) is not null&&HistoricalRows(binary!,["string"],["string"]) is null,"varbinary exact bytes only");
        Check(HistoricalRows(varchar,[new byte[9]],[new byte[9]]) is null,"before value cannot exceed original native capacity");
        Check(HistoricalRows(varchar,Enumerable.Repeat<object?>(null,10001),Enumerable.Repeat<object?>(null,10001)) is null,"bounded witness rejects oversize row count");
        Check(Candidate(Column("varchar",8,0,0,coll:collation),Column("varchar",-1,0,0,coll:collation)) is null,"MAX not finite widening");
        Check(Candidate(Column("nvarchar",7,0,0,coll:collation),Column("nvarchar",16,0,0,coll:collation)) is null,"odd native Unicode storage length refused");
        Check(Candidate(Column("varchar",8,0,0,coll:collation),Column("varchar",12,0,0,coll:"Latin1_General_100_BIN2")) is null,"collation identity change refused");
        Check(Candidate(Column("varchar",8,0,0,coll:collation),Column("nvarchar",16,0,0,coll:collation)) is null,"text type conversion refused");
        Check(Candidate(Column("varbinary",8,0,0),Column("varbinary",16,0,0,false)) is null,"nullability change refused");
        Check(Candidate(Column("varbinary",8,0,0),Column("varbinary",8,0,0)) is null,"no-op not widening");
        var tiny=Column("tinyint",1,3,0);
        var small=Column("smallint",2,5,0);
        var integer=Column("int",4,10,0);
        var big=Column("bigint",8,19,0);
        var ts=Candidate(tiny,small);var ti=Candidate(tiny,integer);var tb=Candidate(tiny,big);var sb=Candidate(small,big);var ib=Candidate(integer,big);
        Check(ts is {Rewrite:RewriteClass.MayRewrite,StorageWidthChanges:true}&&sb is not null&&ib is not null&&ti is not null&&tb is not null,"strict nested native integer ranges all widening");
        Check(Candidate(small,tiny) is null&&Candidate(big,integer)is null&&Candidate(Column("smallint",4,5,0),big)is null,"narrowing and malformed integer native storage refused");
        Check(HistoricalRows(ts!,[(byte)0,(byte)255,null,(byte)255],[(short)255,(short)0,(short)255,null]) is not null,"tinyint to smallint actual typed extrema exact");
        Check(HistoricalRows(ti!,[(byte)0,(byte)255,(byte)255],[255,0,255]) is not null&&
            HistoricalRows(tb!,[(byte)0,(byte)255,null,(byte)255],[255L,0L,255L,null]) is not null&&
            HistoricalRows(sb!,[(short)short.MinValue,(short)short.MaxValue],[(long)short.MaxValue,(long)short.MinValue]) is not null,
            "additional exact integer pairs use native destination CLR types and preserve extrema, duplicate/null witness");
        Check(HistoricalRows(sb!,[(short)short.MinValue,(short)short.MaxValue],[long.MaxValue,(long)short.MinValue]) is null,"wider representability does not imply historical equality");
        Check(HistoricalRows(ib!,[int.MinValue,int.MaxValue],[(long)int.MaxValue,(long)int.MinValue]) is not null&&
            HistoricalRows(ib!,[(long)int.MinValue],[(long)int.MinValue]) is null,"native typed int getter, not coerced before value");
        var nonnull=Candidate(Column("smallint",2,5,0,false),Column("int",4,10,0,false))!;
        Check(HistoricalRows(nonnull,[null],[null]) is null,"nonnull native witness cannot accept NULL");
        var decimalWide=Candidate(Column("decimal",17,37,0),Column("decimal",17,38,1));
        Check(decimalWide is {Rewrite:RewriteClass.MayRewrite,StorageWidthChanges:false}&&decimalWide.ChangedMetadata.SequenceEqual(["precision","scale"]),
            "decimal exact integral/fractional containment potentially rewrites despite same storage band");
        var max=SqlDecimal.Parse("9999999999999999999999999999999999999");
        var maxScale=SqlDecimal.Parse("9999999999999999999999999999999999999.0");
        Check(HistoricalRows(decimalWide!,[max,null],[null,maxScale]) is not null,"SqlDecimal full 38-digit exact conversion without CLR decimal loss");
        Check(HistoricalRows(decimalWide!,[max],[SqlDecimal.Parse("9999999999999999999999999999999999998.0")]) is null,
            "nearby 38-digit decimal value must not compare equal");
        var numeric=Candidate(Column("numeric",5,9,2),Column("numeric",9,10,3));
        Check(numeric is {StorageWidthChanges:true}&&HistoricalRows(numeric,[SqlDecimal.Parse("-7.10"),SqlDecimal.Parse("0.00")],
            [SqlDecimal.Parse("0.000"),SqlDecimal.Parse("-7.100")]) is not null,"numeric scale extension preserves negative/zero exact value");
        Check(HistoricalRows(numeric!,[-7.10m],[-7.10m]) is null&&HistoricalRows(numeric!,[SqlDecimal.Parse("-7.1")],[SqlDecimal.Parse("-7.100")]) is null,"CLR decimal or wrong observed native scale refused");
        Check(Candidate(Column("decimal",5,9,2),Column("decimal",9,10,8)) is null&&Candidate(Column("decimal",5,9,2),Column("numeric",9,10,3)) is null,
            "fractional/integral capacity loss and alias type change refused");
        Check(Candidate(Column("decimal",5,9,2),Column("decimal",5,10,3)) is null,"wrong native decimal storage rejected");
        var time=Candidate(Column("time",3,8,0),Column("time",5,16,7));
        var local=Candidate(Column("datetime2",7,23,3),Column("datetime2",8,27,7));
        var offset=Candidate(Column("datetimeoffset",8,29,2),Column("datetimeoffset",10,33,6));
        Check(time is {Rewrite:RewriteClass.MayRewrite}&&local is not null&&offset is not null,"same temporal type increasing fractional precision");
        var noon=TimeSpan.FromHours(12);var dt=new DateTime(2026,1,1,12,0,0,123,DateTimeKind.Unspecified);
        var dto=new DateTimeOffset(2026,1,1,12,0,0,120,TimeSpan.FromHours(5));
        Check(HistoricalRows(time!,[noon],[noon]) is not null&&HistoricalRows(time!,[noon+TimeSpan.FromTicks(1)],[noon+TimeSpan.FromTicks(1)]) is null,
            "time exact native declared precision");
        Check(HistoricalRows(local!,[dt],[dt]) is not null&&HistoricalRows(local!,[DateTime.SpecifyKind(dt,DateTimeKind.Utc)],[dt]) is null,
            "datetime2 local fields exact without timezone coercion");
        Check(HistoricalRows(offset!,[dto],[dto]) is not null&&HistoricalRows(offset!,[dto],[dto.ToOffset(TimeSpan.Zero)]) is null,
            "datetimeoffset preserves original offset, not just equal instant");
        Check(Candidate(Column("time",3,8,0),Column("time",4,12,3)) is not null&&
            Candidate(Column("time",3,8,0),Column("time",5,16,3)) is null&&Candidate(Column("datetime2",7,23,3),Column("datetimeoffset",10,33,6)) is null,
            "temporal storage/precision/type relationship checked");
        var (source,target)=Pair(small,integer);
        var p0=Analyze(source,target,column)!;
        Check(p0.ExpectedTarget.Objects.Single(o=>o.Key==other).Definition==unrelated.Definition&&p0.ExpectedTarget.CoverageLimits.SequenceEqual(target.CoverageLimits)&&
            p0.ExpectedTarget.Objects.Single(o=>o.Key==table).Definition==source.Objects.Single(o=>o.Key==table).Definition,
            "logical projection preserves unrelated objects and replaces only reviewed native metadata");
        Check(Analyze(source with{CoverageLimits=["SQL Server catalog major version: 16"]},target,column)is null,
            "missing provider context marker refused");
        Check(Analyze(Snap(source.Objects.Select(o=>o.Key==table?o with{Dependencies=[schema.Id]}:o).ToArray()),target,column)is null,"unexpected top-level dependency refused");
        Check(Analyze(Snap(source.Objects.Where(o=>o.Key!=permission).ToArray()),target,column)is null,"unknown ACL inventory refused");
        Check(Analyze(Snap(source.Objects.Append(Obj(new(ObjectKind.View,"dbo","external"),"unknown",table.Id)).ToArray()),target,column)is null,
            "incident dependency refused");
        var altered=(JsonObject)integer.DeepClone();altered["is_sparse"]=true;
        Check(Candidate(small,altered)is null,"special column refused");
        Check(Analyze(Snap(source.Objects.Select(o=>o.Key==column?o with{Definition="{}"}:o).ToArray()),target,column)is null,"standalone/nested mismatch refused");
        var report=new ComparisonReport(Engine.SqlServer,source,target,[new(column.Id,column,ChangeAction.Change,p0.Sql,null,true,null,[],[])],[],
            SourceEndpoint:new("source","dbcmp"),TargetEndpoint:new("target","dbcmp"));
        var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[column.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
        SqlServerWideningStatisticsReview.Bound Bound(string host,string address,int objectId)
        {
            var id=new ObservedSqlDatabase(host,"dbcmp",5,address,1433);
            var obj=new DropPhysicalObject(table,1,objectId,"U","2027-01-01T00:00:00");
            var physical=new DropObservation(id,true,ImmutableDictionary<string,DropPhysicalObject>.Empty.Add(table.Id,obj));
            var stats=new SqlServerWideningStatistics.Observation(objectId,table.Schema,table.Name,[new(null,null,null,null,null,null,null)]);
            return SqlServerWideningStatisticsReview.Bind(physical,table,stats)!;
        }
        var src=Bound("src","172.19.0.2",101);var dst=Bound("dst","172.19.0.3",102);
        var stats=SqlServerWideningStatisticsReview.Make(src,dst)!;
        Check(Bind(report,request,column,stats)is {CanApply:false} review&&Bind(report,request,column,stats)?.ReviewSha256==review.ReviewSha256,
            "closed deterministic review binds native stats/physical observation and exact selected scope");
        Check(Bind(report,request,column,null)is null&&Bind(report,request,column,new(src,src))is null,
            "missing or same physical stats evidence refused");
        Check(Bind(report,request,column,new(src,dst with{Statistics=dst.Statistics with{ObjectId=101}}))is null&&
            Bind(report,request,column,new(src,dst with{Statistics=dst.Statistics with{Rows=[new(2,"stat",true,false,1,1,column.Name)]}}))is null,
            "stats bound to actual object and complete absence, not inferred from flags");
        Check(Bind(report,request with{TargetFingerprint="stale"},column,stats)is null&&Bind(report,request with{AllowDestructive=true},column,stats)is null,
            "stale or destructive review refused");
        // Closed native writer physical postcondition: all these observations
        // are synthetic predicate controls, not a qualification of real DDL.
        var boundReview=Bind(report,request,column,stats)!;
        SqlServerNativeWideningWriter.Heap Heap(int id,int type,int bytes,int precision)=>new(id,1,"2027-01-01T00:00:00",1,1,
            column.Name,type,type,bytes,precision,0,null,true,1,55,66,0,77);
        var sideA=new SqlServerNativeWideningWriter.Side(source,src,Heap(101,56,4,10));
        var sideB=new SqlServerNativeWideningWriter.Side(target,dst,Heap(102,52,2,5));
        var nativeReview=new SqlServerNativeWideningWriter.Review(boundReview,sideA,sideB);
        var postPhysical=dst.Physical with{Objects=dst.Physical.Objects.SetItem(table.Id,dst.Physical.Objects[table.Id] with{Modified="2027-01-01T00:00:01"})};
        var postBound=dst with{Physical=postPhysical};
        var nativePost=new SqlServerNativeWideningWriter.Side(p0.ExpectedTarget,postBound,Heap(102,56,4,10));
        Check(SqlServerNativeWideningWriter.NativeGatePassed&&SqlServerNativeWideningWriter.Scope(p0)&&SqlServerNativeWideningWriter.Scope(binary!)&&
            SqlServerNativeWideningWriter.Scope(decimalWide!)&&SqlServerNativeWideningWriter.Scope(numeric!)&&SqlServerNativeWideningWriter.Scope(offset!),
            "native widening families admitted with independent actual scope; still requires opaque review");
        Check(SqlServerNativeWideningWriter.After(nativeReview,nativePost)&&SqlServerNativeWideningWriter.Same(sideB,sideB)&&
            SqlServerNativeWideningWriter.Digest(nativeReview).Length==64,"exact typed native heap postcondition preserves original physical identity and allocation");
        Check(!SqlServerNativeWideningWriter.After(nativeReview,nativePost with{Native=nativePost.Native with{Allocation=88}})&&
            !SqlServerNativeWideningWriter.After(nativeReview,nativePost with{Native=nativePost.Native with{Hobt=99}})&&
            !SqlServerNativeWideningWriter.After(nativeReview,nativePost with{Native=nativePost.Native with{ObjectId=999}}),
            "unexpected allocation, heap or object replacement rejected");
        Check(!SqlServerNativeWideningWriter.After(nativeReview,nativePost with{Native=nativePost.Native with{HighWater=2}})&&
            !SqlServerNativeWideningWriter.After(nativeReview,nativePost with{Catalog=target})&&
            !SqlServerNativeWideningWriter.After(nativeReview,nativePost with{Native=nativePost.Native with{UserType=123}}),
            "ordinal allocator, selected native alias and catalog drift refused");
        Check(SqlServerNativeWideningWriter.SameNarrowRows(p0,[(short)-7,(short)-7,null],[(short)-7,null,(short)-7])&&
            !SqlServerNativeWideningWriter.SameNarrowRows(p0,[(short)-7,null],[(short)-8,null])&&
            !SqlServerNativeWideningWriter.SameNarrowRows(p0,[(short)-7],[-7]),"independent narrow rollback exact typed row multiset and no implicit coercion");
        Check(SqlServerNativeWideningWriter.SameNarrowRows(binary!,[zero,empty,null],[null,empty,zero])&&
            !SqlServerNativeWideningWriter.SameNarrowRows(binary!,[zero,null],[empty,null]),"native exact byte rollback preserves empty vs NULL");
        Check(SqlServerNativeWideningWriter.SameNarrowRows(decimalWide!,[max,null,max],[max,max,null])&&
            !SqlServerNativeWideningWriter.SameNarrowRows(decimalWide!,[max],[maxScale])&&
            !SqlServerNativeWideningWriter.SameNarrowRows(decimalWide!,[max],[SqlDecimal.Parse("9999999999999999999999999999999999998")]),
            "same declared 37-digit decimal rollback keeps all digits, duplicates, NULL and native scale");
        Check(SqlServerNativeWideningWriter.SameNarrowRows(numeric!,[SqlDecimal.Parse("-7.10")],[SqlDecimal.Parse("-7.10")])&&
            !SqlServerNativeWideningWriter.SameNarrowRows(numeric!,[SqlDecimal.Parse("-7.10")],[-7.10m]),
            "native numeric rollback cannot use CLR decimal");
        Check(SqlServerNativeWideningWriter.SameNarrowRows(offset!,[dto,null],[null,dto])&&
            !SqlServerNativeWideningWriter.SameNarrowRows(offset!,[dto],[dto.ToOffset(TimeSpan.Zero)])&&
            !SqlServerNativeWideningWriter.SameNarrowRows(local!,[dt],[DateTime.SpecifyKind(dt,DateTimeKind.Utc)])&&
            !SqlServerNativeWideningWriter.SameNarrowRows(time!,[noon],[noon+TimeSpan.FromTicks(1)]),
            "exact same-declaration temporal rollback preserves ticks and original offset/local semantics");
        Check(!SqlServerNativeWideningWriter.After(nativeReview,nativePost with{AllocationInventory="unreviewed"})&&
            !SqlServerNativeWideningWriter.Same(sideB,sideB with{AllocationInventory="changed allocation"}),
            "every observed native allocation unit participates in before and after proof");
        var routeSource=source;var routeTarget=Snap(target.Objects.Where(o=>o.Key!=other).ToArray());
        var state=SqlServerAdapter.CatalogOnly(routeSource,routeTarget,"Server=fixture-src;Database=dbcmp","Server=fixture-dst;Database=dbcmp",src.Physical,dst.Physical);
        var d0=state.Report.Differences.Single(d=>d.Id==column.Id);
        var req2=new SelectionRequest(state.Report.SourceFingerprint,state.Report.TargetFingerprint,[column.Id],SourceEndpoint:state.Report.SourceEndpoint,TargetEndpoint:state.Report.TargetEndpoint);
        Check(d0.SelectionGranularity==SqlServerNativeWideningReview.DraftLabel&&d0.ExportSupported,"actual adapter owns new typed native integer scope even with gate closed");
        var webPlan=SqlServerAdapter.PlanCatalog(state,req2);
        Check(SqlServerNativeWideningReview.IsScope(webPlan)&&webPlan.Script.Contains(p0.Sql)&&webPlan.Script.Contains("Application-only review")&&
            SqlServerNativeWideningReview.Prepare(webPlan,state.Report) is null,"application-only native widening review still blocked without qualified opaque witness");
        var forged=webPlan with{Changes=webPlan.Changes.Select(c=>c with{SelectionGranularity=SqlServerNativeWideningReview.ApplyLabel}).ToImmutableArray()};
        var legacy=webPlan with{Changes=webPlan.Changes.Select(c=>c with{SelectionGranularity="Independent reviewed finite widening (fresh physical and statistics evidence required)"}).ToImmutableArray()};
        Check(SqlServerNativeWideningReview.OwnsSelection(legacy,state.Report)&&SqlServerNativeWideningReview.Prepare(legacy,state.Report) is null&&
            SqlServerNativeWideningReview.Prepare(forged,state.Report) is null,"forged old/manual/admitted labels cannot fall through new typed scope");
        var (oldS,oldT)=Pair(Column("varchar",8,0,0,false,collation),Column("varchar",32,0,0,false,collation));
        Check(SqlServerClosedWideningContract.Analyze(oldS,oldT,column) is not null&&SqlServerNativeWideningReview.Candidate(oldS,oldT,column) is null,
            "older admitted finite varchar route preserved unchanged");
        Check(SqlServerNativeWideningReview.FirstScope(p0)&&SqlServerNativeWideningReview.Admitted(p0)&&
            SqlServerNativeWideningReview.PrecisionNativeGatePassed&&SqlServerNativeWideningReview.Admitted(decimalWide!)&&
            !SqlServerNativeWideningReview.FirstScope(ts!)&&!SqlServerNativeWideningReview.ExtraIntegerScope(p0),
            "finite/adjacent integer native admission and precision gate remain separate");
        Check(new[]{ts!,ti!,tb!,sb!}.All(p=>SqlServerNativeWideningWriter.Scope(p)&&
            SqlServerNativeWideningReview.ExtraIntegerScope(p)&&!SqlServerNativeWideningReview.FirstScope(p)&&
            SqlServerNativeWideningReview.Admitted(p)==SqlServerNativeWideningReview.ExtraIntegerNativeGatePassed),
            "all four additional strict widening pairs use their independent pending native/Web admission gate");
        Check(new[]{"bg_sql_widen_tiny_small","bg_sql_widen_tiny_int","bg_sql_widen_tiny_big","bg_sql_widen_small_big"}.All(table=>
            NativeWideningLab.FixtureScope(table,"extra-integer",true)&&!NativeWideningLab.FixtureScope(table,null,true)&&
            !NativeWideningLab.FixtureScope(table,"extra-integer",false)&&!NativeWideningLab.FixtureScope(table,"first",true)),
            "four extra integer synthetic names enter only explicit separate consented driver matrix");
        Check(NativeWideningLab.FixtureScope("bg_sql_widen_smallint",null,true)&&NativeWideningLab.FixtureScope("bg_sql_widen_smallint","first",true)&&
            NativeWideningLab.FixtureScope("bg_sql_widen_varchar",null,false)&&!NativeWideningLab.FixtureScope("bg_sql_widen_smallint","extra-integer",true)&&
            !NativeWideningLab.FixtureScope("not-a-fixture","extra-integer",true)&&!NativeWideningLab.FixtureScope("bg_sql_widen_smallint","other",true),
            "historic allowlist and rewrite consent remain exact; no arbitrary names or matrix mix");
        Console.WriteLine("Total: "+n);return 0;
    }
}
