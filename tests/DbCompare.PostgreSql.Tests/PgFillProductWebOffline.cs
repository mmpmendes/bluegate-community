using System.Collections.Immutable;
using DbCompare.Core;
using L=DbCompare.PostgreSql.PostgreSqlBroadDefaultLiteral;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgFillProductWebOffline
{
    internal static void Run()
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
        var table=new ObjectKey(ObjectKind.Table,"bg","t");
        CatalogObject Col(string name,int pos,string type,string storage,bool notNull,string? literal=null)=>new(new(ObjectKind.Column,"bg",name,"t"),
            ModelJson.Serialize(new{Position=pos,Type=type,TypeSchema="pg_catalog",NotNull=notNull,Default=literal,Identity="",Generated="",CollationSchema=(string?)null,
                Collation=(string?)null,OwnedSequence=false,Storage=storage,TypeStorage=storage,Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0}),true,null,[table.Id]);
        var se=new EndpointIdentity("source","dbcmp");var te=new EndpointIdentity("target","dbcmp");
        foreach(var(type,storage,literal,broad) in new[]{("integer","p","0",false),("integer","p","'-7'::integer",false),("boolean","p","true",true),
            ("text","x","'current'::text",true),("numeric","m","7.125",true),("bytea","x","'\\x1234'::bytea",true),("date","p","'2024-01-01'::date",true)})
        {
            var id=Col("id",1,"integer","p",true);var a=Col("payload",2,type,storage,true,literal);var b=Col("payload",2,type,storage,false,literal);
            var left=CatalogSnapshot.Create(Engine.PostgreSql,[id,a],[]);var right=CatalogSnapshot.Create(Engine.PostgreSql,[id,b],[]);
            var d=new Difference(a.Id,a.Key,ChangeAction.Change,a.Definition,b.Definition,true,null,[table.Id],[Risk.Locking]);
            var r=new ComparisonReport(Engine.PostgreSql,left,right,[d],[],SourceEndpoint:se,TargetEndpoint:te);
            var req=new SelectionRequest(left.Fingerprint,right.Fingerprint,[a.Id],false,false,se,te);
            Check(A.FillProductCandidate(r,d)==broad,"new typed fill family "+type+" "+literal);
            var p=Planning.CreatePlan(r,req,[a.Id],"-- generic",[]);
            var detached=p with{Changes=p.Changes.Select(c=>c with{SelectionGranularity="Independent PostgreSQL existing DEFAULT NULL fill (typed review)"}).ToImmutableArray()};
            Check(A.RecognizedFillProductSelection(p,r)&&A.IsFillProductReview(detached)&&A.PrepareFillProductWebExecution(detached,r) is null,"detached fill refused "+type);
            try{A.Plan(r,req);throw new Exception("generic fill accepted");}catch(PlanBlockedException e){Check(e.Code=="pg_fill_product_review","generic fill refused "+type);}
            Check(A.FillProductCandidate(r,d with{TargetDefinition=Col("payload",2,type,storage,false,null).Definition}) is null,"missing/different DEFAULT refused "+type);
        }
        var fid=Col("id",1,"integer","p",true);var ca=Col("payload",2,"character(4)","x",true,"'é   '::character(4)");var cb=Col("payload",2,"character(4)","x",false,"'é   '::character(4)");
        var ct=CatalogSnapshot.Create(Engine.PostgreSql,[fid,ca],[]);var dt=CatalogSnapshot.Create(Engine.PostgreSql,[fid,cb],[]);
        var cd=new Difference(ca.Id,ca.Key,ChangeAction.Change,ca.Definition,cb.Definition,true,null,[table.Id],[Risk.Locking]);
        var cr=new ComparisonReport(Engine.PostgreSql,ct,dt,[cd],[],SourceEndpoint:se,TargetEndpoint:te);
        Check(A.BoundedCharacterWebKeys(cr,[ca.Id],true).SetEquals([ca.Key])&&A.BoundedCharacterWebKeys(cr,[ca.Id],false).IsEmpty&&
            A.BoundedCharacterWebKeys(cr,[ca.Id,ca.Id],true).IsEmpty,"bounded existing fill scope only selected proven typmod and exact distinct effects");
        var nn=new L.NativeDefault(1,"native","display","abcd",ModelJson.Hash("default"),ModelJson.Hash("pinned"));
        var vv=new L.Literal(new(Engine.PostgreSql,NativeScalarKind.Char,Length:4),"literal","abcd",ModelJson.Hash("literal"));
        var bb=new L.BoundDefault(nn,vv,ModelJson.Hash("bound"));
        Check(A.BoundedCharacterExistingFillWebQualified&&A.BoundedCharacterWebEvidenceAllowed(cr,[ca.Id],true,[(ca.Key,bb)])&&
            !A.BoundedCharacterWebEvidenceAllowed(cr,[ca.Id,ca.Id],true,[(ca.Key,bb)])&&
            !A.BoundedCharacterWebEvidenceAllowed(cr,[ca.Id],false,[(ca.Key,bb)])&&
            A.BoundedCharacterWebEvidenceAllowed(cr,[ca.Id],true,[(ca.Key,bb with{Native=nn with{BoundedCharacterCoercionEvidenceSha256=null}})]),"qualified bounded fill exact scope; duplicate/incorrect operation refused and singleton unaffected");
        var create=new A.FillSchemaAclGrant(10,10,10,"CREATE",false,"owner",true,false,false);
        var usage=create with{Privilege="USAGE"};var reader=new A.FillSchemaAclGrant(10,10,20,"USAGE",false,"reader",true,true,true);
        bool Profile(string principal,params A.FillSchemaAclGrant[] g)=>A.FillSchemaAclProfile(10,"owner",principal,g);
        Check(Profile("reader",create,usage,reader)&&Profile("owner",create,usage,reader),"fill-only explicit narrow owner plus ordinary reader schema USAGE profile");
        Check(!Profile("other",create,usage,reader)&&!Profile("reader",create,usage)&&!Profile("reader",create,usage,reader,reader with{Grantee=30,RoleName="other"}),"other principal, missing or additional grants rejected");
        Check(!Profile("reader",create,usage,reader with{Privilege="CREATE"})&&!Profile("reader",create,usage,reader with{Grantable=true})&&!Profile("reader",create,usage,reader with{Grantor=30})&&!Profile("reader",create,usage,reader with{Grantee=0,RoleName=null}),"CREATE, grant option, other grantor and PUBLIC rejected");
        Check(!Profile("reader",create,usage,reader with{OrdinaryLogin=false})&&!Profile("reader",create,usage,reader with{NotOwnerMember=false})&&!Profile("reader",create,usage,reader with{EffectiveUsageOnly=false}),"nonordinary/inherited owner/different effective schema privileges rejected");
        Check(A.NativeFillProductWebQualified&&A.BroadFillProductWebQualified,"native-proven fill families in isolated Web qualification candidate");
    }
}
