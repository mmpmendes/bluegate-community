using System.Data;
using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.PostgreSql;
using Npgsql;

internal static class PgCompoundIdentityNativeLab
{
    private static readonly ObjectKey Table=new(ObjectKind.Table,"bg_id_scope","things");
    private static readonly ObjectKey Sequence=new(ObjectKind.Sequence,"bg_id_scope","things_allocator");
    private sealed class FixtureFailure(string message):Exception(message);
    private static void Require(bool ok,string message){if(!ok)throw new FixtureFailure(message);}
    private static void Pass(string message)=>Console.WriteLine("PASS compound identity: "+message);
    internal static int Offline()
    {
        const string graph="array:0:row:0:i;check:0:table:0:a;check:0:table:2:n;default:0:table:2:a;row:0:table:0:i;sequence:0:table:1:i;table:0:namespace:0:n";
        Require(!PostgreSqlAdapter.CompoundIdentityCreateNativeGatePassed,"historical compound gate remains closed");
        var a=new PostgreSqlAdapter.IdentityEnvironment(new("dbcmp",1,"123","127.0.0.1",5432),2,"owner");
        var b=new PostgreSqlAdapter.IdentityEnvironment(new("dbcmp",2,"124","127.0.0.1",5433),2,"owner");
        var c=new ObjectKey(ObjectKind.Column,Table.Schema,"id",Table.Name);
        var v=new ObjectKey(ObjectKind.Column,Table.Schema,"n",Table.Name);
        var k=new ObjectKey(ObjectKind.Constraint,Table.Schema,"ck_things_n",Table.Name);
        var i=new PostgreSqlAdapter.IdentityObservation(Table,c,Sequence,10,1,11,"owner","owner","a",1,1,1,2147483647,1,false,true,170012,2);
        var s=new PostgreSqlAdapter.CompoundIdentityScope(a,i,v,k,12,13,14,15,"_things",3,graph);
        var absent=new PostgreSqlAdapter.IdentityAbsent(b,Table,Sequence,"_things");
        var expected="CREATE TABLE \"bg_id_scope\".\"things\" (\"id\" integer GENERATED ALWAYS AS IDENTITY (SEQUENCE NAME \"bg_id_scope\".\"things_allocator\" START WITH 1 INCREMENT BY 1 MINVALUE 1 MAXVALUE 2147483647 CACHE 1 NO CYCLE), \"n\" integer NOT NULL DEFAULT 7, CONSTRAINT \"ck_things_n\" CHECK (\"n\">=0));";
        Require(PostgreSqlAdapter.PrepareCompoundIdentityDraft(s,absent)?.Sql==expected,"fixed typed compound SQL");
        Pass("fixed closed compound draft from exact typed observations");
        Require(!PostgreSqlAdapter.IsVerifiedWebCompoundVariant(s),"historical fixed form is not qualified for the new Web observation");
        Require(PostgreSqlAdapter.PrepareCompoundIdentityDraft(s,absent with{Environment=a}) is null,"distinct databases required");
        Require(PostgreSqlAdapter.PrepareCompoundIdentityDraft(s with{Graph=graph.Replace("default:0:table:2:a;","")},absent) is null,"default edge required");
        Require(PostgreSqlAdapter.PrepareCompoundIdentityDraft(s with{Graph=graph.Replace("check:0:table:2:n;","")},absent) is null,"check column edge required");
        Pass("independent endpoints and both added edges required");
        CatalogObject Obj(ObjectKey key,object definition,bool supported,params string[] deps)=>new(key,ModelJson.Serialize(definition),supported,supported?null:"fixture",deps.ToImmutableArray());
        var schema=new ObjectKey(ObjectKind.Schema,Table.Schema,Table.Schema);
        var schemaPerm=Obj(new(ObjectKind.Permission,Table.Schema,"Schema:"+Table.Schema),new{Kind="Schema",Owner="owner",Acl=(string?)null},false,schema.Id);
        var tablePerm=Obj(new(ObjectKind.Permission,Table.Schema,"Table:"+Table.Name),new{Kind="Table",Owner="owner",Acl=(string?)null},false,Table.Id);
        var seqPerm=Obj(new(ObjectKind.Permission,Table.Schema,"Sequence:"+Sequence.Name),new{Kind="Sequence",Owner="owner",Acl=(string?)null},false,Sequence.Id);
        var schemaObj=Obj(schema,new{Kind="schema"},true);
        var tableObj=Obj(Table,new{Kind="r",Persistence="p",Partition=false,Rls=false,ForceRls=false,Options=(string?)null,PartitionKey=(string?)null,PartitionBound=(string?)null,AccessMethod="heap",Tablespace=(string?)null,ReplicaIdentity="d",Inheritance=false},true,schema.Id);
        CatalogObject Col(ObjectKey key,int position,string? literal,string identity,bool supported)=>Obj(key,new{Position=position,Type="integer",TypeSchema="pg_catalog",NotNull=true,Default=literal,Identity=identity,Generated="",CollationSchema=(string?)null,Collation=(string?)null,OwnedSequence=false,Storage="p",TypeStorage="p",Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0},supported,Table.Id);
        var seqObj=Obj(Sequence,new{Type="integer",Start=1L,Increment=1L,Min=1L,Max=2147483647L,Cache=1L,Cycle=false,Owned=true},false,schema.Id);
        var checkObj=Obj(k,new{Type="c",Sql="CHECK (n >= 0)",Valid=true},true,Table.Id,v.Id);
        var defaults=Obj(new(ObjectKind.Permission,"(engine)","PostgreSQL default type privileges"),new{HasCustomTypeDefaults=false,ServerEncoding="UTF8",MaxIdentifierLength=63,ServerVersionNum=170012,HasActiveEventTriggers=false},false);
        var roles=Obj(new(ObjectKind.Permission,"(engine)","PostgreSQL enum owner role evidence"),new{Observed=true,Roles=new[]{new{Name="owner",CanLogin=true,Inherit=true,Superuser=false,CreateRole=false,CreateDb=false,Replication=false,BypassRls=false,ConnectionLimit=-1,NoPasswordExpiry=true,HasMembership=false,HasRoleConfig=false,IsDatabaseOwner=false}}},false);
        CatalogObject Ns(bool full)=>Obj(new(ObjectKind.Permission,"(engine)","PostgreSQL type namespaces"),new{Names=full?new[]{new{Schema=Table.Schema,Name="_things"},new{Schema=Table.Schema,Name="things"}}:[]},false);
        CatalogObject Rel(bool full)=>Obj(new(ObjectKind.Permission,"(engine)","PostgreSQL relation namespaces"),new{Observed=true,Names=full?new[]{new{Schema=Table.Schema,Name="things",Kind="r"},new{Schema=Table.Schema,Name="things_allocator",Kind="S"}}:[]},false);
        string[] env=[PostgreSqlAdapter.CheckEnvironmentEvidence,PostgreSqlAdapter.ViewEnvironmentEvidence,PostgreSqlAdapter.UniqueEnvironmentEvidence,PostgreSqlAdapter.DefaultEnvironmentEvidence];
        string[] extra=["PostgreSQL independent CHECK table: "+Table.Id,"PostgreSQL direct view base type context: "+Table.Id,"PostgreSQL UNIQUE table outbound context: "+Table.Id,
            "PostgreSQL independent CHECK proof: "+ModelJson.Serialize(new{Id=k.Id,Column="n",CanonicalColumn="n",Literal=0}),"PostgreSQL independent integer DEFAULT proof: "+ModelJson.Serialize(new{Id=v.Id,Literal=7})];
        CatalogObject[] common=[schemaObj,schemaPerm,defaults,roles];
        var ac=CatalogSnapshot.Create(Engine.PostgreSql,[..common,Ns(true),Rel(true),tableObj,Col(c,1,null,"a",false),Col(v,2,"7","",true),seqObj,checkObj,tablePerm,seqPerm],[..env,..extra]);
        var bc=CatalogSnapshot.Create(Engine.PostgreSql,[..common,Ns(false),Rel(false)],env);
        var report=PostgreSqlAdapter.Compare(ac,bc) with{SourceEndpoint=new("source","dbcmp"),TargetEndpoint=new("target","dbcmp")};
        var bound=PostgreSqlAdapter.BindCompoundCreateReview(report,s,absent);
        Require(bound is not null&&bound.ExpectedTarget.Fingerprint==ac.Fingerprint,"closed review complete typed catalog");
        Require(PostgreSqlAdapter.BindCompoundCreateReview(report with{Source=CatalogSnapshot.Create(Engine.PostgreSql,ac.Objects,ac.CoverageLimits.Where(x=>x!=extra[^1]))},s,absent) is null,"default evidence missing");
        Pass("closed review binds exact expected catalog and requires literal evidence");

        // Synthetic only: wider parameters are never read from the native
        // observer and never register a production plan or execution route.
        var parameters=new PostgreSqlAdapter.SyntheticCompoundParameters("a",1,1,1,2147483647,1,false,7,0);
        var synthetic=PostgreSqlAdapter.ReviewSyntheticCompoundParameters(s,absent,parameters,parameters,ac,bc,report.SourceEndpoint!,report.TargetEndpoint!);
        Require(synthetic is not null&&synthetic.CommentedSql.Contains("GENERATED ALWAYS AS IDENTITY",StringComparison.Ordinal)&&
            synthetic.CommentedSql.StartsWith("-- Synthetic offline review; never execute.\n-- CREATE TABLE",StringComparison.Ordinal)&&
            !PostgreSqlAdapter.CompoundIdentityCreateNativeGatePassed,"synthetic ALWAYS typed parameter review remains closed");
        var byDefault=parameters with{IdentityMode="d"};var byDefaultScope=s with{Identity=i with{Mode="d"}};
        var byDefaultCatalog=CatalogSnapshot.Create(Engine.PostgreSql,ac.Objects.Where(x=>x.Id!=c.Id).Append(Col(c,1,null,"d",false)),ac.CoverageLimits);
        var byDefaultReview=PostgreSqlAdapter.ReviewSyntheticCompoundParameters(byDefaultScope,absent,byDefault,byDefault,byDefaultCatalog,bc,report.SourceEndpoint!,report.TargetEndpoint!);
        Require(byDefaultReview is not null&&byDefaultReview.CommentedSql.Contains("GENERATED BY DEFAULT",StringComparison.Ordinal)&&byDefaultReview.Digest!=synthetic!.Digest,
            "identity mode alone changes typed catalog, SQL and review digest");
        var alt=parameters with{IdentityMode="d",Start=9,Increment=-2,Min=-10,Max=20,Cache=4,Cycle=true,DefaultValue=5,CheckMinimum=2};
        var altIdentity=i with{Mode=alt.IdentityMode,Start=alt.Start,Increment=alt.Increment,Min=alt.Min,Max=alt.Max,Cache=alt.Cache,Cycle=alt.Cycle};
        var altScope=s with{Identity=altIdentity};
        var altSequence=Obj(Sequence,new{Type="integer",alt.Start,alt.Increment,alt.Min,alt.Max,alt.Cache,alt.Cycle,Owned=true},false,schema.Id);
        var altCheck=Obj(k,new{Type="c",Sql="CHECK (n >= 2)",Valid=true},true,Table.Id,v.Id);
        var altSource=CatalogSnapshot.Create(Engine.PostgreSql,ac.Objects.Where(x=>x.Id!=c.Id&&x.Id!=v.Id&&x.Id!=Sequence.Id&&x.Id!=k.Id)
            .Concat([Col(c,1,null,"d",false),Col(v,2,"5","",true),altSequence,altCheck]),
            ac.CoverageLimits.Where(x=>x!=extra[^2]&&x!=extra[^1]).Concat([
                "PostgreSQL independent CHECK proof: "+ModelJson.Serialize(new{Id=k.Id,Column="n",CanonicalColumn="n",Literal=2}),
                "PostgreSQL independent integer DEFAULT proof: "+ModelJson.Serialize(new{Id=v.Id,Literal=5})]));
        var alternate=PostgreSqlAdapter.ReviewSyntheticCompoundParameters(altScope,absent,alt,alt,altSource,bc,report.SourceEndpoint!,report.TargetEndpoint!);
        Require(alternate is not null&&alternate.CommentedSql.Contains("GENERATED BY DEFAULT AS IDENTITY",StringComparison.Ordinal)&&
            alternate.CommentedSql.Contains("START WITH 9 INCREMENT BY -2 MINVALUE -10 MAXVALUE 20 CACHE 4 CYCLE",StringComparison.Ordinal)&&
            alternate.CommentedSql.Contains("DEFAULT 5",StringComparison.Ordinal)&&alternate.CommentedSql.Contains("CHECK (\"n\">=2)",StringComparison.Ordinal)&&
            alternate.Digest!=synthetic!.Digest,"synthetic BY DEFAULT preserves typed sequence/default/check and review hash");
        Require(PostgreSqlAdapter.ReviewSyntheticCompoundParameters(altScope,absent,alt,alt with{Increment=1},altSource,bc,report.SourceEndpoint!,report.TargetEndpoint!) is null&&
            PostgreSqlAdapter.ReviewSyntheticCompoundParameters(altScope,absent,alt,alt with{DefaultValue=6},altSource,bc,report.SourceEndpoint!,report.TargetEndpoint!) is null&&
            PostgreSqlAdapter.ReviewSyntheticCompoundParameters(altScope,absent,alt,alt with{CheckMinimum=3},altSource,bc,report.SourceEndpoint!,report.TargetEndpoint!) is null&&
            PostgreSqlAdapter.ReviewSyntheticCompoundParameters(altScope,absent,alt,alt,ac,bc,report.SourceEndpoint!,report.TargetEndpoint!) is null,
            "synthetic requested, independently supplied metadata and catalog must agree exactly");
        Require(PostgreSqlAdapter.ReviewSyntheticCompoundParameters(s with{Identity=i with{Increment=0}},absent,parameters with{Increment=0},parameters with{Increment=0},ac,bc,report.SourceEndpoint!,report.TargetEndpoint!) is null&&
            PostgreSqlAdapter.ReviewSyntheticCompoundParameters(s,absent,parameters,parameters,ac,bc,report.SourceEndpoint!,report.SourceEndpoint!) is null&&
            PostgreSqlAdapter.PrepareCompoundIdentityDraft(altScope,absent) is null&&!PostgreSqlAdapter.CompoundIdentityCreateNativeGatePassed,
            "invalid parameters and endpoints refused; native fixed observer and gate unchanged");
        var repeat=PostgreSqlAdapter.ReviewSyntheticCompoundParameters(altScope,absent,alt,alt,altSource,bc,report.SourceEndpoint!,report.TargetEndpoint!);
        var changedTarget=CatalogSnapshot.Create(Engine.PostgreSql,bc.Objects,bc.CoverageLimits.Append("synthetic changed marker"));
        var changed=PostgreSqlAdapter.ReviewSyntheticCompoundParameters(altScope,absent,alt,alt,altSource,changedTarget,report.SourceEndpoint!,report.TargetEndpoint!);
        Require(repeat is not null&&repeat.Digest==alternate!.Digest&&changed is not null&&changed.Digest!=alternate.Digest,
            "synthetic review digest deterministic and binds both catalog fingerprints");
        Pass("synthetic parameters and metadata matched; execution remains unavailable");

        foreach(var x in new[]{(Mode:"a",Start:10L,Increment:2L,Min:1L,Max:100L,Default:7,Check:0),
                                 (Mode:"d",Start:9L,Increment:-2L,Min:1L,Max:99L,Default:5,Check:2)})
        {
            var observed=s with{Identity=i with{Mode=x.Mode,Start=x.Start,Increment=x.Increment,Min=x.Min,Max=x.Max},DefaultLiteral=x.Default,CheckMinimum=x.Check};
            var sequence=Obj(Sequence,new{Type="integer",x.Start,x.Increment,x.Min,x.Max,Cache=1L,Cycle=false,Owned=true},false,schema.Id);
            var check=Obj(k,new{Type="c",Sql=$"CHECK (n >= {x.Check})",Valid=true},true,Table.Id,v.Id);
            var catalog=CatalogSnapshot.Create(Engine.PostgreSql,ac.Objects.Where(o=>o.Id!=c.Id&&o.Id!=v.Id&&o.Id!=Sequence.Id&&o.Id!=k.Id)
                .Concat([Col(c,1,null,x.Mode,false),Col(v,2,x.Default.ToString(),"",true),sequence,check]),
                ac.CoverageLimits.Where(e=>e!=extra[^2]&&e!=extra[^1]).Concat([
                    "PostgreSQL independent CHECK proof: "+ModelJson.Serialize(new{Id=k.Id,Column="n",CanonicalColumn="n",Literal=x.Check}),
                    "PostgreSQL independent integer DEFAULT proof: "+ModelJson.Serialize(new{Id=v.Id,Literal=x.Default})]));
            var comparison=PostgreSqlAdapter.Compare(catalog,bc) with{SourceEndpoint=report.SourceEndpoint,TargetEndpoint=report.TargetEndpoint};
            var review=PostgreSqlAdapter.BindCompoundCreateReview(comparison,observed,absent);
            var mode=x.Mode=="a"?"ALWAYS":"BY DEFAULT";
            var sql=$"CREATE TABLE \"bg_id_scope\".\"things\" (\"id\" integer GENERATED {mode} AS IDENTITY (SEQUENCE NAME \"bg_id_scope\".\"things_allocator\" START WITH {x.Start} INCREMENT BY {x.Increment} MINVALUE {x.Min} MAXVALUE {x.Max} CACHE 1 NO CYCLE), \"n\" integer NOT NULL DEFAULT {x.Default}, CONSTRAINT \"ck_things_n\" CHECK (\"n\">={x.Check}));";
            Require(review is not null&&review.Draft.Sql==sql&&review.ExpectedTarget.Fingerprint==catalog.Fingerprint,"fixed observed variant and exact expected catalog");
            Require(PostgreSqlAdapter.IsVerifiedWebCompoundVariant(observed)&&
                !PostgreSqlAdapter.IsVerifiedWebCompoundVariant(observed with{DefaultLiteral=x.Default+1})&&
                !PostgreSqlAdapter.IsVerifiedWebCompoundVariant(observed with{CheckMinimum=x.Check+1})&&
                !PostgreSqlAdapter.IsVerifiedWebCompoundVariant(observed with{Identity=observed.Identity with{Cache=2}})&&
                !PostgreSqlAdapter.IsVerifiedWebCompoundVariant(observed with{Identity=observed.Identity with{Increment=0}}),
                "Web evidence limited to the two exactly qualified variants");

            Require(PostgreSqlAdapter.BindCompoundCreateReview(comparison,observed,absent)?.Digest==review!.Digest&&review.Digest!=bound!.Digest,"variant digest binds SQL and metadata");
            var artifact="-- PostgreSQL compound identity commented export; use typed Apply only if the review is eligible.\n-- "+sql+"\n";
            var closedPlan=new ExportPlan(Engine.PostgreSql,review!.SourceFingerprint,review.TargetFingerprint,[Table.Id],[Table.Id],[],[],
                ["Scoped native catalog review SHA-256: "+review.Digest],
                [new(Table.Id,Table,ChangeAction.Add,[],[],"Independent compound PostgreSQL identity table (typed review)",null)],
                artifact,review.SourceEndpoint,review.TargetEndpoint,false,false);
            Require(PostgreSqlAdapter.MatchesClosedCompoundPlan(closedPlan,review)&&
                !PostgreSqlAdapter.MatchesClosedCompoundPlan(closedPlan with{Script=sql},review)&&
                !PostgreSqlAdapter.MatchesClosedCompoundPlan(closedPlan with{Warnings=[]},review)&&
                !PostgreSqlAdapter.MatchesClosedCompoundPlan(closedPlan with{DestructiveAllowed=true},review)&&
                !PostgreSqlAdapter.MatchesClosedCompoundPlan(closedPlan with{Included=[Table.Id,v.Id]},review)&&
                !PostgreSqlAdapter.MatchesClosedCompoundPlan(closedPlan with{TargetEndpoint=review.SourceEndpoint},review)&&
                PostgreSqlAdapter.GetClosedCompoundWriterVerification(closedPlan) is null,
                "exact commented artifact and digest required, reconstructed plans not admitted");
            var closedVerification=new PostgreSqlAdapter.ClosedCompoundWriterVerification(closedPlan,review);
            var delta=closedVerification.ExpectedDelta(comparison);
            Require(delta is not null&&delta.Expected.Length==9&&delta.Added.Length==5&&delta.Removed.IsEmpty&&
                delta.Expected.Any(o=>o.Key==Table)&&delta.Expected.Any(o=>o.Key==Sequence)&&
                closedVerification.ExpectedDelta(comparison with{Target=CatalogSnapshot.Create(Engine.PostgreSql,bc.Objects,bc.CoverageLimits.Append("wrong coverage"))}) is null&&
                PostgreSqlAdapter.PrepareCompoundWriterApply(closedPlan,comparison) is null&&closedVerification.PrepareExecution(comparison) is null,
                "exact pure catalog delta available; unregistered fabricated plan cannot prepare typed execution");
            Require(PostgreSqlAdapter.ClosedCompoundWriterVerification.SameCompoundLogicalShape(observed,observed)&&
                !PostgreSqlAdapter.ClosedCompoundWriterVerification.SameCompoundLogicalShape(observed,observed with{DefaultLiteral=x.Default+1})&&
                !PostgreSqlAdapter.ClosedCompoundWriterVerification.SameCompoundLogicalShape(observed,observed with{CheckMinimum=x.Check+1})&&
                !PostgreSqlAdapter.ClosedCompoundWriterVerification.SameCompoundLogicalShape(observed,observed with{Identity=observed.Identity with{Start=x.Start+1}}),
                "observed fresh logical graph must preserve exact identity, literal and CHECK");

            Require(PostgreSqlAdapter.BindCompoundCreateReview(comparison,observed with{DefaultLiteral=x.Default+1},absent) is null&&
                PostgreSqlAdapter.BindCompoundCreateReview(comparison,observed with{CheckMinimum=x.Check+1},absent) is null&&
                PostgreSqlAdapter.BindCompoundCreateReview(comparison,observed with{Identity=observed.Identity with{Increment=1}},absent) is null&&
                PostgreSqlAdapter.BindCompoundCreateReview(comparison,observed with{Graph=graph.Replace("check:0:table:2:n;","")},absent) is null,
                "different metadata or dependency graph refused");
        }
        Pass("two exact observed variants bind metadata, dependency graph, SQL and digest offline");
        Pass("closed writer observation rejects altered/nonbound artifacts and fresh graph changes");
        return 0;
    }
    private static bool SameLogicalShape(PostgreSqlAdapter.CompoundIdentityScope expected,PostgreSqlAdapter.CompoundIdentityScope actual)
       => actual.Identity.Table==expected.Identity.Table&&actual.Identity.Column==expected.Identity.Column&&actual.Identity.Sequence==expected.Identity.Sequence&&
          actual.Value==expected.Value&&actual.Check==expected.Check&&actual.ArrayName==expected.ArrayName&&actual.Graph==expected.Graph&&
          actual.Identity.TableOwner==expected.Identity.TableOwner&&actual.Identity.SequenceOwner==expected.Identity.SequenceOwner&&
          actual.Identity.Mode==expected.Identity.Mode&&actual.Identity.Start==expected.Identity.Start&&actual.Identity.Increment==expected.Identity.Increment&&
          actual.Identity.Min==expected.Identity.Min&&actual.Identity.Max==expected.Identity.Max&&actual.Identity.Cache==expected.Identity.Cache&&actual.Identity.Cycle==expected.Identity.Cycle;
    private static NpgsqlConnection OpenConnection(string variable,string user)
    {
        var raw=Environment.GetEnvironmentVariable(variable)??throw new InvalidOperationException("fixture endpoint missing");
        var b=new NpgsqlConnectionStringBuilder(raw);
        Require(b.Host=="127.0.0.1"&&b.Database=="dbcmp"&&b.Username==user&&b.Port>0,"disposable loopback endpoint required");
        return new NpgsqlConnection(b.ConnectionString);
    }
    private static async Task<NpgsqlTransaction> ReadTx(NpgsqlConnection db,CancellationToken token,bool writer=false)
    {
        var tx=await db.BeginTransactionAsync(writer?IsolationLevel.Serializable:IsolationLevel.RepeatableRead,token);
        await using var q=new NpgsqlCommand((writer?"":"SET TRANSACTION READ ONLY; ")+"SET LOCAL search_path=pg_catalog; SET LOCAL standard_conforming_strings=on;",db,tx);
        await q.ExecuteNonQueryAsync(token);return tx;
    }
    private static async Task RequireMarker(NpgsqlConnection db,NpgsqlTransaction tx,string marker,CancellationToken token)
    {
        await using var q=new NpgsqlCommand("SELECT marker FROM public.bg_compound_marker",db,tx);
        await using var r=await q.ExecuteReaderAsync(token);
        Require(await r.ReadAsync(token)&&r.GetString(0)==marker&&!await r.ReadAsync(token),"disposable nonce mismatch");
    }
    internal static async Task<int> ReviewOnly()
    {
        try{
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_COMPOUND_REVIEW_ONLY")=="1"&&!PostgreSqlAdapter.CompoundIdentityCreateNativeGatePassed,"closed disposable review only");
            var nonce=Environment.GetEnvironmentVariable("DB_SECURITY_COMPOUND_NONCE")??"";
            Require(System.Text.RegularExpressions.Regex.IsMatch(nonce,"^[a-f0-9]{48}$"),"fixture marker required");
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(120));var ct=timeout.Token;
            await using var src=OpenConnection("DB_SECURITY_SOURCE","dbcmp_reader");
            await using var dst=OpenConnection("DB_SECURITY_TARGET","dbcmp_reader");
            await src.OpenAsync(ct);await dst.OpenAsync(ct);
            await using(var a=await ReadTx(src,ct)){await RequireMarker(src,a,nonce+":source",ct);await a.CommitAsync(ct);}
            await using(var b=await ReadTx(dst,ct)){await RequireMarker(dst,b,nonce+":target",ct);await b.CommitAsync(ct);}
            var source=new Endpoint(Engine.PostgreSql,Environment.GetEnvironmentVariable("DB_SECURITY_SOURCE")!,true);
            var target=new Endpoint(Engine.PostgreSql,Environment.GetEnvironmentVariable("DB_SECURITY_TARGET")!,true);
            // Normal comparison remains unselected. This is read-only research.
            var adapter=new PostgreSqlAdapter();
            var report=await adapter.CompareAsync(source,target,ct);
            var diff=report.Differences.SingleOrDefault(x=>x.Id==Table.Id);
            Require(diff is {Action:ChangeAction.Add,ExportSupported:false},"product compound route must remain unavailable");
            Pass("normal comparison leaves compound table unselectable");
            var review=await PostgreSqlAdapter.CaptureClosedCompoundCreateReview(report,source,target,Table,ct);
            Require(review is not null,"closed complete catalog review unavailable");
            Require(review!.ExpectedTarget.Fingerprint==report.SourceFingerprint,"expected catalog does not equal independent equivalent source reference");
            Pass("closed review exact expected catalog fingerprint matches equivalent native reference");
            var fresh=await adapter.CompareAsync(source,target,ct);
            var again=await PostgreSqlAdapter.CaptureClosedCompoundCreateReview(fresh,source,target,Table,ct);
            Require(again is not null&&again.Digest==review.Digest&&fresh.TargetFingerprint==report.TargetFingerprint&&fresh.SourceFingerprint==report.SourceFingerprint,"read-only review evidence differs");
            Pass("fresh closed review forms identical digest, source and target catalogs unchanged");
            return 0;
        }catch(Exception e){Console.Error.WriteLine("Closed compound review stopped: "+(e is FixtureFailure?e.Message:e.GetType().Name));return 1;}
    }
    // Read-only observation of one pre-provisioned disposable case per run.
    internal static async Task<int> ReviewVariantsOnly()
    {
        try {
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_COMPOUND_VARIANT_REVIEW_ONLY")=="1"&&!PostgreSqlAdapter.CompoundIdentityCreateNativeGatePassed,"closed review only");
            var variant=Environment.GetEnvironmentVariable("DB_SECURITY_COMPOUND_CASE");
            Require(variant is "always10" or "bydefault9","exact case required");
            var nonce=Environment.GetEnvironmentVariable("DB_SECURITY_COMPOUND_NONCE")??"";
            Require(System.Text.RegularExpressions.Regex.IsMatch(nonce,"^[a-f0-9]{48}$"),"fixture marker required");
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(120));var ct=timeout.Token;
            await using var a=OpenConnection("DB_SECURITY_SOURCE","dbcmp_reader");await using var b=OpenConnection("DB_SECURITY_TARGET","dbcmp_reader");
            await a.OpenAsync(ct);await b.OpenAsync(ct);
            await using(var tx=await ReadTx(a,ct)){await RequireMarker(a,tx,nonce+":source",ct);await tx.CommitAsync(ct);}
            await using(var tx=await ReadTx(b,ct)){await RequireMarker(b,tx,nonce+":target",ct);await tx.CommitAsync(ct);}
            var source=new Endpoint(Engine.PostgreSql,Environment.GetEnvironmentVariable("DB_SECURITY_SOURCE")!,true);
            var target=new Endpoint(Engine.PostgreSql,Environment.GetEnvironmentVariable("DB_SECURITY_TARGET")!,true);
            var adapter=new PostgreSqlAdapter();var report=await adapter.CompareAsync(source,target,ct);
            Require(report.Differences.SingleOrDefault(x=>x.Id==Table.Id) is {Action:ChangeAction.Add,ExportSupported:true},"exact ordinary compound review selectable");
            var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[Table.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
            var exported=await adapter.ExportAsync(source,target,request,ct);
            Require(PostgreSqlAdapter.IsCompoundManualReview(exported)&&exported.Script.StartsWith("-- PostgreSQL compound identity review only",StringComparison.Ordinal)&&
                exported.Script.Split('\n',StringSplitOptions.RemoveEmptyEntries).All(l=>l.StartsWith("--",StringComparison.Ordinal))&&
                !PostgreSqlAdapter.CompoundIdentityCreateNativeGatePassed,"actual normal artifact must be commented, gate closed");
            Pass("variant normal comparison and commented export review; Apply remains unavailable");
            var review=await PostgreSqlAdapter.CaptureClosedCompoundCreateReview(report,source,target,Table,ct);
            Require(review is not null&&review.ExpectedTarget.Fingerprint==report.SourceFingerprint,"exact closed expected catalog required");
            var o=review!.Source.Identity;var s=review.Source;
            Require(variant=="always10" ? o.Mode=="a"&&o.Start==10&&o.Increment==2&&o.Min==1&&o.Max==100&&s.DefaultLiteral==7&&s.CheckMinimum==0 :
                o.Mode=="d"&&o.Start==9&&o.Increment==-2&&o.Min==1&&o.Max==99&&s.DefaultLiteral==5&&s.CheckMinimum==2,"observed variant differs");
            var mode=variant=="always10"?"ALWAYS":"BY DEFAULT";
            var sql=$"CREATE TABLE \"bg_id_scope\".\"things\" (\"id\" integer GENERATED {mode} AS IDENTITY (SEQUENCE NAME \"bg_id_scope\".\"things_allocator\" START WITH {o.Start} INCREMENT BY {o.Increment} MINVALUE {o.Min} MAXVALUE {o.Max} CACHE 1 NO CYCLE), \"n\" integer NOT NULL DEFAULT {s.DefaultLiteral}, CONSTRAINT \"ck_things_n\" CHECK (\"n\">={s.CheckMinimum}));";
            Require(review.Draft.Sql==sql,"typed review SQL differs");
            Pass("variant catalog, AST, dependencies and exact review SQL observed");
            var fresh=await adapter.CompareAsync(source,target,ct);var again=await PostgreSqlAdapter.CaptureClosedCompoundCreateReview(fresh,source,target,Table,ct);
            Require(again is not null&&again.Digest==review.Digest&&fresh.SourceFingerprint==report.SourceFingerprint&&fresh.TargetFingerprint==report.TargetFingerprint,"read-only review changed");
            Pass("variant repeated digest and both catalogs match");
            return 0;
        } catch(Exception e){Console.Error.WriteLine("Closed variant review stopped: "+(e is FixtureFailure?e.Message:e is PlanBlockedException pb?pb.Code:e.GetType().Name));return 1;}
    }
    // This selector runs only on an explicitly marked disposable fixture.
    // Fixed DDL is test-owned; it is never read or dispatched from an ExportPlan.
    internal static async Task<int> WriterRollbackVariants()
    {
        try {
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&
                Environment.GetEnvironmentVariable("BLUEGATE_PG_COMPOUND_WRITER_ROLLBACK_ONLY")=="1"&&
                !PostgreSqlAdapter.CompoundIdentityCreateNativeGatePassed,"closed disposable rollback fixture required");
            var variant=Environment.GetEnvironmentVariable("DB_SECURITY_COMPOUND_CASE");
            var sql=variant switch {
                "always10"=>"CREATE TABLE \"bg_id_scope\".\"things\" (\"id\" integer GENERATED ALWAYS AS IDENTITY (SEQUENCE NAME \"bg_id_scope\".\"things_allocator\" START WITH 10 INCREMENT BY 2 MINVALUE 1 MAXVALUE 100 CACHE 1 NO CYCLE), \"n\" integer NOT NULL DEFAULT 7, CONSTRAINT \"ck_things_n\" CHECK (\"n\">=0));",
                "bydefault9"=>"CREATE TABLE \"bg_id_scope\".\"things\" (\"id\" integer GENERATED BY DEFAULT AS IDENTITY (SEQUENCE NAME \"bg_id_scope\".\"things_allocator\" START WITH 9 INCREMENT BY -2 MINVALUE 1 MAXVALUE 99 CACHE 1 NO CYCLE), \"n\" integer NOT NULL DEFAULT 5, CONSTRAINT \"ck_things_n\" CHECK (\"n\">=2));",
                _=>throw new FixtureFailure("exact fixture variant required")};
            var nonce=Environment.GetEnvironmentVariable("DB_SECURITY_COMPOUND_NONCE")??"";
            Require(System.Text.RegularExpressions.Regex.IsMatch(nonce,"^[a-f0-9]{48}$"),"fixture marker required");
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(180));var ct=timeout.Token;
            await using var a=OpenConnection("DB_SECURITY_SOURCE","dbcmp_reader");
            await using var b=OpenConnection("DB_SECURITY_TARGET","dbcmp_reader");
            await using var writer=OpenConnection("DB_SECURITY_WRITER","dbcmp_writer");
            await a.OpenAsync(ct);await b.OpenAsync(ct);await writer.OpenAsync(ct);
            await using(var sa=await ReadTx(a,ct)){await RequireMarker(a,sa,nonce+":source",ct);await sa.CommitAsync(ct);}
            await using(var sb=await ReadTx(b,ct)){await RequireMarker(b,sb,nonce+":target",ct);await sb.CommitAsync(ct);}
            var source=new Endpoint(Engine.PostgreSql,Environment.GetEnvironmentVariable("DB_SECURITY_SOURCE")!,true);
            var target=new Endpoint(Engine.PostgreSql,Environment.GetEnvironmentVariable("DB_SECURITY_TARGET")!,true);
            var adapter=new PostgreSqlAdapter();var report=await adapter.CompareAsync(source,target,ct);
            var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[Table.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
            var plan=await adapter.ExportAsync(source,target,request,ct);
            var proof=PostgreSqlAdapter.GetClosedCompoundWriterVerification(plan);
            Require(proof is not null&&PostgreSqlAdapter.IsCompoundManualReview(plan)&&
                plan.Script=="-- PostgreSQL compound identity commented export; use typed Apply only if the review is eligible.\n-- "+sql+"\n"&&
                PostgreSqlAdapter.GetClosedCompoundWriterVerification(plan with{}) is null,
                "exact normal commented plan and nontransferable verification required");
            Pass("exact normal review is bound; copied plan refused");
            async Task<bool> CommitRead()
            {
                await using var sa=await ReadTx(a,ct);await using var sb=await ReadTx(b,ct);
                await RequireMarker(a,sa,nonce+":source",ct);await RequireMarker(b,sb,nonce+":target",ct);
                var ok=await proof!.VerifyCommitted(a,sa,b,sb,ct);
                await sa.CommitAsync(ct);await sb.CommitAsync(ct);return ok;
            }
            Require(await CommitRead(),"independent committed baseline changed");
            Pass("independent source/target committed catalog, identity and absence");
            await using(var wt=await ReadTx(writer,ct,true))
            {
                await RequireMarker(writer,wt,nonce+":target",ct);
                Require(await proof!.VerifyWriterBefore(writer,wt,ct),"writer baseline refused");
                Pass("ordinary owner and serializable writer catalog and physical namespace absence");
                try {
                    // Exact fixed fixture SQL; no data sent from source and no product writer.
                    await using(var create=new NpgsqlCommand(sql,writer,wt)){await create.ExecuteNonQueryAsync(ct);}
                    Require(await proof.VerifyWriterAfter(writer,wt,ct),"writer postcondition refused");
                    Pass("expected whole catalog, complete native graph, empty rows and initial uncalled allocator");
                    Require(await CommitRead(),"committed scope changed during uncommitted fixture");
                    Pass("independent committed source and target still unchanged before rollback");
                } finally { await wt.RollbackAsync(CancellationToken.None); }
            }
            Require(await CommitRead(),"rollback did not restore exact observed committed scope");
            Pass("rollback restored catalog and namespace absence");
            Require(!PostgreSqlAdapter.CompoundIdentityCreateNativeGatePassed,"compound gate changed");
            return 0;
        } catch(Exception e){Console.Error.WriteLine("Compound writer rollback fixture stopped: "+(e is FixtureFailure?e.Message:e is PlanBlockedException pb?pb.Code:e.GetType().Name));return 1;}
    }

    internal static async Task<int> Run()
    {
        try{
            Require(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_PG_COMPOUND_TYPED_NATIVE_ONLY")=="1"&&!PostgreSqlAdapter.CompoundIdentityCreateNativeGatePassed,"closed disposable test only");
            var nonce=Environment.GetEnvironmentVariable("DB_SECURITY_COMPOUND_NONCE")??"";
            Require(System.Text.RegularExpressions.Regex.IsMatch(nonce,"^[a-f0-9]{48}$"),"fixture marker required");
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(120));var ct=timeout.Token;
            await using var src=OpenConnection("DB_SECURITY_SOURCE","dbcmp_reader");
            await using var dst=OpenConnection("DB_SECURITY_TARGET","dbcmp_reader");
            await using var wr=OpenConnection("DB_SECURITY_WRITER","dbcmp_writer");
            await src.OpenAsync(ct);await dst.OpenAsync(ct);await wr.OpenAsync(ct);
            PostgreSqlAdapter.CompoundIdentityScope? source;PostgreSqlAdapter.IdentityAbsent? target;
            await using(var a=await ReadTx(src,ct)){
                await RequireMarker(src,a,nonce+":source",ct);source=await PostgreSqlAdapter.ReadCompoundIdentityScope(src,a,Table,ct);await a.CommitAsync(ct);}
            await using(var b=await ReadTx(dst,ct)){
                await RequireMarker(dst,b,nonce+":target",ct);target=await PostgreSqlAdapter.ReadIdentityAbsent(dst,b,Table,Sequence,ct);await b.CommitAsync(ct);}
            Require(source is not null&&target is not null,"complete compound source graph or destination absence missing");
            Require(source!.Identity.Mode=="a"&&source.Identity.Start==1&&source.Identity.Increment==1&&source.Identity.Min==1&&source.Identity.Max==2147483647&&source.DefaultLiteral==7&&source.CheckMinimum==0,"historical native lab case only");
            var draft=PostgreSqlAdapter.PrepareCompoundIdentityDraft(source!,target!);
            Require(draft is not null&&draft.Table==Table&&draft.Sequence==Sequence&&draft.Identity.Name=="id"&&draft.Value.Name=="n"&&draft.Check.Name=="ck_things_n","fixed compound scope not admitted");
            Pass("complete native graph and exact absence typed draft");
            foreach(var commit in new[]{false,true}){
                await using(var s=await ReadTx(src,ct)){
                    await RequireMarker(src,s,nonce+":source",ct);
                    Require(await PostgreSqlAdapter.ReadCompoundIdentityScope(src,s,Table,ct)==source,"source scope changed");await s.CommitAsync(ct);}
                await using(var w=await ReadTx(wr,ct,true)){
                    await RequireMarker(wr,w,nonce+":target",ct);
                    await using(var owner=new NpgsqlCommand("SELECT session_user=current_user AND current_user=@owner AND has_schema_privilege(@schema,'CREATE') AND has_schema_privilege(@schema,'USAGE') AND NOT (SELECT rolsuper FROM pg_roles WHERE rolname=current_user)",wr,w)){
                        owner.Parameters.AddWithValue("owner",draft!.Owner);owner.Parameters.AddWithValue("schema",Table.Schema);
                        Require(await owner.ExecuteScalarAsync(ct) is true,"ordinary native owner required");}
                    Require(await PostgreSqlAdapter.ReadIdentityAbsent(wr,w,Table,Sequence,ct)==target,"native writer absence changed");
                    // Closed test only: the generated fixed table DDL, no arbitrary text.
                    await using(var create=new NpgsqlCommand(draft!.Sql,wr,w))await create.ExecuteNonQueryAsync(ct);
                    var fresh=await PostgreSqlAdapter.ReadCompoundIdentityScope(wr,w,Table,ct);
                    Require(fresh is not null&&fresh.Environment==target!.Environment&&SameLogicalShape(source!,fresh),"native graph postcondition differs");
                    await using(var rows=new NpgsqlCommand("SELECT (SELECT count(*)=0 FROM bg_id_scope.things) AND last_value=1 AND NOT is_called FROM bg_id_scope.things_allocator",wr,w))
                        Require(await rows.ExecuteScalarAsync(ct) is true,"empty table/uncalled allocator required");
                    Pass(commit?"commit candidate postconditions":"rollback candidate postconditions");
                    if(commit)await w.CommitAsync(CancellationToken.None);else await w.RollbackAsync(CancellationToken.None);
                }
                await using(var b=await ReadTx(dst,ct)){
                    if(!commit)Require(await PostgreSqlAdapter.ReadIdentityAbsent(dst,b,Table,Sequence,ct)==target,"rollback changed destination absence");
                    else {
                        var after=await PostgreSqlAdapter.ReadCompoundIdentityScope(dst,b,Table,ct);
                        Require(after is not null&&SameLogicalShape(source!,after)&&after.Environment==target!.Environment,"independent native postcommit graph differs");
                    }
                    await b.CommitAsync(ct);
                }
                Pass(commit?"independent native committed graph":"independent native rollback absence");
            }
            return 0;
        }catch(Exception e){Console.Error.WriteLine("Compound native fixture stopped: "+(e is FixtureFailure?e.Message:e.GetType().Name));return 1;}
    }
}
