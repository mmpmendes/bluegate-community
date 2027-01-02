using System.Collections.Immutable;
using DbCompare.Core;
using R=DbCompare.PostgreSql.PostgreSqlCatalogTupleRevision;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;

internal static class PgNativeNullabilityOffline
{
    internal static int Run()
    {
        var passed=0;void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);passed++;Console.WriteLine("PASS PG native nullability: "+label);}
        string H(string s)=>ModelJson.Hash(s);
        var k=new ObjectKey(ObjectKind.Column,"lab","n","t");
        var locale=new N.Collation(100,"pg_catalog","default","d",-1,true,"UTF8","c","C.UTF-8","C.UTF-8",null,null,null,null,H("collation"));
        N.NativeType Small()=>new(21,"pg_catalog","int2",-1,"smallint",2,true,"p",0,0,null);
        N.NativeType Int()=>new(23,"pg_catalog","int4",-1,"integer",4,true,"p",0,0,null);
        N.NativeType Big()=>new(20,"pg_catalog","int8",-1,"bigint",8,true,"p",0,0,null);
        N.NativeType Bool()=>new(16,"pg_catalog","bool",-1,"boolean",1,true,"p",0,0,null);
        N.NativeType Uuid()=>new(2950,"pg_catalog","uuid",-1,"uuid",16,false,"p",0,0,null);
        N.NativeType Text()=>new(25,"pg_catalog","text",-1,"text",-1,false,"x",100,100,locale);
        N.NativeType Var(int? len)=>new(1043,"pg_catalog","varchar",len is int l?l+4:-1,len is int m?"character varying("+m+")":"character varying",-1,false,"x",100,100,locale);
        N.NativeType Char(int len)=>new(1042,"pg_catalog","bpchar",len+4,"character("+len+")",-1,false,"x",100,100,locale);
        N.Role Role(uint n,string name,bool login=true)=>new(n,name,login,false,false,false,false,false);
        N.Acl A(N.AclScope scope,uint oid,int ordinal,bool isNull,params N.Grant[] grants)=>new(scope,oid,ordinal,isNull,grants.ToImmutableArray(),H(scope+"-"+ordinal+"-"+isNull));
        var p=new N.Privileges(10,20,30,1,1,4,1,1,[Role(1,"owner"),Role(2,"reader"),Role(3,"writer"),Role(4,"dbowner",false)],[],
            [A(N.AclScope.Database,10,0,true),A(N.AclScope.Schema,20,0,false,new N.Grant(1,2,"USAGE",false)),
             A(N.AclScope.Table,30,0,false,new N.Grant(1,2,"SELECT",false),new N.Grant(1,0,"REFERENCES",false),new N.Grant(1,3,"UPDATE",true)),
             A(N.AclScope.Column,30,1,false,new N.Grant(1,2,"SELECT",false)),A(N.AclScope.Column,30,2,true)],
            true,true,true,true,true,true,H("roles"),H("defaults"),H("native acl"));
        var perm=N.PermissionDigest(p,2);Check(perm is not null,"direct ordinary owner with legitimate explicit schema/table/column/PUBLIC grants");
        N.Observation Obs(N.NativeType t,bool src,bool nullable)=>new(k,t,1,2,nullable,t.Storage,"",-1,null,true,0,false,"",false,false,false,
            H("unchanged default"),true,true,false,false,false,false,H("shape"),H("columnshape"),H("other raw"),
            src?H("source permission"):perm!,170012,src?101UL:102UL,10,20,30,40,50,H(src?"source raw":"target raw"),new R(100,1,2));
        N.Rows Rows(long nulls=0)=>new(30,50,7,nulls,H("all rows"),true,H("row evidence"));
        foreach(var type in new[]{Small(),Int(),Big(),Bool(),Uuid(),Text(),Var(40),Var(null),Char(10)})
        {
            var target=Obs(type,false,true);var source=Obs(type,true,false);
            Check(N.Describe(source,target,p,Rows()) is {Operation:N.Operation.TightenDirect,CanApply:false,RequiresDataMutation:false,RequiresNativeTrial:true},"direct compatible null tightening: "+type.FormatType);
            Check(N.Describe(source with{Nullable=true},target with{Nullable=false},p,Rows()) is {Operation:N.Operation.RelaxDirect,RequiresDataMutation:false},"direct relax: "+type.FormatType);
            Check(N.Describe(source,target,p,Rows(2)) is {Operation:N.Operation.RequiresSeparateFill,RequiresDataMutation:true,CanApply:false},"NULL data requires separate reviewed fill: "+type.FormatType);
        }
        var t=Obs(Int(),false,true);var s=Obs(Int(),true,false);var r=N.Describe(s,t,p,Rows())!;
        Check(N.Describe(s with{PrimaryKeyMember=true},t,p,Rows()) is null&&N.Describe(s with{Nullable=true},t with{Nullable=false,PrimaryKeyMember=true},p,Rows()) is null,
            "native primary-key nullability excluded, including DROP NOT NULL");
        Check(N.Describe(s,t with{IdentityMode="a"},p,Rows()) is null&&N.Describe(s with{IdentityMode="d"},t,p,Rows()) is null,"identity nullability cannot be relaxed or independently altered");
        Check(N.Describe(s with{Generated=true},t,p,Rows()) is null&&N.Describe(s with{OwnedSequence=true},t,p,Rows()) is null&&
            N.Describe(s with{HasMissingValue=true},t,p,Rows()) is null,"generated/sequence/missing-value native metadata excluded");
        Check(N.Describe(s with{Type=Big()},t,p,Rows()) is null&&N.Describe(s with{DefaultDefinitionSha256=H("different")},t,p,Rows()) is null&&
            N.Describe(s with{ColumnShapeExceptNullabilitySha256=H("other")},t,p,Rows()) is null,"type/default/other column changes cannot piggyback");
        Check(N.Describe(s with{TableShapeExceptNullabilitySha256=H("other")},t,p,Rows()) is null&&N.Describe(s with{CompleteDependencies=false},t,p,Rows()) is null&&
            N.Describe(s with{RowSecurity=true},t,p,Rows()) is null&&N.Describe(s with{TableTriggers=true},t,p,Rows()) is null,"table shape/dependency/trigger/RLS scope closed");
        Check(N.Describe(s,t,p,Rows() with{Complete=false}) is null&&N.Describe(s,t,p,Rows() with{RelationOid=31}) is null&&
            N.Describe(s,t,p,Rows() with{NullCount=8}) is null,"missing or inconsistent complete row evidence");
        Check(N.Describe(s with{Nullable=true},t with{Nullable=false},p,Rows(1)) is null,"observed NOT NULL column cannot contain NULLs");
        Check(N.Decode(Var(40) with{FormatType="varchar(40)"}) is null&&N.Decode(Bool() with{Schema="custom"}) is null&&
            N.Decode(Uuid() with{Length=8}) is null&&N.Decode(Char(0)) is null,"native scalar identity/layout/length exact");
        Check(N.Decode(Text() with{Collation=locale with{DatabaseVersion="old",ActualDatabaseVersion="new"}}) is null&&
            N.Decode(Text() with{AttributeCollationOid=950}) is null,"stale/non-default native collation blocked");
        Check(N.PermissionDigest(p with{CurrentUserOid=3,SessionUserOid=3},2) is null,"table UPDATE grant alone cannot authorize ALTER");
        var inherited=p with{CurrentUserOid=3,SessionUserOid=3,Memberships=[new(3,1,4,true,false,false)]};
        Check(N.PermissionDigest(inherited,2) is not null,"actual inherited owner-role usage allowed");
        Check(N.PermissionDigest(inherited with{Memberships=[new(3,1,4,false,true,false)]},2) is null,"SET-capable membership without immediately inherited owner rights rejected");
        Check(N.PermissionDigest(inherited with{CurrentUserOid=1},2) is null,"session/current user mismatch rejected");
        Check(N.PermissionDigest(inherited with{OwnerUsage=false},2) is null&&N.PermissionDigest(inherited with{SchemaUsage=false},2) is null&&
            N.PermissionDigest(inherited with{TableSelect=false},2) is null,"effective owner/schema/read rights independently observed");
        Check(N.PermissionDigest(p with{Acls=p.Acls.RemoveAt(4)},2) is null&&N.PermissionDigest(p with{AclInventoryComplete=false},2) is null,"all columns and ACL scopes must be observed");
        Check(N.PermissionDigest(p with{Acls=p.Acls.SetItem(4,A(N.AclScope.Column,30,2,false))},2)!=perm,"raw NULL versus explicitly empty ACL must remain distinct");
        Check(N.PermissionDigest(p with{Acls=p.Acls.SetItem(3,A(N.AclScope.Column,30,1,false,new N.Grant(1,2,"ALTER",false)))},2) is null,
            "invented grantable ALTER privilege not accepted");
        Check(N.PermissionDigest(p with{Acls=p.Acls.SetItem(3,A(N.AclScope.Column,30,1,false,new N.Grant(1,99,"SELECT",false)))},2) is null,
            "unresolved ACL grantee blocked");
        Check(N.PermissionDigest(p with{Roles=p.Roles.Reverse().ToImmutableArray(),Acls=p.Acls.Reverse().ToImmutableArray()},2)==perm,"canonical role and ACL enumeration order");
        Check(N.Describe(s,t,p with{NativeEvidenceSha256=H("changed")},Rows()) is null,"ACL observation must bind to target snapshot");
        var after=t with{Nullable=false,TupleRevision=new R(101,1,3),NativeEvidenceSha256=H("new target raw")};
        var afterRows=Rows() with{NativeEvidenceSha256=H("new row observation")};
        Check(N.MatchesDirectAfter(r,s,after,p,afterRows),"direct postcondition preserves exact other data/catalog/ACL/physical relation");
        Check(N.DirectAfterFailure(r,s,after with{OtherRawMetadataSha256=H("changed")},p,afterRows)=="raw_ledger","direct diagnostic classifies raw drift");
        Check(N.DirectAfterFailure(r,s,after,p with{DefaultAclNativeSha256=H("changed")},afterRows)=="permissions","direct diagnostic classifies ACL drift");
        Check(N.DirectAfterFailure(r,s,after,p,afterRows with{CompleteValuesSha256=H("changed rows")})=="rows","direct diagnostic classifies row drift");
        Check(N.DirectAfterFailure(r,s,after with{AttributeVersion=51},p,afterRows with{AttributeVersion=51})=="attribute_token","unexpected attver change rejected");
        Check(N.DirectAfterFailure(r,s,after with{TupleRevision=t.TupleRevision},p,afterRows)=="attribute_tuple_revision"&&
            N.DirectAfterFailure(r,s,after with{TupleRevision=new R(101,1,2)},p,afterRows)=="attribute_tuple_revision"&&
            N.DirectAfterFailure(r,s,after with{TupleRevision=new R(100,1,3)},p,afterRows)=="attribute_tuple_revision","both actual xmin and ctid must change");
        Check(N.Describe(s,t with{TupleRevision=null},p,Rows()) is null&&N.Describe(s with{TupleRevision=new R(0,1,1)},t,p,Rows()) is null,"missing or malformed actual tuple revision refused before direct write");
        Check(R.Parse("100","(1,2)")==new R(100,1,2)&&R.Parse("0","(1,2)") is null&&R.Parse("100","(1,0)") is null&&R.Parse("0100","(1,2)") is null,"exact native xid and tid canonical parse");
        Check(!N.MatchesDirectAfter(r,s,after with{RelationFileNode=41},p,afterRows)&&
            !N.MatchesDirectAfter(r,s,after with{OtherRawMetadataSha256=H("changed")},p,afterRows)&&
            !N.MatchesDirectAfter(r,s,after,p,afterRows with{CompleteValuesSha256=H("changed rows")}),"unexpected rewrite/raw drift/row change detected");
        Check(!N.MatchesDirectAfter(r,s,after,p with{DefaultAclNativeSha256=H("changed")},afterRows)&&
            !N.MatchesDirectAfter(r,s with{NativeEvidenceSha256=H("changed")},after,p,afterRows),"ACL and source preserved after direct change");
        var fill=N.Describe(s,t,p,Rows(1))!;
        Check(!N.MatchesDirectAfter(fill,s,after,p,afterRows),"fill cannot reuse direct nullability postcondition");
        Console.WriteLine("PG native nullability descriptor checks: "+passed);return 0;
    }
}
