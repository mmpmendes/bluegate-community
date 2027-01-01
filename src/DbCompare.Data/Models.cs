using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DbCompare.Core;

namespace DbCompare.Data;
public enum DataKind { Integer, Decimal, Boolean, Text, Binary, Guid, Date, Timestamp, OffsetTimestamp, Time, Floating, Json, Unsupported }
public sealed record TableRef(string Schema,string Table);
// Local evidence for one relation, never compared across databases. It is not
// a durable globally unique ID; catalog version changes invalidate a review.
public sealed record RelationIdentity(Engine Engine,string ObjectId,string Incarnation,string CatalogVersion);
public static class RelationIdentityGuard
{
    public static bool IsComplete(Engine engine,RelationIdentity? identity)=>
        identity is not null&&identity.Engine==engine&&Enum.IsDefined(engine)&&
        !string.IsNullOrWhiteSpace(identity.ObjectId)&&!string.IsNullOrWhiteSpace(identity.Incarnation)&&
        !string.IsNullOrWhiteSpace(identity.CatalogVersion)&&
        (engine!=Engine.PostgreSql||identity.Incarnation is not ("0" or "1" or "2"));
    public static void Check(RelationIdentity? expected,RelationIdentity? actual)
    {
        if(expected is null||actual is null||!IsComplete(expected.Engine,expected)||!IsComplete(actual.Engine,actual))
            throw new PlanBlockedException("relation_identity_unavailable","Table identity cannot be established; recompare with sufficient metadata visibility.");
        if(expected!=actual)throw new PlanBlockedException("relation_changed","Reviewed table identity changed; recompare before applying.");
    }
    public static bool ManifestIdentitiesComplete(DataManifest manifest)=>
        IsComplete(manifest.Engine,manifest.SourceRelation)&&IsComplete(manifest.Engine,manifest.TargetRelation);
}
public sealed record DataColumn(string Name,int Ordinal,DataKind Kind,string NativeType,bool Nullable,bool Identity,bool Generated,
    string? Collation,bool Supported,string? UnsupportedReason);
public sealed record KeyCandidate(string Name,ImmutableArray<string> Columns,bool Primary,bool AllNotNull,bool Enforced);
public sealed record ForeignKey(string Name,TableRef RelatedTable,ImmutableArray<string> Columns,ImmutableArray<string> RelatedColumns,bool Incoming,string DeleteAction,string UpdateAction="unknown");
public sealed record TableShape(TableRef Table,ImmutableArray<DataColumn> Columns,ImmutableArray<KeyCandidate> Keys,
    ImmutableArray<ForeignKey> ForeignKeys,bool HasTriggers,bool SpecialTable,string SemanticFingerprint="",bool WriteRestricted=false,bool HasSequenceDefault=false,bool CompleteDependencyMetadata=false)
{
    [JsonIgnore] public string Fingerprint=>ModelJson.Hash(ModelJson.Serialize(this));
}
public sealed record Cell(DataKind Kind,string? Value)
{
    [JsonIgnore] public bool IsNull=>Value is null;
}
public sealed record DataRow(ImmutableArray<Cell> Key,ImmutableArray<Cell> Cells);
public sealed record CellChange(string Id,string Column,Cell? Source,Cell? Target,bool Selectable,string? UnsupportedReason);
public sealed record AlignedDataRow(long Ordinal,string Id,AlignmentState State,DataRow? Source,DataRow? Target,
    ImmutableArray<CellChange> Changes,bool RowSelectable,string? UnsupportedReason);
public sealed record DataCounts(long Equal,long Different,long SourceOnly,long TargetOnly,long Indeterminate)
{
    public long Total=>Equal+Different+SourceOnly+TargetOnly+Indeterminate;
}
public sealed record DataMetrics(long DurationMs,long LogicalPayloadBytes,long? ProviderBytesRead,long? ProviderBytesWritten,long PeakWorkingSetBytes,long SpoolBytes,
    string ProviderMetricDescription);
public sealed record DataManifest(Engine Engine,EndpointIdentity SourceEndpoint,EndpointIdentity TargetEndpoint,TableShape Source,TableShape Target,
    ImmutableArray<string> Key,bool UserMappedKey,bool ReportOnly,string? ReportOnlyReason,long SourceRows,long TargetRows,DataCounts Counts,
    string SourceDataFingerprint,string TargetDataFingerprint,string SpoolSha256,DataMetrics Metrics,ImmutableArray<string> Warnings,string SpoolFormat="compact-values-v2",long MaxSpoolBytes=2L*1024*1024*1024,long DiskReserveBytes=2L*1024*1024*1024,RelationIdentity? SourceRelation=null,RelationIdentity? TargetRelation=null)
{
    [JsonIgnore] public string Id=>ModelJson.Hash(ModelJson.Serialize(this));
}
public sealed record DataPage(AlignmentFilter Filter,long After,int Limit,ImmutableArray<AlignedDataRow> Rows,long? NextAfter,DataCounts Counts);
public sealed record BoundValue(string Name,string Column,DataKind Kind,string NativeType,string? Value);
public sealed record DataOperation(string RowId,ChangeAction Action,ImmutableArray<string> SelectedColumnIds,string SqlTemplate,
    ImmutableArray<BoundValue> Parameters,string PreviewSql,int ExpectedAffectedRows,ImmutableArray<Risk> Risks);
