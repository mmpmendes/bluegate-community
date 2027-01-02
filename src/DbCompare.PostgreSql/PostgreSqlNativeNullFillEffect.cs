using System.Collections.Immutable;
using System.Globalization;
using DbCompare.Core;
using E=DbCompare.PostgreSql.PostgreSqlRequiredDefaultEffect;
using N=DbCompare.PostgreSql.PostgreSqlNativeNullability;

namespace DbCompare.PostgreSql;

// Closed multi-column int4 NULL fill effect. The replacement value is the
// actual existing primitive DEFAULT in both catalogues, not caller SQL,
// invented replacement values, source data, or historical missing value.
internal static class PostgreSqlNativeNullFillEffect
{
    internal sealed record Rule(ObjectKey Column,int Ordinal,int Literal,long NullCount,E.Table Source,E.Table Target,
        N.Privileges Permissions,NativeScalarRowWitness Before,NativeScalarRowWitness Expected,string RowEvidenceSha256,string Digest)
    {
        internal bool CanApply=>false;
        internal bool RequiresExistingRowsConfirmation=>true;
        internal bool AcceptsConsent(string hash,bool confirmed)=>confirmed&&hash==Digest;
    }
    private static string H(object o)=>ModelJson.Hash(ModelJson.Serialize(o));
    private static bool Hash(string? s)=>NativeScalarContract.IsDigest(s);
    private static string Num(int n)=>n.ToString(CultureInfo.InvariantCulture);
    private static bool Literal(E.NativeDefault? d)=>d is not null&&d.Oid>0&&Hash(d.NativeEvidenceSha256)&&
        d.DeparsedExpression==(d.Literal<0?"'"+Num(d.Literal)+"'::integer":Num(d.Literal))&&
        d.RawTree is {Length:>0 and <=65536}&&PostgreSqlAdapter.OrdinaryTableComponents.DecodeNativeInt4Constant(d.RawTree)==d.Literal;
    private static bool ValidColumn(E.Column c,ObjectKey table,int ordinal)
        =>c is not null&&c.Scalar is not null&&NativeScalarContract.ValidateColumn(c.Scalar).Type==new NativeScalarSpec(Engine.PostgreSql,NativeScalarKind.Int)&&
            c.Scalar.Ordinal==ordinal&&c.Scalar.Key.Schema==table.Schema&&c.Scalar.Key.Parent==table.Name&&c.TypeOid==23&&c.Typmod==-1&&c.OrdinaryInt4&&
            !c.Generated&&!c.Identity&&!c.OwnedSequence&&!c.Dropped&&c.AttributeVersion>0&&Hash(c.RawAttributeSha256)&&
            (c.CurrentDefault is null||Literal(c.CurrentDefault))&&c.Missing is not null&&
            PostgreSqlAdapter.TryAddDefaultMissingLiteral(c.Missing.Present,c.Missing.RawArray,out var missing)&&missing==c.Missing.Literal;
    private static bool Valid(E.Table t)
    {
        if(t is null||t.Key is not {Kind:ObjectKind.Table,Parent:null}||t.SystemIdentifier==0||t.DatabaseOid==0||t.NamespaceOid==0||
            t.RelationOid==0||t.RelationFileNode==0||t.RowTypeOid==0||t.ArrayTypeOid==0||t.RowTypeOid==t.ArrayTypeOid||string.IsNullOrWhiteSpace(t.Owner)||
            !t.OrdinaryIndependentHeap||!t.CompleteMetadata||t.ActiveEventTriggers||t.ServerVersionNumber!=170012||
            !Hash(t.LogicalNonColumnShapeSha256)||!Hash(t.OtherRawMetadataSha256)||!Hash(t.PermissionStateSha256)||!Hash(t.NativeEvidenceSha256)||
            t.Columns.IsDefaultOrEmpty||t.ColumnCount!=t.Columns.Length||t.ColumnCount>1024||
            t.Columns.Select((c,i)=>ValidColumn(c,t.Key,i+1)).Any(ok=>!ok)||
            t.Columns.Select(c=>c.Scalar.Key.Id).Distinct(StringComparer.Ordinal).Count()!=t.ColumnCount)return false;
        var defaults=t.Columns.Where(c=>c.CurrentDefault is not null).Select(c=>c.CurrentDefault!.Oid).ToArray();
        return defaults.Distinct().Count()==defaults.Length;
    }
    private static bool SameLogical(E.Column a,E.Column b,bool selected)=>a.Scalar.Key==b.Scalar.Key&&a.Scalar.Ordinal==b.Scalar.Ordinal&&a.Scalar.Type==b.Scalar.Type&&
        a.Scalar.NativeDefinitionSha256==b.Scalar.NativeDefinitionSha256&&
        (selected||a.Scalar.Nullable==b.Scalar.Nullable)&&a.CurrentDefault?.Literal==b.CurrentDefault?.Literal;
    private static bool Rows(E.RowCapture r,E.Table t)=>r is not null&&r.Complete&&r.RelationOid==t.RelationOid&&
        r.TableNativeEvidenceSha256==t.NativeEvidenceSha256&&Hash(r.NativeEvidenceSha256)&&!r.Values.IsDefault;
    private static string Digest(Rule r)=>H(new{Scope="pg_native_null_fill_effect_v1",r.Column,r.Ordinal,r.Literal,r.NullCount,r.Source,r.Target,
        Permissions=r.Target.PermissionStateSha256,r.Before,r.Expected,r.RowEvidenceSha256});
    internal static Rule? Describe(E.Table source,E.Table target,ObjectKey selected,N.Privileges permission,E.RowCapture rows)
    {
        try
        {
            if(!Valid(source)||!Valid(target)||source.Key!=target.Key||source.Owner!=target.Owner||source.ColumnCount!=target.ColumnCount||
                source.LogicalNonColumnShapeSha256!=target.LogicalNonColumnShapeSha256||(source.SystemIdentifier,source.DatabaseOid)==(target.SystemIdentifier,target.DatabaseOid)||
                !Rows(rows,target)||permission is null||permission.RelationOid!=target.RelationOid||permission.NamespaceOid!=target.NamespaceOid||
                permission.DatabaseOid!=target.DatabaseOid||!permission.ColumnUpdate||N.PermissionDigest(permission,target.ColumnCount)!=target.PermissionStateSha256||
                !source.Columns.Zip(target.Columns).All(x=>SameLogical(x.First,x.Second,x.First.Scalar.Key==selected)))return null;
            var desired=source.Columns.SingleOrDefault(c=>c.Scalar.Key==selected);var old=target.Columns.SingleOrDefault(c=>c.Scalar.Key==selected);
            if(desired is null||old is null||desired.Scalar.Nullable||!old.Scalar.Nullable||desired.CurrentDefault is not {} defaultSource||
                old.CurrentDefault is not {} defaultTarget||defaultSource.Literal!=defaultTarget.Literal||
                desired.TupleRevision is not {Valid:true}||old.TupleRevision is not {Valid:true}||
                desired.DefaultRevision is not {Valid:true}||old.DefaultRevision is not {Valid:true})return null;
            int ordinal=old.Scalar.Ordinal-1;var before=NativeScalarWitness.Capture(target.Columns.Select(c=>c.Scalar).ToImmutableArray(),rows.Values);
            long count=rows.Values.LongCount(r=>r[ordinal].Kind==NativeScalarValueKind.Null);
            if(count==0)return null; // direct tightening is a different contract
            var expectedColumns=target.Columns.Select(c=>c.Scalar.Key==selected?c.Scalar with{Nullable=false}:c.Scalar).ToImmutableArray();
            var expectedRows=rows.Values.Select(r=>r[ordinal].Kind==NativeScalarValueKind.Null?r.SetItem(ordinal,NativeScalarValue.Integer(defaultTarget.Literal)):r);
            var expected=NativeScalarWitness.Capture(expectedColumns,expectedRows);
            var r0=new Rule(selected,old.Scalar.Ordinal,defaultTarget.Literal,count,source,target,permission,before,expected,rows.NativeEvidenceSha256,"");
            return r0 with{Digest=Digest(r0)};
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or InvalidOperationException or NullReferenceException or IndexOutOfRangeException){return null;}
    }

