using System.Collections.Immutable;
using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;
using static DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgVariableCompoundTableNativeLab
{
    private sealed record Request(string Source,string Target,string Restore,string Owner,string Nonce,string Table);
    private sealed record Variant(int Count,int IdOrdinal,string Mode,long Start,long Increment,long Min,long Max,long Cache,bool Cycle,int Default,int Check);
    private static readonly Dictionary<string,Variant> Cases=new(StringComparer.Ordinal)
    {
        ["bg_id_pgvar3"]=new(3,1,"a",11,3,1,999,2,true,7,0),
        ["bg_id_pgvar5"]=new(5,2,"d",50,-7,-100,100,3,false,5,2)
    };
    private sealed class Failure(string reason):Exception(reason);
    private static void Require(bool condition,string reason){if(!condition)throw new Failure(reason);}
    private static int Port(string connection)=>new NpgsqlConnectionStringBuilder(connection).Port;
    private static async Task Verify(string connection,string user,string marker,CancellationToken ct)
    {
        var b=new NpgsqlConnectionStringBuilder(connection);
        Require(b.Host=="127.0.0.1"&&b.Database=="dbcmp"&&b.Username==user&&b.Port>0&&!string.IsNullOrEmpty(b.Password)&&string.IsNullOrEmpty(b.Options),"disposable marked connection only");
        b.Pooling=false;b.Timeout=5;
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await using(var setup=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog;",db,tx))await setup.ExecuteNonQueryAsync(ct);
        await using(var cmd=new NpgsqlCommand("SELECT marker FROM ONLY public.bg_compound_marker",db,tx){CommandTimeout=8})
        await using(var r=await cmd.ExecuteReaderAsync(ct))Require(await r.ReadAsync(ct)&&r.GetString(0)==marker&&!await r.ReadAsync(ct),"exact fixture nonce required");
        await tx.CommitAsync(ct);
    }
    internal static int Offline()
    {
        var table=new ObjectKey(ObjectKind.Table,"bg_id_scope","variable");var seq=new ObjectKey(ObjectKind.Sequence,table.Schema,"allocator");
        ObjectKey C(string name)=>new(ObjectKind.Column,table.Schema,name,table.Name);
        var id=C("id");var code=C("code");var n=C("n");var ck=new ObjectKey(ObjectKind.Constraint,table.Schema,"ck_variable_n",table.Name);
        var pk=new ObjectKey(ObjectKind.Constraint,table.Schema,"pk_variable",table.Name);var uq=new ObjectKey(ObjectKind.Constraint,table.Schema,"uq_variable",table.Name);var ix=new ObjectKey(ObjectKind.Index,table.Schema,"ix_variable_n",table.Name);
        foreach(int pos in new[]{1,2})
        {
            var columns=new List<VariableNativeColumn>();var specCols=new List<OrdinaryTableColumn>();
            if(pos==2){columns.Add(new(C("before_id"),1,"integer",true,1,"",null,null,null));specCols.Add(new(C("before_id"),1,OrdinaryIntegerType.Int,true));}
            columns.Add(new(id,pos,"integer",false,1,"a",null,null,null));specCols.Add(new(id,pos,OrdinaryIntegerType.Int,false,new(OrdinaryIdentityMode.PostgreSqlAlways,11,3,1,999,2,true,seq)));
            columns.Add(new(code,pos+1,"integer",false,1,"",null,null,null));specCols.Add(new(code,pos+1,OrdinaryIntegerType.Int,false));
            columns.Add(new(n,pos+2,"integer",false,1,"",30,7,"literal"));specCols.Add(new(n,pos+2,OrdinaryIntegerType.Int,false,Default:new(null,7)));
            if(pos==2){columns.Add(new(C("after_n"),5,"integer",true,1,"",null,null,null));specCols.Add(new(C("after_n"),5,OrdinaryIntegerType.Int,true));}
            var spec=OrdinaryTableContract.Validate(new(Engine.PostgreSql,table,specCols.ToImmutableArray(),[new(pk,true,[id.Id]),new(uq,false,[code.Id])],[new(ix,[n.Id])],[new(ck,n.Id,OrdinaryIntegerComparison.GreaterOrEqual,0)]));
            var env=new IdentityEnvironment(new("dbcmp",1,"123","127.0.0.1",5432),3,"owner");
            var identity=new VariableNativeIdentity(id,seq,11,12,"a",11,3,1,999,2,true);
            var keys=new[]{new RelatedConstraint(31,10,pk.Name,"p","id",41,0,null,"PRIMARY KEY (id)"),new RelatedConstraint(32,10,uq.Name,"u","code",42,0,null,"UNIQUE (code)")};
            var indexes=new[]{new RelatedIndex(41,10,51,pk.Name,"id",true,true,31,"pk"),new RelatedIndex(42,10,52,uq.Name,"code",true,false,32,"uq"),new RelatedIndex(43,10,53,ix.Name,"n",false,false,0,"ix")};
            var check=new OrdinaryTableComponents.CheckInput(ck,n,new(new(table.Schema,table.Name,ck.Name,n.Name,n.Name,">=","n >= 0","CHECK (n >= 0)",true,true,true,true,true,true),10,33,new(1,2,1,2,">=","int4ge","pg_catalog",23,23,16),"check"));
            VariableNativeEdge E(string a,string b,int i,string k)=>new(a,0,b,i,k);
            var edges=new[]{E("table","namespace",0,"n"),E("row","table",0,"i"),E("array","row",0,"i"),E("sequence","table",pos,"i"),
                E("default:"+(pos+2),"table",pos+2,"a"),E("constraint:"+pk.Name,"table",pos,"a"),E("index:"+pk.Name,"constraint:"+pk.Name,0,"i"),
                E("constraint:"+uq.Name,"table",pos+1,"a"),E("index:"+uq.Name,"constraint:"+uq.Name,0,"i"),E("index:"+ix.Name,"table",pos+2,"a"),
                E("constraint:"+ck.Name,"table",pos+2,"n"),E("constraint:"+ck.Name,"table",0,"a")}.ToImmutableArray();
            var scope=new VariableNativeScope(env,table,10,20,21,22,"_variable",columns.ToImmutableArray(),identity,indexes.ToImmutableArray(),keys.ToImmutableArray(),[check],edges,spec);
            Require(ValidateVariableNativeEdges(scope),"exact incident graph");Console.WriteLine("PASS exact native edge closure at IDENTITY ordinal "+pos);
            Require(!ValidateVariableNativeEdges(scope with{Edges=edges.RemoveAt(3)}),"missing owned sequence edge");Console.WriteLine("PASS missing identity ownership rejected "+pos);
            Require(!ValidateVariableNativeEdges(scope with{Edges=edges.SetItem(3,E("sequence","table",pos+1,"i"))}),"wrong variable ordinal");Console.WriteLine("PASS wrong native identity ordinal rejected "+pos);
            Require(!ValidateVariableNativeEdges(scope with{Edges=edges.Add(E("foreign","table",pos,"n"))}),"external dependency");Console.WriteLine("PASS external incident dependency rejected "+pos);
            Require(!ValidateVariableNativeEdges(scope with{Edges=edges.Add(edges[0])}),"duplicated edge");Console.WriteLine("PASS duplicated dependency rejected "+pos);
            Require(!ValidateVariableNativeEdges(scope with{Edges=edges.RemoveAt(6)}),"missing owned index edge");Console.WriteLine("PASS missing backing index ownership rejected "+pos);
        }
        return 0;
    }
    internal static async Task<int> AdmissionOffline(bool admitted)
    {
        Require(VariableCompoundTableReaderQualified==admitted&&VariableCompoundTableWriterQualified==admitted,
            "variable reader and writer both match the independently selected qualification state");
        Console.WriteLine("PASS variable reader/writer qualification state is exact");
        // Even qualified scope never accepts a reconstructed/serialized plan
        // without the actual native weak-key review and physical binding.
        var table=new ObjectKey(ObjectKind.Table,"bg_id_scope","forged_variable");
        var a=CatalogSnapshot.Create(Engine.PostgreSql,[],[]);var b=CatalogSnapshot.Create(Engine.PostgreSql,[],[]);
        var report=PostgreSqlAdapter.Compare(a,b) with{SourceEndpoint=new("127.0.0.1:15000","dbcmp"),TargetEndpoint=new("127.0.0.1:15001","dbcmp")};
        var plan=new ExportPlan(Engine.PostgreSql,report.SourceFingerprint,report.TargetFingerprint,[table.Id],[table.Id],[],[],
            ["Scoped native catalog review SHA-256: "+new string('a',64)],
            [new(table.Id,table,ChangeAction.Add,[],[],"Independent variable PostgreSQL compound identity table (typed review)",null)],
            "-- PostgreSQL variable compound identity commented export; use typed Apply only if the review is eligible.\n-- CREATE TABLE forged;\n",
            report.SourceEndpoint,report.TargetEndpoint,false,false);
        Require(IsVariableCompoundManualReview(plan)&&IsCompoundManualReview(plan)&&PrepareCompoundWriterApply(plan,report) is null,
            "variable route is recognized but detached plan cannot authorize");
        Console.WriteLine("PASS unbound variable typed plan cannot enter Apply even with admission");
        var s=new Endpoint(Engine.PostgreSql,"not a connection string",true);var t=new Endpoint(Engine.PostgreSql,"not a connection string",true);
        var sp=new DateProtectionIdentity("dbcmp","1","123","127.0.0.1","5432");var tp=new DateProtectionIdentity("dbcmp","2","456","127.0.0.1","5432");
        Require(await CaptureClosedCompoundWebBinding(plan,report,s,t,sp,tp,CancellationToken.None) is null,
            "no native binding may be reconstructed or connect for forged plan");
        Console.WriteLine("PASS forged variable plan cannot acquire native evidence or contact endpoint");
        Require(PrepareCompoundWriterApply(plan with{DependenciesAllowed=true},report) is null&&PrepareCompoundWriterApply(plan with{DestructiveAllowed=true},report) is null&&
            PrepareCompoundWriterApply(plan with{Included=[table.Id,"other"]},report) is null,"detached and broadened variable reviews refused");
        Console.WriteLine("PASS generic dependency, destructive and additional-selection variants refused");
        Require(CompoundWriterWebGatePassed&&!CompoundIdentityCreateNativeGatePassed&&ParameterizedCompoundIdentityReaderQualified&&ParameterizedCompoundIdentityWriterQualified,
            "existing independently admitted fixed and parameterized compound scopes remain intact");
        Console.WriteLine("PASS prior fixed and parameterized compound qualification unchanged");
        return 0;
    }
    internal static async Task<int> Run()
    {
        try
        {
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_VARIABLE_COMPOUND_TABLE_NATIVE_ONLY")=="1"&&
                !VariableCompoundTableReaderQualified&&!VariableCompoundTableWriterQualified,"closed separate disposable qualification path required");
            var request=JsonSerializer.Deserialize<Request>(await Console.In.ReadLineAsync()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Require(request is not null&&Regex.IsMatch(request.Nonce,"^[a-f0-9]{48}$")&&Cases.ContainsKey(request.Table),"fixed explicit disposable variant required");
            var v=Cases[request!.Table];var r=request;
            Require(new[]{Port(r.Source),Port(r.Target),Port(r.Restore)}.Distinct().Count()==3&&Port(r.Owner)==Port(r.Target),"three distinct disposable endpoints and direct owner");
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(4));var ct=timeout.Token;
            await Verify(r.Source,"dbcmp_reader",r.Nonce+":source",ct);await Verify(r.Target,"dbcmp_reader",r.Nonce+":target",ct);
            await Verify(r.Restore,"dbcmp_reader",r.Nonce+":target",ct);await Verify(r.Owner,"dbcmp_writer",r.Nonce+":target",ct);
            var source=new Endpoint(Engine.PostgreSql,r.Source,true);var target=new Endpoint(Engine.PostgreSql,r.Target,true);
            var restore=new Endpoint(Engine.PostgreSql,r.Restore,true);var owner=new Endpoint(Engine.PostgreSql,r.Owner,true);
            var key=new ObjectKey(ObjectKind.Table,"bg_id_scope",r.Table);var adapter=new PostgreSqlAdapter();var report=await adapter.CompareAsync(source,target,ct);
            async Task<VariableTableExecutionReview> Review()=>await PrepareVariableTableExecutionReviewAsync(source,target,restore,report,key.Id,ct);
            VariableTableApproval Approval(VariableTableExecutionReview review)=>new(review.Hash,true,true,true);
            async Task<VariableTableResult> Execute(VariableTableExecutionReview review,VariableTableApproval approved,Endpoint writer,bool rollback)=>await ExecuteVariableTableNativeAsync(review,approved,source,target,restore,writer,rollback,ct);
            var rejected=await Review();var s=rejected.Draft.Source;var i=s.Identity;
            Require(s.Spec.Columns.Length==v.Count&&s.Spec.Columns.Single(c=>c.Identity is not null).Ordinal==v.IdOrdinal&&
                i.Mode==v.Mode&&i.Start==v.Start&&i.Increment==v.Increment&&i.Min==v.Min&&i.Max==v.Max&&i.Cache==v.Cache&&i.Cycle==v.Cycle&&i.Sequence.Name==r.Table+"_allocator"&&
                s.Spec.Keys.Length==2&&s.Spec.Keys.Single(k=>k.Primary).ColumnIds.SequenceEqual([new ObjectKey(ObjectKind.Column,key.Schema,"id",key.Name).Id])&&
                s.Spec.Keys.Single(k=>!k.Primary).Key.Name=="uq_"+r.Table&&s.Spec.Indexes.Single().Key.Name=="ix_"+r.Table+"_n"&&s.Spec.Checks.Single().Value==v.Check&&
                s.Spec.Columns.Single(c=>c.Default is not null).Default!.Value==v.Default,"exact native observed variable column positions, identity, DEFAULT/CHECK, PK/UQ/index");
            Console.WriteLine("PASS native variable columns and component graph, identity ordinal, options, default/check/key/index");
            Require(rejected.Draft.Commands.Statements.Length>=2&&rejected.Draft.Commands.Statements.All(q=>q.StartsWith("CREATE TABLE ",StringComparison.Ordinal)||q.StartsWith("CREATE INDEX ",StringComparison.Ordinal)||q.StartsWith("ALTER TABLE ",StringComparison.Ordinal))&&
                rejected.Draft.Commands.ProjectionSha256.Length==64&&rejected.Draft.ExpectedTarget.Fingerprint!=report.TargetFingerprint&&
                rejected.Draft.Review.AtomicComponents.Any(c=>c.Kind==OrdinaryTableAtomicKind.PostgreSqlOwnedSequence),"closed typed commands, scoped atomic capsule and restored target");
            Console.WriteLine("PASS exact typed whole-table review, atomic commands and independent restored target");
            Require((await Execute(rejected,Approval(rejected) with{MaintenanceConfirmed=false},owner,true)).State=="rejected"&&
                (await Execute(rejected,Approval(rejected),owner,true)).State=="rejected","missing consent and consumed review");
            Console.WriteLine("PASS missing consent rejects and consumes");
            var wrong=await Review();Require((await Execute(wrong,Approval(wrong),target,true)).State=="rejected","reader cannot execute");
            Console.WriteLine("PASS metadata reader cannot write");
            var rollback=await Review();var rolled=await Execute(rollback,Approval(rollback),owner,true);
            Require(rolled.State=="rolled_back"&&rolled.Code=="pg_variable_table_rollback_verified","rollback: "+rolled.Code);
            Console.WriteLine("PASS entire typed table/index rollback and exact original catalog verified");
            var commit=await Review();var committed=await Execute(commit,Approval(commit),owner,false);
            Require(committed.State=="committed"&&committed.Code=="pg_variable_table_commit_verified","commit: "+committed.Code);
            Console.WriteLine("PASS atomic commit, exact components, empty table and initial uncalled allocator");
            Require((await Execute(commit,Approval(commit),owner,false)).State=="rejected","committed review consumed");
            Console.WriteLine("PASS committed review cannot replay");
            var after=await adapter.CompareAsync(source,target,ct);Require(after.SourceFingerprint==report.SourceFingerprint&&after.TargetFingerprint==commit.Draft.ExpectedTarget.Fingerprint&&
                after.Rows.Single(x=>x.Id==key.Id).State==AlignmentState.Equal,"fresh independent catalog recompare");
            Console.WriteLine("PASS fresh normal comparison verifies exact expected destination catalog");
            return 0;
        }
        catch(PlanBlockedException e){Console.WriteLine("FAIL "+e.Code);return 1;}
        catch(PostgresException e){Console.WriteLine("FAIL variable PostgreSQL SQLSTATE "+e.SqlState+" position "+e.Position);return 1;}
        catch(Failure e){Console.WriteLine("FAIL "+e.Message);return 1;}
        catch(Exception e){Console.WriteLine("FAIL variable compound lab: "+e.GetType().Name);return 1;}
    }
}
