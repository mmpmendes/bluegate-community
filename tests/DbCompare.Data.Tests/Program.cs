using System.Collections.Immutable;
using System.Data;
using System.Data.Common;
using System.Text.Json;
using DbCompare.Core;
using DbCompare.Data;
using Microsoft.Data.SqlClient;
using Npgsql;

static void Check(bool success,string label){if(!success)throw new Exception(label);Console.WriteLine("PASS "+label);}
if (args is ["--rollback-only-trial"])
{
    foreach (var fail in new[]{"none","prepare","rollback","verify","cancel"})
    {
        var calls=new List<string>();using var cancellation=new CancellationTokenSource();
        if(fail=="cancel")cancellation.Cancel();
        var result=await RollbackOnlyTrial.Run(ct=>{calls.Add("prepare");if(fail=="prepare")throw new InvalidOperationException();return Task.CompletedTask;},
            ct=>{calls.Add("rollback");Check(!ct.IsCancellationRequested,"Mandatory rollback independent of cancellation");if(fail=="rollback")throw new InvalidOperationException();return Task.CompletedTask;},
            ct=>{calls.Add("verify");Check(!ct.IsCancellationRequested,"Independent verify not using operator token");if(fail=="verify")throw new InvalidOperationException();return Task.CompletedTask;},cancellation.Token,()=>RollbackTrialStage.Space);
        Check(result.Changes==0&&result.State!=("committed"),"Trial never commits or reports mutation");
        Check(calls.SequenceEqual(fail=="cancel"?["rollback","verify"]:fail=="rollback"?["prepare","rollback"]:["prepare","rollback","verify"]),"Lifecycle "+fail);
        Check(result.Code==(fail=="none"?"trial_preparation_verified":fail=="rollback"?"trial_rollback_unconfirmed:rollback:invalid_operation":fail=="verify"?"trial_cleanup_unconfirmed:cleanup:invalid_operation":fail=="cancel"?"trial_preparation_failed:space:cancelled":"trial_preparation_failed:space:invalid_operation"),"Terminal result "+fail);
        Check(result.State==(fail is "rollback" or "verify"?"unknown":"rolled_back"),"Terminal state "+fail);
    }
    foreach(var stage in Enum.GetValues<RollbackTrialStage>())
    {
        var res=await RollbackOnlyTrial.Run(_=>throw new InvalidOperationException("secret connection string; forbidden SQL"),_=>Task.CompletedTask,_=>Task.CompletedTask,default,()=>stage);
        Check(res.Code=="trial_preparation_failed:"+RollbackOnlyTrial.Stage(stage)+":invalid_operation"&&!res.Message.Contains("secret")&&!res.Code.Contains("secret"),"Bounded stage-only diagnostic "+stage);
    }
    bool rollbackAfterBadDiagnostic=false;
    var badDiagnostic=await RollbackOnlyTrial.Run(_=>throw new InvalidOperationException("secret"),_=>{rollbackAfterBadDiagnostic=true;return Task.CompletedTask;},_=>Task.CompletedTask,default,()=>throw new InvalidOperationException());
    Check(rollbackAfterBadDiagnostic&&badDiagnostic.State=="rolled_back"&&badDiagnostic.Code=="trial_preparation_failed:preflight:invalid_operation","Diagnostic callback failure cannot bypass rollback");
    Check(RollbackOnlyTrial.SqlNumber(-2)=="sql_negative_2"&&RollbackOnlyTrial.SqlNumber(2627)=="sql_2627"&&RollbackOnlyTrial.SqlNumber(int.MinValue)=="sql_negative_2147483648","Bounded native SQL numbers without exception text");
    Check(RollbackOnlyTrial.FailureKind(new PlanBlockedException("reorder_trial_space_unqualified","secret"))=="reorder_trial_space_unqualified"&&RollbackOnlyTrial.FailureKind(new PlanBlockedException("sensitive string", "secret"))=="plan_blocked","Only bounded safe refusal code emitted");
    return 0;
}
// Pure terminal receipts: no connection, server, or real transaction required.
var missingTerminal=ApplyTerminalReceipt.Require(null);
Check(missingTerminal.State=="unknown"&&missingTerminal.Changes==0&&missingTerminal.Code=="execution_unconfirmed"&&missingTerminal.Message.Contains("Do not retry"),"Missing apply receipt is unknown, never success or cancellation");
foreach(var receipt in new[]{new ApplyOutcome("committed",1,"ok","acknowledged"), new ApplyOutcome("rolled_back",0,"failed","rollback acknowledged"), new ApplyOutcome("rejected",0,"denied","before mutation"),new ApplyOutcome("unknown",0,"commit_unknown","unconfirmed")})
    Check(ReferenceEquals(receipt,ApplyTerminalReceipt.Require(receipt)),"Preserve authoritative terminal receipt "+receipt.State);
