using System.Collections.Immutable;
using System.Globalization;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

// F1-03 required ADD DEFAULT, first closed native int4 effect descriptor.
// The source is a desired schema, never a source of destination historical
// row values. This is a pure proof contract, not an Apply gate or SQL emitter.
internal static class PostgreSqlRequiredDefaultEffect
{
    internal enum Operation { AppendRequiredDefault, ExistingDefaultFutureOnly }
    internal sealed record NativeDefault(uint Oid,int Literal,string DeparsedExpression,string RawTree,string NativeEvidenceSha256);
    internal sealed record MissingValue(bool Present,int? Literal,string? RawArray);
    internal sealed record Column(NativeScalarColumn Scalar,uint TypeOid,int Typmod,bool OrdinaryInt4,
        bool Generated,bool Identity,bool OwnedSequence,bool Dropped,ulong AttributeVersion,string RawAttributeSha256,
        NativeDefault? CurrentDefault,MissingValue Missing,PostgreSqlCatalogTupleRevision? TupleRevision=null,PostgreSqlCatalogTupleRevision? DefaultRevision=null);
    internal sealed record Table(ObjectKey Key,ulong SystemIdentifier,uint DatabaseOid,uint NamespaceOid,uint RelationOid,
        uint RelationFileNode,uint RowTypeOid,uint ArrayTypeOid,string Owner,int ColumnCount,ImmutableArray<Column> Columns,
        bool OrdinaryIndependentHeap,bool CompleteMetadata,bool ActiveEventTriggers,int ServerVersionNumber,
        string LogicalNonColumnShapeSha256,string OtherRawMetadataSha256,string PermissionStateSha256,string NativeEvidenceSha256);
    internal sealed record RowCapture(uint RelationOid,string TableNativeEvidenceSha256,
        ImmutableArray<ImmutableArray<NativeScalarValue>> Values,bool Complete,string NativeEvidenceSha256);
    internal sealed record Added(ObjectKey Key,int Position,int FutureDefault,int ExistingRowsValue,
        NativeScalarSpec Type,MissingValue SourceHistoricalMissing,string SourceDefaultEvidenceSha256);
    internal sealed record Rule(Operation Operation,Table Source,Table Target,ImmutableArray<Added> AddedColumns,
        NativeScalarRowWitness BeforeRows,NativeScalarRowWitness ExpectedRows,string OldRowsNativeEvidenceSha256,string Digest)
    {
        internal bool CanApply=>false;
        internal bool RequiresNativeTrial=>true;
        internal bool RequiresExistingRowsConfirmation=>Operation==Operation.AppendRequiredDefault&&BeforeRows.RowCount>0;
    }
    internal sealed record FutureOnlyRule(ObjectKey Column,int Position,int NewDefault,MissingValue TargetHistoricalMissing,string Digest)
    {
        internal Operation Operation=>Operation.ExistingDefaultFutureOnly;
        internal bool ChangesExistingRows=>false;
        internal bool CanApply=>false;
    }
    private static string H(object x)=>ModelJson.Hash(ModelJson.Serialize(x));
    private static bool Hash(string? s)=>NativeScalarContract.IsDigest(s);
    private static string N(int n)=>n.ToString(CultureInfo.InvariantCulture);
    private static bool PlainName(string? s)=>s is {Length:>0 and <=63}&&char.IsAsciiLetter(s[0])&&s.All(c=>char.IsAsciiLetterLower(c)||char.IsAsciiDigit(c)||c=='_');
    private static string CanonicalDefault(int n)=>n<0?"'"+N(n)+"'::integer":N(n);

    // The independent raw int4 CONST parser is already in the provider's
    // ordinary component contract; reuse it rather than accepting executable
    // expressions or inventing another AST vocabulary.
    private static bool DefaultValid(NativeDefault? d)=>d is null||
        d.Oid>0&&d.DeparsedExpression==CanonicalDefault(d.Literal)&&Hash(d.NativeEvidenceSha256)&&
        d.RawTree is {Length:>0 and <=65536}&&PostgreSqlAdapter.OrdinaryTableComponents.DecodeNativeInt4Constant(d.RawTree)==d.Literal;
    private static bool MissingValid(MissingValue? m)=>m is not null&&
        PostgreSqlAdapter.TryAddDefaultMissingLiteral(m.Present,m.RawArray,out var literal)&&literal==m.Literal;

