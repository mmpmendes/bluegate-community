using DbCompare.Core;
using DbCompare.PostgreSql;
using P=DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgAddDefaultWriterProtectionOffline
{
    internal static int Run()
    {
        void Check(bool good,string label){if(!good)throw new InvalidOperationException(label);Console.WriteLine("PASS ADD writer protection offline: "+label);}
        var table=new ObjectKey(ObjectKind.Table,"lab","scores");
        var selected=new ObjectKey(ObjectKind.Column,"lab","score","scores");
        var left=new PostgreSqlAddDefaultHistory(100,"owner",[new("id",1,false,null,true,8),new("score",2,true,"7",true,7)]);
        var right=new PostgreSqlAddDefaultHistory(200,"owner",[new("id",1,false,null,true,19)]);
        var proof=P.PrepareAddDefaultHistoryProof(left,right,selected.Name,7,"owner");
        Check(proof is not null,"independent historical values allowed");
        var after=right with{Columns=[right.Columns[0],left.Columns[1]]};
        Check(P.MatchesAddDefaultHistoryAfter(proof!,after,selected.Name,7,"owner"),"exact added literal and original historical value");
        Check(!P.MatchesAddDefaultHistoryAfter(proof!,after with{TableOid=201},selected.Name,7,"owner"),"replacement relation rejected");
        Check(!P.MatchesAddDefaultHistoryAfter(proof!,after with{Columns=[right.Columns[0] with{MissingLiteral=8},left.Columns[1]]},selected.Name,7,"owner"),"source history must not replace destination history");
        Check(!P.MatchesAddDefaultHistoryAfter(proof!,after with{Columns=[right.Columns[0],left.Columns[1] with{MissingLiteral=8}]},selected.Name,7,"owner"),"wrong added historical literal rejected");
        Check(!P.MatchesAddDefaultHistoryAfter(proof!,after with{Columns=[right.Columns[0],left.Columns[1] with{NotNull=false}]},selected.Name,7,"owner"),"incorrect nullability rejected");
        Check(!P.MatchesAddDefaultHistoryAfter(proof!,after with{Columns=[right.Columns[0],left.Columns[1] with{Default="8"}]},selected.Name,7,"owner"),"incorrect future default rejected");
        Check(P.PrepareAddDefaultHistoryProof(left,right,selected.Name,7,"another") is null,"different owner rejected");
        PostgreSqlRemoveDefaultExecution.RowDigest Digest(params int?[] values)
        {
            using var r=new PostgreSqlRemoveDefaultExecution.RowProof(1);
            foreach(var value in values)r.Append([value]);return r.Finish();
        }
        Check(Digest(null,0,7,7)==Digest(null,0,7,7),"stable canonical repeated nullable rows");
        Check(Digest(null,0,7,7)!=Digest(0,0,7,7),"NULL distinct from zero");
        Check(Digest(null,0,7,7)!=Digest(null,0,7,8),"same count different values rejected");
        Check(Digest(null,0,7,7)!=Digest(null,0,7),"duplicate row retained");
        var a=CatalogSnapshot.Create(Engine.PostgreSql,[],[]);
        var b=CatalogSnapshot.Create(Engine.PostgreSql,[],[]);
        var ae=new EndpointIdentity("left:5432","lab");var be=new EndpointIdentity("right:5432","lab");
        var report=new ComparisonReport(Engine.PostgreSql,a,b,[],[],SourceEndpoint:ae,TargetEndpoint:be);
        var plan=new ExportPlan(Engine.PostgreSql,a.Fingerprint,b.Fingerprint,[selected.Id],[selected.Id],[],[],[],
            [new(selected.Id,selected,ChangeAction.Add,[],[],null,null)],"ALTER TABLE \"lab\".\"scores\" ADD COLUMN \"score\" integer DEFAULT 7 NOT NULL;",ae,be,false,false);
        Check(P.PrepareAddDefaultWriterProtectionDraft(plan,report) is null&&P.CapturedAddDefaultReviewDigest(plan) is null,"synthetic exact SQL cannot manufacture actual reader evidence");
        var ordinaryTarget=new PostgreSqlAddDefaultHistory(200,"owner",[new("id",1,true,null,false,null)]);
        var ordinarySource=new PostgreSqlAddDefaultHistory(100,"owner",[ordinaryTarget.Columns[0],left.Columns[1]]);
        var ordinary=P.PrepareAddDefaultHistoryProof(ordinarySource,ordinaryTarget,"score",7,"owner")!;
        Check(P.AddDefaultWriterProtection.NativeFixtureScope(ordinary,7),"native narrow ordinary NOT NULL id and literal 7 allowed as draft");
        Check(!P.AddDefaultWriterProtection.NativeFixtureScope(proof!,7),"nullable old column is outside native fixture scope");
        Check(!P.AddDefaultWriterProtection.NativeFixtureScope(ordinary,8),"unqualified literal outside native fixture scope");
        Check(P.PrepareAddDefaultJournalWriterApply(plan,report) is null,"admission never accepts a synthetic plan without actual bound evidence");
        Check(P.PrepareAddDefaultJournalWriterApply(plan with{DependenciesAllowed=true},report) is null,"dependency-enabled unbound plan is refused");
        Check(P.PrepareNewIntegerDefaultApply(plan,report) is null&&!P.NewIntegerDefaultApplyValidated&&!P.AddDefaultCatalogWitnessNativeGatePassed,"both existing ADD gates remain closed");
        return 0;
    }
}