foreach(var malformed in new[]{new ApplyOutcome("complete",0,"ok","unqualified"),new ApplyOutcome("cancelled",0,"cancelled","unqualified"),new ApplyOutcome("committed",-1,"ok","unqualified"),new ApplyOutcome("rolled_back",1,"ok","unqualified"),new ApplyOutcome("unknown",1,"ok","unqualified")})
    Check(ApplyTerminalReceipt.Require(malformed)==missingTerminal,"Unqualified receipt remains unknown "+malformed.State+" "+malformed.Changes);
var denied=new PostgresException("sensitive relation and server details","ERROR","ERROR",PostgresErrorCodes.InsufficientPrivilege);
try{await ApplyPreflight.Read<int>(()=>Task.FromException<int>(denied));throw new Exception("Permission failure was accepted");}
catch(PlanBlockedException e){Check(e.Code=="preflight_permission_denied"&&!e.Message.Contains("sensitive")&&e.InnerException is null,"Preflight PostgreSQL permission failure is safely rejected");}
var otherPg=new PostgresException("sensitive detail","ERROR","ERROR",PostgresErrorCodes.SerializationFailure);
try{await ApplyPreflight.Read<int>(()=>Task.FromException<int>(otherPg));throw new Exception("Other PostgreSQL failure was reclassified");}
catch(PostgresException e){Check(ReferenceEquals(e,otherPg),"Other PostgreSQL failures remain unclassified");}
var networkFailure=new IOException("sensitive connection detail");
try{await ApplyPreflight.Read<int>(()=>Task.FromException<int>(networkFailure));throw new Exception("Network failure was reclassified");}
catch(IOException e){Check(ReferenceEquals(e,networkFailure),"Uncertain connection failures remain unclassified");}
Check(await ApplyPreflight.Read(()=>Task.FromResult(42))==42,"Successful preflight preserves result");
if(args.Length==1&&args[0]=="--relation-identity-unavailable-lab")
{
    var engine=Enum.Parse<Engine>(Environment.GetEnvironmentVariable("DB_SECURITY_ENGINE")??"");
    var raw=Environment.GetEnvironmentVariable("DB_SECURITY_FIRST")??throw new InvalidOperationException("Fixture connection missing");
    if(engine==Engine.SqlServer){var b=new SqlConnectionStringBuilder(raw);if(!b.DataSource.StartsWith("127.0.0.1,",StringComparison.Ordinal)||b.InitialCatalog!="dbcmp"||b.UserID!="dbcmp_reader")throw new InvalidOperationException("Local disposable fixture only");}
    else{var b=new NpgsqlConnectionStringBuilder(raw);if(b.Host!="127.0.0.1"||b.Database!="dbcmp"||b.Username!="dbcmp_reader")throw new InvalidOperationException("Local disposable fixture only");}
    await using var session=await DataSession.Open(new(engine,raw,true),true,CancellationToken.None);
    var schema=engine==Engine.PostgreSql?"public":"dbo";
    var present=await session.ObserveRelation(new(schema,"dml_relation_unavailable"),CancellationToken.None);
    Check(present is not null,"Visible relation identity available");
    var missing=await session.ObserveRelation(new(schema,"dml_relation_missing"),CancellationToken.None);
    Check(missing is null,"Missing relation observation unavailable without permission error");
    try{RelationIdentityGuard.Check(present,missing);throw new InvalidOperationException("Unavailable identity accepted");}
    catch(PlanBlockedException e){Check(e.Code=="relation_identity_unavailable","Exact relation_identity_unavailable guard");}
    return 0;
}
if(args.Length==1&&args[0]=="--audit-identity-lab")
{
    var engine=Enum.Parse<Engine>(Environment.GetEnvironmentVariable("DB_SECURITY_ENGINE")??"");
    Endpoint Get(string name){
        var raw=Environment.GetEnvironmentVariable(name)??throw new InvalidOperationException("Fixture connection missing");
        if(engine==Engine.SqlServer){var b=new SqlConnectionStringBuilder(raw);if(!b.DataSource.StartsWith("127.0.0.1,")||b.InitialCatalog!="dbcmp"||b.UserID!="dbcmp_reader")throw new InvalidOperationException("Local disposable fixture only");}
        else{var b=new NpgsqlConnectionStringBuilder(raw);if(b.Host!="127.0.0.1"||b.Database!="dbcmp"||b.Username!="dbcmp_reader")throw new InvalidOperationException("Local disposable fixture only");}
        return new(engine,raw,true);
    }
    var first=await DatabaseGuard.Read(Get("DB_SECURITY_FIRST"),CancellationToken.None);
    var second=await DatabaseGuard.Read(Get("DB_SECURITY_SECOND"),CancellationToken.None);
    Check(first.Address!=second.Address&&first.DatabaseId==second.DatabaseId&&first.Database==second.Database,"Same real database across two observed interfaces");
    var expected=Environment.GetEnvironmentVariable("DB_SECURITY_EXPECT")=="identity_indeterminate"?"identity_indeterminate":"same_database";
    if(engine==Engine.PostgreSql)
    {
        if(expected=="identity_indeterminate")Check(first.ClusterId==""&&second.ClusterId=="","Unprivileged PG login cannot read cluster identity");
        else Check(first.ClusterId!=""&&first.ClusterId==second.ClusterId,"Actual PG cluster identifier stable across interfaces");
    }
    try{DatabaseGuard.Check(first,second,second);throw new InvalidOperationException("Aliased same database was allowed");}
    catch(PlanBlockedException e){Check(e.Code==expected,"Real aliased same database rejected ("+expected+")");}
    return 0;
}
if(args.Length>0&&args[0]=="--apply-parameters-in-lab")
{
    // Test harness only. There is deliberately no apply command in DbCompare.Cli.
    // Requires generated disposable lab environment and explicit fixture-only table.
    var plan=JsonSerializer.Deserialize<DataExportPlan>(File.ReadAllText(args[1]),ModelJson.Options)??throw new InvalidOperationException();
    if(!plan.Table.Table.StartsWith("m2",StringComparison.Ordinal)||plan.TargetEndpoint.Database!="dbcmp"||!plan.TargetEndpoint.Server.StartsWith("127.0.0.1",StringComparison.Ordinal))throw new InvalidOperationException("Fixture only");
    DbConnection db;
    if(plan.Engine==Engine.SqlServer)
    {
        var b=new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("DB_M0_SQL_DST_ADMIN")??"");
        if(b.InitialCatalog!="dbcmp"||b.DataSource!=plan.TargetEndpoint.Server||b.UserID!="sa")throw new InvalidOperationException("Fixture only");
        db=new SqlConnection(b.ConnectionString);
    }
    else
    {
        var b=new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("DB_M0_PG_DST_ADMIN")??"");
        if(b.Host!="127.0.0.1"||b.Database!="dbcmp"||b.Host+":"+b.Port!=plan.TargetEndpoint.Server||b.Username!="postgres")throw new InvalidOperationException("Fixture only");
        db=new NpgsqlConnection(b.ConnectionString);
    }
    await using(db)
    {
        await db.OpenAsync();
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            foreach(var op in plan.Operations)
            {
                // SQL is emitted by the reviewed fixture planner and hash-linked to the
                // exact plan; test harness verifies affected rows, never applies to real DB.
                await using var cmd=db.CreateCommand();cmd.Transaction=tx;cmd.CommandText=op.SqlTemplate;
                foreach(var value in op.Parameters)
                {
                    var p=cmd.CreateParameter();p.ParameterName=value.Name;
                    p.DbType=value.Kind switch{DataKind.Binary=>DbType.Binary,DataKind.Boolean=>DbType.Boolean,_=>DbType.String};
                    p.Value=value.Value is null?DBNull.Value:value.Kind switch{DataKind.Binary=>Convert.FromBase64String(value.Value),DataKind.Boolean=>value.Value=="true",_=>value.Value};
                    cmd.Parameters.Add(p);
                }
                var count=await cmd.ExecuteNonQueryAsync();
                if(count!=op.ExpectedAffectedRows)throw new InvalidOperationException("Expected affected rows mismatch");
            }
            await tx.CommitAsync();
        }
        catch{await tx.RollbackAsync();Console.Error.WriteLine("BLOCKED parameter_apply_conflict; transaction rolled back");return 2;}
    }
    Console.WriteLine("PASS fixture parameterized plan applied with exact row-count checks");
    return 0;
}
var t=new TableRef("a.b","quoted table");
DbCompare.Data.DataColumn Col(string n,DataKind k)=>new(n,1,k,k.ToString(),false,false,false,null,true,null);
var cols=ImmutableArray.Create(Col("id",DataKind.Integer),Col("name",DataKind.Text));
var shape=new TableShape(t,cols,[new("pk",["id"],true,true,true)],[],false,false);
var a=new DbCompare.Data.DataRow([new(DataKind.Integer,"1")],[new(DataKind.Integer,"1"),new(DataKind.Text,null)]);
var otherRow=new DbCompare.Data.DataRow([new(DataKind.Integer,"1")],[new(DataKind.Integer,"1"),new(DataKind.Text,"")]);
var diff=DataRules.Align(shape,1,a,otherRow);
Check(diff.State==AlignmentState.Different&&diff.Changes.Single().Column=="name","NULL distinct from empty string");
Check(diff.Id==DataRules.RowId(t,a.Key),"Stable row identity");
Check(diff.Changes.Single().Id==DataRules.ColumnId(diff.Id,"name"),"Stable cell identity");
Check(DataRules.DecimalCanonical("0001234567890123456789012345678.1234567890")=="1234567890123456789012345678.123456789","38-digit decimal exact canonical");
Check(DataRules.DecimalCanonical("-000.000")=="0","Numeric negative zero canonical");
Check(DataRules.CompareKey(Engine.PostgreSql,[new(DataKind.Decimal,"-100000000000000000000")],[new(DataKind.Decimal,"-9.9")])<0,"Wide decimal order negative");
Check(DataRules.CompareKey(Engine.PostgreSql,[new(DataKind.Decimal,"999.99")],[new(DataKind.Decimal,"1000")])<0,"Wide decimal order positive");
Check(DataRules.CompareKey(Engine.PostgreSql,[new(DataKind.Decimal,"Infinity")],[new(DataKind.Decimal,"NaN")])<0,"PG special numeric ordering");
Check(DataRules.CompareKey(Engine.SqlServer,[new(DataKind.Integer,"1"),new(DataKind.Text,"A")],[new(DataKind.Integer,"1"),new(DataKind.Text,"a")])<0,"SQL byte-exact composite key ordering");
Check(DataRules.ChooseKey(shape,shape,[]).SequenceEqual(["id"]),"Enforced non-null PK auto-selected");
Check(DataRules.ChooseKey(shape with{Keys=[]},shape with{Keys=[]},[]).IsEmpty,"No key no arbitrary matching");
Check(DataRules.ChooseKey(shape with{Keys=[]},shape with{Keys=[]},["id"]).SequenceEqual(["id"]),"Explicit mapping candidate (provider validates)");
Check(DataRules.Align(shape,2,a,null).State==AlignmentState.SourceOnly&&DataRules.Align(shape,3,null,otherRow).State==AlignmentState.TargetOnly,"Exclusive aligned row sides");
Check(!DataRules.Align(shape with{HasTriggers=true},1,a,otherRow).Changes.Single().Selectable,"Trigger-protected cell not selectable");
var id1=new PhysicalDatabase(Engine.SqlServer,"server","a","1","127.0.0.1","1433");var id2=id1 with{Database="b",DatabaseId="2"};
void BlockIdentity(Action action,string expected){try{action();throw new InvalidOperationException("Guard did not block");}catch(PlanBlockedException e){Check(e.Code==expected,"Physical identity: "+expected);}}
foreach(var engine in new[]{Engine.SqlServer,Engine.PostgreSql})
{
    var relation=new RelationIdentity(engine,"123","456","catalog-version");
    RelationIdentityGuard.Check(relation,relation);
    Check(true,engine+" unchanged relation accepted");
    BlockIdentity(()=>RelationIdentityGuard.Check(relation,relation with{ObjectId="124"}),"relation_changed");
    BlockIdentity(()=>RelationIdentityGuard.Check(relation,relation with{Incarnation="457"}),"relation_changed");
    BlockIdentity(()=>RelationIdentityGuard.Check(relation,relation with{CatalogVersion="other"}),"relation_changed");
    BlockIdentity(()=>RelationIdentityGuard.Check(relation,null),"relation_identity_unavailable");
    BlockIdentity(()=>RelationIdentityGuard.Check(null,relation),"relation_identity_unavailable");
    BlockIdentity(()=>RelationIdentityGuard.Check(relation with{Incarnation=""},relation),"relation_identity_unavailable");
    BlockIdentity(()=>RelationIdentityGuard.Check(relation,relation with{ObjectId=" "}),"relation_identity_unavailable");
    BlockIdentity(()=>RelationIdentityGuard.Check(relation,relation with{Incarnation=" "}),"relation_identity_unavailable");
    BlockIdentity(()=>RelationIdentityGuard.Check(relation,relation with{CatalogVersion=" "}),"relation_identity_unavailable");
    Check(!RelationIdentityGuard.IsComplete(engine,relation with{Engine=engine==Engine.SqlServer?Engine.PostgreSql:Engine.SqlServer}),engine+" other engine cannot establish identity");
}
foreach(var frozen in new[]{"0","1","2"})
{
    var incomplete=new RelationIdentity(Engine.PostgreSql,"123",frozen,"(1,1)");
    BlockIdentity(()=>RelationIdentityGuard.Check(incomplete,incomplete),"relation_identity_unavailable");
}
var sourceRelation=new RelationIdentity(Engine.PostgreSql,"10","500","(1,1)");
var targetRelation=new RelationIdentity(Engine.PostgreSql,"20","501","(1,2)");
var manifestIdentity=new DataManifest(Engine.PostgreSql,new("source","db"),new("target","db"),shape,shape,["id"],false,false,null,1,1,new(0,1,0,0,0),"a","b","spool",new(0,0,null,null,0,0,""),[],SourceRelation:sourceRelation,TargetRelation:targetRelation);
Check(manifestIdentity.Id!= (manifestIdentity with{SourceRelation=sourceRelation with{ObjectId="11"}}).Id,"Source relation bound to manifest hash");
Check(manifestIdentity.Id!= (manifestIdentity with{TargetRelation=targetRelation with{ObjectId="21"}}).Id,"Target relation bound to manifest hash");
Check(DataRules.ShapesCompatible(manifestIdentity.Source,manifestIdentity.Target),"Independent relation identities do not affect logical compatibility");
Check(RelationIdentityGuard.ManifestIdentitiesComplete(manifestIdentity),"Exact independent manifest identities complete");
Check(!RelationIdentityGuard.ManifestIdentitiesComplete(manifestIdentity with{SourceRelation=sourceRelation with{Engine=Engine.SqlServer}}),"Source identity engine must match manifest");
Check(!RelationIdentityGuard.ManifestIdentitiesComplete(manifestIdentity with{TargetRelation=targetRelation with{CatalogVersion=" "}}),"Target identity must be complete");
var reviewedIdentityPlan=new DataExportPlan(manifestIdentity.Engine,manifestIdentity.SourceEndpoint,manifestIdentity.TargetEndpoint,shape.Table,manifestIdentity.Id,
    manifestIdentity.SourceDataFingerprint,manifestIdentity.TargetDataFingerprint,shape.Fingerprint,shape.Fingerprint,manifestIdentity.SpoolSha256,
    [],[],[],false,false,"");
