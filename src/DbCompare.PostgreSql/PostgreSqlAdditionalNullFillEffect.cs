using System.Collections.Immutable;
using DbCompare.Core;
using L=DbCompare.PostgreSql.PostgreSqlBroadDefaultLiteral;
using X=DbCompare.PostgreSql.PostgreSqlAdditionalDefaultLiteral;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;
using E=DbCompare.PostgreSql.PostgreSqlAdditionalDirectNullability;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;
using A=DbCompare.PostgreSql.PostgreSqlAdapter;

namespace DbCompare.PostgreSql;

// Closed data-changing historical fill from the existing deterministic
// native literal only. Nothing here admits a DEFAULT replacement or a
// generic direct ALTER fallback; old missing bytes remain independent.
internal static class PostgreSqlAdditionalNullFillEffect
{
    internal sealed record DefaultColumn(ObjectKey Key,L.NativeDefault? Current,string? Sql,string? BinaryHex,L.NativeMissing Historical,L.Missing Missing,PostgreSqlCatalogTupleRevision? DefaultRevision);
    internal sealed record Scope(E.Scope Shape,ImmutableArray<DefaultColumn> Defaults);
    internal sealed record Rule(Scope Source,Scope Target,N.Privileges Permission,E.Rows Before,S.RowWitness Expected,int NullCount,string Digest)
    { internal bool CanApply=>false; }
    private static string H(object v)=>ModelJson.Hash(ModelJson.Serialize(v));
    internal static string ScopeDigest(Scope s)=>H(s);
    private static bool Valid(Scope s)
    {
        if(s is null||!E.Valid(s.Shape)||s.Defaults.IsDefaultOrEmpty||s.Defaults.Length!=s.Shape.Native.Columns.Length)return false;
        for(int i=0;i<s.Defaults.Length;i++)
        {
            var d=s.Defaults[i];var c=s.Shape.Native.Columns[i];if(d is null||d.Key!=c.Key||d.Missing is null)return false;
            if((c.Extra is not null?X.DecodeMissing(c.Native,d.Historical):L.DecodeMissing(c.Native,d.Historical))!=d.Missing)return false;
            if(d.Current is null)
            {if(d.Sql is not null||d.BinaryHex is not null||d.DefaultRevision is not null)return false;}
            else
            {
                if(d.DefaultRevision is not {Valid:true})return false;
                if(c.Extra is not null)
                {if(X.Bind(c.Native,d.Current) is not {} x||x.Value.Sql!=d.Sql||x.Value.BinaryHex!=d.BinaryHex)return false;}
                else
                {if(L.Bind(c.Native,d.Current) is not {} l||l.Value.Sql!=d.Sql||l.Value.BinaryHex!=d.BinaryHex)return false;}
            }
        }
        return s.Defaults.Single(d=>d.Key==s.Shape.Selected).Current is not null;
    }
    internal static bool SameLogical(Scope a,Scope b)=>E.SameLogical(a.Shape,b.Shape)&&
        a.Defaults.Select(d=>(d.Key,d.Current?.DeparsedExpression,d.Sql,d.BinaryHex)).SequenceEqual(b.Defaults.Select(d=>(d.Key,d.Current?.DeparsedExpression,d.Sql,d.BinaryHex)));
    private static string Digest(Rule r)=>H(new{Scope="pg_additional_existing_default_fill_v1",r.Source,r.Target,Permission=N.PermissionDigest(r.Permission,r.Target.Shape.Native.Columns.Length),
        r.Before.NativeScopeSha256,r.Before.NativeEvidenceSha256,r.Before.Witness,r.Expected,r.NullCount});
    internal static Rule? Describe(Scope source,Scope target,N.Privileges permission,E.Rows rows)
    {
        if(!Valid(source)||!Valid(target)||!SameLogical(source,target)||!E.ValidRows(target.Shape,rows)||!E.ValidPermissions(target.Shape,permission)||
            (source.Shape.Native.Environment.Database.Cluster,source.Shape.Native.Environment.Database.Oid)==(target.Shape.Native.Environment.Database.Cluster,target.Shape.Native.Environment.Database.Oid)||
            rows.SelectedNullCount<=0||source.Shape.Native.Columns.Single(c=>c.Key==source.Shape.Selected).Nullable||
            !target.Shape.Native.Columns.Single(c=>c.Key==target.Shape.Selected).Nullable)return null;
        var c=target.Shape.Native.Columns.Single(c=>c.Key==target.Shape.Selected);var i=c.Ordinal-1;var d=target.Defaults[i];
        if(d.BinaryHex is null||d.Current is null)return null;
        try
        {
            var literal=NativeScalarValue.NativeBytes(Convert.FromHexString(d.BinaryHex).ToImmutableArray());
            var projection=target.Shape.Native with{Columns=target.Shape.Native.Columns.SetItem(i,c with{Nullable=false})};
            var values=rows.Values.Select(r=>r[i].Kind==NativeScalarValueKind.Null?r.SetItem(i,literal):r);
            var expected=S.Capture(A.AdditionalAppendProjection(projection),values);
            var draft=new Rule(source,target,permission,rows,expected,rows.SelectedNullCount,"");return draft with{Digest=Digest(draft)};
        }
        catch(Exception ex) when(ex is PlanBlockedException or FormatException){return null;}
    }
    internal static bool MatchesAfter(Rule r,Scope source,Scope after,N.Privileges p,E.Rows rows,long updated)
    {
        if(r is null||Describe(r.Source,r.Target,r.Permission,r.Before) is not {} canonical||canonical.Digest!=r.Digest||canonical.Expected!=r.Expected||canonical.NullCount!=r.NullCount||
            ScopeDigest(source)!=ScopeDigest(r.Source)||!Valid(after)||!E.ValidRows(after.Shape,rows)||updated!=r.NullCount||rows.SelectedNullCount!=0||rows.Witness!=r.Expected||
            !E.ValidPermissions(after.Shape,p)||N.PermissionDigest(p,after.Shape.Native.Columns.Length)!=N.PermissionDigest(r.Permission,r.Target.Shape.Native.Columns.Length)||
            !r.Target.Defaults.Select(H).SequenceEqual(after.Defaults.Select(H)))return false;
        return E.MatchesNativeAfter(r.Target.Shape,after.Shape,true);
    }
}
