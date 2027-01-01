using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Closed recovery witness. Neither a backup declaration nor a different
    // connection string proves recovery. Read the independently restored table
    // using the same scoped ordinary read contract, and bind the actual identity.
    // No DB writes, credentials retained, product dispatch, or final approval.
    internal sealed record OrdinalRecoveryReview(string ReviewDigest,string PlanDigest,string RecoveryDigest,
        OrdinalReorderNative Restored,int Rows,string OriginalRowsDigest,string ExpectedLogicalObjectsDigest)
    {
        internal string Confirmation=>"RECONSTRUIR "+Restored.Table.DisplayName;
        internal bool Confirmed(string review,string plan,string recovery,string confirmation,bool reviewed,bool backup,bool maintenance,bool replacement)=>
            reviewed&&backup&&maintenance&&replacement&&review==ReviewDigest&&plan==PlanDigest&&recovery==RecoveryDigest&&confirmation==Confirmation;
    }

    internal static async Task<OrdinalRecoveryReview?> ObserveOrdinalRecoveryAsync(NpgsqlConnection source,NpgsqlConnection target,NpgsqlConnection restored,
        OrdinalReorderDraft approved,CancellationToken token)
    {
        if(ReferenceEquals(source,restored)||ReferenceEquals(target,restored)||DescribeOrdinalCommands(approved) is not {} plan)return null;
        var fresh=await ObserveOrdinalReorderReviewAsync(source,target,approved.Table,token);
        if(fresh?.ReviewDigest!=approved.ReviewDigest)return null;
        var copy=await ObserveOrdinalReorderReviewAsync(source,restored,approved.Table,token);
        if(copy is null||ModelJson.Serialize(copy.Source)!=ModelJson.Serialize(fresh.Source)||
            (copy.Target.SystemIdentifier,copy.Target.DatabaseOid)==(fresh.Target.SystemIdentifier,fresh.Target.DatabaseOid)||
            (copy.Target.SystemIdentifier,copy.Target.DatabaseOid)==(fresh.Source.SystemIdentifier,fresh.Source.DatabaseOid)||
            copy.Target.Owner!=fresh.Target.Owner||copy.Target.ReaderAcl!=fresh.Target.ReaderAcl||
            !copy.Target.Columns.SequenceEqual(fresh.Target.Columns)||copy.Count!=fresh.Count||copy.TargetRowsDigest!=fresh.TargetRowsDigest||
            copy.ExpectedLogicalObjectsDigest!=fresh.ExpectedLogicalObjectsDigest||copy.ExpectedRowsDigest!=fresh.ExpectedRowsDigest)return null;
        var digest=ModelJson.Hash(ModelJson.Serialize(new{Operation="pg17-ordinal-restored-recovery-review-v1",fresh.ReviewDigest,plan.PlanDigest,Restored=copy.Target,
            fresh.Count,fresh.TargetRowsDigest,fresh.ExpectedLogicalObjectsDigest}));
        return new(fresh.ReviewDigest,plan.PlanDigest,digest,copy.Target,fresh.Count,fresh.TargetRowsDigest,fresh.ExpectedLogicalObjectsDigest);
    }
}