DataApply.CheckReviewedManifest(reviewedIdentityPlan,manifestIdentity);
Check(true,"Exact reviewed manifest accepted");
foreach(var changed in new[]{
    manifestIdentity with{SourceRelation=sourceRelation with{CatalogVersion="new-version"}},
    manifestIdentity with{TargetRelation=targetRelation with{CatalogVersion="new-version"}},
    manifestIdentity with{Source=shape with{SemanticFingerprint="new-schema"}},
    manifestIdentity with{Target=shape with{SemanticFingerprint="new-schema"}},
    manifestIdentity with{SourceDataFingerprint="new-data"},
    manifestIdentity with{TargetDataFingerprint="new-data"},
    manifestIdentity with{SpoolSha256="new-spool"},
    manifestIdentity with{SourceRows=2},
    manifestIdentity with{TargetRows=2}})
    BlockIdentity(()=>DataApply.CheckReviewedManifest(reviewedIdentityPlan,changed),"stale_manifest");
foreach(var changed in new[]{
    reviewedIdentityPlan with{ManifestId="other-manifest"},
    reviewedIdentityPlan with{Engine=Engine.SqlServer},
    reviewedIdentityPlan with{SourceEndpoint=new("other","db")},
    reviewedIdentityPlan with{TargetEndpoint=new("other","db")},
    reviewedIdentityPlan with{Table=new("other","table")},
    reviewedIdentityPlan with{SourceFingerprint="other-data"},
    reviewedIdentityPlan with{TargetFingerprint="other-data"},
    reviewedIdentityPlan with{SourceSchemaFingerprint="other-schema"},
    reviewedIdentityPlan with{TargetSchemaFingerprint="other-schema"},
    reviewedIdentityPlan with{SpoolSha256="other-spool"}})
    BlockIdentity(()=>DataApply.CheckReviewedManifest(changed,manifestIdentity),"stale_manifest");
