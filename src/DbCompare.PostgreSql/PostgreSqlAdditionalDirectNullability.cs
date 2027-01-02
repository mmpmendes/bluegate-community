using System.Collections.Immutable;
using DbCompare.Core;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;

namespace DbCompare.PostgreSql;

// Closed direct SET/DROP NOT NULL. Additional native scalar values remain
// exact binary-send tokens (not CLR conversions). No public Apply path.
internal static class PostgreSqlAdditionalDirectNullability
{
    internal sealed record Scope(A.AdditionalAppendScope Native,ObjectKey Selected,string LogicalShape,string OtherRaw,string PermissionRaw,
        ImmutableArray<PostgreSqlCatalogTupleRevision> AttributeRevisions,ImmutableArray<string> AttributeInvariants);
    internal sealed record Rows(string NativeScopeSha256,S.RowWitness Witness,int SelectedNullCount,string NativeEvidenceSha256,ImmutableArray<ImmutableArray<NativeScalarValue>> Values);
    internal sealed record Rule(Scope Source,Scope Target,N.Privileges Permission,Rows Before,bool Tightens,string Digest)
    { internal bool CanApply=>false; }
    private static string H(object x)=>ModelJson.Hash(ModelJson.Serialize(x));
    private static bool Hash(string s)=>NativeScalarContract.IsDigest(s);
    internal static string ScopeDigest(Scope s)=>H(s);
    internal static bool Valid(Scope s)=>s is not null&&s.Native is not null&&A.ValidAdditionalAppendScope(s.Native)&&
        s.Selected is {Kind:ObjectKind.Column,Parent:not null}&&s.Selected.Schema==s.Native.Table.Schema&&s.Selected.Parent==s.Native.Table.Name&&
        s.Native.Columns.Count(c=>c.Key==s.Selected&&c.Extra is not null)==1&&Hash(s.LogicalShape)&&Hash(s.OtherRaw)&&Hash(s.PermissionRaw)&&
        !s.AttributeRevisions.IsDefault&&s.AttributeRevisions.Length==s.Native.Columns.Length&&s.AttributeRevisions.All(x=>x is {Valid:true})&&
        !s.AttributeInvariants.IsDefault&&s.AttributeInvariants.Length==s.Native.Columns.Length&&s.AttributeInvariants.All(Hash);
    internal static bool SameLogical(Scope a,Scope b)=>a.Native.Table==b.Native.Table&&a.Selected==b.Selected&&a.Native.Environment.Owner==b.Native.Environment.Owner&&
        a.LogicalShape==b.LogicalShape&&a.Native.Columns.Length==b.Native.Columns.Length&&a.Native.Columns.Zip(b.Native.Columns).All(x=>
            x.First.Key==x.Second.Key&&x.First.Ordinal==x.Second.Ordinal&&x.First.Native==x.Second.Native&&x.First.Common==x.Second.Common&&x.First.Extra==x.Second.Extra&&
            (x.First.Key==a.Selected||x.First.Nullable==x.Second.Nullable));
    internal static Rows? Capture(Scope s,ImmutableArray<ImmutableArray<NativeScalarValue>> values)
    {
        if(!Valid(s)||values.IsDefault)return null;
        try
        {
            var projection=A.AdditionalAppendProjection(s.Native);var ordinal=s.Native.Columns.Single(c=>c.Key==s.Selected).Ordinal-1;
            var witness=S.Capture(projection,values);var count=values.Count(r=>r[ordinal].Kind==NativeScalarValueKind.Null);
            var scope=ScopeDigest(s);return new(scope,witness,count,H(new{Scope="pg_additional_direct_rows_v1",NativeScope=scope,witness,count}),values);
        }
        catch(PlanBlockedException){return null;}
    }
    internal static bool ValidRows(Scope s,Rows r)=>r is not null&&Capture(s,r.Values) is {} actual&&
        r.NativeScopeSha256==actual.NativeScopeSha256&&r.Witness==actual.Witness&&r.SelectedNullCount==actual.SelectedNullCount&&r.NativeEvidenceSha256==actual.NativeEvidenceSha256;
    private static string Digest(Rule r)=>H(new{Scope="pg_additional_direct_null_v1",r.Source,r.Target,Permission=N.PermissionDigest(r.Permission,r.Target.Native.Columns.Length),
        r.Before.NativeScopeSha256,r.Before.Witness,r.Before.SelectedNullCount,r.Before.NativeEvidenceSha256,r.Tightens});
    internal static bool ValidPermissions(Scope target,N.Privileges permission)=>permission is not null&&
        permission.DatabaseOid==target.Native.Environment.Database.Oid&&permission.NamespaceOid==target.Native.Environment.NamespaceOid&&
        permission.RelationOid==target.Native.RelationOid&&N.PermissionDigest(permission,target.Native.Columns.Length) is not null&&
        permission.Roles.Single(r=>r.Oid==permission.TableOwnerOid).Name==target.Native.Environment.Owner;
    internal static Rule? Describe(Scope source,Scope target,N.Privileges permission,Rows rows)
    {
        if(!Valid(source)||!Valid(target)||!SameLogical(source,target)||!ValidRows(target,rows)||!ValidPermissions(target,permission)||
            (source.Native.Environment.Database.Cluster,source.Native.Environment.Database.Oid)==(target.Native.Environment.Database.Cluster,target.Native.Environment.Database.Oid))return null;
        var a=source.Native.Columns.Single(c=>c.Key==source.Selected);var b=target.Native.Columns.Single(c=>c.Key==target.Selected);
        if(a.Nullable==b.Nullable||rows.SelectedNullCount!=0)return null;
        var draft=new Rule(source,target,permission,rows,!a.Nullable,"");return draft with{Digest=Digest(draft)};
    }
    internal static bool MatchesAfter(Rule r,Scope source,Scope after,N.Privileges p,Rows rows)
    {
        if(r is null||Describe(r.Source,r.Target,r.Permission,r.Before) is not {} canonical||canonical.Digest!=r.Digest||canonical.Tightens!=r.Tightens||
            ScopeDigest(source)!=ScopeDigest(r.Source)||!Valid(after)||!ValidRows(after,rows)||!S.SameValues(r.Before.Witness,rows.Witness)||rows.SelectedNullCount!=0||
            !ValidPermissions(after,p)||N.PermissionDigest(p,after.Native.Columns.Length)!=N.PermissionDigest(r.Permission,r.Target.Native.Columns.Length))return false;
        return MatchesNativeAfter(r.Target,after,r.Tightens);
    }
    internal static bool MatchesNativeAfter(Scope target,Scope after,bool tightens)
    {
        if(!Valid(target)||!Valid(after))return false;
        var old=target.Native.Columns.Single(c=>c.Key==target.Selected);var now=after.Native.Columns.SingleOrDefault(c=>c.Key==target.Selected);
        if(now is null||now.Nullable==tightens||now.AttributeVersion!=old.AttributeVersion||now.NativeSha256==old.NativeSha256||
            now!=(old with{Nullable=!tightens,NativeSha256=now.NativeSha256})||
            !target.Native.Columns.Where(c=>c.Key!=target.Selected).SequenceEqual(after.Native.Columns.Where(c=>c.Key!=target.Selected)))return false;
        var ix=old.Ordinal-1;
        // Stable pg_attver, revised actual selected xmin/ctid, exact raw
        // selected attribute excluding attnotnull and identical sibling
        // native revisions/ACL/TOAST/raw metadata under the same lock.
        if(!after.AttributeRevisions[ix].ChangedFrom(target.AttributeRevisions[ix]))return false;
        return ScopeDigest(after with{Native=after.Native with{Columns=target.Native.Columns},
            AttributeRevisions=after.AttributeRevisions.SetItem(ix,target.AttributeRevisions[ix])})==ScopeDigest(target);
    }
}
