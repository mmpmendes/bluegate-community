using System.Reflection;
using DbCompare.Core;

if(args is ["--required-empty-append-web-policy"]){RequiredEmptyAppendClosedWebTests.Run(Assembly.Load("DbCompare.Web"));return;}
if(args is ["--additional-append-web-policy"]){AdditionalAppendClosedWebTests.Run(Assembly.Load("DbCompare.Web"));return;}

if(args is ["--native-existing-fill-web-policy"]){NativeFillClosedWebTests.Run(Assembly.Load("DbCompare.Web"));return;}

if(args is ["--native-direct-nullability-web-policy"]){NativeNullabilityClosedWebTests.Run(Assembly.Load("DbCompare.Web"));return;}

if(args is ["--nullable-append-web-policy"]){PgNullableAppendWebPolicyTests.Run();return;}

if(args is ["--scalar-widen-web-policy"]){PgScalarWidenWebPolicyTests.Run();return;}

if(args is ["--pg-additional-default-web-policy"]){PgAdditionalDefaultWebPolicyTests.Run();return;}
if(args is ["--broad-default-web-policy"]){PgBroadDefaultWebPolicyTests.Run();return;}

if(args is ["--fill-product-web-policy"]){PgFillProductWebPolicyTests.Run();return;}

if(args is ["--pg-additional-append-web-policy"]){PgAdditionalAppendWebPolicyTests.Run();return;}

if(args is ["--broad-append-web-policy"]){PgBroadAppendWebPolicyTests.Run();return;}

if(args is ["--direct-null-web-policy"]){PgDirectNullProductWebPolicyTests.Run();return;}

if(args is ["--signed-default-web-policy"]){IntegerDefaultClosedWebTests.Run(Assembly.Load("DbCompare.Web"));PgRequiredDefaultProductPolicyTests.Run();return;}

