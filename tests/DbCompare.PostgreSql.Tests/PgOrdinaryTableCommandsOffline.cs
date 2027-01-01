using System.Collections.Immutable;
using DbCompare.Core;
using C=DbCompare.PostgreSql.PostgreSqlAdapter.OrdinaryTableComponents;
using B=DbCompare.PostgreSql.PostgreSqlAdapter.OrdinaryTableCommands;

internal static class PgOrdinaryTableCommandsOffline
{
    internal static int Run()
    {
        var passed=0;void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);passed++;Console.WriteLine("PASS PG ordinary command: "+label);}
        var schema=new ObjectKey(ObjectKind.Schema,"lab","lab");var t=new ObjectKey(ObjectKind.Table,"lab","t");
        ObjectKey K(ObjectKind kind,string n)=>new(kind,"lab",n,"t");
        ObjectKey P(ObjectKey k)=>new(ObjectKind.Permission,k.Schema,k.Kind+":"+k.Name,k.Parent);
        var a=K(ObjectKind.Column,"id");var b=K(ObjectKind.Column,"n");var c=K(ObjectKind.Column,"q");
        var ck=K(ObjectKind.Constraint,"ck_n");var pk=K(ObjectKind.Constraint,"pk_t");var uq=K(ObjectKind.Constraint,"uq_n");
        var ix=K(ObjectKind.Index,"ix_q");var seq=new ObjectKey(ObjectKind.Sequence,"lab","alloc");
        var config=new OrdinaryTableIdentity(OrdinaryIdentityMode.PostgreSqlByDefault,9,-1,1,99,2,false,seq);
        var s=new OrdinaryTableSpec(Engine.PostgreSql,t,[new(a,1,OrdinaryIntegerType.Int,false,config),
            new(b,2,OrdinaryIntegerType.Int,false,Default:new(null,7)),new(c,3,OrdinaryIntegerType.Int,true)],
            [new(pk,true,[a.Id]),new(uq,false,[b.Id])],[new(ix,[c.Id])],[new(ck,b.Id,OrdinaryIntegerComparison.GreaterOrEqual,0)]);
        string J(object o)=>ModelJson.Serialize(o);string H(string text)=>ModelJson.Hash(text);
        CatalogObject Row(ObjectKey k,object definition,bool supported,params string[] deps)=>new(k,J(definition),supported,supported?null:"native",deps.ToImmutableArray());
        var tn=new ObjectKey(ObjectKind.Permission,"(engine)","PostgreSQL type namespaces");var rn=new ObjectKey(ObjectKind.Permission,"(engine)","PostgreSQL relation namespaces");
        var ip=new ObjectKey(ObjectKind.Permission,"(engine)","PostgreSQL ordinary index evidence");
        object Type(string n)=>new{Schema="lab",Name=n};object Rel(string n,string k)=>new{Schema="lab",Name=n,Kind=k};
        object Ix(string n,string key,bool standalone)=>new{Schema="lab",Table="t",Name=n,Owner="lab_owner",Keys=new[]{key},Ordinary=standalone};
        CatalogObject Permission(ObjectKey k,string kind)=>Row(P(k),new{Kind=kind,Owner="lab_owner",Acl=(string?)null},false,k.Id);
        var common=new[]{Row(schema,new{},true),Permission(schema,"Schema")};
        var members=OrdinaryTableContract.Members(s);
        var additions=new List<CatalogObject>{
            Row(t,new{Kind="r",Persistence="p",Partition=false,Rls=false,ForceRls=false,Options=(string?)null,PartitionKey=(string?)null,PartitionBound=(string?)null,AccessMethod="heap",Tablespace=(string?)null,ReplicaIdentity="d",Inheritance=false},true,schema.Id),
            Row(seq,new{Type="integer",Start=9,Increment=-1,Min=1,Max=99,Cache=2,Cycle=false,Owned=true},false,schema.Id),
            Permission(t,"Table"),Permission(seq,"Sequence")};
        additions.AddRange(members.Where(m=>m.Key!=schema&&m.Key!=t).Select(m=>Row(m.Key,m.Key==ck?(object)new{Type="c",Sql="CHECK (n >= 0)",Valid=true,RiTriggers=(string?)null}:new{},m.Key!=a,m.Dependencies.ToArray())));
        var sourceRows=common.Concat(additions).Concat([
            Row(tn,new{Names=new[]{Type("_t"),Type("t")}},false),
            Row(rn,new{Observed=true,Names=new[]{Rel("alloc","S"),Rel("ix_q","i"),Rel("pk_t","i"),Rel("t","r"),Rel("uq_n","i")}},false),
            Row(ip,new{Observed=true,DefaultTablespace=true,Indexes=new[]{Ix("ix_q","q",true),Ix("pk_t","id",false),Ix("uq_n","n",false)}},false)]);
        var targetRows=common.Concat([Row(tn,new{Names=Array.Empty<object>()},false),Row(rn,new{Observed=true,Names=Array.Empty<object>()},false),
            Row(ip,new{Observed=true,DefaultTablespace=true,Indexes=Array.Empty<object>()},false)]);
        string[] env=["PostgreSQL 17 CHECK metadata observed","PostgreSQL 17 independent direct view metadata observed","PostgreSQL 17 independent UNIQUE metadata observed","PostgreSQL 17 independent DEFAULT metadata observed"];
        var markers=new[]{"PostgreSQL direct view base type context: "+t.Id,"PostgreSQL UNIQUE table outbound context: "+t.Id,
            "PostgreSQL independent CHECK proof: "+J(new{Id=ck.Id,Column="n",CanonicalColumn="n",Literal=0}),
            "PostgreSQL independent integer DEFAULT proof: "+J(new{Id=b.Id,Literal=7})};
        var source=CatalogSnapshot.Create(Engine.PostgreSql,sourceRows,env.Concat(markers));var target=CatalogSnapshot.Create(Engine.PostgreSql,targetRows,env);
        var diffs=additions.Select(o=>new Difference(o.Id,o.Key,ChangeAction.Add,o.Definition,null,o.Supported,o.UnsupportedReason,o.Dependencies,[])).ToImmutableArray();
        var report=new ComparisonReport(Engine.PostgreSql,source,target,diffs,[],SourceEndpoint:new("src","db"),TargetEndpoint:new("dst","db"));
        var review=OrdinaryTableScopeReview.Bind(report,new(source.Fingerprint,target.Fingerprint,[t.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint),s);
        // Normal UI promotion changes Difference metadata, which is
        // deliberately in the raw scoped-review digest. Revalidate native
        // evidence using retained original report, not its display row.
        var selected=report.Differences.Single(d=>d.Id==t.Id);
        var displayed=selected with{SourceDefinition="-- reviewed typed CREATE",Dependencies=[],Risks=[Risk.Locking,Risk.Dependency,Risk.Security,Risk.Unknown],
            SelectionGranularity="Independent variable PostgreSQL compound identity table (typed review)"};
        var promoted=report with{Differences=report.Differences.Select(d=>d.Id==t.Id?displayed:d).ToImmutableArray()};
        var selection=new SelectionRequest(source.Fingerprint,target.Fingerprint,[t.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
        Check(OrdinaryTableScopeReview.Bind(promoted,selection,s).ReviewSha256!=review.ReviewSha256&&
            OrdinaryTableScopeReview.Bind(report,selection,s).ReviewSha256==review.ReviewSha256,"retained raw comparison revalidates exact hash despite UI presentation changes");
        Check(DbCompare.PostgreSql.PostgreSqlAdapter.MatchesVariablePresentation(report,promoted,displayed),"only exact provider-promoted presentation matches retained raw comparison");
        Check(!DbCompare.PostgreSql.PostgreSqlAdapter.MatchesVariablePresentation(report,
            promoted with{Differences=promoted.Differences.Select(d=>d.Id==t.Id?d with{SourceDefinition="-- forged"}:d).ToImmutableArray()},displayed)&&
            !DbCompare.PostgreSql.PostgreSqlAdapter.MatchesVariablePresentation(report,
                promoted with{Differences=promoted.Differences.Select(d=>d.Id==ck.Id?d with{Risks=[Risk.PossibleDataLoss]}:d).ToImmutableArray()},displayed)&&
            !DbCompare.PostgreSql.PostgreSqlAdapter.MatchesVariablePresentation(report,promoted with{TargetEndpoint=new("other","db")},displayed),
            "forged presentation, unselected differences and endpoint cannot bypass raw binding");
        var binding=new C.Binding(OrdinaryTableContract.Digest(s),source.Fingerprint,101,
            [new(b,2,7,101,201,"{CONST :location 9}",H("d"))],
            [new(ck,b,2,">=",0,101,301,"{OPEXPR :location 2}",H("ck"))],
            [new(pk,a,1,"p",101,302,401,"CREATE UNIQUE INDEX pk_t ON lab.t USING btree (id)","PRIMARY KEY (id)",H("pk")),
            new(uq,b,2,"u",101,303,402,"CREATE UNIQUE INDEX uq_n ON lab.t USING btree (n)","UNIQUE (n)",H("uq"))],
            [new(ix,c,3,101,403,"CREATE INDEX ix_q ON lab.t USING btree (q)",H("ix"))],H("b"));
        var witness=new B.IdentityWitness(101,102,a,seq,config,"lab_owner",true,H("native"));
        var draft=B.Prepare(s,review,binding,witness);
        Check(draft is {CanApply:false}&&draft.Statements.Length==2&&draft.Statements[0].Contains("GENERATED BY DEFAULT AS IDENTITY (SEQUENCE NAME \"lab\".\"alloc\" START WITH 9 INCREMENT BY -1 MINVALUE 1 MAXVALUE 99 CACHE 2 NO CYCLE)")&&
            draft.Statements[0].Contains("\"n\" integer NOT NULL DEFAULT 7")&&draft.Statements[0].Contains("CONSTRAINT \"ck_n\" CHECK (\"n\" >= 0)")&&
            draft.Statements[0].Contains("CONSTRAINT \"pk_t\" PRIMARY KEY (\"id\")")&&draft.Statements[0].Contains("CONSTRAINT \"uq_n\" UNIQUE (\"n\")")&&
            draft.Statements[1]=="CREATE INDEX \"ix_q\" ON \"lab\".\"t\" USING btree (\"q\");","typed atomic CREATE TABLE and independent index only");
        Check(B.Prepare(s,review,binding,witness with{InternalOwnershipProved=false}) is null,"owned sequence witness mandatory");
        Check(B.Prepare(s,review,binding,witness with{SequenceOid=401}) is null,"physical key index and sequence cannot alias");
        Check(B.Prepare(s,review with{AtomicComponents=review.AtomicComponents.RemoveAt(0)},binding,witness) is null,"partial atomic inventory rejected");
        Check(B.Prepare(s,review,binding with{Keys=binding.Keys.RemoveAt(0)},witness) is null,"partial component inventory rejected");
        Check(B.Prepare(s,review,binding with{Defaults=[binding.Defaults[0] with{Literal=8}]},witness) is null,"default mismatch rejected");
        Check(B.Prepare(s,review with{SourceFingerprint=H("other")},binding,witness) is null,"source drift rejected");
        var altered=binding with{Defaults=[binding.Defaults[0] with{RawTree="{CONST :location -1}"}],Checks=[binding.Checks[0] with{RawTree="{OPEXPR :location 999}"}]};
        Check(B.Projection(s,altered,witness)==draft!.ProjectionSha256,"parser locations normalized independently of raw evidence hash");
        Check(B.Projection(s,binding with{Indexes=[binding.Indexes[0] with{NativeIndex="different"}]},witness)!=draft!.ProjectionSha256,"native index deparser drift visible");
        var expected=B.ExpectedTarget(report,s,review,binding,witness,"_t");
        Check(expected is not null&&expected.Fingerprint==source.Fingerprint,"expected target adds only selected exact source objects and provider namespace/proof inventories");
        Check(B.ExpectedTarget(report,s,review,binding,witness,"_other") is null,"wrong independently observed array name rejected");
        var moved=s with{Columns=[s.Columns[0] with{Ordinal=2},s.Columns[1] with{Ordinal=1},s.Columns[2]]};
        var movedReview=OrdinaryTableScopeReview.Bind(report,new(source.Fingerprint,target.Fingerprint,[t.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint),moved);
        var movedBinding=binding with{SpecSha256=OrdinaryTableContract.Digest(moved),Defaults=[binding.Defaults[0] with{Position=1}],
            Checks=[binding.Checks[0] with{Position=1}],Keys=binding.Keys.Select(k=>k with{Position=k.Column==a?2:1}).ToImmutableArray()};
        Check(B.Prepare(moved,movedReview,movedBinding,witness)?.Statements[0].StartsWith("CREATE TABLE \"lab\".\"t\" (\"n\" integer NOT NULL DEFAULT 7, \"id\" integer GENERATED",StringComparison.Ordinal)==true,
            "identity may appear after another column; declared order retained");
        Console.WriteLine("PG ordinary command checks: "+passed);return 0;
    }
}
