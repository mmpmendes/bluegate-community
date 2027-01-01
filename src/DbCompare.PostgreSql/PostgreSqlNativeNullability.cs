using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

// Pure native nullability descriptor. A role/ACL observation is not writer
// authorization; all facts must be acquired under actual native transactions.
// Nothing here emits SQL, grants permissions, exposes an Apply gate, or
// substitutes for exact native dependency and catalogue evidence.
internal static class PostgreSqlNativeNullability
{
    internal enum Kind { SmallInt, Int, BigInt, Boolean, Uuid, Text, VarChar, Char }
    internal enum Operation { RelaxDirect, TightenDirect, RequiresSeparateFill }
    internal enum AclScope { Database, Schema, Table, Column }
    internal sealed record Collation(uint Oid,string Schema,string Name,string Provider,int Encoding,bool Deterministic,
        string DatabaseEncoding,string DatabaseProvider,string DatabaseCollate,string DatabaseCType,
        string? DatabaseLocale,string? DatabaseIcuRules,string? DatabaseVersion,string? ActualDatabaseVersion,
        string NativeIdentitySha256);
    internal sealed record NativeType(uint Oid,string Schema,string Name,int Typmod,string FormatType,short Length,bool ByValue,
        string Storage,uint TypeCollationOid,uint AttributeCollationOid,Collation? Collation);
    internal sealed record TypeShape(Kind Kind,uint Oid,int Typmod,string CanonicalType,int? Length=null,bool Unbounded=false);
    internal sealed record Role(uint Oid,string Name,bool Login,bool Superuser,bool CreateRole,bool CreateDatabase,bool Replication,bool BypassRls);
    internal sealed record Membership(uint Member,uint Role,uint Grantor,bool Inherit,bool Set,bool Admin);
    internal sealed record Grant(uint Grantor,uint Grantee,string Privilege,bool Grantable);
    internal sealed record Acl(AclScope Scope,uint ObjectOid,int ColumnOrdinal,bool IsNull,
        ImmutableArray<Grant> Grants,string RawAclSha256);
    internal sealed record Privileges(uint DatabaseOid,uint NamespaceOid,uint RelationOid,uint TableOwnerOid,
        uint SchemaOwnerOid,uint DatabaseOwnerOid,uint CurrentUserOid,uint SessionUserOid,
        ImmutableArray<Role> Roles,ImmutableArray<Membership> Memberships,ImmutableArray<Acl> Acls,
        bool RoleGraphComplete,bool AclInventoryComplete,bool OwnerUsage,bool SchemaUsage,bool TableSelect,bool ColumnUpdate,
        string RoleNativeSha256,string DefaultAclNativeSha256,string NativeEvidenceSha256);
    internal sealed record Observation(ObjectKey Column,NativeType Type,int Position,int TableColumnCount,bool Nullable,
        string AttributeStorage,string Compression,int StatisticsTarget,string? AttributeOptions,
        bool Local,int InheritanceCount,bool PrimaryKeyMember,string IdentityMode,bool Generated,bool OwnedSequence,bool HasMissingValue,
        string? DefaultDefinitionSha256,bool OrdinaryHeap,bool CompleteDependencies,bool ActiveEventTriggers,bool TableTriggers,
        bool RowSecurity,bool InheritedOrPartitioned,string TableShapeExceptNullabilitySha256,string ColumnShapeExceptNullabilitySha256,
        string OtherRawMetadataSha256,string PermissionStateSha256,int ServerVersionNumber,ulong SystemIdentifier,uint DatabaseOid,
        uint NamespaceOid,uint RelationOid,uint RelationFileNode,ulong AttributeVersion,string NativeEvidenceSha256,PostgreSqlCatalogTupleRevision? TupleRevision=null);
    internal sealed record Rows(uint RelationOid,ulong AttributeVersion,long Count,long NullCount,string CompleteValuesSha256,bool Complete,
        string NativeEvidenceSha256);
    internal sealed record Rule(Operation Operation,TypeShape Type,Observation Source,Observation Target,Privileges TargetPrivileges,
        Rows BeforeRows,string Digest)
    {
        internal bool CanApply=>false;
        internal bool RequiresNativeTrial=>true;
        internal bool RequiresDataMutation=>Operation==Operation.RequiresSeparateFill;
    }
    private static bool IsHash(string? s)=>s is {Length:64}&&s.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
    private static bool Text(string? s)=>s is {Length:>0 and <=4096}&&!s.Any(char.IsControl);
    private static bool Name(string? s)
    {
        if(!Text(s))return false;
        try{return new UTF8Encoding(false,true).GetByteCount(s!)<=63;}catch(EncoderFallbackException){return false;}
    }
    private static string H(object x)=>ModelJson.Hash(ModelJson.Serialize(x));
    private static string N(int n)=>n.ToString(CultureInfo.InvariantCulture);
    private static bool DefaultCollation(NativeType n)
    {
        var c=n.Collation;
        return n.TypeCollationOid==100&&n.AttributeCollationOid==100&&c is
            {Oid:100,Schema:"pg_catalog",Name:"default",Provider:"d",Encoding:-1,Deterministic:true,DatabaseProvider:"c",
                DatabaseLocale:null,DatabaseIcuRules:null}&&Text(c.DatabaseEncoding)&&Text(c.DatabaseCollate)&&Text(c.DatabaseCType)&&
            (c.DatabaseVersion is null||Text(c.DatabaseVersion))&&c.DatabaseVersion==c.ActualDatabaseVersion&&IsHash(c.NativeIdentitySha256);
    }
    internal static TypeShape? Decode(NativeType n)
    {
        if(n is null||n.Schema!="pg_catalog")return null;
        TypeShape? shape=n.Oid switch
        {
            21 when n.Name=="int2"&&n.Typmod==-1&&n.Length==2&&n.ByValue&&n.Storage=="p"=>new(Kind.SmallInt,n.Oid,-1,"smallint"),
            23 when n.Name=="int4"&&n.Typmod==-1&&n.Length==4&&n.ByValue&&n.Storage=="p"=>new(Kind.Int,n.Oid,-1,"integer"),
            20 when n.Name=="int8"&&n.Typmod==-1&&n.Length==8&&n.ByValue&&n.Storage=="p"=>new(Kind.BigInt,n.Oid,-1,"bigint"),
            16 when n.Name=="bool"&&n.Typmod==-1&&n.Length==1&&n.ByValue&&n.Storage=="p"=>new(Kind.Boolean,n.Oid,-1,"boolean"),
            2950 when n.Name=="uuid"&&n.Typmod==-1&&n.Length==16&&!n.ByValue&&n.Storage=="p"=>new(Kind.Uuid,n.Oid,-1,"uuid"),
            25 when n.Name=="text"&&n.Typmod==-1&&n.Length==-1&&!n.ByValue&&n.Storage=="x"&&DefaultCollation(n)=>new(Kind.Text,n.Oid,-1,"text",Unbounded:true),
            1043 when n.Name=="varchar"&&n.Length==-1&&!n.ByValue&&n.Storage=="x"&&DefaultCollation(n)&&n.Typmod==-1
                =>new(Kind.VarChar,n.Oid,-1,"character varying",Unbounded:true),
            1043 when n.Name=="varchar"&&n.Length==-1&&!n.ByValue&&n.Storage=="x"&&DefaultCollation(n)&&n.Typmod is >=5 and <=10485764
                =>new(Kind.VarChar,n.Oid,n.Typmod,"character varying("+N(n.Typmod-4)+")",Length:n.Typmod-4),
            1042 when n.Name=="bpchar"&&n.Length==-1&&!n.ByValue&&n.Storage=="x"&&DefaultCollation(n)&&n.Typmod is >=5 and <=10485764
                =>new(Kind.Char,n.Oid,n.Typmod,"character("+N(n.Typmod-4)+")",Length:n.Typmod-4),
            _=>null
        };
        if(shape is null||shape.CanonicalType!=n.FormatType||shape.Kind is not (Kind.Text or Kind.VarChar or Kind.Char)&&
            (n.TypeCollationOid!=0||n.AttributeCollationOid!=0||n.Collation is not null))return null;
        return shape;
    }
    private static bool GrantType(AclScope s,string p)=>s switch
    {
        AclScope.Database=>p is "CONNECT" or "CREATE" or "TEMPORARY",
        AclScope.Schema=>p is "USAGE" or "CREATE",
        AclScope.Table=>p is "SELECT" or "INSERT" or "UPDATE" or "DELETE" or "TRUNCATE" or "REFERENCES" or "TRIGGER" or "MAINTAIN",
        AclScope.Column=>p is "SELECT" or "INSERT" or "UPDATE" or "REFERENCES",
        _=>false
    };
    private static bool Ordinary(Role r)=>!r.Superuser&&!r.CreateRole&&!r.CreateDatabase&&!r.Replication&&!r.BypassRls;
    private static bool Inherits(Privileges p,uint start,uint goal)
    {
        var seen=new HashSet<uint>();var queue=new Queue<uint>();queue.Enqueue(start);
        while(queue.TryDequeue(out var id))
        {
            if(id==goal)return true;if(!seen.Add(id))continue;
            foreach(var edge in p.Memberships.Where(e=>e.Member==id&&e.Inherit))queue.Enqueue(edge.Role);
        }
        return false;
    }