foreach(var engine in new[]{Engine.SqlServer,Engine.PostgreSql})
{
    var approvedRelation=new RelationIdentity(engine,"12","25","catalog");
    var actualRelation=approvedRelation;var locked=false;
    await DataApply.LockAndCheckRelation(()=>{locked=true;return Task.CompletedTask;},()=>{Check(locked,"Observation follows lock");return Task.FromResult<RelationIdentity?>(actualRelation);},approvedRelation);
    locked=false;
    try{
        await DataApply.LockAndCheckRelation(()=>{actualRelation=approvedRelation with{ObjectId="13"};locked=true;return Task.CompletedTask;},()=>{Check(locked,"Replacement observed after lock");return Task.FromResult<RelationIdentity?>(actualRelation);},approvedRelation);
        throw new Exception("Replacement while waiting for lock accepted");
    }catch(PlanBlockedException e){Check(e.Code=="relation_changed",engine+" replacement while locking rejected");}
    foreach(var (witness,code) in new (RelationIdentity?,string)[]{
        (approvedRelation with{Incarnation="26"},"relation_changed"),
        (approvedRelation with{CatalogVersion="later"},"relation_changed"),
        (approvedRelation with{CatalogVersion=""},"relation_identity_unavailable"),
        (null,"relation_identity_unavailable")})
    {
        var calls=new List<string>();var continued=false;
        try{
            await DataApply.LockAndCheckRelation(()=>{calls.Add("lock");return Task.CompletedTask;},
                ()=>{calls.Add("observe");return Task.FromResult(witness);},approvedRelation);
            continued=true;
        }catch(PlanBlockedException e){Check(e.Code==code,engine+" simulated changed or missing locked identity rejected");}
        Check(!continued&&calls.SequenceEqual(new[]{"lock","observe"}),engine+" locked observation must pass before continuing");
    }
    var observedAfterFailedLock=false;
    try{
        await DataApply.LockAndCheckRelation(()=>Task.FromException(new TimeoutException("Synthetic lock unavailable")),
            ()=>{observedAfterFailedLock=true;return Task.FromResult<RelationIdentity?>(approvedRelation);},approvedRelation);
        throw new Exception("Unavailable lock accepted");
    }catch(TimeoutException){Check(!observedAfterFailedLock,engine+" observation not accepted after failed lock");}
}
foreach(var (count,code) in new (object?,string)[]{(1L,"ddl_triggers"),(7L,"ddl_triggers"),(null,"ddl_trigger_visibility"),(-1L,"ddl_trigger_visibility"),(0,"ddl_trigger_visibility")})
{
    // Pure sequential observations of the actual provider decision. A
    // reviewed zero count never authorizes reuse of an outdated observation.
    DataSession.RequireDdlTriggerCount(0L);
    var continued=false;
    try{DataSession.RequireDdlTriggerCount(count);continued=true;}
    catch(PlanBlockedException e){Check(e.Code==code,"Later simulated DDL trigger observation rejected");}
    Check(!continued,"Unsafe later DDL observation cannot continue");
}
DataSession.RequireDdlTriggerCount(0L);Check(true,"Valid bigint zero trigger count accepted");
BlockIdentity(()=>DatabaseGuard.Check(id1,id1,id1),"same_database");BlockIdentity(()=>DatabaseGuard.Check(id1,id2,id1),"same_database");BlockIdentity(()=>DatabaseGuard.Check(id1,id2,id2 with{Address="127.0.0.2"}),"destination_identity");BlockIdentity(()=>DatabaseGuard.Check(id1,id2 with{Address=""},id2 with{Address=""}),"identity_unavailable");DatabaseGuard.Check(id1,id2,id2);Check(true,"Distinct actual destination accepted");
BlockIdentity(()=>DatabaseGuard.Check(id1,id1 with{Address="127.0.0.2",Port="51433"},id1 with{Address="127.0.0.2",Port="51433"}),"same_database");
BlockIdentity(()=>DatabaseGuard.Check(id1,id1 with{Server="SERVER",Address="127.0.0.2"},id1 with{Server="SERVER",Address="127.0.0.2"}),"same_database");
DatabaseGuard.Check(id1,id2 with{Port="51433"},id2 with{Port="51433"});Check(true,"Distinct SQL database on high port accepted");
var pgA=new PhysicalDatabase(Engine.PostgreSql,"dbcmp","dbcmp","42","192.0.2.1","5432","1234");var pgB=pgA with{Address="192.0.2.2"};
BlockIdentity(()=>DatabaseGuard.Check(pgA,pgB,pgB),"same_database");
BlockIdentity(()=>DatabaseGuard.Check(pgA,pgB with{ClusterId=""},pgB with{ClusterId=""}),"identity_indeterminate");
BlockIdentity(()=>DatabaseGuard.Check(pgA with{ClusterId=""},pgB with{ClusterId=""},pgB with{ClusterId=""}),"identity_indeterminate");
BlockIdentity(()=>DatabaseGuard.Check(pgA,pgB with{ClusterId="9999"},pgB with{ClusterId="",Address="192.0.2.1"}),"same_database");
DatabaseGuard.Check(pgA,pgB with{ClusterId="9999"},pgB with{ClusterId="9999"});Check(true,"Independent PG cluster with same name/OID accepted");
DatabaseGuard.Check(pgA with{ClusterId=""},pgB with{ClusterId="",DatabaseId="43"},pgB with{ClusterId="",DatabaseId="43"});Check(true,"PG distinct OID fallback accepted");
Check(DataSession.SimplePgCheck("{OPEXPR :args ({VAR :varno 1} {CONST :consttype 23})}"),"Simple PG CHECK allowed");
Check(!DataSession.SimplePgCheck("{OPEXPR :args ({VAR :varno 1} {FUNCEXPR :funcid 1574})}"),"PG volatile CHECK function rejected");
Check(!DataSession.SimplePgCheck("{NEXTVALUEEXPR :seqid 123}"),"PG sequence CHECK rejected");
var numericCasts=new HashSet<(long Function,long Result)>{(1740,1700)};
var numericCheck="{OPEXPR :args ({VAR :varno 1} {FUNCEXPR :funcid 1740 :funcresulttype 1700 :funcretset false :funcvariadic false :funcformat 2 :args ({CONST :consttype 23})})}";
Check(DataSession.SimplePgCheck(numericCheck,numericCasts),"PG verified implicit integer-to-numeric cast allowed");
Check(DataSession.SimplePgCheck(numericCheck.Replace(":funcformat 2",":funcformat 1"),numericCasts),"PG verified explicit numeric cast allowed");
Check(!DataSession.SimplePgCheck(numericCheck),"PG numeric cast absent catalog proof rejected");
Check(!DataSession.SimplePgCheck(numericCheck.Replace(":funcid 1740",":funcid 1574"),numericCasts),"PG unverified/volatile function rejected even with allowlist");
Check(!DataSession.SimplePgCheck(numericCheck.Replace(":funcresulttype 1700",":funcresulttype 23"),numericCasts),"PG wrong cast result type rejected");
Check(!DataSession.SimplePgCheck(numericCheck.Replace(":funcformat 2",":funcformat 0"),numericCasts),"PG ordinary function invocation still rejected");
Check(!DataSession.SimplePgCheck(numericCheck.Replace("{CONST :consttype 23}","{FUNCEXPR :funcid 1574 :funcresulttype 23 :funcretset false :funcvariadic false :funcformat 2}"),numericCasts),"PG nested unverified function rejected");
Check(!DataSession.SimplePgCheck(numericCheck.Replace("{CONST :consttype 23}","{NEXTVALUEEXPR :seqid 123}"),numericCasts),"PG nested sequence node rejected");
var orderTable=new TableRef("sales","orders");var parentTable=new TableRef("sales","customers");var childTable=new TableRef("sales","order_lines");
var fkShape=new TableShape(orderTable,[Col("id",DataKind.Integer),Col("customer_id",DataKind.Integer),Col("status",DataKind.Text),Col("external_ref",DataKind.Guid)],
    [new("pk",["id"],true,true,true),new("unique_external",["external_ref"],false,true,true)],
    [new("parent",parentTable,["customer_id"],["id"],false,"NO ACTION"),new("child",childTable,["id"],["order_id"],true,"CASCADE")],false,false,CompleteDependencyMetadata:true);
