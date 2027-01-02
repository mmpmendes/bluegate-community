using System.Collections.Immutable;
using DbCompare.Core;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;
using L=DbCompare.PostgreSql.PostgreSqlBroadDefaultLiteral;

namespace DbCompare.PostgreSql;

// Closed F1-03 typed effect model. Native declaration, today's default,
// historical missing value and actual tuple values are independent facts.
internal static class PostgreSqlBroadDefaultEffect
{
    internal static bool NativeGatePassed=>false;
    internal enum Operation { AddRequiredDefault,AddNullableDefault,SetFutureDefault }
    internal sealed record Column(NativeScalarColumn Scalar,T.Observation Native,L.BoundDefault? CurrentDefault,L.NativeMissing HistoricalMissing,
        ulong AttributeVersion,string AttributeRawSha256,bool Ordinary,bool Generated,bool Identity,bool OwnedSequence,bool Dropped,PostgreSqlCatalogTupleRevision? TupleRevision=null,PostgreSqlCatalogTupleRevision? DefaultRevision=null);
    internal sealed record Table(ObjectKey Key,string Cluster,long DatabaseOid,long NamespaceOid,long RelationOid,long RelationFile,long RowTypeOid,long ArrayTypeOid,
        string Owner,ImmutableArray<Column> Columns,bool OrdinaryCompleteScope,bool EventTriggersActive,int ServerVersion,string NonColumnLogicalSha256,
        string RawUnselectedSha256,string PermissionSha256,string MetadataSha256);
    internal sealed record Rows(long RelationOid,string TableMetadataSha256,ImmutableArray<ImmutableArray<NativeScalarValue>> Values,bool Complete,string NativeEvidenceSha256);
    internal sealed record Added(ObjectKey Key,int Ordinal,bool Nullable,L.Literal Value,L.Missing SourceHistory);
    internal sealed record Rule(Operation Operation,Table Source,Table Target,ImmutableArray<Added> AddedColumns,NativeScalarRowWitness BeforeRows,
        NativeScalarRowWitness ExpectedRows,string OldRowsObservationSha256,string Digest)
    {
        internal bool CanApply=>false;
        internal bool AffectsExistingRows=>BeforeRows.RowCount>0;
        internal bool RequiresExistingRowsConfirmation=>AffectsExistingRows;
    }
    internal sealed record FutureRule(Table Source,Table Target,ObjectKey Column,L.Literal FutureDefault,L.Missing TargetHistory,NativeScalarRowWitness BeforeRows,
        string Digest)
    {internal bool CanApply=>false; internal bool ChangesExistingRows=>false;}
    private static string H(object v)=>ModelJson.Hash(ModelJson.Serialize(v));
    private static bool Hash(string? v)=>NativeScalarContract.IsDigest(v);
    private static bool Good(Column c)
    {
        if(c is null||!c.Ordinary||c.Generated||c.Identity||c.OwnedSequence||c.Dropped||c.AttributeVersion==0||!Hash(c.AttributeRawSha256)||
            T.Describe(c.Native) is not {} declaration||c.Scalar.Type!=declaration.Type||L.DecodeMissing(c.Native,c.HistoricalMissing) is null)return false;
        _=NativeScalarContract.ValidateColumn(c.Scalar);
        return c.CurrentDefault is null||L.Bind(c.Native,c.CurrentDefault.Native)==c.CurrentDefault;
    }
    private static bool Good(Table t)=>t is not null&&t.Key.Kind==ObjectKind.Table&&t.Key.Parent is null&&ulong.TryParse(t.Cluster,out var cluster)&&cluster>0&&
        t.DatabaseOid>0&&t.NamespaceOid>0&&t.RelationOid>0&&t.RelationFile>0&&t.RowTypeOid>0&&t.ArrayTypeOid>0&&t.RowTypeOid!=t.ArrayTypeOid&&
        !string.IsNullOrWhiteSpace(t.Owner)&&t.Columns.Length is >=1 and <=128&&t.OrdinaryCompleteScope&&!t.EventTriggersActive&&t.ServerVersion==170012&&
        Hash(t.NonColumnLogicalSha256)&&Hash(t.RawUnselectedSha256)&&Hash(t.PermissionSha256)&&Hash(t.MetadataSha256)&&
        t.Columns.Select(c=>c.Scalar.Key.Id).Distinct(StringComparer.Ordinal).Count()==t.Columns.Length&&
        t.Columns.Select((c,i)=>Good(c)&&c.Scalar.Ordinal==i+1&&c.Scalar.Key.Schema==t.Key.Schema&&c.Scalar.Key.Parent==t.Key.Name).All(x=>x);
    private static bool Pair(Table a,Table b)=>Good(a)&&Good(b)&&a.Key==b.Key&&a.Owner==b.Owner&&
        (a.Cluster,a.DatabaseOid)!=(b.Cluster,b.DatabaseOid)&&a.NonColumnLogicalSha256==b.NonColumnLogicalSha256&&a.PermissionSha256==b.PermissionSha256;
    private static bool Logical(Column a,Column b)=>a.Scalar==b.Scalar&&a.Native==b.Native&&
        a.CurrentDefault?.Value==b.CurrentDefault?.Value&&
        a.CurrentDefault?.Native.BoundedCharacterCoercionEvidenceSha256==b.CurrentDefault?.Native.BoundedCharacterCoercionEvidenceSha256; // history and physical default OIDs intentionally not equated across DBs
    private static bool ValidRows(Rows r,Table t)=>r is not null&&r.Complete&&r.RelationOid==t.RelationOid&&r.TableMetadataSha256==t.MetadataSha256&&Hash(r.NativeEvidenceSha256)&&!r.Values.IsDefault;
    private static NativeScalarRowWitness Capture(IEnumerable<Column> columns,IEnumerable<ImmutableArray<NativeScalarValue>> rows)=>
        NativeScalarWitness.Capture(columns.Select(c=>c.Scalar).ToImmutableArray(),rows,mode:NativeScalarWitnessMode.NativeStorageExact,projection:"pg_pinned_binary_send_v1");
    private static NativeScalarValue Cell(L.Literal value)=>NativeScalarValue.NativeBytes(Convert.FromHexString(value.BinaryHex).ToImmutableArray());
    private static string Digest(Rule r)=>H(new{Scope="pg_broad_default_effect_v1",r.Operation,r.Source,r.Target,r.AddedColumns,r.BeforeRows,r.ExpectedRows,r.OldRowsObservationSha256});