    // Accept explicit ACL rows, including column grants and PUBLIC. Preserve
    // raw null/empty/explicit representation independently. PostgreSQL ALTER
    // authority derives from actual ownership/inherited owner usage, never
    // from an invented ALTER privilege or from SELECT/UPDATE grants alone.
    internal static string? PermissionDigest(Privileges p,int columns)
    {
        if(p is null||columns is <1 or >1600||p.DatabaseOid==0||p.NamespaceOid==0||p.RelationOid==0||
            p.CurrentUserOid==0||p.CurrentUserOid!=p.SessionUserOid||!p.RoleGraphComplete||!p.AclInventoryComplete||
            !p.OwnerUsage||!p.SchemaUsage||!p.TableSelect||!IsHash(p.RoleNativeSha256)||!IsHash(p.DefaultAclNativeSha256)||!IsHash(p.NativeEvidenceSha256)||
            p.Roles.IsDefaultOrEmpty||p.Roles.Length>8192||p.Memberships.IsDefault||p.Memberships.Length>32768||p.Acls.IsDefault||p.Acls.Length!=columns+3)return null;
        if(p.Roles.Any(r=>r is null||r.Oid==0||!Name(r.Name))||p.Roles.Select(r=>r.Oid).Distinct().Count()!=p.Roles.Length||
            p.Roles.Select(r=>r.Name).Distinct(StringComparer.Ordinal).Count()!=p.Roles.Length)return null;
        var roles=p.Roles.ToDictionary(r=>r.Oid);
        if(!roles.TryGetValue(p.CurrentUserOid,out var principal)||!principal.Login||!Ordinary(principal)||
            !roles.TryGetValue(p.TableOwnerOid,out var owner)||!Ordinary(owner)||!roles.ContainsKey(p.SchemaOwnerOid)||!roles.ContainsKey(p.DatabaseOwnerOid))return null;
        if(p.Memberships.Any(m=>m is null||m.Member==m.Role||!roles.ContainsKey(m.Member)||!roles.ContainsKey(m.Role)||!roles.ContainsKey(m.Grantor))||
            p.Memberships.Select(m=>(m.Member,m.Role,m.Grantor)).Distinct().Count()!=p.Memberships.Length||
            !Inherits(p,p.CurrentUserOid,p.TableOwnerOid))return null;
        var expected=new HashSet<(AclScope,uint,int)>{(AclScope.Database,p.DatabaseOid,0),(AclScope.Schema,p.NamespaceOid,0),(AclScope.Table,p.RelationOid,0)};
        for(int i=1;i<=columns;i++)expected.Add((AclScope.Column,p.RelationOid,i));
        foreach(var a in p.Acls)
        {
            if(a is null||!expected.Remove((a.Scope,a.ObjectOid,a.ColumnOrdinal))||a.Grants.IsDefault||!IsHash(a.RawAclSha256)||
                a.IsNull&&!a.Grants.IsEmpty||a.Grants.Any(g=>g is null||!roles.ContainsKey(g.Grantor)||
                    g.Grantee!=0&&!roles.ContainsKey(g.Grantee)||g.Grantee==0&&g.Grantable||!GrantType(a.Scope,g.Privilege))||
                a.Grants.Select(g=>(g.Grantor,g.Grantee,g.Privilege)).Distinct().Count()!=a.Grants.Length)return null;
        }
        if(expected.Count!=0)return null;
        return H(new{Scope="pg_nullability_acl_v1",p.DatabaseOid,p.NamespaceOid,p.RelationOid,p.TableOwnerOid,p.SchemaOwnerOid,p.DatabaseOwnerOid,
            p.CurrentUserOid,p.SessionUserOid,Roles=p.Roles.OrderBy(r=>r.Oid),
            Memberships=p.Memberships.OrderBy(r=>r.Member).ThenBy(r=>r.Role).ThenBy(r=>r.Grantor),
            Acls=p.Acls.OrderBy(a=>a.Scope).ThenBy(a=>a.ObjectOid).ThenBy(a=>a.ColumnOrdinal).Select(a=>new{a.Scope,a.ObjectOid,a.ColumnOrdinal,a.IsNull,a.RawAclSha256,
                Grants=a.Grants.OrderBy(g=>g.Grantor).ThenBy(g=>g.Grantee).ThenBy(g=>g.Privilege,StringComparer.Ordinal)}),
            p.OwnerUsage,p.SchemaUsage,p.TableSelect,p.ColumnUpdate,p.RoleNativeSha256,p.DefaultAclNativeSha256,p.NativeEvidenceSha256});
    }

