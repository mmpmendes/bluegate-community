using System.Collections.Immutable;
using DbCompare.Core;
using P=DbCompare.SqlServer.SqlServerMixedAdditionalSuffix;
using A=DbCompare.SqlServer.SqlServerAdditionalScalar;

namespace DbCompare.SqlServer;

// Closed native preparation for only the independent large mixed MAX
// reference shape. No adapter/normal Web route invokes this contract. An
// actual committed reference must select the pattern before qualification.
internal static class SqlServerMixedMaxSuffixClosed
{
    internal static bool NativeGatePassed=>false;
    internal static bool WebGatePassed=>false;
    internal enum Pattern { OneLob,OneLobAndRowOverflow }
    internal sealed record ReferenceRule(Pattern Pattern,string ReceiptSha256);
    // Independent native B/A/R plus separate committed C and future probe
    // reference, 32/32 checks, commit 3bc1304, source fdbbcdb1. This is
    // a physical rule only, not product-native or normal-Web admission.
    internal static ReferenceRule? QualifiedReference=>new(Pattern.OneLobAndRowOverflow,"7b6a3334cf004f187944a3ebd9eba69907f7cec71719ec6cbbfc3ced3fccc37f");
    internal sealed record Unit(long Id,int Type,long Container,int Filegroup);
    internal sealed record Layout(int ObjectId,int Filegroup,long Partition,long Hobt,int LobFilegroup,ImmutableArray<Unit> Units)
    {
        internal bool Valid=>ObjectId>0&&Filegroup>0&&Partition>0&&Hobt>0&&!Units.IsDefaultOrEmpty&&
            Units.SequenceEqual(Units.OrderBy(x=>x.Id))&&Units.Select(x=>x.Id).Distinct().Count()==Units.Length&&Units.Select(x=>x.Type).Distinct().Count()==Units.Length&&
            Units.Count(x=>x.Type==1)==1&&Units.All(x=>x.Id>0&&x.Type is >=1 and <=3&&x.Filegroup==Filegroup&&x.Container==(x.Type==2?Partition:Hobt))&&
            LobFilegroup==(Units.Any(x=>x.Type==2)?Filegroup:0);
        internal bool Same(Layout? other)=>other is not null&&Valid&&other.Valid&&ObjectId==other.ObjectId&&Filegroup==other.Filegroup&&Partition==other.Partition&&
            Hobt==other.Hobt&&LobFilegroup==other.LobFilegroup&&Units.SequenceEqual(other.Units);
    }
    internal sealed record Transition(Pattern Pattern,Layout Original,Layout Observed,ImmutableArray<Unit> Added);
    // Classify candidate evidence, not infer admissibility. Actual independent
    // reference must establish which pattern occurs (including rollback and
    // a separately committed exact readback) before selecting a rule.
    internal static Transition? Classify(Layout before,Layout after)
    {
        if(!before.Valid||!after.Valid||before.ObjectId!=after.ObjectId||before.Filegroup!=after.Filegroup||before.Partition!=after.Partition||before.Hobt!=after.Hobt||
            before.Units is not [var inRow]||inRow.Type!=1||before.LobFilegroup!=0||after.LobFilegroup!=before.Filegroup||!after.Units.Contains(inRow))return null;
        var added=after.Units.Where(x=>x!=inRow).ToImmutableArray();
        if(added.Any(x=>x.Id==inRow.Id))return null;
        var types=added.Select(x=>x.Type).Order().ToArray();
        Pattern? pattern=types is [2]?Pattern.OneLob:types is [2,3]?Pattern.OneLobAndRowOverflow:null;
        return pattern is {} kind?new(kind,before,after,added):null;
    }
    internal const long ByteLimit=8L*1024*1024;
    // Future live reader must ask DATALENGTH first and use a server-side
    // byte bound before fetching varbinary(max), never decode/re-encode or
    // materialize a payload outside the reviewed byte budget.
    internal static A.Cell? CompleteBytes(A.Shape shape,long? nativeLength,byte[]? observed)
    {
        if(!shape.IsMax)return null;
        if(nativeLength is null)return shape.Nullable&&observed is null?A.Cell.Null:null;
        if(nativeLength<0||nativeLength>ByteLimit||observed is null||observed.LongLength!=nativeLength||
            nativeLength>shape.MaximumNativeBytes||shape.Kind==A.Kind.NVarCharMax&&nativeLength%2!=0)return null;
        return A.Cell.Raw(nativeLength.Value,observed.ToImmutableArray());
    }