DataOperation Op(ChangeAction action,params string[] fields)=>new("fixture-row",action,fields.Select(c=>DataRules.ColumnId("fixture-row",c)).ToImmutableArray(),"",[],"",1,[]);
Check(DataApply.RequiredLockTables(fkShape,[Op(ChangeAction.Change,"status")]).SequenceEqual([orderTable]),"Non-FK cell update locks only target");
Check(DataApply.RequiredLockTables(fkShape,[Op(ChangeAction.Change,"customer_id")]).Length==3,"FK update retains full related locks");
Check(DataApply.RequiredLockTables(fkShape,[Op(ChangeAction.Change,"id")]).Length==3,"Referenced key update retains child locks");
Check(DataApply.RequiredLockTables(fkShape,[Op(ChangeAction.Remove)]).Length==3,"Delete retains full related locks");
Check(DataApply.RequiredLockTables(fkShape,[Op(ChangeAction.Add)]).Length==3,"Insert retains full related locks");
Check(DataApply.RequiredLockTables(fkShape,[Op(ChangeAction.Change)]).Length==3,"Unknown update selection retains full related locks");
Check(DataApply.RequiredLockTables(fkShape,[Op(ChangeAction.Change,"status"),Op(ChangeAction.Remove)]).Length==3,"Mixed plan retains full related locks");
Check(DataApply.RequiredLockTables(fkShape,[Op(ChangeAction.Change,"external_ref")]).Length==3,"Unique key change retains full related locks");
Check(DataApply.RequiredLockTables(fkShape with{CompleteDependencyMetadata=false},[Op(ChangeAction.Change,"status")]).Length==3,"Incomplete metadata cannot reduce locks");
Check(DataApply.RequiredLockTables(fkShape with{HasTriggers=true},[Op(ChangeAction.Change,"status")]).Length==3,"Active trigger cannot reduce locks");
Check(DataApply.RequiredLockTables(fkShape with{WriteRestricted=true},[Op(ChangeAction.Change,"status")]).Length==3,"Unproven dependency cannot reduce locks");
Check(DataApply.RequiredLockTables(fkShape with{SpecialTable=true},[Op(ChangeAction.Change,"status")]).Length==3,"Special table cannot reduce locks");
Check(DataApply.RequiredLockTables(fkShape with{Keys=[new("filtered_unique",["status"],false,true,false)]},[Op(ChangeAction.Change,"status")]).Length==3,"Unproven unique index cannot reduce locks");