    private static bool Valid(Observation o)=>o is not null&&o.Column is {Kind:ObjectKind.Column,Parent:not null}&&Name(o.Column.Schema)&&Name(o.Column.Parent)&&Name(o.Column.Name)&&
        o.Type is not null&&o.Position>=1&&o.TableColumnCount is >=1 and <=1600&&o.Position<=o.TableColumnCount&&o.AttributeStorage==o.Type.Storage&&
        o.Compression==""&&o.StatisticsTarget==-1&&o.AttributeOptions is null&&o.Local&&o.InheritanceCount==0&&o.IdentityMode==""&&!o.Generated&&!o.OwnedSequence&&!o.HasMissingValue&&
        !o.PrimaryKeyMember&&(o.DefaultDefinitionSha256 is null||IsHash(o.DefaultDefinitionSha256))&&o.OrdinaryHeap&&o.CompleteDependencies&&
        !o.ActiveEventTriggers&&!o.TableTriggers&&!o.RowSecurity&&!o.InheritedOrPartitioned&&IsHash(o.TableShapeExceptNullabilitySha256)&&
        IsHash(o.ColumnShapeExceptNullabilitySha256)&&IsHash(o.OtherRawMetadataSha256)&&IsHash(o.PermissionStateSha256)&&IsHash(o.NativeEvidenceSha256)&&
        o.ServerVersionNumber==170012&&o.SystemIdentifier>0&&o.DatabaseOid>0&&o.NamespaceOid>0&&o.RelationOid>0&&o.RelationFileNode>0&&o.AttributeVersion>0;
    private static bool SameLogical(Observation a,Observation b)=>a.Column==b.Column&&a.Type==b.Type&&a.Position==b.Position&&a.TableColumnCount==b.TableColumnCount&&
        a.DefaultDefinitionSha256==b.DefaultDefinitionSha256&&a.TableShapeExceptNullabilitySha256==b.TableShapeExceptNullabilitySha256&&
        a.ColumnShapeExceptNullabilitySha256==b.ColumnShapeExceptNullabilitySha256;
    private static bool ValidRows(Rows r,Observation o)=>r is not null&&r.Complete&&r.RelationOid==o.RelationOid&&r.AttributeVersion==o.AttributeVersion&&
        r.Count>=0&&r.NullCount>=0&&r.NullCount<=r.Count&&(o.Nullable||r.NullCount==0)&&IsHash(r.CompleteValuesSha256)&&IsHash(r.NativeEvidenceSha256);