    private static bool Valid(Column c,ObjectKey table,int position)
    {
        if(c is null||c.Scalar is null||c.Scalar.Key is not {Kind:ObjectKind.Column}||c.Scalar.Key.Schema!=table.Schema||
            c.Scalar.Key.Parent!=table.Name||!PlainName(c.Scalar.Key.Name)||c.Scalar.Ordinal!=position||
            c.TypeOid!=23||c.Typmod!=-1||!c.OrdinaryInt4||c.Generated||c.Identity||c.OwnedSequence||c.Dropped||
            c.AttributeVersion==0||!Hash(c.RawAttributeSha256)||!DefaultValid(c.CurrentDefault)||!MissingValid(c.Missing)||
            NativeScalarContract.ValidateColumn(c.Scalar).Type!=new NativeScalarSpec(Engine.PostgreSql,NativeScalarKind.Int))return false;
        // A NULL missing datum isn't represented by this initial ordinary int4
        // native witness. Source historical values may differ from current
        // defaults and can also be absent after a rewrite.
        return true;
    }
    private static bool Valid(Table t)
    {
        if(t is null||t.Key is not {Kind:ObjectKind.Table,Parent:null}||!PlainName(t.Key.Schema)||!PlainName(t.Key.Name)||
            t.SystemIdentifier==0||t.DatabaseOid==0||t.NamespaceOid==0||t.RelationOid==0||t.RelationFileNode==0||
            t.RowTypeOid==0||t.ArrayTypeOid==0||t.RowTypeOid==t.ArrayTypeOid||!PlainName(t.Owner)||
            !t.OrdinaryIndependentHeap||!t.CompleteMetadata||t.ActiveEventTriggers||t.ServerVersionNumber!=170012||
            !Hash(t.LogicalNonColumnShapeSha256)||!Hash(t.OtherRawMetadataSha256)||!Hash(t.PermissionStateSha256)||!Hash(t.NativeEvidenceSha256)||
            t.Columns.IsDefaultOrEmpty||t.ColumnCount!=t.Columns.Length||t.ColumnCount>1024||
            t.Columns.Select((c,i)=>Valid(c,t.Key,i+1)).Any(ok=>!ok)||
            t.Columns.Select(c=>c.Scalar.Key.Id).Distinct(StringComparer.Ordinal).Count()!=t.ColumnCount)return false;
        var defaults=t.Columns.Where(c=>c.CurrentDefault is not null).Select(c=>c.CurrentDefault!.Oid).ToArray();
        return defaults.Distinct().Count()==defaults.Length;
    }
    private static bool SameLogicalColumn(Column a,Column b)=>a.Scalar==b.Scalar&&a.TypeOid==b.TypeOid&&a.Typmod==b.Typmod&&
        a.CurrentDefault?.Literal==b.CurrentDefault?.Literal;
    private static bool ValidPair(Table source,Table target)=>Valid(source)&&Valid(target)&&source.Key==target.Key&&source.Owner==target.Owner&&
        (source.SystemIdentifier,source.DatabaseOid)!=(target.SystemIdentifier,target.DatabaseOid)&&source.LogicalNonColumnShapeSha256==target.LogicalNonColumnShapeSha256;
    private static ImmutableArray<NativeScalarColumn> Scalars(IEnumerable<Column> c)=>c.Select(x=>x.Scalar).ToImmutableArray();
    private static bool ValidRows(RowCapture capture,Table table)=>capture is not null&&capture.Complete&&capture.RelationOid==table.RelationOid&&
        capture.TableNativeEvidenceSha256==table.NativeEvidenceSha256&&Hash(capture.NativeEvidenceSha256)&&!capture.Values.IsDefault;

    private static string Digest(Rule proof)=>H(new{Scope="pg_required_default_effect_v1",proof.Operation,proof.Source,proof.Target,proof.AddedColumns,
        proof.BeforeRows,proof.ExpectedRows,proof.OldRowsNativeEvidenceSha256});

    // A complete ordered suffix, no interleaving, no omitted extra column,
    // all pre-existing native column logical definitions exactly equivalent.
    // Old missing-value history need not be the same across independent DBs.
    internal static Rule? Describe(Table source,Table target,ImmutableArray<ObjectKey> selection,RowCapture targetRows)
    {
        try
        {
            if(!ValidPair(source,target)||!ValidRows(targetRows,target)||source.ColumnCount<=target.ColumnCount||
                selection.IsDefaultOrEmpty||selection.Length!=source.ColumnCount-target.ColumnCount||
                !selection.SequenceEqual(source.Columns.Skip(target.ColumnCount).Select(c=>c.Scalar.Key))||
                !source.Columns.Take(target.ColumnCount).Zip(target.Columns).All(x=>SameLogicalColumn(x.First,x.Second)))return null;
            var appended=source.Columns.Skip(target.ColumnCount).ToArray();
            if(appended.Any(c=>c.Scalar.Nullable||c.CurrentDefault is null))return null;
            var added=appended.Select(c=>new Added(c.Scalar.Key,c.Scalar.Ordinal,c.CurrentDefault!.Literal,c.CurrentDefault.Literal,
                c.Scalar.Type,c.Missing,c.CurrentDefault.NativeEvidenceSha256)).ToImmutableArray();
            var before=NativeScalarWitness.Capture(Scalars(target.Columns),targetRows.Values);
            // Compute exact expected full tuples, not a separate per-column
            // count/hash: duplicates, NULLs and original cross-column pairing
            // remain significant. This never reads or copies source rows.
            var expectedColumns=Scalars(target.Columns.Concat(appended));
            var suffixValues=added.Select(c=>NativeScalarValue.Integer(c.ExistingRowsValue)).ToImmutableArray();
            var extended=targetRows.Values.Select(row=>row.AddRange(suffixValues));
            var expected=NativeScalarWitness.Capture(expectedColumns,extended);
            var draft=new Rule(Operation.AppendRequiredDefault,source,target,added,before,expected,targetRows.NativeEvidenceSha256,"");
            return draft with{Digest=Digest(draft)};
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or InvalidOperationException or NullReferenceException){return null;}
    }

