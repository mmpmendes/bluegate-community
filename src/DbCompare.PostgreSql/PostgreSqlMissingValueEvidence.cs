using System.Buffers.Binary;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // These observations are inventory only; neither pending DDL path is enabled.
    internal enum MissingValueKind { Absent, NullElement, Int4Literal }
    internal sealed record MissingValueEvidence(string ColumnId,long RelationOid,int AttributeNumber,MissingValueKind Kind,int? Literal);
    private const string MissingValuePrefix="PostgreSQL 17 int4 historical missing value v1: ";
    internal static string MissingValueCoverage(MissingValueEvidence value)=>MissingValuePrefix+ModelJson.Serialize(value);

    // PostgreSQL array_send wire format: ndim, hasnull, element OID, dimension
    // length/lower bound, element length, followed by network-order int4 bytes.
    // Never infer the historical value from the current DEFAULT or text output.
    internal static MissingValueEvidence? ObserveMissingValue(ObjectKey column,long relationOid,int attributeNumber,
        bool contextProven,bool? hasMissing,byte[]? binary)
    {
        if(!contextProven||column.Kind!=ObjectKind.Column||column.Parent is null||relationOid<=0||attributeNumber<=0||hasMissing is null)return null;
        if(hasMissing==false)return binary is null?new(column.Id,relationOid,attributeNumber,MissingValueKind.Absent,null):null;
        if(binary is null||binary.Length<24)return null;
        int Read(int offset)=>BinaryPrimitives.ReadInt32BigEndian(binary.AsSpan(offset,4));
        if(Read(0)!=1||Read(8)!=23||Read(12)!=1||Read(16)!=1)return null;
        if(Read(4)==1&&Read(20)==-1&&binary.Length==24)return new(column.Id,relationOid,attributeNumber,MissingValueKind.NullElement,null);
        if(Read(4)!=0||Read(20)!=4||binary.Length!=28)return null;
        return new(column.Id,relationOid,attributeNumber,MissingValueKind.Int4Literal,Read(24));
    }

    // Missing, duplicated, malformed or non-canonical evidence is unknown.
    internal static MissingValueEvidence? MissingValueFor(CatalogSnapshot snapshot,ObjectKey column)
    {
        try
        {
            var matches=snapshot.CoverageLimits.Where(x=>x.StartsWith(MissingValuePrefix,StringComparison.Ordinal))
                .Select(x=>(Text:x,Value:Parse<MissingValueEvidence>(x[MissingValuePrefix.Length..])))
                .Where(x=>x.Value.ColumnId==column.Id).ToArray();
            if(snapshot.Engine!=Engine.PostgreSql||column.Kind!=ObjectKind.Column||matches.Length!=1)return null;
            var v=matches[0].Value;
            if(v.RelationOid<=0||v.AttributeNumber<=0||v.Kind==MissingValueKind.NullElement||matches[0].Text!=MissingValueCoverage(v)||
                !(v.Kind switch {MissingValueKind.Absent or MissingValueKind.NullElement=>v.Literal is null,MissingValueKind.Int4Literal=>v.Literal is not null,_=>false}))return null;
            return v;
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or NullReferenceException){return null;}
    }

    // Before/after only within the same already-verified physical database.
    internal static bool MissingValueUnchanged(MissingValueEvidence? before,MissingValueEvidence? after)=>
        before is not null&&after is not null&&before==after;
}