    // ADD ... DEFAULT changes the logical interpretation of existing rows.
    // For the first fast-default recorte we require non-NULL literal for
    // every selected column and exact full source append suffix.
    internal static Rule? DescribeAppend(Operation op,Table source,Table target,ImmutableArray<ObjectKey> selection,Rows oldRows)
    {
        try
        {
            if(op is not(Operation.AddRequiredDefault or Operation.AddNullableDefault)||!Pair(source,target)||!ValidRows(oldRows,target)||
                source.Columns.Length<=target.Columns.Length||selection.Length!=source.Columns.Length-target.Columns.Length||
                !selection.SequenceEqual(source.Columns.Skip(target.Columns.Length).Select(c=>c.Scalar.Key))||
                !source.Columns.Take(target.Columns.Length).Zip(target.Columns).All(x=>Logical(x.First,x.Second)))return null;
            var appended=source.Columns.Skip(target.Columns.Length).ToArray();
            if(appended.Any(c=>c.Scalar.Nullable!=(op==Operation.AddNullableDefault)||c.CurrentDefault is null)||
                appended.All(c=>c.Scalar.Type.Kind==NativeScalarKind.Int))return null; // established signed int4 route remains separate
            var added=appended.Select(c=>new Added(c.Scalar.Key,c.Scalar.Ordinal,c.Scalar.Nullable,c.CurrentDefault!.Value,L.DecodeMissing(c.Native,c.HistoricalMissing)!)).ToImmutableArray();
            var before=Capture(target.Columns,oldRows.Values);
            var defaults=added.Select(c=>Cell(c.Value)).ToImmutableArray();
            var expected=Capture(target.Columns.Concat(appended),oldRows.Values.Select(row=>row.AddRange(defaults)));
            var draft=new Rule(op,source,target,added,before,expected,oldRows.NativeEvidenceSha256,"");
            return draft with{Digest=Digest(draft)};
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or InvalidOperationException or NullReferenceException){return null;}
    }

    internal static bool MatchesAfter(Rule rule,Table observedSource,Table target,Rows afterRows)
    {
        try
        {
            if(rule is null||Digest(rule)!=rule.Digest||H(rule.Source)!=H(observedSource)||!Good(target)||!ValidRows(afterRows,target)||
                rule.Operation is not(Operation.AddRequiredDefault or Operation.AddNullableDefault)||
                target.Columns.Length!=rule.Target.Columns.Length+rule.AddedColumns.Length||
                // Main heap file identity + complete unselected physical and
                // native permissions remain exact; TOAST transitions require
                // separate qualification before this rule can be executed.
                H(target with{Columns=rule.Target.Columns,MetadataSha256=rule.Target.MetadataSha256})!=H(rule.Target)||
                !target.Columns.Take(rule.Target.Columns.Length).SequenceEqual(rule.Target.Columns))return false;
            foreach(var (added,after) in rule.AddedColumns.Zip(target.Columns.Skip(rule.Target.Columns.Length)))
            {
                var desired=rule.Source.Columns[added.Ordinal-1];
                var historical=L.DecodeMissing(after.Native,after.HistoricalMissing);
                if(!Logical(desired,after)||after.Scalar.Key!=added.Key||after.Scalar.Nullable!=added.Nullable||after.CurrentDefault?.Value!=added.Value||
                    historical is null||!historical.Present||historical.BinaryHex!=added.Value.BinaryHex)return false;
            }
            return Capture(target.Columns,afterRows.Values)==rule.ExpectedRows&&
                Capture(rule.Target.Columns,afterRows.Values.Select(row=>row.Take(rule.Target.Columns.Length).ToImmutableArray()))==rule.BeforeRows;
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or InvalidOperationException or NullReferenceException or IndexOutOfRangeException){return false;}
    }