Check(DataApply.CascadeBlockReason(fkShape,[Op(ChangeAction.Remove)]) is not null,"Cascade delete blocked even if no visible children");
Check(DataApply.CascadeBlockReason(fkShape,[Op(ChangeAction.Change,"id")]) is not null,"Unknown inbound update action blocked");
Check(DataApply.CascadeBlockReason(fkShape,[Op(ChangeAction.Change,"status")]) is null,"Unrelated cell update unaffected by cascade");
var restrictFk=fkShape with{ForeignKeys=[new("child",childTable,["id"],["order_id"],true,"NO_ACTION","RESTRICT")]};
Check(DataApply.CascadeBlockReason(restrictFk,[Op(ChangeAction.Remove),Op(ChangeAction.Change,"id")]) is null,"Restrictive FK actions allowed subject to visibility");
var setNull=restrictFk with{ForeignKeys=[restrictFk.ForeignKeys[0] with{UpdateAction="SET_NULL"}]};
Check(DataApply.CascadeBlockReason(setNull,[Op(ChangeAction.Change,"id")]) is not null,"ON UPDATE SET NULL blocked");
Check(restrictFk.Fingerprint!=setNull.Fingerprint,"Update referential action included in schema fingerprint");
Check(DataApply.CascadeBlockReason(setNull,[Op(ChangeAction.Remove)]) is null,"Restrictive delete distinct from cascading update");
Check(!DataApply.RelatedShapeSafe(fkShape with{SpecialTable=true}),"Related table RLS/special blocked");
Check(!DataApply.RelatedShapeSafe(fkShape with{CompleteDependencyMetadata=false}),"Incomplete related metadata blocked");
Check(!DataApply.RelatedShapeSafe(fkShape with{WriteRestricted=true}),"Related unproven semantics blocked");
Check(DataApply.RelatedShapeSafe(fkShape),"Ordinary related table allowed");
return 0;
