using System.Globalization;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.Data;

// A preparation trial has no commit callback. Successful operation is only
// reported after confirmed rollback and independent cleanup verification.
internal static class RollbackOnlyTrial
{
    internal static string Stage(RollbackTrialStage value)=>value switch
    {
        RollbackTrialStage.Preflight=>"preflight",RollbackTrialStage.Identity=>"identity",RollbackTrialStage.Trigger=>"trigger",
        RollbackTrialStage.Lock=>"lock",RollbackTrialStage.Authority=>"authority",RollbackTrialStage.Space=>"space",
        RollbackTrialStage.Create=>"create",RollbackTrialStage.Copy=>"copy",RollbackTrialStage.Catalog=>"catalog",
        RollbackTrialStage.Rollback=>"rollback",RollbackTrialStage.Cleanup=>"cleanup",_=>"preflight"
    };
    internal static string SqlNumber(int number)=>number<0?"sql_negative_"+(-(long)number).ToString(CultureInfo.InvariantCulture):"sql_"+number.ToString(CultureInfo.InvariantCulture);
    // Fixed, bounded type/code vocabulary. Never serialize Exception.Message,
    // StackTrace, inner exception, SQL, provider connection details or names.
    internal static string FailureKind(Exception error)=>error switch
    {
        SqlException sql=>SqlNumber(sql.Number),
        PlanBlockedException blocked when blocked.Code.Length is >0 and <=80 && blocked.Code.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_')=>blocked.Code,
        PlanBlockedException=>"plan_blocked",
        OperationCanceledException=>"cancelled",
        TimeoutException=>"timeout",
        InvalidOperationException=>"invalid_operation",
        ArgumentException=>"argument_error",
        FormatException=>"format_error",
        OverflowException=>"overflow",
        System.IO.IOException=>"io_error",
        System.Data.Common.DbException=>"provider_error",
        _=>"unexpected_error"
    };
    private static string SafeStage(Func<RollbackTrialStage>? stage)
    { try { return Stage(stage?.Invoke()??RollbackTrialStage.Preflight); } catch { return "preflight"; } }
    internal static async Task<ApplyOutcome> Run(Func<CancellationToken,Task> prepare,
        Func<CancellationToken,Task> rollback, Func<CancellationToken,Task> verifyCleanup,
        CancellationToken token,Func<RollbackTrialStage>? currentStage=null)
    {
        bool prepared=false;string? refusal=null;
        try { token.ThrowIfCancellationRequested(); await prepare(token); token.ThrowIfCancellationRequested(); prepared=true; }
        catch(Exception ex) { refusal=SafeStage(currentStage)+":"+FailureKind(ex); }
        // No command or cleanup evidence can waive this mandatory rollback.
        try { await rollback(CancellationToken.None); }
        catch(Exception ex) { return new("unknown",0,"trial_rollback_unconfirmed:rollback:"+FailureKind(ex),"Preparation rollback acknowledgement unavailable. Inspect destination; do not retry."); }
        try
        {
            // Do not abandon confirmation because the operator cancelled the trial.
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(45));
            await verifyCleanup(deadline.Token);
        }
        catch(Exception ex) { return new("unknown",0,"trial_cleanup_unconfirmed:cleanup:"+FailureKind(ex),"Independent preparation cleanup could not be confirmed. Inspect destination; do not retry."); }
        return prepared
            ? new("rolled_back",0,"trial_preparation_verified","Preparation verified and rolled back; original table retained. Reconstruction is not authorized.")
            : new("rolled_back",0,"trial_preparation_failed:"+refusal,"Preparation did not complete; rollback and cleanup confirmed. Recompare before another review.");
    }
}
