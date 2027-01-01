namespace DbCompare.Core;

// Closed vocabulary shared by the typed SQL Server preparation and its
// rollback-only lifecycle. It never contains table names, SQL, or credentials.
public enum RollbackTrialStage
{
    Preflight, Identity, Trigger, Lock, Authority, Space, Create, Copy, Catalog, Rollback, Cleanup
}
