using System.Runtime.CompilerServices;
using DbCompare.Core;

namespace DbCompare.SqlServer;

// Legacy review evidence remains server-owned and tied to the exact report
// object. A trusted report promotion may retain earlier independent evidence
// only if the reviewed row and both catalog/endpoint identities are unchanged.
internal static class SqlServerScopedLegacyReview
{
    static readonly ConditionalWeakTable<ComparisonReport,Dictionary<(Type,string),object>> Reviews=new();

    internal static void Remember<T>(ComparisonReport report,string id,T value) where T:class
    {
        var map=Reviews.GetValue(report,_=>new());
        lock(map)map.Add((typeof(T),id),value);
    }
    internal static T? For<T>(ComparisonReport report,string id) where T:class
    {
        if(!Reviews.TryGetValue(report,out var map))return null;
        lock(map)return map.TryGetValue((typeof(T),id),out var value)?(T)value:null;
    }
    internal static T? ForSelection<T>(ComparisonReport report,ExportPlan plan) where T:class=>
        plan.Included is [var id]?For<T>(report,id):null;

    internal static void CarryPromotion(ComparisonReport before,ComparisonReport after)
    {
        if(!ReferenceEquals(before.Source,after.Source)||!ReferenceEquals(before.Target,after.Target)||
            before.SourceFingerprint!=after.SourceFingerprint||before.TargetFingerprint!=after.TargetFingerprint||
            before.SourceEndpoint!=after.SourceEndpoint||before.TargetEndpoint!=after.TargetEndpoint||
            !Reviews.TryGetValue(before,out var prior))return;
        var next=Reviews.GetValue(after,_=>new());
        lock(prior)lock(next)
        foreach(var item in prior)
        {
            var oldRow=before.Differences.SingleOrDefault(d=>d.Id==item.Key.Item2);
            var newRow=after.Differences.SingleOrDefault(d=>d.Id==item.Key.Item2);
            if(oldRow is not null&&ReferenceEquals(oldRow,newRow))next.Add(item.Key,item.Value);
        }
    }
}
