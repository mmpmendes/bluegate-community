namespace DbCompare.Core;

// An operator confirmation is a required precondition, not an engine lock.
// This never claims that the maintenance window is enforced by Bluegate.
public static class DdlMaintenanceConsent
{
    public static void Require(bool reviewed,bool backupConfirmed,bool maintenanceConfirmed)
    {
        if(!reviewed||!backupConfirmed||!maintenanceConfirmed)
            throw new PlanBlockedException("confirmation_required","Confirm exact reviewed DDL, verified backup and exclusive maintenance before execution.");
    }
}