    internal sealed record BoundBytes(P.Proposal Proposal,ImmutableArray<P.ColumnBinding> Old,ImmutableArray<P.ColumnBinding> All,
        P.RowsWitness Source,P.Historical Historical);
    // Full raw MAX bytes via the existing native scalar codec. Metadata
    // must independently bind these exact reference codepages (not infer)
    // and no other MAX shape enters the prepared profile.
    internal static BoundBytes? BindBytes(P.Proposal p,ImmutableArray<A.NativeMetadata> meta,ImmutableArray<A.NativeMetadata> targetMeta,ImmutableArray<ImmutableArray<P.Cell>> source,ImmutableArray<ImmutableArray<P.Cell>> target)
    {
        if(!P.ExactProposal(p)||!P.MaxProfile(p)||meta.IsDefault||meta.Length!=p.All.Length||targetMeta.IsDefault||!targetMeta.SequenceEqual(meta.Take(p.Old.Length))||source.IsDefault||target.IsDefault)return null;
        var bindings=ImmutableArray.CreateBuilder<P.ColumnBinding>();
        foreach(var pair in p.All.Zip(meta))
        {
            var c=pair.First;var m=pair.Second;
            if(c.FiniteShape is {} f)
            {
                if(m.MajorVersion!=16||m.ColumnId!=c.Ordinal||m.SystemTypeId!=f.SystemTypeId||m.UserTypeId!=f.SystemTypeId||m.MaxLength!=f.Bytes||
                    m.Precision!=f.Precision||m.Scale!=f.Scale||m.Nullable!=c.Nullable||m.Collation is not null||m.CodePage is not null)return null;
                bindings.Add(new(c,null));continue;
            }
            if(c.Extra is not {} shape||!shape.IsMax||m.CodePage!=(shape.Kind switch{A.Kind.VarCharMax=>65001,A.Kind.NVarCharMax=>1252,_=>(int?)null})||
                A.Bind(shape,m,A.Representation.MaxCompleteBytes,P.ExtraProjection) is not {} bound)return null;
            bindings.Add(new(c,bound));
        }
        var all=bindings.ToImmutable();var old=all.Take(p.Old.Length).ToImmutableArray();
        // The large-reference profile does not silently admit the separate
        // short MAX fixture. At least one complete native source tuple must
        // have a genuine >8000-byte value in *each* of the three MAX columns.
        if(!source.Any(row=>row.Length==all.Length&&all.Select((binding,i)=>(binding,i)).Where(x=>x.binding.Entry.Extra?.IsMax==true)
            .All(x=>row[x.i]?.Extra is {IsNull:false,NativeLength:>8000})))return null;
        if(P.CaptureRows(all,source) is not {} actual||P.Review(p,old,all,target) is not {} historical)return null;
        return new(p,old,all,actual,historical);
    }
    internal sealed record PhysicalReview(BoundBytes Bytes,ObservedSqlDatabase SourceIdentity,ObservedSqlDatabase TargetIdentity,Layout Source,Layout Target,ReferenceRule Reference,string EffectSha256);
    internal sealed record Consent(string EffectSha256,string HistoricalEffectSha256,int Rows,long Cells,bool HistoricalConfirmed,bool PhysicalConfirmed,bool Backup,bool Maintenance,bool Reviewed);
    // The effect binds the complete catalog proposal and typed row/metadata
    // witnesses, exact original physical identities, and recorded reference
    // pattern. No caller-supplied pattern enables this closed preparation.
    static string Effect(BoundBytes rows,ObservedSqlDatabase sourceIdentity,ObservedSqlDatabase targetIdentity,Layout source,Layout target,ReferenceRule reference)=>ModelJson.Hash(ModelJson.Serialize(new{
        Scope="sql_mixed_max_suffix_physical_closed_v1",rows.Proposal.Digest,SourceRows=rows.Source,Historical=rows.Historical.EffectSha256,
        rows.Historical.Before,rows.Historical.Expected,rows.Historical.RequiredCells,SourceIdentity=sourceIdentity,TargetIdentity=targetIdentity,Source=source,Target=target,Reference=reference}));
    internal static PhysicalReview? Prepare(BoundBytes bytes,ObservedSqlDatabase sourceIdentity,ObservedSqlDatabase targetIdentity,Layout source,Layout target)
    {
        if(QualifiedReference is not {} reference||!NativeScalarContract.IsDigest(reference.ReceiptSha256)||!P.MaxProfile(bytes.Proposal)||!P.ExactProposal(bytes.Proposal)||
            !SqlServerDropExport.Distinct(sourceIdentity,targetIdentity)||!source.Valid||!source.Units.Any(x=>x.Type==2)||!target.Valid||target.Units is not [{Type:1}]||target.LobFilegroup!=0)return null;
        return new(bytes,sourceIdentity,targetIdentity,source,target,reference,Effect(bytes,sourceIdentity,targetIdentity,source,target,reference));
    }
    internal static bool Accepts(PhysicalReview r,Consent c)=>QualifiedReference==r.Reference&&NativeGatePassed&&
        r.EffectSha256==Effect(r.Bytes,r.SourceIdentity,r.TargetIdentity,r.Source,r.Target,r.Reference)&&c.EffectSha256==r.EffectSha256&&
        c.HistoricalEffectSha256==r.Bytes.Historical.EffectSha256&&c.Rows==r.Bytes.Historical.Before.Count&&c.Cells==r.Bytes.Historical.RequiredCells&&
        c.HistoricalConfirmed&&c.PhysicalConfirmed&&c.Backup&&c.Maintenance&&c.Reviewed;
    internal sealed record ObservedWitness(PhysicalReview Review,Transition Transition,string ObservedSha256);
    static string WitnessDigest(PhysicalReview review,Transition transition)=>ModelJson.Hash(ModelJson.Serialize(new{
        Scope="sql_mixed_max_suffix_observed_v1",review.EffectSha256,transition.Pattern,transition.Original,transition.Observed,transition.Added}));
    // Actual native writer binds this observation under the same exclusive
    // transaction. Closed gates and reference identity still required.
    internal static ObservedWitness? Observe(PhysicalReview r,Consent c,Layout lockedBefore,Layout lockedAfter)
    {
        if(!Accepts(r,c)||!r.Target.Same(lockedBefore)||Classify(lockedBefore,lockedAfter) is not {} transition||transition.Pattern!=r.Reference.Pattern)return null;
        return new(r,transition,WitnessDigest(r,transition));
    }
    internal static bool Committed(ObservedWitness w,ObservedSqlDatabase independentIdentity,Layout recreatedIndependent)=>
        QualifiedReference==w.Review.Reference&&NativeGatePassed&&independentIdentity==w.Review.TargetIdentity&&
        w.Review.Target.Same(w.Transition.Original)&&Classify(w.Transition.Original,w.Transition.Observed) is {} derived&&
        derived.Pattern==w.Review.Reference.Pattern&&derived.Pattern==w.Transition.Pattern&&derived.Added.SequenceEqual(w.Transition.Added)&&
        w.Transition.Observed.Same(recreatedIndependent)&&w.ObservedSha256==WitnessDigest(w.Review,w.Transition);
    internal static bool RolledBack(PhysicalReview r,ObservedSqlDatabase independentIdentity,Layout recreatedIndependent)=>
        QualifiedReference==r.Reference&&NativeGatePassed&&independentIdentity==r.TargetIdentity&&r.Target.Same(recreatedIndependent);
    internal static string? Warning(ReferenceRule rule)=>QualifiedReference==rule?rule.Pattern switch
    {
        Pattern.OneLob=>"The exact mixed native append adds one LOB allocation unit in the same original heap/partition/filegroup; original units remain.",
        Pattern.OneLobAndRowOverflow=>"The exact mixed native append adds one LOB and one ROW_OVERFLOW allocation unit in the same original heap/partition/filegroup; original units remain.",
        _=>null
    }:null;
}