    internal static Rule? Describe(Observation source,Observation target,Privileges permissions,Rows rows)
    {
        if(!Valid(source)||!Valid(target)||!SameLogical(source,target)||source.Nullable==target.Nullable||
            (source.SystemIdentifier,source.DatabaseOid)==(target.SystemIdentifier,target.DatabaseOid)||Decode(source.Type) is not {} type||
            !ValidRows(rows,target)||permissions is null||permissions.DatabaseOid!=target.DatabaseOid||permissions.NamespaceOid!=target.NamespaceOid||
            permissions.RelationOid!=target.RelationOid||PermissionDigest(permissions,target.TableColumnCount)!=target.PermissionStateSha256)return null;
        var operation=source.Nullable?Operation.RelaxDirect:rows.NullCount==0?Operation.TightenDirect:Operation.RequiresSeparateFill;
        if(operation!=Operation.RequiresSeparateFill&&(source.TupleRevision is not {Valid:true}||target.TupleRevision is not {Valid:true}))return null;
        // RequiresSeparateFill only explains why direct SET NOT NULL is not
        // eligible. It never supplies a default/value or authorizes mutation.
        return new(operation,type,source,target,permissions,rows,
            H(new{Scope="pg_native_nullability_descriptor_v1",Source=source,Target=target,Permissions=target.PermissionStateSha256,Rows=rows,Operation=operation}));
    }