    // SET DEFAULT is future-only, even when existing data is represented
    // by a previous fast-default missing value that differs from the new default.
    internal static FutureRule? DescribeFuture(Table source,Table target,ObjectKey selected,Rows rows)
    {
        try
        {
            if(!Pair(source,target)||!ValidRows(rows,target)||source.Columns.Length!=target.Columns.Length)return null;
            var a=source.Columns.SingleOrDefault(c=>c.Scalar.Key==selected);var b=target.Columns.SingleOrDefault(c=>c.Scalar.Key==selected);
            if(a is null||b is null||a.CurrentDefault is null||b.CurrentDefault is null||a.CurrentDefault.Value==b.CurrentDefault.Value||
                a.TupleRevision is not {Valid:true}||b.TupleRevision is not {Valid:true}||a.DefaultRevision is not {Valid:true}||b.DefaultRevision is not {Valid:true}||
                a.Scalar.Key!=b.Scalar.Key||a.Scalar.Ordinal!=b.Scalar.Ordinal||a.Scalar.Type!=b.Scalar.Type||a.Scalar.Nullable!=b.Scalar.Nullable||a.Native!=b.Native||
                source.Columns.Where(c=>c.Scalar.Key!=selected).Zip(target.Columns.Where(c=>c.Scalar.Key!=selected)).Any(x=>!Logical(x.First,x.Second)))return null;
            var before=Capture(target.Columns,rows.Values);var history=L.DecodeMissing(b.Native,b.HistoricalMissing)!;
            return new(source,target,selected,a.CurrentDefault.Value,history,before,H(new{Scope="pg_broad_default_future_v1",source,target,selected,Future=a.CurrentDefault.Value,history,before}));
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or InvalidOperationException or NullReferenceException){return null;}
    }
    internal static bool FutureAfter(FutureRule rule,Table observedSource,Table target,Rows afterRows)=>
        FutureAfterFailure(rule,observedSource,target,afterRows) is null;

    // Fixed diagnostic categories only. No native data, identifiers, SQL,
    // hashes or credential details are emitted.
    internal static string? FutureAfterFailure(FutureRule rule,Table observedSource,Table target,Rows afterRows)
    {
        try
        {
            if(rule is null||rule.Digest!=H(new{Scope="pg_broad_default_future_v1",source=rule.Source,target=rule.Target,selected=rule.Column,Future=rule.FutureDefault,history=rule.TargetHistory,before=rule.BeforeRows}))return "rule";
            if(H(observedSource)!=H(rule.Source))return "source";
            if(!Good(target)||!ValidRows(afterRows,target)||target.Columns.Length!=rule.Target.Columns.Length)return "observation";
            if(target.RawUnselectedSha256!=rule.Target.RawUnselectedSha256)return "raw_ledger";
            if(target.PermissionSha256!=rule.Target.PermissionSha256)return "permissions";
            if(H(target with{Columns=rule.Target.Columns,MetadataSha256=rule.Target.MetadataSha256})!=H(rule.Target))return "table";
            for(int i=0;i<target.Columns.Length;i++)
            {
                var old=rule.Target.Columns[i];var actual=target.Columns[i];
                if(old.Scalar.Key!=rule.Column){if(actual!=old)return "unselected_column";continue;}
                var desired=rule.Source.Columns[i];var history=L.DecodeMissing(actual.Native,actual.HistoricalMissing);
                if(!Logical(desired,actual)||actual.CurrentDefault?.Value!=rule.FutureDefault)return "selected_default";
                if(history!=rule.TargetHistory)return "historical_missing";
                // Actual reference: stable pg_attver token and changed native
                // attribute/attrdef tuples under owner lock; historical data unchanged.
                if(actual.AttributeVersion!=old.AttributeVersion)return "attribute_token";
                if(actual.TupleRevision is not {Valid:true} revision||!revision.ChangedFrom(old.TupleRevision))return "attribute_tuple_revision";
                if(actual.CurrentDefault is null||old.CurrentDefault is null||actual.CurrentDefault.Native.Oid==old.CurrentDefault.Native.Oid||
                    actual.DefaultRevision is not {Valid:true} defRevision||!defRevision.ChangedFrom(old.DefaultRevision))return "default_tuple_revision";
            }
            var current=Capture(target.Columns,afterRows.Values);
            return NativeScalarWitness.SameValues(current,rule.BeforeRows)?null:"rows";
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or InvalidOperationException or NullReferenceException){return "invalid_evidence";}
    }
}