// Exercises the actual workspace with an in-memory provider. It does not open a database.
var assembly=Assembly.Load("DbCompare.Web");
AppendNullableClosedWebTests.Run(assembly);
AdditionalAppendClosedWebTests.Run(assembly);
RequiredEmptyAppendClosedWebTests.Run(assembly);
NativeWideningClosedWebTests.Run(assembly);
IntegerDefaultClosedWebTests.Run(assembly);
NativeNullabilityClosedWebTests.Run(assembly);
NativeFillClosedWebTests.Run(assembly);
TypedDefaultClosedWebTests.Run(assembly);
AdditionalDefaultClosedWebTests.Run(assembly);
MultiDefaultClosedWebTests.Run(assembly);
MixedAdditionalSuffixClosedWebTests.Run(assembly);
MixedMaxClosedWebTests.Run(assembly);
PgNullableAppendWebPolicyTests.Run();
PgScalarWidenWebPolicyTests.Run();
PgRequiredDefaultProductPolicyTests.Run();
PgDirectNullProductWebPolicyTests.Run();
PgBroadAppendWebPolicyTests.Run();
PgEmptyRequiredAppendWebPolicyTests.Run();
PgAdditionalAppendWebPolicyTests.Run();
PgFillProductWebPolicyTests.Run();
PgAdditionalDefaultWebPolicyTests.Run();
PgBroadDefaultWebPolicyTests.Run();
var workspaceType=assembly.GetType("Workspace",true)!;
const BindingFlags fields=BindingFlags.Instance|BindingFlags.NonPublic;
var runDir=Path.Combine(Path.GetTempPath(),"bluegate-schema-review-"+Guid.NewGuid().ToString("N"));
var ws=Activator.CreateInstance(workspaceType,runDir,TimeSpan.FromMinutes(5),true,false)!;
void Set(string name,object? value)=>workspaceType.GetField(name,fields)!.SetValue(ws,value);
object? Get(string name)=>workspaceType.GetField(name,fields)!.GetValue(ws);
object? Call(string name,params object?[] args)=>workspaceType.GetMethod(name)!.Invoke(ws,args);
object Request(string type,params object?[] args)=>Activator.CreateInstance(assembly.GetType(type,true)!,args)!;
void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
void Refused(Action action){try{action();}catch(TargetInvocationException e) when(e.InnerException is PlanBlockedException){return;}throw new Exception("Expected closed route");}
var src=new Endpoint(Engine.SqlServer,"Server=127.0.0.1,1433;Database=dbcmp;User Id=reader;Password=secret-source;TrustServerCertificate=True",true);
var dst=new Endpoint(Engine.SqlServer,"Server=127.0.0.1,1433;Database=dbcmp;User Id=reader2;Password=secret-target;TrustServerCertificate=True",true);
var restored=new Endpoint(Engine.SqlServer,"Server=127.0.0.1,1433;Database=dbcmp;User Id=reader3;Password=secret-restored;TrustServerCertificate=True",true);
var provider=new FakeProvider();
Set("source",src);Set("target",dst);Set("adapter",provider);
var key=new ObjectKey(ObjectKind.Schema,"s","s");
var group=new OrdinarySchemaReviewedGroup(key.Id,key,Engine.SqlServer,new("source","db"),new("target","dbcmp"),"source-fingerprint","target-fingerprint","graph","native","read-hash",[],[],[],[],[],true);
var snap=CatalogSnapshot.Create(Engine.SqlServer,[],[]);
Set("ddl",new ComparisonReport(Engine.SqlServer,snap,snap,[],[],SourceEndpoint:new("source","db"),TargetEndpoint:new("target","dbcmp")));
void Seed(DateTimeOffset expiry)
{
    Set("schemaGroupPreview",group);Set("schemaGroupExecution",new FakeHandle());Set("schemaGroupRestored",restored);
    Set("schemaGroupRevisionId","revision");Set("schemaGroupExecutionHash","execution-hash");Set("schemaGroupConfirmation","confirm");Set("schemaGroupExpires",expiry);
}
bool Cleared()=>new[]{"schemaGroupPreview","schemaGroupExecution","schemaGroupRestored","schemaGroupRevisionId","schemaGroupExecutionHash","schemaGroupConfirmation"}.All(n=>Get(n) is null)&&(DateTimeOffset)Get("schemaGroupExpires")! == default;
var execution=Request("OrdinarySchemaExecutionRequest",key.Id,"read-hash","unused",null);
var apply=Request("OrdinarySchemaApplyRequest","revision","read-hash","execution-hash","confirm",true,true,true,true,"Server=127.0.0.1,1433;Database=dbcmp;User Id=writer;Password=secret-writer;TrustServerCertificate=True");
foreach(var (route,arg) in new[]{("OrdinarySchemaPreview",(object?)null),("StartOrdinarySchemaExecutionReview",execution),("StartOrdinarySchemaApply",apply)})
{
    Seed(DateTimeOffset.UtcNow.AddSeconds(-1));
    Refused(()=>{if(arg is null)Call(route);else Call(route,arg);});
    Check(Cleared(),route+" clears expired review, handle and restored endpoint");
}
Seed(default);
Refused(()=>Call("OrdinarySchemaPreview"));
Check(Cleared(),"missing expiry fails closed and clears held review");
Seed(DateTimeOffset.UtcNow.AddMinutes(2));
Set("schemaGroupExecution",null);Set("schemaGroupRestored",null);Set("schemaGroupPreview",group with{CanReviewExecution=false});
Refused(()=>Call("StartOrdinarySchemaExecutionReview",execution));
Check(provider.ReviewCalls==0,"closed reviewed scope blocks execution review despite global capability");
Set("schemaGroupPreview",group);
var extra=Request("OrdinarySchemaExecutionRequest",key.Id,"read-hash","unused","unwanted");
Refused(()=>Call("StartOrdinarySchemaExecutionReview",extra));
Check(provider.ReviewCalls==0,"extra owner credential rejected for non-populated scope");
Set("schemaGroupPreview",group with{RequiresTargetOwnerRead=true});
Refused(()=>Call("StartOrdinarySchemaExecutionReview",execution));
Check(provider.ReviewCalls==0,"required owner credential cannot be omitted");
Set("schemaGroupPreview",group);provider.ScopeQualified=false;
Refused(()=>Call("StartOrdinarySchemaExecutionReview",execution));
Check(provider.ReviewCalls==0,"provider current scope gate blocks execution review");
Seed(DateTimeOffset.UtcNow.AddMinutes(2));
Refused(()=>Call("StartOrdinarySchemaApply",apply));
Check(provider.Calls==0,"provider current scope gate blocks Apply");
provider.ScopeQualified=true;
var pgSrc=new Endpoint(Engine.PostgreSql,"Host=127.0.0.1;Database=dbcmp;Username=reader;Password=secret-source",true);
var pgDst=new Endpoint(Engine.PostgreSql,"Host=127.0.0.1;Database=dbcmp;Username=reader2;Password=secret-target",true);
var pgSnap=CatalogSnapshot.Create(Engine.PostgreSql,[],[]);
Set("source",pgSrc);Set("target",pgDst);Set("ddl",new ComparisonReport(Engine.PostgreSql,pgSnap,pgSnap,[],[],SourceEndpoint:new("source","db"),TargetEndpoint:new("target","dbcmp")));
Seed(DateTimeOffset.UtcNow.AddMinutes(2));Set("schemaGroupExecution",null);Set("schemaGroupRestored",null);Set("schemaGroupPreview",group with{Engine=Engine.PostgreSql,RequiresTargetOwnerRead=true});
var pgRestore="Host=127.0.0.1;Database=dbcmp;Username=owner;Password=secret-restored";
var pgOwner="Host=127.0.0.1;Database=dbcmp;Username=owner;Password=secret-owner";
Call("StartOrdinarySchemaExecutionReview",Request("OrdinarySchemaExecutionRequest",key.Id,"read-hash",pgRestore,pgOwner));
await (Task)Get("active")!;
Check(provider.OwnerReviews==1&&provider.ReviewCalls==0,"only owner scoped provider receives extra endpoint");
Check(Get("schemaGroupExecution") is null&&Get("schemaGroupRestored") is null,"failed owner review retains no handle or restore endpoint");
Set("source",src);Set("target",dst);Set("ddl",new ComparisonReport(Engine.SqlServer,snap,snap,[],[],SourceEndpoint:new("source","db"),TargetEndpoint:new("target","dbcmp")));
Seed(DateTimeOffset.UtcNow.AddMinutes(2));
var invalid=Request("OrdinarySchemaApplyRequest","revision","read-hash","execution-hash","wrong",true,true,true,true,"unused");
Refused(()=>Call("StartOrdinarySchemaApply",invalid));
var beforeHistory=Get("history")!;
Check(((Array)beforeHistory.GetType().GetMethod("Read")!.Invoke(beforeHistory,null)!).Length==0,"refused confirmation creates no start marker");
Call("OrdinarySchemaPreview");
Check(Get("schemaGroupExecution") is not null&&ReferenceEquals(Get("schemaGroupRestored"),restored),"fresh review and endpoint retained");
Call("StartOrdinarySchemaApply",apply);
var history=Get("history")!;
var entries=(Array)history.GetType().GetMethod("Read")!.Invoke(history,null)!;
Check(entries.Length==1,"start marker recorded before provider completes");
var entry=entries.GetValue(0)!;string Read(string n)=>entry.GetType().GetProperty(n)!.GetValue(entry)?.ToString()??"";
Check(Read("Action")=="Native ordinary schema started — reconcile if no terminal result"&&Read("PlanSha256")=="read-hash","marker binds reviewed digest and remains explicitly unconfirmed");
var text=ModelJson.Serialize(entry);
Check(!text.Contains("secret-",StringComparison.Ordinal)&&!text.Contains("Password",StringComparison.OrdinalIgnoreCase),"marker contains no connection credentials");
Check(Cleared(),"workspace revision and backup consumed before dispatch");
Refused(()=>Call("StartOrdinarySchemaApply",apply));
Check(provider.Calls<=1,"second request cannot dispatch a second write");
provider.Done.TrySetResult(new("unknown","fake_unknown"));
var active=(Task)Get("active")!;await active;
Check(provider.Calls==1,"only in-memory fake provider was invoked");