public sealed record DataExportPlan(Engine Engine,EndpointIdentity SourceEndpoint,EndpointIdentity TargetEndpoint,TableRef Table,string ManifestId,
    string SourceFingerprint,string TargetFingerprint,string SourceSchemaFingerprint,string TargetSchemaFingerprint,string SpoolSha256,
    ImmutableArray<string> Selected,ImmutableArray<DataOperation> Operations,ImmutableArray<string> Warnings,bool DestructiveAllowed,bool IdentityAllowed,string Script)
{
    public string ScriptSha256=>ModelJson.Hash(Script);
    public string PlanSha256=>ModelJson.Hash(ModelJson.Serialize(new{Engine,SourceEndpoint,TargetEndpoint,Table,ManifestId,SourceFingerprint,TargetFingerprint,
        SourceSchemaFingerprint,TargetSchemaFingerprint,SpoolSha256,Selected,Operations,Warnings,DestructiveAllowed,IdentityAllowed,ScriptSha256}));
}
public static class DataRules
{
    public static bool KeyType(DataKind kind)=>kind is DataKind.Integer or DataKind.Decimal or DataKind.Text or DataKind.Binary or DataKind.Guid;
    public static ImmutableArray<string> ChooseKey(TableShape a,TableShape b,ImmutableArray<string> requested)
    {
        if(requested.Length!=0)
        {
            if(requested.Distinct(StringComparer.Ordinal).Count()!=requested.Length)throw new PlanBlockedException("duplicate_key_columns","Mapped key columns must be distinct");
            foreach(var name in requested)
            {
                var ac=a.Columns.SingleOrDefault(x=>x.Name==name);var bc=b.Columns.SingleOrDefault(x=>x.Name==name);
                if(ac is null||bc is null||!ac.Supported||!bc.Supported||!KeyType(ac.Kind)||ac.Kind!=bc.Kind)
                    throw new PlanBlockedException("invalid_key_mapping","Mapped key contains an absent or unsupported column");
            }
            return requested;
        }
        foreach(var k in a.Keys.Where(k=>k.Enforced&&k.AllNotNull).OrderByDescending(k=>k.Primary).ThenBy(k=>k.Name,StringComparer.Ordinal))
            if(b.Keys.Any(j=>j.Enforced&&j.AllNotNull&&j.Columns.SequenceEqual(k.Columns,StringComparer.Ordinal))&&
               k.Columns.All(name=>a.Columns.Any(c=>c.Name==name&&c.Supported&&KeyType(c.Kind))))
                return k.Columns;
        return [];
    }
    public static bool ShapesCompatible(TableShape a,TableShape b)
    {
        // Match by exact column identity; ordinal drift is never guessed as a mapping.
        return a.Columns.Select(x=>(x.Name,x.Kind,x.NativeType,x.Nullable,x.Identity,x.Generated,x.Collation,x.Supported))
            .SequenceEqual(b.Columns.Select(x=>(x.Name,x.Kind,x.NativeType,x.Nullable,x.Identity,x.Generated,x.Collation,x.Supported)));
    }
    public static string RowId(TableRef table,ImmutableArray<Cell> key)
    {
        using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendString(sha,table.Schema);AppendString(sha,table.Table);
        foreach(var value in key)AppendCell(sha,value);
        return "row:"+Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
    }
    public static string ColumnId(string row,string col)=>"cell:"+ModelJson.Hash(row+"\0"+col);
    public static void AppendString(IncrementalHash hash,string? text)
    {
        Span<byte> length=stackalloc byte[4];
        if(text is null){System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(length,-1);hash.AppendData(length);return;}
        var bytes=Encoding.UTF8.GetBytes(text);System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(length,bytes.Length);hash.AppendData(length);hash.AppendData(bytes);
    }
    public static void AppendCell(IncrementalHash h,Cell cell)
    {
        Span<byte> kind=stackalloc byte[1];kind[0]=(byte)cell.Kind;h.AppendData(kind);AppendString(h,cell.Value);
    }
    public static int CompareKey(Engine engine,ImmutableArray<Cell> a,ImmutableArray<Cell> b)
    {
        if(a.Length!=b.Length)throw new PlanBlockedException("key_shape","Key shapes differ");
        for(var i=0;i<a.Length;i++)
        {
            var x=a[i];var y=b[i];
            if(x.IsNull||y.IsNull||x.Kind!=y.Kind)throw new PlanBlockedException("invalid_key","Null or incompatible key");
            var l=x.Value!;var r=y.Value!;
            int c=x.Kind switch{
                DataKind.Integer=>long.Parse(l,CultureInfo.InvariantCulture).CompareTo(long.Parse(r,CultureInfo.InvariantCulture)),
                DataKind.Decimal=>CompareDecimal(l,r),
                DataKind.Guid=>StringComparer.Ordinal.Compare(l,r),
                DataKind.Text=>(engine==Engine.SqlServer?Encoding.Unicode.GetBytes(l):Encoding.UTF8.GetBytes(l)).AsSpan().SequenceCompareTo(engine==Engine.SqlServer?Encoding.Unicode.GetBytes(r):Encoding.UTF8.GetBytes(r)),
                DataKind.Binary=>Convert.FromBase64String(l).AsSpan().SequenceCompareTo(Convert.FromBase64String(r)),
                _=>throw new PlanBlockedException("unsupported_key_type","Unsupported key comparison")
            };
            if(c!=0)return c;
        }
        return 0;
    }
    public static string DecimalCanonical(string value)
    {
        if(value is "NaN" or "Infinity" or "-Infinity")return value;
        var negative=value.StartsWith('-');if(negative||value.StartsWith('+'))value=value[1..];
        var parts=value.Split('.');
        if(parts.Length>2||parts.Any(p=>p.Any(c=>!char.IsAsciiDigit(c))))throw new PlanBlockedException("decimal_format","Unexpected numeric representation");
        var whole=parts[0].TrimStart('0');if(whole.Length==0)whole="0";
        var frac=parts.Length==2?parts[1].TrimEnd('0'):"";
        return (negative&&(whole!="0"||frac.Length!=0)?"-":"")+whole+(frac.Length!=0?"."+frac:"");
    }
    private static int CompareDecimal(string left,string right)
    {
        int Rank(string x)=>x switch{"-Infinity"=>0,"Infinity"=>2,"NaN"=>3,_=>1};
        var rank=Rank(left).CompareTo(Rank(right));if(rank!=0)return rank;if(Rank(left)!=1)return 0;
        var negL=left.StartsWith('-');var negR=right.StartsWith('-');if(negL!=negR)return negL?-1:1;
        if(negL)left=left[1..];if(negR)right=right[1..];
        var a=left.Split('.');var b=right.Split('.');
        var v=a[0].Length.CompareTo(b[0].Length);
        if(v==0)v=StringComparer.Ordinal.Compare(a[0],b[0]);
        if(v==0)
        {
            var af=a.Length>1?a[1]:"";var bf=b.Length>1?b[1]:"";var max=Math.Max(af.Length,bf.Length);
            for(var i=0;i<max&&v==0;i++)v=(i<af.Length?af[i]:'0').CompareTo(i<bf.Length?bf[i]:'0');
        }
        return negL?-v:v;
    }
    public static AlignedDataRow Align(TableShape shape,long ordinal,DataRow? source,DataRow? target)
    {
        var row=source??target??throw new InvalidOperationException();
        var id=RowId(shape.Table,row.Key);
        var state=source is null?AlignmentState.TargetOnly:target is null?AlignmentState.SourceOnly:
            source.Cells.SequenceEqual(target.Cells)?AlignmentState.Equal:AlignmentState.Different;
        ImmutableArray<CellChange> changes=[];
        bool writable=!shape.HasTriggers&&!shape.SpecialTable;
        if(source is not null&&target is not null&&state==AlignmentState.Different)
        {
            var builder=ImmutableArray.CreateBuilder<CellChange>();
            for(var i=0;i<shape.Columns.Length;i++)
            {
                var c=shape.Columns[i];if(source.Cells[i]==target.Cells[i])continue;
                var selectable=writable&&c.Supported&&!c.Identity&&!c.Generated;
                builder.Add(new(ColumnId(id,c.Name),c.Name,source.Cells[i],target.Cells[i],selectable,selectable?null:"Generated/identity/unsupported/trigger-protected column is not selectable"));
            }
            changes=builder.ToImmutable();
        }
        return new(ordinal,id,state,source,target,changes,writable&&state!=AlignmentState.Equal&&
            (state!=AlignmentState.Different||changes.Any(c=>c.Selectable)),writable?null:"Triggers or special table block data writes");
    }
}
