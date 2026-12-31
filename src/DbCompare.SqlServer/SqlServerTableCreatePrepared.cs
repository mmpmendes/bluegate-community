using DbCompare.Core;

namespace DbCompare.SqlServer;

// Isolated preparation only. A scope is not an execution authorization.
internal sealed record SqlServerPreparedTableCreate(TableCreateObservationScope Scope,string GuardedBody);
internal static class SqlServerTableCreatePrepared
{
    // Deliberately fixed until the normal-route concurrency and full gate pass.
    internal static bool ApplyEnabled => true;

    internal static SqlServerPreparedTableCreate? Prepare(ExportPlan plan,ComparisonReport report,
        ObservedSqlDatabase? source,ObservedSqlDatabase? target)
    {
        var scope=SqlServerTableCreateObserver.Bind(plan,report,source,target);
        if(scope is null)return null;
        var identity=SqlServerIdentityTableCandidate.Prepare(plan,report);
        var namedDefault=SqlServerNamedDefaultTableCandidate.Prepare(plan,report);
        if((identity is null)==(namedDefault is null))return null;
        var expected=identity?.Expected??namedDefault!.Expected;
        if(!expected.SequenceEqual(scope.Expected)||(identity is null)!=(scope.Default is not null))return null;
        return new(scope,identity?.GuardedBody??namedDefault!.GuardedBody);
    }
}