sealed class FakeHandle():OrdinarySchemaExecutionHandle(null!,"native-execution-hash","dbcmp","backup");
sealed class FakeProvider:IDdlAdapter,IOrdinarySchemaExecutionProvider,IOrdinarySchemaOwnerReadReviewProvider
{
    public int Calls;
    public int ReviewCalls;
    public int OwnerReviews;
    public bool ScopeQualified=true;
    public readonly TaskCompletionSource<OrdinarySchemaExecutionResult> Done=new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Engine Engine=>Engine.SqlServer;
    public bool OrdinarySchemaPreviewQualified=>true;
    public bool OrdinarySchemaExecutionQualified=>true;
    public bool CanReviewExecution(ComparisonReport report,OrdinarySchemaReviewedGroup review)=>ScopeQualified&&review.CanReviewExecution;
    public Task<ComparisonReport> CompareAsync(Endpoint s,Endpoint t,CancellationToken ct)=>throw new NotSupportedException();
    public Task<ExportPlan> ExportAsync(Endpoint s,Endpoint t,SelectionRequest r,CancellationToken ct)=>throw new NotSupportedException();
    public Task<OrdinarySchemaProviderPreview> PrepareOrdinarySchemaPreviewAsync(Endpoint s,Endpoint t,ComparisonReport r,string id,CancellationToken ct)=>throw new NotSupportedException();
    public Task<OrdinarySchemaExecutionHandle> PrepareOrdinarySchemaExecutionReviewAsync(Endpoint s,Endpoint t,Endpoint b,ComparisonReport r,OrdinarySchemaReviewedGroup g,CancellationToken ct){ReviewCalls++;throw new NotSupportedException();}
    public Task<OrdinarySchemaExecutionHandle> PrepareOrdinarySchemaOwnerReadReviewAsync(Endpoint s,Endpoint t,Endpoint b,Endpoint owner,ComparisonReport r,OrdinarySchemaReviewedGroup g,CancellationToken ct){OwnerReviews++;if(owner.Engine!=Engine.PostgreSql)throw new Exception("invalid owner endpoint");throw new NotSupportedException();}
    public Task<OrdinarySchemaExecutionResult> ExecuteOrdinarySchemaAsync(OrdinarySchemaExecutionHandle h,OrdinarySchemaExecutionApproval a,Endpoint s,Endpoint t,Endpoint b,Endpoint w,CancellationToken ct){Interlocked.Increment(ref Calls);return Done.Task;}
}