    internal static bool MatchesAfter(Rule rule,E.Table source,E.Table after,N.Privileges permissions,E.RowCapture rows,long updated)
    {
        try
        {
            if(rule is null||rule.Digest!=Digest(rule)||H(source)!=H(rule.Source)||!Valid(after)||!Rows(rows,after)||updated!=rule.NullCount||
                N.PermissionDigest(permissions,after.ColumnCount)!=rule.Target.PermissionStateSha256||after.NativeEvidenceSha256==rule.Target.NativeEvidenceSha256||
                H(after with{Columns=rule.Target.Columns,NativeEvidenceSha256=rule.Target.NativeEvidenceSha256})!=H(rule.Target))return false;
            var before=rule.Target.Columns[rule.Ordinal-1];var now=after.Columns[rule.Ordinal-1];
            if(now.Scalar.Nullable||now.AttributeVersion!=before.AttributeVersion||now.RawAttributeSha256==before.RawAttributeSha256||
                now.TupleRevision is not {Valid:true} revision||!revision.ChangedFrom(before.TupleRevision)||now.DefaultRevision!=before.DefaultRevision||
                now!=(before with{Scalar=before.Scalar with{Nullable=false},TupleRevision=now.TupleRevision,RawAttributeSha256=now.RawAttributeSha256})||
                !after.Columns.Where(c=>c.Scalar.Key!=rule.Column).SequenceEqual(rule.Target.Columns.Where(c=>c.Scalar.Key!=rule.Column)))return false;
            var witness=NativeScalarWitness.Capture(after.Columns.Select(c=>c.Scalar).ToImmutableArray(),rows.Values);
            return witness==rule.Expected;
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or InvalidOperationException or NullReferenceException or IndexOutOfRangeException){return false;}
    }
}
