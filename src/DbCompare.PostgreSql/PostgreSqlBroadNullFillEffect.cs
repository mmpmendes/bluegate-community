using System.Collections.Immutable;
using DbCompare.Core;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using L=DbCompare.PostgreSql.PostgreSqlBroadDefaultLiteral;
using D=DbCompare.PostgreSql.PostgreSqlBroadDefaultEffect;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;

namespace DbCompare.PostgreSql;

// Separate broad typed fill effect. Native binary-send literal derived from
// the exact existing attrdef, not SQL supplied by caller or source rows.
// Historical missing array is independent of current DEFAULT.
internal static class PostgreSqlBroadNullFillEffect
{
    internal sealed record Scope(D.Table Table,A.BroadAppendToast? Toast);
    internal sealed record Rule(ObjectKey Column,int Ordinal,L.BoundDefault ExistingDefault,L.Missing TargetHistory,
        long NullCount,Scope Source,Scope Target,N.Privileges Permission,NativeScalarRowWitness Before,
        NativeScalarRowWitness Expected,string RowEvidenceSha256,string Digest)
    {
        internal bool CanApply=>false;
        internal bool RequiresExistingRowsConfirmation=>true;
        internal bool AcceptsConsent(string hash,bool confirmed)=>confirmed&&hash==Digest;
    }
    private static string H(object o)=>ModelJson.Hash(ModelJson.Serialize(o));
    private static bool Hash(string? s)=>NativeScalarContract.IsDigest(s);
    private static bool ValidColumn(D.Column c,ObjectKey table,int ordinal)
        =>c is not null&&c.Scalar is not null&&c.Scalar.Key.Schema==table.Schema&&c.Scalar.Key.Parent==table.Name&&
            c.Scalar.Ordinal==ordinal&&c.Ordinary&&!c.Generated&&!c.Identity&&!c.OwnedSequence&&!c.Dropped&&c.AttributeVersion>0&&Hash(c.AttributeRawSha256)&&
            T.Describe(c.Native) is {} d&&NativeScalarContract.ValidateColumn(c.Scalar).Type==d.Type&&
            L.DecodeMissing(c.Native,c.HistoricalMissing) is not null&&(c.CurrentDefault is null||L.Bind(c.Native,c.CurrentDefault.Native)==c.CurrentDefault);
    private static bool Valid(Scope s)
    {
        if(s is null||s.Table is not {} t||t.Key is not {Kind:ObjectKind.Table,Parent:null}||
            !ulong.TryParse(t.Cluster,out var cluster)||cluster==0||t.DatabaseOid<=0||t.NamespaceOid<=0||t.RelationOid<=0||t.RelationFile<=0||
            t.RowTypeOid<=0||t.ArrayTypeOid<=0||t.RowTypeOid==t.ArrayTypeOid||string.IsNullOrWhiteSpace(t.Owner)||
            !t.OrdinaryCompleteScope||t.EventTriggersActive||t.ServerVersion!=170012||t.Columns.IsDefaultOrEmpty||t.Columns.Length>128||
            !Hash(t.NonColumnLogicalSha256)||!Hash(t.RawUnselectedSha256)||!Hash(t.PermissionSha256)||!Hash(t.MetadataSha256)||
            t.Columns.Select((c,i)=>ValidColumn(c,t.Key,i+1)).Any(ok=>!ok)||
            t.Columns.Select(c=>c.Scalar.Key.Id).Distinct(StringComparer.Ordinal).Count()!=t.Columns.Length)return false;
        var defaults=t.Columns.Where(c=>c.CurrentDefault is not null).Select(c=>c.CurrentDefault!.Native.Oid).ToArray();
        if(defaults.Distinct().Count()!=defaults.Length)return false;
        return s.Toast is null||s.Toast.Oid>0&&s.Toast.File>0&&s.Toast.IndexOid>0&&s.Toast.IndexFile>0&&s.Toast.Oid!=s.Toast.IndexOid&&Hash(s.Toast.NativeDigest);
    }
    private static bool Logical(D.Column a,D.Column b,bool selected)=>a.Scalar.Key==b.Scalar.Key&&a.Scalar.Ordinal==b.Scalar.Ordinal&&
        a.Scalar.Type==b.Scalar.Type&&a.Scalar.NativeDefinitionSha256==b.Scalar.NativeDefinitionSha256&&
        (selected||a.Scalar.Nullable==b.Scalar.Nullable)&&a.Native==b.Native&&a.CurrentDefault?.Value==b.CurrentDefault?.Value&&
        a.CurrentDefault?.Native.BoundedCharacterCoercionEvidenceSha256==b.CurrentDefault?.Native.BoundedCharacterCoercionEvidenceSha256;
    private static bool ValidRows(D.Rows r,Scope s)=>r is not null&&r.Complete&&r.RelationOid==s.Table.RelationOid&&r.TableMetadataSha256==s.Table.MetadataSha256&&
        Hash(r.NativeEvidenceSha256)&&!r.Values.IsDefault;
    private static NativeScalarRowWitness Capture(IEnumerable<D.Column> cols,IEnumerable<ImmutableArray<NativeScalarValue>> rows)
        =>NativeScalarWitness.Capture(cols.Select(c=>c.Scalar).ToImmutableArray(),rows,mode:NativeScalarWitnessMode.NativeStorageExact,projection:"pg_pinned_binary_send_v1");
    private static string Digest(Rule r)=>H(new{Scope="pg_broad_null_fill_effect_v1",r.Column,r.Ordinal,r.ExistingDefault,r.TargetHistory,r.NullCount,r.Source,r.Target,
        Permission=N.PermissionDigest(r.Permission,r.Target.Table.Columns.Length),r.Before,r.Expected,r.RowEvidenceSha256});
    internal static Rule? Describe(Scope source,Scope target,ObjectKey selected,N.Privileges p,D.Rows rows)
    {
        try
        {
            if(!Valid(source)||!Valid(target)||source.Table.Key!=target.Table.Key||source.Table.Owner!=target.Table.Owner||source.Table.Columns.Length!=target.Table.Columns.Length||
                source.Table.NonColumnLogicalSha256!=target.Table.NonColumnLogicalSha256||(source.Table.Cluster,source.Table.DatabaseOid)==(target.Table.Cluster,target.Table.DatabaseOid)||
                !ValidRows(rows,target)||p is null||p.RelationOid!=target.Table.RelationOid||p.NamespaceOid!=target.Table.NamespaceOid||p.DatabaseOid!=target.Table.DatabaseOid||
                !p.ColumnUpdate||N.PermissionDigest(p,target.Table.Columns.Length)!=target.Table.PermissionSha256||
                p.Roles.Single(r=>r.Oid==p.TableOwnerOid).Name!=target.Table.Owner||
                !source.Table.Columns.Zip(target.Table.Columns).All(x=>Logical(x.First,x.Second,x.First.Scalar.Key==selected)))return null;
            var desired=source.Table.Columns.SingleOrDefault(c=>c.Scalar.Key==selected);var old=target.Table.Columns.SingleOrDefault(c=>c.Scalar.Key==selected);
            if(desired is null||old is null||desired.Scalar.Nullable||!old.Scalar.Nullable||old.Scalar.Type.Kind==NativeScalarKind.Int||
                desired.CurrentDefault is not {} sourceDefault||old.CurrentDefault is not {} current||sourceDefault.Value!=current.Value||
                L.DecodeMissing(old.Native,old.HistoricalMissing) is not {} history||
                desired.TupleRevision is not {Valid:true}||old.TupleRevision is not {Valid:true}||
                desired.DefaultRevision is not {Valid:true}||old.DefaultRevision is not {Valid:true})return null;
            int ordinal=old.Scalar.Ordinal-1;var before=Capture(target.Table.Columns,rows.Values);
            long count=rows.Values.LongCount(r=>r[ordinal].Kind==NativeScalarValueKind.Null);if(count==0)return null;
            var replacement=NativeScalarValue.NativeBytes(Convert.FromHexString(current.Value.BinaryHex).ToImmutableArray());
            var expected=Capture(target.Table.Columns.Select(c=>c.Scalar.Key==selected?c with{Scalar=c.Scalar with{Nullable=false}}:c),
                rows.Values.Select(r=>r[ordinal].Kind==NativeScalarValueKind.Null?r.SetItem(ordinal,replacement):r));
            var draft=new Rule(selected,old.Scalar.Ordinal,current,history,count,source,target,p,before,expected,rows.NativeEvidenceSha256,"");
            return draft with{Digest=Digest(draft)};
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or InvalidOperationException or NullReferenceException or IndexOutOfRangeException or FormatException){return null;}
    }
    internal static bool MatchesAfter(Rule r,Scope source,Scope target,N.Privileges p,D.Rows rows,long updated)
    {
        try
        {
            if(r is null||r.Digest!=Digest(r)||H(source)!=H(r.Source)||!Valid(target)||!ValidRows(rows,target)||updated!=r.NullCount||
                N.PermissionDigest(p,target.Table.Columns.Length)!=r.Target.Table.PermissionSha256||target.Table.MetadataSha256==r.Target.Table.MetadataSha256||
                target.Toast!=r.Target.Toast||
                H(target.Table with{Columns=r.Target.Table.Columns,MetadataSha256=r.Target.Table.MetadataSha256})!=H(r.Target.Table))return false;
            var before=r.Target.Table.Columns[r.Ordinal-1];var after=target.Table.Columns[r.Ordinal-1];
            // NativeMissing stores an ImmutableArray<byte>; compare canonical
            // serialization so independently read identical byte arrays match.
            if(after.Scalar.Nullable||after.AttributeVersion!=before.AttributeVersion||after.AttributeRawSha256==before.AttributeRawSha256||
                after.TupleRevision is not {Valid:true} revision||!revision.ChangedFrom(before.TupleRevision)||after.DefaultRevision!=before.DefaultRevision||
                H(after)!=H(before with{Scalar=before.Scalar with{Nullable=false},TupleRevision=after.TupleRevision,AttributeRawSha256=after.AttributeRawSha256})||
                H(target.Table.Columns.Where(c=>c.Scalar.Key!=r.Column))!=H(r.Target.Table.Columns.Where(c=>c.Scalar.Key!=r.Column)))return false;
            return Capture(target.Table.Columns,rows.Values)==r.Expected;
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or InvalidOperationException or NullReferenceException or IndexOutOfRangeException){return false;}
    }
}
