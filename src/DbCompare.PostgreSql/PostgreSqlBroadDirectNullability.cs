using System.Collections.Immutable;
using DbCompare.Core;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;

namespace DbCompare.PostgreSql;

// Closed same-native-type direct NULL/NOT NULL extension. Exact pinned
// binary send witnesses preserve values outside common CLR scalar ranges
// (numeric NaN, temporal infinities/BC, bytes, UUID and text padding).
internal static class PostgreSqlBroadDirectNullability
{
    internal sealed record Scope(A.BroadAppendScope Native,ObjectKey Selected,string LogicalShape,string OtherRaw,string PermissionRaw,ImmutableArray<PostgreSqlCatalogTupleRevision> AttributeRevisions);
    internal sealed record Rows(string NativeScopeSha256,NativeScalarRowWitness Witness,int SelectedNullCount,string NativeEvidenceSha256);
    internal sealed record Rule(Scope Source,Scope Target,N.Privileges Permission,Rows Before,bool Tightens,string Digest)
    {internal bool CanApply=>false;}
    private static string H(object x)=>ModelJson.Hash(ModelJson.Serialize(x));
    private static bool Hash(string s)=>NativeScalarContract.IsDigest(s);
    internal static string ScopeDigest(Scope s)=>H(s);
    private static bool Valid(Scope s)
    {
        if(s is null||s.Native is null||s.Selected is not {Kind:ObjectKind.Column,Parent:not null}||s.Selected.Schema!=s.Native.Table.Schema||s.Selected.Parent!=s.Native.Table.Name||
            s.Native.Environment.NamespaceOid<=0||s.Native.Environment.Database.Oid<=0||!ulong.TryParse(s.Native.Environment.Database.Cluster,out var cluster)||cluster==0||
            string.IsNullOrWhiteSpace(s.Native.Environment.Owner)||s.Native.Endpoint.Database!=s.Native.Environment.Database.Name||s.Native.RelationOid<=0||s.Native.FileNode<=0||s.Native.RowTypeOid<=0||s.Native.ArrayTypeOid<=0||s.Native.RowTypeOid==s.Native.ArrayTypeOid||
            s.Native.Columns.IsDefaultOrEmpty||s.Native.Columns.Length>128||s.AttributeRevisions.IsDefaultOrEmpty||s.AttributeRevisions.Length!=s.Native.Columns.Length||s.AttributeRevisions.Any(x=>x is not {Valid:true})||!Hash(s.LogicalShape)||!Hash(s.OtherRaw)||!Hash(s.PermissionRaw)||
            s.Native.Columns.Select(c=>c.Key.Id).Distinct(StringComparer.Ordinal).Count()!=s.Native.Columns.Length||
            s.Native.Columns.Count(c=>c.Key==s.Selected)!=1)return false;
        var toast=s.Native.Toast;
        if(toast is not null&&(toast.Oid<=0||toast.File<=0||toast.IndexOid<=0||toast.IndexFile<=0||toast.Oid==toast.IndexOid||!Hash(toast.NativeDigest)))return false;
        return s.Native.Columns.Select((c,i)=>c.Ordinal==i+1&&c.Key.Kind==ObjectKind.Column&&c.Key.Schema==s.Native.Table.Schema&&
            c.Key.Parent==s.Native.Table.Name&&c.AttributeVersion>0&&Hash(c.NativeSha256)&&T.Describe(c.Native)==c.Declaration).All(x=>x);
    }
    private static bool SameLogical(Scope a,Scope b)=>a.Native.Table==b.Native.Table&&a.Selected==b.Selected&&a.Native.Environment.Owner==b.Native.Environment.Owner&&
        a.LogicalShape==b.LogicalShape&&a.Native.Columns.Length==b.Native.Columns.Length&&a.Native.Columns.Zip(b.Native.Columns).All(x=>
            x.First.Key==x.Second.Key&&x.First.Ordinal==x.Second.Ordinal&&x.First.Native==x.Second.Native&&x.First.Declaration==x.Second.Declaration&&
            (x.First.Key==a.Selected||x.First.Nullable==x.Second.Nullable));
    private static bool ValidRows(Scope s,Rows r)
    {
        if(r is null||r.Witness is null||r.NativeScopeSha256!=ScopeDigest(s)||!Hash(r.NativeEvidenceSha256)||
            r.SelectedNullCount<0||r.SelectedNullCount>r.Witness.RowCount||r.Witness.RowCount<0||r.Witness.ByteCount<0||
            !Hash(r.Witness.ShapeSha256)||!Hash(r.Witness.ColumnSemanticsSha256)||!Hash(r.Witness.ValueSha256)||
            (!s.Native.Columns.Single(c=>c.Key==s.Selected).Nullable&&r.SelectedNullCount!=0))return false;
        // Verify shape and projection mode against the actual native columns,
        // not a generic witness provided for a different type/projection.
        var shape=NativeScalarWitness.Capture(A.BroadAppendColumns(s.Native,s.Native.Columns.Length),
            Array.Empty<ImmutableArray<NativeScalarValue>>(),mode:NativeScalarWitnessMode.NativeStorageExact,projection:"pg_pinned_binary_send_v1");
        return shape.ShapeSha256==r.Witness.ShapeSha256&&shape.ColumnSemanticsSha256==r.Witness.ColumnSemanticsSha256;
    }
    private static string Digest(Rule r)=>H(new{Scope="pg_broad_direct_null_v1",r.Source,r.Target,Permission=N.PermissionDigest(r.Permission,r.Target.Native.Columns.Length),r.Before,r.Tightens});
    internal static Rule? Describe(Scope source,Scope target,N.Privileges permission,Rows rows)
    {
        if(!Valid(source)||!Valid(target)||!SameLogical(source,target)||!ValidRows(target,rows)||permission is null||
            permission.DatabaseOid!=target.Native.Environment.Database.Oid||permission.NamespaceOid!=target.Native.Environment.NamespaceOid||
            permission.RelationOid!=target.Native.RelationOid||N.PermissionDigest(permission,target.Native.Columns.Length) is null||
            permission.Roles.Single(r=>r.Oid==permission.TableOwnerOid).Name!=target.Native.Environment.Owner||
            (source.Native.Environment.Database.Cluster,source.Native.Environment.Database.Oid)==(target.Native.Environment.Database.Cluster,target.Native.Environment.Database.Oid))return null;
        var a=source.Native.Columns.Single(c=>c.Key==source.Selected);var b=target.Native.Columns.Single(c=>c.Key==target.Selected);
        if(a.Nullable==b.Nullable||rows.SelectedNullCount!=0)return null;
        // No fill on signed/zero/etc or implicit replacement. This is exactly
        // a direct attnotnull-only operation preserving the full storage witness.
        var draft=new Rule(source,target,permission,rows,!a.Nullable,"");return draft with{Digest=Digest(draft)};
    }
    internal static bool MatchesAfter(Rule r,Scope source,Scope after,N.Privileges p,Rows rows)
    {
        if(r is null||r.Digest!=Digest(r)||ScopeDigest(source)!=ScopeDigest(r.Source)||!Valid(after)||!ValidRows(after,rows)||
            !NativeScalarWitness.SameValues(r.Before.Witness,rows.Witness)||rows.SelectedNullCount!=0||
            N.PermissionDigest(p,after.Native.Columns.Length)!=N.PermissionDigest(r.Permission,r.Target.Native.Columns.Length))return false;
        var old=r.Target.Native.Columns.Single(c=>c.Key==r.Target.Selected);var now=after.Native.Columns.SingleOrDefault(c=>c.Key==r.Target.Selected);
        if(now is null||now.Nullable==r.Tightens||now.AttributeVersion!=old.AttributeVersion||now.NativeSha256==old.NativeSha256||
            now!=(old with{Nullable=!r.Tightens,NativeSha256=now.NativeSha256})||
            !r.Target.Native.Columns.Where(c=>c.Key!=r.Target.Selected).SequenceEqual(after.Native.Columns.Where(c=>c.Key!=r.Target.Selected)))return false;
        // Full selected native heap/type/array/TOAST physical identity and
        // every other raw object/ACL remains exactly unchanged.
        // pg_attver remains stable; only the selected tuple's actual MVCC
        // revision changes. Independently retain the exact sibling revisions.
        var ix=old.Ordinal-1;
        if(!after.AttributeRevisions[ix].ChangedFrom(r.Target.AttributeRevisions[ix]))return false;
        return ScopeDigest(after with{Native=after.Native with{Columns=r.Target.Native.Columns},
            AttributeRevisions=after.AttributeRevisions.SetItem(ix,r.Target.AttributeRevisions[ix])})==ScopeDigest(r.Target);
    }
}
