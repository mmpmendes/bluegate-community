using DbCompare.Core;
using DbCompare.SqlServer;

internal static class AbsDefaultClosedLab
{
    private static readonly ObjectKey Table=new(ObjectKind.Table,"dbo","bg_abs_scores");
    private static readonly ObjectKey Column=new(ObjectKind.Column,Table.Schema,"n",Table.Name);
    private static readonly ObjectKey Constraint=new(ObjectKind.Constraint,Table.Schema,"DF_bg_abs_n",Table.Name);
    private sealed class LabFailure(string message):Exception(message);
    private static void Require(bool ok,string message){if(!ok)throw new LabFailure(message);}
    internal static int Offline()
    {
        Require(!SqlServerAbsDefaultClosedReview.NativeGatePassed,"closed expression gate");
        foreach(var expr in new[]{"ABS(-7)","(abs((-7)))","(ABS( (-7) ))"})
        {
            var parsed=SqlServerConstraintExport.FixedAbsDefault(Constraint,Column,expr);
            Require(parsed is {Value:7}&&parsed.Value.Sql=="ALTER TABLE [dbo].[bg_abs_scores] ADD CONSTRAINT [DF_bg_abs_n] DEFAULT "+expr+" FOR [n];","fixed native ABS(-7) draft");
        }
        Console.WriteLine("PASS ABS fixed AST and literal description");
        Require(SqlServerConstraintExport.FixedAbsDefault(Constraint,Column,"ABS(-8)") is null&&
            SqlServerConstraintExport.FixedAbsDefault(Constraint,Column,"ABS(7)") is null,"other deterministic arguments remain outside this fixed recorte");
        Console.WriteLine("PASS ABS other arguments remain unqualified");
        return 0;
    }
}
