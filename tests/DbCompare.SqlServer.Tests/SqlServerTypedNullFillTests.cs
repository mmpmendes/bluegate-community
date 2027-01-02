using System.Collections.Immutable;
using System.Text.Json.Nodes;
using DbCompare.Core;
using DbCompare.SqlServer;
using static DbCompare.SqlServer.SqlServerTypedNullFill;

internal static class SqlServerTypedNullFillTests
{
    internal static int Run()
    {
        int n=0;
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);n++;}
        var table=new ObjectKey(ObjectKind.Table,"dbo","t]able");var schema=new ObjectKey(ObjectKind.Schema,"dbo","dbo");
        var seed=new ObjectKey(ObjectKind.Column,"dbo","seed",table.Name);var column=new ObjectKey(ObjectKind.Column,"dbo","n]ame",table.Name);
        var constraint=new ObjectKey(ObjectKind.Constraint,"dbo","df]n",table.Name);
        var other=new ObjectKey(ObjectKind.Table,"dbo","other");
        var perm=new ObjectKey(ObjectKind.Permission,"dbo","database_permissions");var principals=new ObjectKey(ObjectKind.Principal,"dbo","database_principals");
        const string coll="Latin1_General_100_CI_AS_SC";
        CatalogObject Obj(ObjectKey key,string definition,params string[] deps)=>new(key,definition,true,null,deps.ToImmutableArray());
        var ns=Obj(schema,"{\"owner\":\"dbo\"}");
        var acl=Obj(perm,"[{\"class_desc\":\"DATABASE\",\"objectSchema\":null,\"objectName\":null,\"columnName\":null,\"permission_name\":\"CONNECT\",\"state_desc\":\"GRANT\",\"grantee\":\"public\",\"grantor\":\"dbo\"}]");
        var principal=Obj(principals,"[{\"name\":\"public\"},{\"name\":\"dbo\"}]");
        var unrelated=Obj(other,"target-only");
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
        CatalogSnapshot Snap(params CatalogObject[] objects)=>CatalogSnapshot.Create(Engine.SqlServer,objects,["SQL Server catalog major version: 16","global coverage limited"]);
        CatalogSnapshot Side(bool nullable,string type,int bytes,int precision,int scale,string? definition,string? collation=null,bool source=true)
        {
            var old=Column(seed,1,"bigint",8,19,0,false);var c=Column(column,2,type,bytes,precision,scale,nullable,collation,definition);
            var d=definition is null?null:new JsonObject{["name"]=constraint.Name,["type_desc"]="DEFAULT_CONSTRAINT",["constraintColumn"]=column.Name,["definition"]=definition};
            var all=new List<CatalogObject>{ns,acl,principal,Obj(table,Parent([old,c],d).ToJsonString()),Obj(seed,old.ToJsonString(),table.Id),Obj(column,c.ToJsonString(),table.Id)};
            if(d is not null)all.Add(Obj(constraint,d.ToJsonString(),table.Id));
            if(!source)all.Add(unrelated);
            return Snap(all.ToArray());
        }
        var cases=new(string Type,int Bytes,int Precision,int Scale,string Literal,string? Collation,NativeScalarValue Other)[]
        {
            ("bit",1,1,0,"((1))",null,NativeScalarValue.Boolean(false)),
            ("uniqueidentifier",16,0,0,"('ffffffff-ffff-ffff-ffff-ffffffffffff')",null,new(NativeScalarValueKind.Guid,"00000000-0000-0000-0000-000000000000")),
            ("nvarchar",16,0,0,"(N'Å漢𝄞 ')",coll,NativeScalarValue.NativeBytes([0x6f,0,0x6b,0])),
            ("varbinary",8,0,0,"(0x00AF)",null,NativeScalarValue.NativeBytes([0xff,0x00])),
            ("decimal",17,38,4,"((-9999999999999999999999999999999999.9999))",null,NativeScalarValue.ExactNumeric("12500",4)),
            ("date",3,10,0,"('20240229')",null,new(NativeScalarValueKind.Temporal,"2000-01-01")),
            ("time",5,16,7,"('23:59:59.9999999')",null,new(NativeScalarValueKind.Temporal,"00:00:00.0000000")),
            ("datetime2",7,23,3,"('2024-02-29T12:30:41.123')",null,new(NativeScalarValueKind.Temporal,"2000-01-01T00:00:00.0000000")),
            ("datetimeoffset",10,33,6,"('2024-02-29T12:30:41.123456+05:30')",null,new(NativeScalarValueKind.Temporal,"2024-02-29T07:00:41.1234560+00:00")),
            ("smallint",2,5,0,"((-32768))",null,NativeScalarValue.Integer(13)),
            ("tinyint",1,3,0,"((255))",null,NativeScalarValue.Integer(0)),
            ("varchar",8,0,0,"('ASCII ')",coll,NativeScalarValue.NativeBytes([0xe9,0x20])),
            ("varchar",8,0,0,"('ASCII ')","Latin1_General_100_CI_AS_SC_UTF8",NativeScalarValue.NativeBytes([0xc3,0xa9,0x20])),
            ("char",4,0,0,"('A''B ')",coll,NativeScalarValue.NativeBytes([0xe9,0x20,0x20,0x20])),
            ("char",4,0,0,"('A''B ')","Latin1_General_100_CI_AS_SC_UTF8",NativeScalarValue.NativeBytes([0xc3,0xa9,0x20,0x20])),
            ("nchar",12,0,0,"(N'Å漢𝄞  ')",coll,NativeScalarValue.NativeBytes([0x58,0,0x20,0,0x20,0,0x20,0,0x20,0,0x20,0])),
            ("binary",4,0,0,"(0x00AF00FF)",null,NativeScalarValue.NativeBytes([0xab,0,0,0])),
            ("numeric",9,12,3,"(-123.450)",null,NativeScalarValue.ExactNumeric("1250",3))
        };
        foreach(var c in cases)
        {
            var source=Side(false,c.Type,c.Bytes,c.Precision,c.Scale,c.Literal,c.Collation);
            var target=Side(true,c.Type,c.Bytes,c.Precision,c.Scale,c.Literal,c.Collation,false);
            var p=Analyze(source,target,column);
            Check(p is {CanApply:false}&&p.Update=="UPDATE [dbo].[t]]able] SET [n]]ame] = DEFAULT WHERE [n]]ame] IS NULL;"&&
                p.Tighten.EndsWith(" NOT NULL;",StringComparison.Ordinal)&&p.Constraint==constraint&&p.Direct.PreservedComponents.Contains(constraint),
                "distinct typed DEFAULT fill with exact unchanged association "+c.Type);
            Check(SqlServerNativeExistingDefaultFill.Analyze(source,target,column)is null,"legacy signed-int fill remains unchanged "+c.Type);
            var rows=ImmutableArray.Create<ImmutableArray<NativeScalarValue>>([NativeScalarValue.Integer(1),NativeScalarValue.Null],
                [NativeScalarValue.Integer(1),NativeScalarValue.Null],[NativeScalarValue.Integer(2),c.Other]);
            var expected=rows.Select(r=>r[1].Kind==NativeScalarValueKind.Null?r.SetItem(1,p!.Literal.Value):r).Reverse().ToImmutableArray();
            var effect=DescribeEffect(p!,rows);
            Check(effect is {CanApply:false,Rows:3,NullCount:2}&&Matches(p!,effect,rows,expected,2,false)&&Matches(p!,effect,rows,expected,2,true),
                "exact typed replacement of NULL only, duplicate whole tuples and count "+c.Type);
            Check(!Matches(p!,effect!,rows,expected,1,false)&&!Matches(p!,effect!,rows,expected.SetItem(0,expected[0].SetItem(1,p!.Literal.Value)),2,true),
                "affected-count mismatch or altered nonnull value rejected "+c.Type);
            Check(DescribeEffect(p!,expected)is null,"no NULL rows is direct tightening, never fill "+c.Type);
            if(c.Type is "varchar" or "char" or "nchar" or "binary" or "numeric")
            {
                Check(WebQualified(p!),"remaining finite family independently native-proven for Web trial "+c.Type);
                if(c.Type is "char" or "nchar" or "binary")
                {
                    var shortCell=NativeScalarValue.NativeBytes([0x01]);
                    Check(DescribeEffect(p!,rows.SetItem(2,rows[2].SetItem(1,shortCell)))is null&&
                        !Matches(p!,effect!,rows,expected.SetItem(0,expected[0].SetItem(1,shortCell)),2,true),
                        "fixed width native historical bytes and padding cannot be truncated "+c.Type);
                }
            }
        }
        bool Rejected(string type,int bytes,int precision,int scale,string literal,string? collation=null)=>
            Analyze(Side(false,type,bytes,precision,scale,literal,collation),Side(true,type,bytes,precision,scale,literal,collation,false),column)is null;
        Check(Rejected("char",4,0,0,"('A')",coll)&&Rejected("nchar",12,0,0,"(N'X')",coll)&&
            Rejected("binary",4,0,0,"(0xAB)")&&Rejected("numeric",5,6,2,"(1.234)")&&Rejected("varchar",8,0,0,"('é')",coll),
            "padding-needed DEFAULT, rounded numeric and unsupported non-ASCII DEFAULT remain rejected");
        var src=Side(false,"nvarchar",16,0,0,"(N'Å漢𝄞 ')",coll);
        var dst=Side(true,"nvarchar",16,0,0,"(N'Å漢𝄞 ')",coll,false);
        var unicode=Analyze(src,dst,column)!;
        Check(Analyze(src,Side(true,"nvarchar",16,0,0,null,coll,false),column)is null&&
            Analyze(src,Side(true,"nvarchar",16,0,0,"(N'other')",coll,false),column)is null,"no DEFAULT or changed DEFAULT never infers fill");
        Check(Analyze(Side(false,"bit",1,1,0,"(NULL)"),Side(true,"bit",1,1,0,"(NULL)",source:false),column)is null&&
            Analyze(Side(false,"bit",1,1,0,"(ABS(-1))"),Side(true,"bit",1,1,0,"(ABS(-1))",source:false),column)is null,
            "NULL DEFAULT and expression DEFAULT excluded");
        Check(Analyze(Side(false,"nvarchar",16,0,0,"(N'x')",coll),Side(true,"nvarchar",16,0,0,"(N'x')","Latin1_General_100_BIN2",false),column)is null,
            "collation change cannot be hidden in fill");
        Check(unicode.Direct.ExpectedTarget.Objects.Single(o=>o.Key==other).Definition==unrelated.Definition&&
            unicode.Direct.ExpectedTarget.Objects.Single(o=>o.Key==constraint).Definition==dst.Objects.Single(o=>o.Key==constraint).Definition,
            "unrelated target catalogue and original named default exact");
        var before=ImmutableArray.Create<ImmutableArray<NativeScalarValue>>([NativeScalarValue.Integer(1),NativeScalarValue.Null],
            [NativeScalarValue.Integer(2),NativeScalarValue.NativeBytes([0x61,0])]);
        var ef=DescribeEffect(unicode,before)!;
        Check(!Matches(unicode,ef,before,[[NativeScalarValue.Integer(1),NativeScalarValue.NativeBytes([0x61,0])],[NativeScalarValue.Integer(2),unicode.Literal.Value]],1,true),
            "per-column identical multiset but cross-row swapped replacement rejected");
        Check(DescribeEffect(unicode,Enumerable.Repeat(before[0],10001).ToImmutableArray())is null,
            "bounded full historical witness, no sampling");
        var forged=unicode with{Literal=unicode.Literal with{Value=NativeScalarValue.Null}};
        Check(DescribeEffect(forged,before)is null,"forged typed replacement token rejected");
        Check(DescribeEffect(unicode with{Update="UPDATE dbo.other SET n=1;"},before)is null&&
            DescribeEffect(unicode with{Direct=unicode.Direct with{Sql="ALTER TABLE dbo.other ALTER COLUMN n int NOT NULL;"}},before)is null,
            "forged update/alter command cannot be bound to a historical effect");
        // Synthetic consent contract only; no native observer/writer invoked.
        var digest=ModelJson.Hash("fixture review");
        var review=new Review(unicode,null!,null!,null!,before,null!,"","",ef,digest);
        var ok=new Consent(digest,ef.EffectSha256,ef.NullCount,true,true,true,true);
        Check(Accepts(review,ok)&&!Accepts(review,ok with{HistoricalEffectConfirmed=false})&&!Accepts(review,ok with{NullCount=2})&&
            !Accepts(review,ok with{EffectSha256=ModelJson.Hash("other")})&&!Accepts(review,ok with{BackupConfirmed=false})&&!Accepts(review,ok with{MaintenanceConfirmed=false}),
            "exact independent historical effect/count/backup/maintenance acknowledgement");
        Check(review.Consume()&&!review.Consume(),"review consumed once before mutation");
        ComparisonReport FillReport(CatalogSnapshot a,CatalogSnapshot b)
        {
            var l=a.Objects.Single(o=>o.Key==column);var r=b.Objects.Single(o=>o.Key==column);
            var d=new Difference(column.Id,column,ChangeAction.Change,l.Definition,r.Definition,false,"inventory",[],[Risk.Unknown]);
            return new(Engine.SqlServer,a,b,[d],[],SourceEndpoint:new("source","dbcmp"),TargetEndpoint:new("target","dbcmp"));
        }
        var report=FillReport(src,dst);var typedRoute=SqlServerNativeFillReview.Describe(report,column);
        Check(typedRoute is {Typed:not null,Signed:null,Admitted:true}&&typedRoute.Update==unicode.Update&&typedRoute.Tighten==unicode.Tighten,
            "typed existing DEFAULT fill owns separately gated historical effect route");
        Check(!WebQualified(unicode with{Literal=unicode.Literal with{Type=unicode.Literal.Type with{Kind=NativeScalarKind.Text}}})&&
            !WebQualified(unicode with{Literal=unicode.Literal with{Type=unicode.Literal.Type with{Kind=NativeScalarKind.Uuid}}}),
            "typed Web admission limited to independently native-proven families");
        var signedReport=FillReport(Side(false,"bigint",8,19,0,"((-7))"),Side(true,"bigint",8,19,0,"((-7))",source:false));
        Check(SqlServerNativeFillReview.Describe(signedReport,column)is {Signed:not null,Typed:null,Admitted:true},
            "signed integer fill uses its independent exact native gate");
        var promoted=SqlServerNativeFillReview.Promote(report);
        var rr=new SelectionRequest(promoted.SourceFingerprint,promoted.TargetFingerprint,[column.Id],false,false,promoted.SourceEndpoint,promoted.TargetEndpoint);
        Check(promoted.Differences.Single() is {ExportSupported:true,SelectionGranularity:SqlServerNativeFillReview.DraftLabel},
            "actual comparison promotion marks only separately reviewed historical fill");
        var draftPlan=SqlServerNativeFillReview.Plan(promoted,rr);
        Check(draftPlan.Script.Contains("-- "+unicode.Update)&&draftPlan.Script.Contains("-- "+unicode.Tighten)&&
            SqlServerNativeFillReview.Prepare(draftPlan,promoted)is null,"closed preview contains two exact commented statements, no execution");
        var fake=draftPlan with{Changes=draftPlan.Changes.Select(x=>x with{SelectionGranularity=SqlServerNativeFillReview.ApplyLabel}).ToImmutableArray()};
        var old=draftPlan with{Changes=draftPlan.Changes.Select(x=>x with{SelectionGranularity="Independent reviewed integer nullability tightening"}).ToImmutableArray()};
        Check(SqlServerNativeFillReview.Prepare(fake,promoted)is null&&SqlServerNativeFillReview.OwnsSelection(old,promoted)&&SqlServerNativeFillReview.Prepare(old,promoted)is null,
            "forged admitted or direct operation cannot bypass opaque native fill review");
        Check(SqlServerNativeFillReview.Describe(FillReport(src,Side(true,"nvarchar",16,0,0,null,coll,false)),column)is null&&
            SqlServerNativeFillReview.Describe(FillReport(dst,src),column)is null&&
            SqlServerNativeNullabilityReview.Candidate(src,dst,column)is null,"no missing-default or relaxation fill; direct NULL and historical fill disjoint");
        var overlapReport=FillReport(Side(false,"int",4,10,0,"((-7))"),Side(true,"int",4,10,0,"((-7))",source:false));
        var directCandidate=SqlServerNativeNullabilityReview.Candidate(overlapReport.Source,overlapReport.Target,column);
        Check(directCandidate is not null,"signed unchanged compatible DEFAULT supports separate direct candidate");
        var directReport=overlapReport with{Differences=overlapReport.Differences.Select(d=>d with{ExportSupported=true,UnsupportedReason=null,
            SourceDefinition=directCandidate!.Sql,SelectionGranularity=SqlServerNativeNullabilityReview.DraftLabel,Risks=[Risk.Locking,Risk.Dependency,Risk.Security]}).ToImmutableArray()};
        var directReq=new SelectionRequest(directReport.SourceFingerprint,directReport.TargetFingerprint,[column.Id],SourceEndpoint:directReport.SourceEndpoint,TargetEndpoint:directReport.TargetEndpoint);
        var directPlan=Planning.CreatePlan(directReport,directReq,[column.Id],directCandidate!.Sql,[]);
        Check(SqlServerNativeFillReview.Describe(directReport,column)is not null&&SqlServerNativeFillReview.Promote(directReport)==directReport&&
            !SqlServerNativeFillReview.OwnsSelection(directPlan,directReport)&&SqlServerNativeNullabilityReview.OwnsSelection(directPlan,directReport),
            "direct overlap remains direct without positive independent historical NULL observation");
        var forgedDirect=directPlan with{Changes=directPlan.Changes.Select(c=>c with{SelectionGranularity="unrelated generic ALTER"}).ToImmutableArray()};
        Check(SqlServerNativeFillReview.OwnsSelection(forgedDirect,directReport)&&SqlServerNativeNullabilityReview.OwnsSelection(forgedDirect,directReport),
            "generic relabel cannot bypass either direct or explicit historical fill gate");
        Console.WriteLine("Total: "+n);return 0;
    }
}