    // Existing SET DEFAULT affects future inserts only, including a column
    // originally appended using a different historical missing value. It
    // cannot be reframed as ADD required default or historical fill.
    internal static FutureOnlyRule? DescribeExistingFutureDefault(Table source,Table target,ObjectKey selected)
    {
        try
        {
            if(!ValidPair(source,target)||source.ColumnCount!=target.ColumnCount)return null;
            var desired=source.Columns.SingleOrDefault(c=>c.Scalar.Key==selected);
            var existing=target.Columns.SingleOrDefault(c=>c.Scalar.Key==selected);
            if(desired is null||existing is null||desired.CurrentDefault is not {} d||existing.CurrentDefault?.Literal==d.Literal||
                desired.Scalar.Key!=existing.Scalar.Key||desired.Scalar.Ordinal!=existing.Scalar.Ordinal||desired.Scalar.Type!=existing.Scalar.Type||
                desired.Scalar.Nullable!=existing.Scalar.Nullable||
                source.Columns.Where(c=>c.Scalar.Key!=selected).Zip(target.Columns.Where(c=>c.Scalar.Key!=selected)).Any(x=>!SameLogicalColumn(x.First,x.Second)))return null;
            return new(selected,desired.Scalar.Ordinal,d.Literal,existing.Missing,
                H(new{Scope="pg_existing_default_future_only_v1",Source=source,Target=target,Column=selected,Default=d.Literal,PreserveHistoricalMissing=existing.Missing}));
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or InvalidOperationException or NullReferenceException){return null;}
    }

    // Caller must supply independently captured source and writer-transaction
    // destination observations. The first fast-default native recorte expects
    // unchanged heap file, all old column raw versions/history exactly
    // preserved, and every new missing value equal to the reviewed literal.
    internal static bool MatchesAfter(Rule proof,Table observedSource,Table after,RowCapture rows)
    {
        try
        {
            if(proof is null||proof.Operation!=Operation.AppendRequiredDefault||proof.Digest!=Digest(proof)||!Valid(after)||!ValidRows(rows,after)||
                !Valid(proof.Source)||!Valid(proof.Target)||H(observedSource)!=H(proof.Source)||proof.AddedColumns.IsDefaultOrEmpty||
                after.ColumnCount!=proof.Target.ColumnCount+proof.AddedColumns.Length||
                after.NativeEvidenceSha256==proof.Target.NativeEvidenceSha256||
                H(after with{ColumnCount=proof.Target.ColumnCount,Columns=proof.Target.Columns,NativeEvidenceSha256=proof.Target.NativeEvidenceSha256})!=H(proof.Target)||
                !after.Columns.Take(proof.Target.ColumnCount).SequenceEqual(proof.Target.Columns))return false;
            foreach(var (item,column) in proof.AddedColumns.Zip(after.Columns.Skip(proof.Target.ColumnCount)))
            {
                var planned=proof.Source.Columns[item.Position-1];
                if(column.Scalar!=planned.Scalar||column.Scalar.Key!=item.Key||column.Scalar.Ordinal!=item.Position||column.Scalar.Nullable||
                    column.CurrentDefault?.Literal!=item.FutureDefault||item.ExistingRowsValue!=item.FutureDefault||
                    !column.Missing.Present||column.Missing.Literal!=item.ExistingRowsValue||
                    column.Missing.RawArray!="{"+N(item.ExistingRowsValue)+"}")return false;
            }
            var actual=NativeScalarWitness.Capture(Scalars(after.Columns),rows.Values);
            var prefix=NativeScalarWitness.Capture(Scalars(proof.Target.Columns),rows.Values.Select(row=>row.Take(proof.Target.ColumnCount).ToImmutableArray()));
            return actual==proof.ExpectedRows&&prefix==proof.BeforeRows;
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or InvalidOperationException or NullReferenceException or IndexOutOfRangeException){return false;}
    }
}
