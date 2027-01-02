using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // These are independently qualified only after the closed native and
    // actual normal Web fixtures pass; neither existing gate can admit them.
    public static bool AdditionalDirectNullProductWebQualified=>false;
    public static bool AdditionalFillProductWebQualified=>false;
    internal static bool AdditionalDirectNullAdmittedFamily(string type)=>type is "real" or "double precision" or "time with time zone" or
        "time(3) with time zone" or "interval" or "interval day to second(3)";
    internal static bool AdditionalFillAdmittedFamily(string type)=>type is "real" or "double precision" or "time with time zone" or "interval";

    // Recognize additional null-only changes even if the exact native scope
    // is ineligible; the generic exporter/dispatcher must not bypass review.
    internal static bool AdditionalNullProductRecognized(ComparisonReport report,Difference d,bool fill)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||!ChangesNullability(d)||d.Key.Parent is null)return false;
            var desired=Parse<ColumnDef>(d.SourceDefinition!);
            return AdditionalAppendTypeCandidate(desired.Type)&&(fill==(desired.NotNull&&desired.Default is not null));
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return false;}
    }
    internal static bool AdditionalNullProductCandidate(ComparisonReport report,Difference d,bool fill)
    {
        try
        {
            if(!AdditionalNullProductRecognized(report,d,fill)||d.SelectionGranularity is not null&&d.SelectionGranularity!=(fill?FillProductGranularity:DirectNullProductGranularity)||
                ExpectedDirectNull(report,d.Key) is null)return false;
            var desired=Parse<ColumnDef>(d.SourceDefinition!);
            if(fill?!AdditionalFillAdmittedFamily(desired.Type):!AdditionalDirectNullAdmittedFamily(desired.Type))return false;
            var table=new ObjectKey(ObjectKind.Table,d.Key.Schema,d.Key.Parent!);var a=OrderedAppendColumns(report.Source,table);var b=OrderedAppendColumns(report.Target,table);
            if(a.Length is <1 or >128||a.Length!=b.Length||!a.Zip(b).All(p=>p.First.Id==p.Second.Id&&
                (p.First.Id==d.Id||p.First.Definition==p.Second.Definition)&&p.First.Supported&&p.Second.Supported&&
                p.First.Dependencies.SequenceEqual([table.Id])&&p.Second.Dependencies.SequenceEqual([table.Id])))return false;
            var cols=a.Select(c=>Parse<ColumnDef>(c.Definition)).ToArray();
            // No direct operation with any DEFAULT; historical fill binds
            // only the existing current literal, never a changed DEFAULT.
            return cols.Select(c=>c.Position).SequenceEqual(Enumerable.Range(1,cols.Length))&&cols.All(c=>c.TypeSchema=="pg_catalog"&&
                (NullProductBroadType(c.Type)||AdditionalAppendTypeCandidate(c.Type))&&c.Identity==""&&c.Generated==""&&!c.OwnedSequence&&
                c.Collation is null&&c.CollationSchema is null&&c.Compression==""&&c.Storage==c.TypeStorage&&c.Options is null&&c.StatisticsTarget==-1&&c.IsLocal&&c.InheritanceCount==0&&
                (c.Default is null||fill&&BroadDefaultLiteralCandidate(c.Default)));
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return false;}
    }
    private static bool AdditionalNullProductQualified(ComparisonReport report,ObjectKey key,bool fill)=>
        (fill?AdditionalFillProductWebQualified:AdditionalDirectNullProductWebQualified)&&
        report.Differences.SingleOrDefault(d=>d.Key==key) is {} selected&&AdditionalNullProductCandidate(report,selected,fill);
}
