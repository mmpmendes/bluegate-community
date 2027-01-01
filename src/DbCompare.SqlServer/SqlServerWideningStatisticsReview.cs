using System.Runtime.CompilerServices;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// A widening-only capability. It does not change manual export or make a plan
// eligible for execution. The physical observation and statistics must come
// from the same connection/transaction, not a separately supplied endpoint.
internal static class SqlServerWideningStatisticsReview
{
    internal sealed record Bound(ObservedSqlDatabase Identity,ObjectKey Table,SqlServerWideningStatistics.Observation Statistics,DropObservation Physical);
    internal sealed record Review(Bound Source,Bound Target);
    private static readonly ConditionalWeakTable<ComparisonReport,Dictionary<ObjectKey,Review>> Reviews=new();
    private static readonly ConditionalWeakTable<ExportPlan,Review> Plans=new();

    internal static Bound? Bind(DropObservation? physical,ObjectKey table,SqlServerWideningStatistics.Observation? statistics)
    {
        if(physical?.Identity is not { } identity||!physical.DdlSafe||table.Kind!=ObjectKind.Table||
            !physical.Objects.TryGetValue(table.Id,out var obj)||obj.Key!=table||obj.Type!="U"||obj.ObjectId<=0||
            obj.SchemaId<=0||string.IsNullOrWhiteSpace(obj.Modified)||!SqlServerWideningStatistics.Empty(statistics,table)||
            statistics!.ObjectId!=obj.ObjectId)return null;
        return new(identity,table,statistics,physical);
    }
    internal static Review? Make(Bound? source,Bound? target)=>
        source is not null&&target is not null&&source.Table==target.Table&&SqlServerDropExport.Distinct(source.Identity,target.Identity)?new(source,target):null;
    internal static bool Matches(Bound? reviewed,Bound? current)=>
        reviewed is not null&&current is not null&&reviewed.Identity==current.Identity&&reviewed.Table==current.Table&&
        SqlServerWideningStatistics.SameEmptyTable(reviewed.Statistics,current.Statistics,reviewed.Table);
    // Every visible physical object must retain its reviewed identity before
    // mutation; logical fingerprints alone do not prove physical continuity.
    internal static bool SameBefore(Bound? reviewed,Bound? current)=>
        Matches(reviewed,current)&&SqlServerDropExport.SameObservation(reviewed!.Physical,current!.Physical);
    internal static bool SameReview(Review? reviewed,Review? current)=>
        reviewed is not null&&current is not null&&SameBefore(reviewed.Source,current.Source)&&SameBefore(reviewed.Target,current.Target);
    internal static bool WriterBefore(Review? review,Bound? writer)=>review is not null&&SameBefore(review.Target,writer);
    internal static bool WriterAfter(Review? review,Bound? writerBefore,Bound? writerAfter)
    {
        if(!WriterBefore(review,writerBefore)||!Matches(writerBefore,writerAfter))return false;
        var beforeBound=writerBefore!;var afterBound=writerAfter!;
        var before=beforeBound.Physical;var after=afterBound.Physical;
        if(!before.DdlSafe||!after.DdlSafe||before.Identity!=beforeBound.Identity||after.Identity!=afterBound.Identity||before.Objects.Count!=after.Objects.Count)return false;
        // ALTER COLUMN may update only the selected table's modify_date. Do not
        // accept a replaced table, a changed schema/owner reach, or an unrelated
        // physical object change merely because its logical definition matches.
        foreach(var item in before.Objects)
        {
            if(!after.Objects.TryGetValue(item.Key,out var actual))return false;
            if(item.Key==beforeBound.Table.Id)
            {
                if(string.IsNullOrWhiteSpace(actual.Modified)||(item.Value with{Modified=actual.Modified})!=actual)return false;
            }
            else if(item.Value!=actual)return false;
        }
        return true;
    }
    internal static string Digest(Review review)
    {
        object Evidence(Bound b)=>new{b.Identity,b.Table,b.Statistics,b.Physical.DdlSafe,
            Objects=b.Physical.Objects.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value).ToArray()};
        return ModelJson.Hash(ModelJson.Serialize(new{Source=Evidence(review.Source),Target=Evidence(review.Target)}));
    }
    internal static void Remember(ComparisonReport report,Review? review)
    {
        if(review is null)return;
        var entries=Reviews.GetValue(report,_=>new());
        lock(entries)entries.Add(review.Source.Table,review);
    }
    internal static Review? For(ComparisonReport report,ObjectKey table)
    {
        if(!Reviews.TryGetValue(report,out var entries))return null;
        lock(entries)return entries.TryGetValue(table,out var review)?review:null;
    }
    internal static Review? ForSelection(ComparisonReport report,string id)
    {
        var column=report.Source.Objects.SingleOrDefault(o=>o.Id==id)?.Key;
        return column is {Kind:ObjectKind.Column,Parent:not null}?For(report,new(ObjectKind.Table,column.Schema,column.Parent)):null;
    }
    internal static void RememberPlan(ExportPlan plan,Review? review)
    {
        if(review is not null)Plans.Add(plan,review);
    }
    internal static Review? ForPlan(ExportPlan plan)=>Plans.TryGetValue(plan,out var review)?review:null;

    // The writer must call this on its existing transaction after obtaining the
    // table lock, then again before commit. No lock is acquired by this method.
    // The caller must enforce both results and the remaining widening policy.
    internal static async Task<Bound?> Capture(SqlConnection db,SqlTransaction tx,ObjectKey table,Func<string,ObjectKind> kind,CancellationToken token,DropObservation? expected=null)
    {
        var physical=await SqlServerDropObservation.Read(db,tx,kind,token);
        if(expected is not null&&!SqlServerDropExport.SameObservation(expected,physical))return null;
        var stats=await SqlServerWideningStatistics.Read(db,tx,table,token);
        return Bind(physical,table,stats);
    }
}