    // Direct ALTER must preserve physical relation, every other raw metadata
    // row and every existing value, including duplicates/NULLs. The old raw
    // attributes and new attnotnull/xmin have distinct native evidence hashes.
    // No fill operation may use this direct verification path.
    internal static bool MatchesDirectAfter(Rule rule,Observation observedSource,Observation after,Privileges afterPermissions,Rows rows)=>
        DirectAfterFailure(rule,observedSource,after,afterPermissions,rows) is null;

    // Fixed diagnostic categories only, preserving every original condition.
    internal static string? DirectAfterFailure(Rule rule,Observation observedSource,Observation after,Privileges afterPermissions,Rows rows)
    {
        if(rule is null||rule.Operation==Operation.RequiresSeparateFill||rule.Source!=observedSource)return "source_rule";
        if(!Valid(after)||!ValidRows(rows,after))return "observation";
        if(Describe(rule.Source,rule.Target,rule.TargetPrivileges,rule.BeforeRows) is not {} fresh||fresh.Digest!=rule.Digest)return "canonical";
        if(after.Nullable!=rule.Source.Nullable)return "nullability";
        // Native PG17.12 reference proves SET/DROP NOT NULL leave the
        // attoptions pg_attver token unchanged while the actual attribute
        // tuple xmin and ctid are revised. Require both independent facts.
        if(after.AttributeVersion!=rule.Target.AttributeVersion)return "attribute_token";
        if(after.TupleRevision is not {Valid:true} revision||!revision.ChangedFrom(rule.Target.TupleRevision))return "attribute_tuple_revision";
        if(after.NativeEvidenceSha256==rule.Target.NativeEvidenceSha256)return "attribute_evidence";
        if(after.OtherRawMetadataSha256!=rule.Target.OtherRawMetadataSha256)return "raw_ledger";
        if(after.PermissionStateSha256!=rule.Target.PermissionStateSha256||PermissionDigest(afterPermissions,after.TableColumnCount)!=rule.Target.PermissionStateSha256)return "permissions";
        if(after.TableShapeExceptNullabilitySha256!=rule.Target.TableShapeExceptNullabilitySha256||after.ColumnShapeExceptNullabilitySha256!=rule.Target.ColumnShapeExceptNullabilitySha256)return "logical_shape";
        if(after!=(rule.Target with{Nullable=rule.Source.Nullable,TupleRevision=after.TupleRevision,NativeEvidenceSha256=after.NativeEvidenceSha256}))return "scope";
        if(rows.Count!=rule.BeforeRows.Count||rows.NullCount!=rule.BeforeRows.NullCount||rows.CompleteValuesSha256!=rule.BeforeRows.CompleteValuesSha256)return "rows";
        return null;
    }
}
