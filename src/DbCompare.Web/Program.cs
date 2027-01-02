using System.Collections.Immutable;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DbCompare.Core;
using Endpoint = DbCompare.Core.Endpoint;
using DbCompare.Data;
using DbCompare.PostgreSql;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;
using Npgsql;

// Single trusted operator. Native listens only on loopback; Docker binds its
// isolated container interface and requires the Docker bridge gateway as peer.
// Host/origin and per-session token remain mandatory in both modes.
// Published portable packages may be started from a shortcut or any working
// directory. Development dotnet run still uses the project/static assets.
var publishedRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
var builder = WebApplication.CreateBuilder(new WebApplicationOptions {
    Args = args, ContentRootPath = Directory.Exists(publishedRoot) ? AppContext.BaseDirectory : null
});
var port = int.TryParse(Environment.GetEnvironmentVariable("DBCOMPARE_WEB_PORT"), out var p) && p is > 0 and <= 65535 ? p : 5097;
var containerMode = Environment.GetEnvironmentVariable("DBCOMPARE_WEB_CONTAINER") == "1";
var gateway = containerMode ? ContainerNetwork.DefaultGateway() : null;
builder.WebHost.ConfigureKestrel(o => { o.Configure(new ConfigurationBuilder().Build(), reloadOnChange:false); o.Listen(containerMode ? IPAddress.Any : IPAddress.Loopback, port); o.Limits.MaxRequestBodySize = 4 * 1024 * 1024; });
builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromMinutes(3));
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole();
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services.ConfigureHttpJsonOptions(o => { foreach (var c in ModelJson.Options.Converters) o.SerializerOptions.Converters.Add(c); });
var app = builder.Build();
using var workRoot = new EphemeralRoot(Environment.GetEnvironmentVariable("DBCOMPARE_WEB_WORK") ??
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DbCompare", "web-ephemeral"));
var idleSeconds = int.TryParse(Environment.GetEnvironmentVariable("DBCOMPARE_IDLE_SECONDS"), out var t) && t is >= 1 and <= 86400 ? t : 1800;
var reviewSeconds = int.TryParse(Environment.GetEnvironmentVariable("DBCOMPARE_REVIEW_SECONDS"), out var reviewTtl) && reviewTtl is >= 1 and <= 600 ? reviewTtl : 600;
var labEnabled = Environment.GetEnvironmentVariable("DBCOMPARE_WEB_LOCAL_LAB") == "1";
var buildVersion = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(System.Reflection.Assembly.GetExecutingAssembly())?.InformationalVersion ?? "unavailable";
var sessions = new SessionRegistry(workRoot.Runtime, TimeSpan.FromSeconds(idleSeconds), TimeSpan.FromSeconds(reviewSeconds), labEnabled, containerMode);
var host = $"127.0.0.1:{port}";
var origin = "http://" + host;
app.Use(async (ctx, next) => {
    ctx.Response.Headers.CacheControl = "no-store";
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    ctx.Response.Headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self'; connect-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
    var remote = ctx.Connection.RemoteIpAddress ?? IPAddress.None;
    if (!IPAddress.IsLoopback(remote) && (!containerMode || !remote.Equals(gateway)) || ctx.Request.Host.Value != host || (ctx.Request.Headers.Origin.Count != 0 && ctx.Request.Headers.Origin.ToString() != origin)) { ctx.Response.StatusCode = 403; return; }
    Workspace? lease = null;
    if (ctx.Request.Path.StartsWithSegments("/api") && ctx.Request.Path != "/api/session") {
        if (!ctx.Request.Cookies.TryGetValue("dbcmp-session", out var sid) ||
            !sessions.TryEnter(sid, ctx.Request.Headers["X-DbCompare-Token"].ToString(), ctx.Request.Path != "/api/status", out lease)) { ctx.Response.StatusCode = 403; return; }
        ctx.Items["workspace"] = lease;
    }
    try { await next(); }
    catch (PlanBlockedException ex) { if (!ctx.Response.HasStarted) { ctx.Response.StatusCode = 409; await ctx.Response.WriteAsJsonAsync(new { code = ex.Code, message = ex.Message }); } }
    catch (OperationCanceledException) { if (!ctx.Response.HasStarted) ctx.Response.StatusCode = 499; }
    catch (Exception ex) { if (!ctx.Response.HasStarted) { ctx.Response.StatusCode = 500; await ctx.Response.WriteAsJsonAsync(new { code = "failed", message = "Operation failed (" + ex.GetType().Name + "). No SQL executed." }); } }
    finally { lease?.ExitRequest(); }
});
app.UseDefaultFiles(); app.UseStaticFiles();
app.MapGet("/api/session", (HttpContext ctx) => {
    if (ctx.Request.Headers["X-DbCompare-Client"] != "web-v1") return Results.StatusCode(403);
    ctx.Request.Cookies.TryGetValue("dbcmp-session", out var cookie);
    if (!sessions.Open(cookie, out var sid, out var ws)) return Results.Conflict(new { code = "session_busy", message = "Another session is open. Close it or wait for idle expiry." });
    if (cookie != sid) ctx.Response.Cookies.Append("dbcmp-session", sid, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, IsEssential = true, Path = "/" });
    return Results.Json(new { token = ws!.Token, localLab = labEnabled, executionEnabled = true, idleSeconds, ephemeral = true, buildVersion });
});
Workspace W(HttpContext ctx) => (Workspace)ctx.Items["workspace"]!;
app.MapPost("/api/connect", (HttpContext c, ConnectRequest r) => W(c).ConnectAsync(r,c.RequestAborted));
app.MapPost("/api/disconnect", (HttpContext c) => W(c).Disconnect());
app.MapPost("/api/ddl/compare", (HttpContext c, string? nullFillId) => W(c).StartDdl(nullFillId));
app.MapPost("/api/data/compare", (HttpContext c, DataRequest r) => W(c).StartData(r));
app.MapGet("/api/status", (HttpContext c) => W(c).Status());
app.MapPost("/api/cancel", (HttpContext c) => W(c).Cancel());
app.MapGet("/api/ddl/page", (HttpContext c, AlignmentFilter filter, int offset, int limit, string? search, string? objectKind) => W(c).DdlPage(filter, offset, limit, search, objectKind));
app.MapGet("/api/data/page", (HttpContext c, AlignmentFilter filter, long after, int limit) => W(c).DataPage(filter, after, limit));
app.MapPost("/api/preview", (HttpContext c, PreviewRequest r) => W(c).StartPreview(r));
// Dedicated PostgreSQL-native metadata/maintenance review. Not a DDL/DML plan.
app.MapGet("/api/ddl/postgresql-cluster/capability", () => Results.Json(PostgreSqlAdapter.ClusterCapability(),ModelJson.Options));
app.MapPost("/api/ddl/postgresql-cluster/preview", (HttpContext c, ClusterProductRequest r) => W(c).StartClusterProductPreview(r));
app.MapGet("/api/ddl/postgresql-cluster/preview", (HttpContext c) => W(c).ClusterProductPreview());
app.MapPost("/api/ddl/postgresql-cluster/preview-key", (HttpContext c, ClusterLogicalProductRequest r) => W(c).StartClusterLogicalProductPreview(r));
app.MapPost("/api/ddl/postgresql-cluster/review-execution", (HttpContext c, ClusterNativeExecutionRequest r) => W(c).StartClusterNativeExecutionReview(r));
app.MapPost("/api/ddl/postgresql-cluster/apply", (HttpContext c, ClusterNativeApplyRequest r) => W(c).StartClusterNativeApply(r));
app.MapPost("/api/ddl/postgresql-cluster/review-key-execution", (HttpContext c, ClusterLogicalNativeExecutionRequest r) => W(c).StartClusterLogicalNativeExecutionReview(r));
app.MapPost("/api/ddl/postgresql-cluster/apply-key", (HttpContext c, ClusterLogicalNativeApplyRequest r) => W(c).StartClusterLogicalNativeApply(r));
// Whole ordinary schema review is separate from generic Apply/export.
app.MapGet("/api/ddl/ordinary-schema/capability", (HttpContext c) => W(c).OrdinarySchemaCapability());
app.MapPost("/api/ddl/ordinary-schema/preview", (HttpContext c, OrdinarySchemaGroupRequest r) => W(c).StartOrdinarySchemaReview(r));
app.MapGet("/api/ddl/ordinary-schema/preview", (HttpContext c) => W(c).OrdinarySchemaPreview());
app.MapPost("/api/ddl/ordinary-schema/review-execution", (HttpContext c, OrdinarySchemaExecutionRequest r) => W(c).StartOrdinarySchemaExecutionReview(r));
app.MapPost("/api/ddl/ordinary-schema/apply", (HttpContext c, OrdinarySchemaApplyRequest r) => W(c).StartOrdinarySchemaApply(r));
app.MapPost("/api/invalidate", (HttpContext c) => W(c).Invalidate());
app.MapGet("/api/preview", (HttpContext c) => W(c).Preview());
app.MapGet("/api/review", (HttpContext c) => W(c).Review());
app.MapPost("/api/apply", (HttpContext c, ApplyRequest r) => W(c).StartApply(r));
app.MapPost("/api/reorder/prepare", (HttpContext c, ReorderTrialRequest r) => W(c).StartReorderTrial(r));
app.MapPost("/api/reorder/replace", (HttpContext c, ReorderFinalRequest r) => W(c).StartReorderFinal(r));
app.MapGet("/api/export/sql", (HttpContext c) => W(c).Export(false,c.Request.Query["hash"].ToString()));
app.MapGet("/api/export/plan", (HttpContext c) => W(c).Export(true,c.Request.Query["hash"].ToString()));
app.MapGet("/api/history", (HttpContext c) => W(c).History());
app.MapPost("/api/close", (HttpContext c) => {
    sessions.Close(c.Request.Cookies["dbcmp-session"]!, W(c));
    c.Response.Cookies.Delete("dbcmp-session", new CookieOptions { Path = "/" });
    return Results.Ok();
});
app.Lifetime.ApplicationStarted.Register(() => Console.WriteLine($"Bluegate local: {origin} (Ctrl+C para terminar)"));
using var sweepCancel = new CancellationTokenSource();
var sweep = sessions.SweepAsync(sweepCancel.Token);
app.Lifetime.ApplicationStopping.Register(() => { sweepCancel.Cancel(); sessions.BeginShutdown(); });
try { await app.RunAsync(); } finally { sweepCancel.Cancel(); await sweep; await sessions.DisposeAsync(); }

record ConnectRequest(Engine Engine, string Source, string Target, bool LocalLab = false);
record DataRequest(string Schema, string Table, string[]? Key, bool AllowLockingRead = false, int MaxSpoolMiB = 2048);
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
record ApplyRequest(string RevisionId,string ReviewHash,string PlanHash,string Confirmation,string? DestructiveConfirmation,bool BackupConfirmed,bool Reviewed,bool MaintenanceConfirmed,string Writer,bool ExistingRowsDefaultConfirmed=false,bool ExistingRowsConfirmed=false,bool PhysicalRewriteConfirmed=false,string? SqlIntegerDefaultEffectSha256=null,int? SqlIntegerDefaultHistoricalRows=null,string? SqlMultiDefaultAppendEffectSha256=null,int? SqlMultiDefaultAppendHistoricalRows=null,long? SqlMultiDefaultAppendRequiredCells=null,string? SqlTypedDefaultEffectSha256=null,int? SqlTypedDefaultHistoricalRows=null,string? SqlNativeFillEffectSha256=null,int? SqlNativeFillNullCount=null,string? SqlAdditionalDefaultEffectSha256=null,int? SqlAdditionalDefaultHistoricalRows=null)
{
    public string? SqlMixedMaxSuffixEffectSha256{get;init;}
    public int? SqlMixedMaxSuffixHistoricalRows{get;init;}
    public long? SqlMixedMaxSuffixRequiredCells{get;init;}
    public string? SqlMixedMaxSuffixPhysicalEffectSha256{get;init;}
    public string? SqlMixedAdditionalSuffixEffectSha256{get;init;}
    public int? SqlMixedAdditionalSuffixHistoricalRows{get;init;}
    public long? SqlMixedAdditionalSuffixRequiredCells{get;init;}
    public string? HistoricalDefaultIntent{get;init;}
    public string? SqlNullableWithValuesEffectSha256{get;init;}
    public int? SqlNullableWithValuesHistoricalRows{get;init;}
    public string? PgPreserveHistoryDefaultEffectSha256{get;init;}
    public int? PgPreserveHistoryDefaultRows{get;init;}
}
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
record ReorderTrialRequest(string RevisionId,string ReviewHash,string PlanHash,string TrialHash,string Confirmation,bool BackupConfirmed,bool Reviewed,bool MaintenanceConfirmed,bool PreparationConfirmed,string Writer,string RestoredBackup);
record ReorderTrialReview(string TrialHash,string Confirmation,int Rows,string Commands);
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
record ReorderFinalRequest(string RevisionId,string ReviewHash,string PlanHash,string FinalHash,string Confirmation,bool BackupConfirmed,bool Reviewed,bool MaintenanceConfirmed,bool ReplaceConfirmed,string Writer,string RestoredBackup,bool SpaceConfirmed=false);
record ReorderFinalReview(string FinalHash,string Confirmation,int Rows,string Commands,bool SpaceRequired=false);

record ExecutionReview(string RevisionId,string ReviewHash,string PlanHash,string Mode,PhysicalDatabase? Source,PhysicalDatabase? Target,DateTimeOffset ExpiresUtc,bool Eligible,string? Reason,bool Destructive,string Confirmation,string? DestructiveConfirmation,DdlExecutionSpec? Ddl,ImmutableArray<DataOperation> Data,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ExistingRowsEffect=null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ReorderTrialReview? Preparation {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ReorderFinalReview? Reconstruction {get;init;}
    // Closed evidence, never an execution specification or eligibility bit.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ClosedCompoundEvidenceSha256 {get;init;}

    // Presentation only, derived from the server-held reviewed execution.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? SqlServerNullability => Eligible && Target?.Engine == Engine.SqlServer &&
        Ddl is { NullabilityChange: true, SqlFill:null, SqlNativeFill:null } ? (Ddl.SqlServerNullabilityTightening ? "tighten" : "relax") : null;
}
record PreviewRequest(string Mode, string[] Selected, bool IncludeDependencies = false, bool AllowDestructive = false, bool AllowIdentity = false, string? RestoredBackup = null)
{
    public string? HistoricalDefaultIntent{get;init;}
}
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
record ClusterProductRequest(string CatalogId,PostgreSqlAdapter.ClusterPreferenceAction? Action);
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
record ClusterLogicalProductRequest(string CatalogId);
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
record ClusterNativeExecutionRequest(string CatalogId,PostgreSqlAdapter.ClusterPreferenceAction? Action,string RestoredBackup);
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
record ClusterNativeApplyRequest(string RevisionId,string ReviewSha256,PostgreSqlAdapter.ClusterPreferenceAction? Action,string Confirmation,
    bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed,bool SpaceConfirmed,bool PhysicalRewriteConfirmed,string Writer);
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
record ClusterLogicalNativeExecutionRequest(string CatalogId,string RestoredBackup);
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
record ClusterLogicalNativeApplyRequest(string RevisionId,string ReviewSha256,string Confirmation,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed,
    bool ReplicaIdentityAcknowledged,string Writer);

[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
record OrdinarySchemaGroupRequest(string CatalogId,bool WholeSchema);
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
record OrdinarySchemaExecutionRequest(string CatalogId,string ReadReviewSha256,string RestoredBackup,string? TargetOwnerRead=null);
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
record OrdinarySchemaApplyRequest(string RevisionId,string ReviewSha256,string ExecutionReviewSha256,string Confirmation,
    bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed,bool WholeGroupConfirmed,string Writer);

sealed class Workspace
{
    readonly object gate = new(); readonly string path; readonly bool lab, containerMode; readonly TimeSpan reviewTtl; readonly SessionHistory history = new();
    Endpoint? source, target; IDdlAdapter? adapter; ComparisonReport? ddl; ImmutableArray<AlignedRow> ddlRows = [];
    DataManifest? manifest; string? job; bool lockingRead; Task? active; CancellationTokenSource? cts; string state = "idle", message = "", kind = "";
    PostgreSqlAdapter.ClusterProductPreview? clusterPreview; PostgreSqlAdapter.ClusterLogicalKeyProductPreview? clusterLogicalPreview;
    PostgreSqlAdapter.ClusterNativeProductExecutionHandle? clusterExecution; PostgreSqlAdapter.ClusterLogicalKeyNativeProductExecutionHandle? clusterLogicalExecution; Endpoint? clusterRestored; string? clusterRevisionId,clusterConfirmation; DateTimeOffset clusterPreviewExpires;
    OrdinarySchemaReviewedGroup? schemaGroupPreview; DateTimeOffset schemaGroupExpires;
    OrdinarySchemaExecutionHandle? schemaGroupExecution; Endpoint? schemaGroupRestored;
    string? schemaGroupRevisionId,schemaGroupExecutionHash,schemaGroupConfirmation;
    object? preview; string? script, plan, previewHash; ExecutionReview? review; ApplyOutcome? outcome; bool closed, connecting; long rowsProcessed; int requests; long touched = Environment.TickCount64; CancellationTokenSource? connectCts; TaskCompletionSource? connectFinished;
    public string Token { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public Workspace(string path, TimeSpan reviewTtl, bool lab, bool containerMode) { this.path = path; this.reviewTtl=reviewTtl; this.lab = lab; this.containerMode = containerMode; Directory.CreateDirectory(path); if(!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute); }
    void Touch() => touched = Environment.TickCount64;
    bool Running => connecting || active is { IsCompleted: false };
    public bool TryEnterRequest(string token, bool touch) { lock(gate) {
        if (closed || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Token), Encoding.UTF8.GetBytes(token))) return false;
        requests++; if(touch)Touch(); return true;
    } }
    public void ExitRequest() { lock(gate) requests--; }
    public bool TryExpire(TimeSpan ttl) { lock(gate) {
        if (closed || Running || requests != 0 || Environment.TickCount64 - touched < ttl.TotalMilliseconds) return false;
        closed=true; return true;
    } }
    public bool TryEnd() { lock(gate) {
        if (closed || Running || requests != 1) return false;
        closed=true; return true;
    } }
    public bool ResumeSession() { lock(gate) { if(closed)return false;Touch();return true; } }
    public bool CanErase { get { lock(gate) return closed&&!Running&&requests==0; } }
    void Idle() { if (closed) throw new PlanBlockedException("closed", "Session closed"); if (connecting || active is { IsCompleted: false }) throw new PlanBlockedException("busy", "Wait or cancel current operation"); }
    void Connected() { if(source is null || target is null || adapter is null) throw new PlanBlockedException("connect", "Configure connections first"); }
    void ClearPreview() { preview = null; script = null; plan = null; previewHash=null; review=null; clusterPreview=null; clusterLogicalPreview=null; clusterExecution=null; clusterLogicalExecution=null; clusterRestored=null; clusterRevisionId=clusterConfirmation=null; clusterPreviewExpires=default; schemaGroupPreview=null; schemaGroupExpires=default; schemaGroupExecution=null; schemaGroupRestored=null; schemaGroupRevisionId=schemaGroupExecutionHash=schemaGroupConfirmation=null; }
    // Called only while holding gate; release the schema review and restored
    // endpoint as soon as an entry point observes expiry.
    bool ExpireOrdinarySchemaReview()
    {
        if(schemaGroupExpires>DateTimeOffset.UtcNow||schemaGroupExpires==default&&schemaGroupPreview is null&&schemaGroupExecution is null&&schemaGroupRestored is null)return false;
        schemaGroupPreview=null;schemaGroupExpires=default;schemaGroupExecution=null;schemaGroupRestored=null;
        schemaGroupRevisionId=schemaGroupExecutionHash=schemaGroupConfirmation=null;
        return true;
    }
    void ClearData() { var oldJob=job;job=null;manifest=null; if(oldJob is not null && Directory.Exists(oldJob)) Directory.Delete(oldJob,true); }
    Endpoint SafeEndpoint(Engine engine,string raw,bool insecureLab)
    {
        try {
            if(engine==Engine.SqlServer) {
                var b=new SqlConnectionStringBuilder(raw);
                var local=insecureLab&&b.DataSource.StartsWith("127.0.0.1,",StringComparison.Ordinal)&&b.InitialCatalog=="dbcmp";
                if(string.IsNullOrWhiteSpace(b.DataSource)||string.IsNullOrWhiteSpace(b.InitialCatalog)||!string.IsNullOrEmpty(b.AttachDBFilename)||b.UserInstance)throw new PlanBlockedException("connection","Explicit server/database required; attach-file and user-instance are forbidden");
                if(b.Authentication is not (SqlAuthenticationMethod.NotSpecified or SqlAuthenticationMethod.SqlPassword))throw new PlanBlockedException("authentication_unsupported","This SQL Server pilot supports named SQL authentication (or native integrated read authentication); Microsoft Entra extension is not included");
                if(containerMode) ContainerNetwork.CheckSql(b,local);
                if(insecureLab&&!local||!local&&(b.TrustServerCertificate||b.Encrypt==SqlConnectionEncryptOption.Optional))throw new PlanBlockedException("tls_required","SQL Server TLS validation is required");
                b.Pooling=false;b.PersistSecurityInfo=false;b.ConnectTimeout=Math.Clamp(b.ConnectTimeout,1,30);return new(engine,b.ConnectionString,insecureLab);
            }
            var p=new NpgsqlConnectionStringBuilder(raw);var localPg=insecureLab&&p.Host=="127.0.0.1"&&p.Database=="dbcmp";
            if(string.IsNullOrWhiteSpace(p.Host)||string.IsNullOrWhiteSpace(p.Database)||!string.IsNullOrEmpty(p.Options))throw new PlanBlockedException("connection","Explicit host/database required; startup Options forbidden");
            if(containerMode) ContainerNetwork.CheckPg(p,localPg);
            if(insecureLab&&!localPg||!localPg&&p.SslMode!=SslMode.VerifyFull)throw new PlanBlockedException("tls_required","PostgreSQL TLS VerifyFull is required");
            p.Pooling=false;p.PersistSecurityInfo=false;p.IncludeErrorDetail=false;p.LogParameters=false;p.Timeout=Math.Clamp(p.Timeout,1,30);return new(engine,p.ConnectionString,insecureLab);
        }catch(ArgumentException){throw new PlanBlockedException("connection","Invalid connection options for selected engine");}
    }
    static async Task TestRead(Endpoint endpoint,CancellationToken token)
    {
        await using System.Data.Common.DbConnection c=endpoint.Engine==Engine.SqlServer?new SqlConnection(endpoint.GetConnectionString()):new NpgsqlConnection(endpoint.GetConnectionString());
        await c.OpenAsync(token);await using var cmd=c.CreateCommand();cmd.CommandText="SELECT 1";cmd.CommandTimeout=10;await cmd.ExecuteScalarAsync(token);
    }
    void ResetConnection(){ClearData();ClearPreview();ddl=null;ddlRows=[];source=null;target=null;adapter=null;outcome=null;state="idle";message="Connections cleared; configure again.";}
    public IResult Disconnect(){lock(gate){Idle();ResetConnection();return Results.Ok();}}
    public async Task<IResult> ConnectAsync(ConnectRequest r,CancellationToken token)
    {
        Endpoint a,b;
        lock(gate){Idle();ResetConnection();if(r.Engine is not (Engine.SqlServer or Engine.PostgreSql)||string.IsNullOrWhiteSpace(r.Source)||string.IsNullOrWhiteSpace(r.Target)||r.Source.Length>8192||r.Target.Length>8192||r.LocalLab&&!lab)throw new PlanBlockedException("connection","Invalid connections or local lab disabled");
            a=SafeEndpoint(r.Engine,r.Source,r.LocalLab);b=SafeEndpoint(r.Engine,r.Target,r.LocalLab);connecting=true;connectCts=CancellationTokenSource.CreateLinkedTokenSource(token);connectFinished=new(TaskCreationOptions.RunContinuationsAsynchronously);token=connectCts.Token;}
        try{await Task.WhenAll(TestRead(a,token),TestRead(b,token));lock(gate){if(closed)throw new PlanBlockedException("closed","Session closed");ClearData();ClearPreview();ddl=null;ddlRows=[];source=a;target=b;adapter=r.Engine==Engine.SqlServer?new SqlServerAdapter():new PostgreSqlAdapter();state="idle";message="Both read-only connection tests passed.";return Results.Ok(new{engine=r.Engine});}}
        finally{lock(gate){connecting=false;connectCts?.Dispose();connectCts=null;connectFinished?.TrySetResult();connectFinished=null;Touch();}}
    }
    IResult Start(string operation, Func<CancellationToken,Task> run) { Idle(); Connected(); ClearPreview(); cts?.Dispose(); cts=new(); var token=cts.Token; state="running"; kind=operation; message=""; rowsProcessed=0; outcome=null;
        active=Task.Run(async()=> {
            string terminalState="complete",terminalMessage="Completed; nothing executed.";
            try { await run(token); }
            catch(OperationCanceledException) { terminalState="cancelled";terminalMessage="Cancelled; nothing executed."; }
            catch(PlanBlockedException e) { terminalState="blocked";terminalMessage=e.Code+": "+e.Message; }
            catch(Exception e) { terminalState="failed";terminalMessage="Operation failed ("+e.GetType().Name+"); no SQL executed."; }
            finally { lock(gate) {
                if(operation=="apply"){
                    // The worker's receipt is the only authority for a terminal
                    // transaction result. Never infer a rollback or rejection
                    // from an escaped exception (including cancellation).
                    var observed=outcome;outcome=ApplyTerminalReceipt.Require(observed);
                    if(!ReferenceEquals(observed,outcome)||terminalState!="complete")terminalState="failed";
                    terminalMessage=outcome.Message;
                    // Consume the comparison as well as its review on every
                    // terminal path. Clear references before any cleanup I/O.
                    ClearPreview();ddl=null;ddlRows=[];fillSummary=null;
                    try{ClearData();}catch{terminalState="failed";}
                }
                state=terminalState;message=terminalMessage;Touch();
            } }
        });return Results.Accepted(); }
    string? fillSummary;
    public IResult StartDdl(string? nullFillId)
    {
        lock(gate)
        {
            Idle(); Connected();
            SelectionRequest? selection = null;
            if (nullFillId != null)
            {
                if (ddl is not { Engine: Engine.PostgreSql or Engine.SqlServer } ||
                    !ddl.Differences.Any(d => d.Id == nullFillId && d.Key.Kind == ObjectKind.Column && d.Action == ChangeAction.Change))
                    throw new PlanBlockedException("selection","Compare and select one changed column");
                selection = new(ddl.SourceFingerprint, ddl.TargetFingerprint, [nullFillId], false, false,
                    ddl.SourceEndpoint, ddl.TargetEndpoint);
            }
            ddl=null;ddlRows=[];fillSummary=null;
            return Start("ddl",async token=>{
                var result=await DdlAddDefaultPreview.Promote(await adapter!.CompareAsync(source!,target!,token),source!,target!,token);
                result=await DdlFill.Promote(result,source!,target!,token);
                result=await DdlSqlFill.Promote(result,source!,target!,token);
                result=await DdlNativeFill.Promote(result,source!,target!,token);
                result=await DdlExplicitAcl.Promote(result,source!,target!,token);
                var summary = selection is null ? null :
                    await DdlAddDefaultPreview.NullFill(result, selection, source!, target!, token);
                var rows=result.Rows; token.ThrowIfCancellationRequested();
                lock(gate){ddl=result;ddlRows=rows;fillSummary=summary;AddHistory("DDL comparison",result.SourceEndpoint,result.TargetEndpoint,rows.Length,null);}
            });
        }
    }
    public IResult StartData(DataRequest r) { lock(gate) { Idle(); Connected(); if(string.IsNullOrWhiteSpace(r.Schema)||string.IsNullOrWhiteSpace(r.Table)||r.MaxSpoolMiB is <1 or >2048|| (r.Key?.Length??0)>32)throw new PlanBlockedException("input","Specify schema/table and quota 1–2048 MiB");ClearData();lockingRead=r.AllowLockingRead;var dest=Path.Combine(path,"job-"+Guid.NewGuid().ToString("N"));return Start("data",async token=>{var result=await new DataComparison().CompareAsync(source!,target!,new(r.Schema,r.Table),(r.Key??[]).ToImmutableArray(),dest,lockingRead,token,(long)r.MaxSpoolMiB*1024*1024,count=>Interlocked.Exchange(ref rowsProcessed,count));lock(gate){job=dest;manifest=result;AddHistory("Data comparison",result.SourceEndpoint,result.TargetEndpoint,result.Counts.Total,null);} }); } }
    public IResult Status(){lock(gate){return Results.Json(new{state,kind,message,rowsProcessed=Interlocked.Read(ref rowsProcessed),ddl=ddl is null?null:new { source=ddl.SourceEndpoint,target=ddl.TargetEndpoint,total=ddlRows.Length,equal=ddlRows.Count(r=>r.State==AlignmentState.Equal),different=ddlRows.Count(r=>r.State!=AlignmentState.Equal),coverage=ddl.CoverageLimits,fillSummary },data=manifest,hasPreview=preview is not null,applyOutcome=outcome},ModelJson.Options);}}
    public IResult Cancel(){lock(gate){cts?.Cancel();connectCts?.Cancel();return Results.Ok();}}
    public IResult DdlPage(AlignmentFilter filter,int offset,int limit,string? search,string? objectKind){lock(gate){if(ddl is null||offset<0||limit is <1 or >100||!Enum.IsDefined(filter))throw new PlanBlockedException("page","No DDL report or invalid page");var filtered=ddlRows.Where(r=>(filter==AlignmentFilter.All|| (filter==AlignmentFilter.Equal?r.State==AlignmentState.Equal:r.State!=AlignmentState.Equal))&&(string.IsNullOrWhiteSpace(search)||r.Key.DisplayName.Contains(search,StringComparison.OrdinalIgnoreCase))&&(string.IsNullOrWhiteSpace(objectKind)||r.Key.Kind.ToString()==objectKind));var rows=filtered.Skip(offset).Take(limit).Select(r=>new{row=r,detail=r.DifferenceId is null?null:ddl.Differences.FirstOrDefault(d=>d.Id==r.DifferenceId),
            canChooseHistoricalDefaultFill=r.Selectable&&r.DifferenceId is {} id&&ddl.Engine==Engine.SqlServer&&SqlServerNullableWithValuesReview.CanChoose(ddl,id),
            historicalDefaultFillWebQualified=ddl.Engine==Engine.SqlServer&&SqlServerNullableWithValuesReview.GateReady,
            canChooseHistoricalDefaultPreserve=r.DifferenceId is {} pgId&&ddl.Engine==Engine.PostgreSql&&PostgreSqlAdapter.CanChoosePreserveHistoryDefault(ddl,pgId),
            historicalDefaultPreserveWebQualified=ddl.Engine==Engine.PostgreSql&&PostgreSqlAdapter.PreserveHistoryDefaultWebQualified}).ToArray();return Results.Json(new{rows,total=filtered.Count(),offset,limit},ModelJson.Options);}}
    public IResult DataPage(AlignmentFilter filter,long after,int limit){lock(gate){if(job is null||manifest is null||after<0||limit is <1 or >100||!Enum.IsDefined(filter))throw new PlanBlockedException("page","No data job or invalid page");return Results.Json(DataComparison.Page(job,filter,after,limit),ModelJson.Options);}}
    public IResult StartPreview(PreviewRequest r){lock(gate){Idle(); Connected();if(r.Selected is null||r.Selected.Length is <1 or >100000)throw new PlanBlockedException("selection","Select one or more differences");var ids=r.Selected.Distinct(StringComparer.Ordinal).ToImmutableArray();
        if(r.HistoricalDefaultIntent is not null)
        {
            if(r.Mode!="ddl"||ddl is not {} explicitReport||r.Selected.Length!=ids.Length||r.IncludeDependencies||r.AllowDestructive||r.AllowIdentity||r.RestoredBackup is not null||
                !(r.HistoricalDefaultIntent==SqlServerNullableWithValuesReview.Intent&&adapter is SqlServerAdapter&&ids is [var id]&&SqlServerNullableWithValuesReview.CanChoose(explicitReport,id)||
                  r.HistoricalDefaultIntent==HistoricalDefaultIntents.PreserveNewNullableRowsAsNull&&adapter is PostgreSqlAdapter&&PostgreSqlAdapter.CanChoosePreserveHistoryDefaultSelection(explicitReport,ids)))
                throw new PlanBlockedException("historical_default_intent","Choose an exact provider-specific historical intent and complete supported nullable DEFAULT selection; no dependency, destructive or identity options.");
            return Start("preview",async token=>{
                var request=new SelectionRequest(explicitReport.SourceFingerprint,explicitReport.TargetFingerprint,ids,false,false,explicitReport.SourceEndpoint,explicitReport.TargetEndpoint){HistoricalDefaultIntent=r.HistoricalDefaultIntent};
                // No legacy fill/default/ACL pre-preview overlays: explicit
                // mode must reach its own provider review or fail closed.
                var result=await adapter!.ExportAsync(source!,target!,request,token);
                var execution=await BuildReview(result,explicitReport,token);
                lock(gate){review=execution;preview=result;script=result.Script;plan=ModelJson.Serialize(result);previewHash=result.PlanSha256;AddHistory("Explicit historical DEFAULT preview",result.SourceEndpoint,result.TargetEndpoint,result.Included.Length,result.PlanSha256);}
            });
        }
        if(r.RestoredBackup is not null)
        {
            if(r.Mode!="ddl"||ddl is not {} report||ids is not [var only]||
                r.Selected.Length!=1||r.IncludeDependencies||r.AllowDestructive||r.AllowIdentity||
                !report.Differences.Any(d=>d.Id==only&&(adapter is SqlServerAdapter&&d.SelectionGranularity=="SQL Server ordinal rebuild review (non-executable)"||adapter is PostgreSqlAdapter&&d.SelectionGranularity==PostgreSqlAdapter.OrdinalReviewLabel))||
                string.IsNullOrWhiteSpace(r.RestoredBackup)||r.RestoredBackup.Length>8192)
                throw new PlanBlockedException("reorder_recovery_scope","A restored backup connection may only accompany one selected ordinary table rebuild review.");
            var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,ids,false,false,report.SourceEndpoint,report.TargetEndpoint);
            if(adapter is SqlServerAdapter sql)return StartRecoveryPreview(sql,report,request,SafeEndpoint(Engine.SqlServer,r.RestoredBackup,target!.AllowInsecureLocalLab));
            if(adapter is PostgreSqlAdapter pg)return StartPgOrdinalRecoveryPreview(pg,report,request,SafeEndpoint(Engine.PostgreSql,r.RestoredBackup,target!.AllowInsecureLocalLab));
            throw new PlanBlockedException("reorder_recovery_scope","Unsupported recovery provider.");
        }
        if(r.Mode=="ddl"&&ddl is not null){var report=ddl;return Start("preview",async token=>{var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,ids,r.IncludeDependencies,r.AllowDestructive,report.SourceEndpoint,report.TargetEndpoint);var fill=await DdlFill.Review(report,source!,target!,request,token);var sqlFill=await DdlSqlFill.Review(report,source!,target!,request,token);var explicitAcl=await DdlExplicitAcl.Review(report,source!,target!,request,token);var result=explicitAcl?.Plan()??sqlFill?.Plan()??fill?.Plan()??await DdlNativeFill.Review(report,source!,target!,request,token)??await DdlAddDefaultPreview.Prepare(report,adapter!,source!,target!,request,token)??await adapter!.ExportAsync(source!,target!,request,token);var execution=await BuildReview(result,report,token,fill,sqlFill,explicitAcl);lock(gate){review=execution;preview=result;script=result.Script;plan=ModelJson.Serialize(result);previewHash=result.PlanSha256;AddHistory("DDL preview",result.SourceEndpoint,result.TargetEndpoint,result.Included.Length,result.PlanSha256);} });}if(r.Mode=="data"&&job is not null){var currentJob=job;return Start("preview",async token=>{var result=await new DataPlanning().ExportAsync(source!,target!,currentJob,ids,r.AllowDestructive,r.AllowIdentity,lockingRead,token);var execution=await BuildReview(result,manifest!,token);lock(gate){review=execution;preview=result;script=result.Script;plan=ModelJson.Serialize(result);previewHash=result.PlanSha256;AddHistory("Data preview",result.SourceEndpoint,result.TargetEndpoint,result.Operations.Length,result.PlanSha256);} });}throw new PlanBlockedException("comparison","Compare before preview");}}
    // No endpoint is assigned to workspace state: only the derived opaque review
    // fingerprint is retained. Release the short-lived reference after the read.
    IResult StartPgOrdinalRecoveryPreview(PostgreSqlAdapter pg,ComparisonReport report,SelectionRequest request,Endpoint? restored)
    {
        return Start("preview",async token=>{
            ExportPlan result;PostgreSqlAdapter.OrdinalFinalReview final;
            try{(result,final)=await pg.ReviewOrdinalFinalAsync(source!,target!,restored!,request,token);}
            finally{restored=null;}
            var execution=await BuildReview(result,report,token);
            execution=execution with{Reconstruction=new(final.FinalHash,final.Confirmation,final.Rows,final.Commands,true),ReviewHash=ModelJson.Hash(ModelJson.Serialize(new{execution.ReviewHash,final}))};
            lock(gate){review=execution;preview=result;script=result.Script;plan=ModelJson.Serialize(result);previewHash=result.PlanSha256;
                AddHistory("DDL preview",result.SourceEndpoint,result.TargetEndpoint,result.Included.Length,result.PlanSha256);}
        });
    }
    IResult StartRecoveryPreview(SqlServerAdapter sql,ComparisonReport report,SelectionRequest request,Endpoint? restored)
    {
        return Start("preview",async token=>{
            ExportPlan result;SqlServerReorderPreparation? trial;
            try { (result,trial)=await sql.ReviewReorderTrialAsync(source!,target!,restored!,request,token); }
            finally { restored=null; }
            var execution=await BuildReview(result,report,token);
            // This is consent to attempt qualification, not an eligible final Apply.
            if(trial is not null){
                var a=await DatabaseGuard.Read(source!,token);var b=await DatabaseGuard.Read(target!,token);DatabaseGuard.Check(a,b,b);
                execution=execution with {Source=a,Target=b,Preparation=new(trial.ConsentHash,trial.Consent,trial.Rows,trial.CreateShadow+"\n"+trial.CopyRows+"\n-- Reversão obrigatória pelo Bluegate; não executar autonomamente."),
                    ReviewHash=ModelJson.Hash(ModelJson.Serialize(new{execution.ReviewHash,a,b,trial.ConsentHash,trial.Consent}))};
                // Final review is only shown to the already authenticated actual
                // database owner reader. It never changes ordinary Apply eligibility.
                try {
                    await using var ownerRead=await DataSession.Open(target!,true,token);
                    if(await ownerRead.ActualIdentity(token)==b&&await SqlServerReorderPreparation.IsActualDatabaseOwner((SqlConnection)ownerRead.Connection,(SqlTransaction)ownerRead.Transaction,token))
                        execution=execution with {Reconstruction=new(trial.FinalConsentHash,trial.FinalConsent,trial.Rows,trial.FinalCommands),
                            ReviewHash=ModelJson.Hash(ModelJson.Serialize(new{execution.ReviewHash,trial.FinalConsentHash,trial.FinalConsent}))};
                } catch(OperationCanceledException){throw;} catch { /* No final review if owner observation is unavailable. */ }

            }
            lock(gate){review=execution;preview=result;script=result.Script;plan=ModelJson.Serialize(result);previewHash=result.PlanSha256;
                AddHistory("DDL preview",result.SourceEndpoint,result.TargetEndpoint,result.Included.Length,result.PlanSha256);}
        });
    }
    public IResult OrdinarySchemaCapability()
    {
        lock(gate)
        {
            var available=adapter is IOrdinarySchemaReviewProvider provider&&provider.OrdinarySchemaPreviewQualified;
            var apply=available&&adapter is IOrdinarySchemaExecutionProvider {OrdinarySchemaExecutionQualified:true};
            return Results.Json(new{mode="ordinary_schema_group",canPreview=available,canPreviewExecution=apply,canApply=apply,canExport=false},ModelJson.Options);
        }
    }
    public IResult StartOrdinarySchemaReview(OrdinarySchemaGroupRequest r)
    {
        lock(gate)
        {
            Idle();Connected();ClearPreview();
            if(adapter is not IOrdinarySchemaReviewProvider {OrdinarySchemaPreviewQualified:true} provider)
                throw new PlanBlockedException("schema_group_reader_pending","Native ordinary schema group review is not yet qualified for this provider.");
            if(ddl is not {} report||report.Engine!=adapter!.Engine||!r.WholeSchema||string.IsNullOrWhiteSpace(r.CatalogId)||r.CatalogId.Length>128||
                !report.Source.Objects.Any(o=>o.Key.Kind==ObjectKind.Schema&&o.Id==r.CatalogId))
                throw new PlanBlockedException("schema_group_selection","Compare and explicitly review one whole source schema, including its ordinary dependencies.");
            return Start("ordinary-schema-preview",async token=>{
                var native=await provider.PrepareOrdinarySchemaPreviewAsync(source!,target!,report,r.CatalogId,token);
                var value=OrdinarySchemaReview.Bind(report,r.CatalogId,native);
                token.ThrowIfCancellationRequested();
                lock(gate){schemaGroupPreview=value;schemaGroupExpires=DateTimeOffset.UtcNow.Add(reviewTtl);}
            });
        }
    }
    public IResult OrdinarySchemaPreview()
    {
        lock(gate)
        {
            if(ExpireOrdinarySchemaReview())throw new PlanBlockedException("schema_group_expired","Recompare before reviewing another schema group.");
            if(schemaGroupPreview is null)return Results.NotFound();
            if(schemaGroupExecution is not null)
                return Results.Json(new{preview=schemaGroupPreview,expiresUtc=schemaGroupExpires,canApply=true,revisionId=schemaGroupRevisionId,
                    executionReviewSha256=schemaGroupExecutionHash,confirmation=schemaGroupConfirmation,
                    targetDatabase=schemaGroupExecution.TargetDatabase,restoredDatabase=schemaGroupExecution.RestoredDatabase},ModelJson.Options);
            return Results.Json(new{preview=schemaGroupPreview,expiresUtc=schemaGroupExpires,canApply=false},ModelJson.Options);
        }
    }
    static bool SchemaReviewDigest(string? value)=>value is {Length:64}&&value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
    static bool SchemaReviewDatabase(string? value)=>value is {Length:>0 and <=512}&&!string.IsNullOrWhiteSpace(value)&&!value.Any(char.IsControl);
    public IResult StartOrdinarySchemaExecutionReview(OrdinarySchemaExecutionRequest r)
    {
        lock(gate)
        {
            ExpireOrdinarySchemaReview();
            Idle();Connected();
            if(adapter is not IOrdinarySchemaExecutionProvider {OrdinarySchemaPreviewQualified:true,OrdinarySchemaExecutionQualified:true} provider)
                throw new PlanBlockedException("schema_group_writer_pending","Native ordinary schema writer qualification is pending.");
            if(ddl is not {} report||schemaGroupPreview is not {} previous||schemaGroupExecution is not null||schemaGroupExpires<=DateTimeOffset.UtcNow||
                r.CatalogId!=previous.CatalogId||r.ReadReviewSha256!=previous.ReviewSha256||string.IsNullOrWhiteSpace(r.RestoredBackup)||r.RestoredBackup.Length>8192)
                throw new PlanBlockedException("schema_group_execution_review","Select one freshly reviewed complete schema group and an independent restored backup.");
            if(!previous.CanReviewExecution||!provider.CanReviewExecution(report,previous))
                throw new PlanBlockedException("schema_group_writer_pending","This reviewed schema scope is not qualified for execution review.");
            if(previous.RequiresTargetOwnerRead?(string.IsNullOrWhiteSpace(r.TargetOwnerRead)||r.TargetOwnerRead.Length>8192||provider is not IOrdinarySchemaOwnerReadReviewProvider):r.TargetOwnerRead is not null)
                throw new PlanBlockedException("schema_group_owner_read_scope","A target owner read connection is required only for the reviewed populated scope.");
            var backup=SafeEndpoint(report.Engine,r.RestoredBackup,target!.AllowInsecureLocalLab);
            Endpoint? ownerRead=previous.RequiresTargetOwnerRead?SafeEndpoint(report.Engine,r.TargetOwnerRead!,target.AllowInsecureLocalLab):null;
            var originalSource=source!;var originalTarget=target!;
            return Start("ordinary-schema-preview",async token=>{
                // A new provider read must reproduce the exact previous graph and
                // reviewed commands; the opaque native handle additionally binds
                // the legitimate writer prerequisites and actual restored backup.
                OrdinarySchemaExecutionHandle candidate;
                try {
                    candidate=ownerRead is null
                        ?await provider.PrepareOrdinarySchemaExecutionReviewAsync(originalSource,originalTarget,backup,report,previous,token)
                        :await ((IOrdinarySchemaOwnerReadReviewProvider)provider).PrepareOrdinarySchemaOwnerReadReviewAsync(originalSource,originalTarget,backup,ownerRead,report,previous,token);
                } finally { ownerRead=null; }
                var fresh=OrdinarySchemaReview.Bind(report,previous.CatalogId,candidate.ProviderPreview);
                if(!fresh.CanReviewExecution||!provider.CanReviewExecution(report,fresh)||fresh.ReviewSha256!=previous.ReviewSha256||!SchemaReviewDigest(candidate.ExecutionSha256)||
                    !SchemaReviewDatabase(candidate.TargetDatabase)||!SchemaReviewDatabase(candidate.RestoredDatabase)||candidate.TargetDatabase!=fresh.Target.Database)
                    throw new PlanBlockedException("schema_group_review_changed","Native reviewed commands, catalogue, destination or backup evidence changed; recompare before execution.");
                var id=Guid.NewGuid().ToString("N");
                var consent="CreateOrdinarySchemaGroup "+fresh.Schema.Name+" -> "+candidate.TargetDatabase;
                var hash=ModelJson.Hash(ModelJson.Serialize(new{scope="ordinary_schema_execution_v1",id,fresh.ReviewSha256,candidate.ExecutionSha256,candidate.TargetDatabase,candidate.RestoredDatabase,consent}));
                token.ThrowIfCancellationRequested();
                lock(gate){schemaGroupPreview=fresh;schemaGroupExecution=candidate;schemaGroupRestored=backup;
                    schemaGroupRevisionId=id;schemaGroupExecutionHash=hash;schemaGroupConfirmation=consent;schemaGroupExpires=DateTimeOffset.UtcNow.Add(reviewTtl);}
            });
        }
    }
    public IResult StartOrdinarySchemaApply(OrdinarySchemaApplyRequest r)
    {
        lock(gate)
        {
            ExpireOrdinarySchemaReview();
            Idle();Connected();
            if(adapter is not IOrdinarySchemaExecutionProvider {OrdinarySchemaPreviewQualified:true,OrdinarySchemaExecutionQualified:true} provider)
                throw new PlanBlockedException("schema_group_writer_pending","Native ordinary schema writer qualification is pending.");
            if(schemaGroupExecution is not {} current||schemaGroupPreview is not {} group||schemaGroupRestored is not {} backup||
                schemaGroupRevisionId is null||schemaGroupExecutionHash is null||schemaGroupConfirmation is null||schemaGroupExpires<=DateTimeOffset.UtcNow||
                r.RevisionId!=schemaGroupRevisionId||r.ReviewSha256!=group.ReviewSha256||r.ExecutionReviewSha256!=schemaGroupExecutionHash||r.Confirmation!=schemaGroupConfirmation||
                !r.Reviewed||!r.BackupConfirmed||!r.MaintenanceConfirmed||!r.WholeGroupConfirmed||string.IsNullOrWhiteSpace(r.Writer)||r.Writer.Length>8192)
                throw new PlanBlockedException("schema_group_execution_confirmation","Exact fresh complete group revision and all schema execution confirmations required.");
            if(ddl is not {} report||!group.CanReviewExecution||!provider.CanReviewExecution(report,group))
                throw new PlanBlockedException("schema_group_writer_pending","This reviewed schema scope is not qualified for execution.");
            var writer=SafeEndpoint(group.Engine,r.Writer,target!.AllowInsecureLocalLab);var originalSource=source!;var originalTarget=target!;
            var approval=new OrdinarySchemaExecutionApproval(current.ExecutionSha256,r.Reviewed,r.BackupConfirmed,r.MaintenanceConfirmed,r.WholeGroupConfirmed);
            AddHistory("Native ordinary schema started — reconcile if no terminal result",group.Source,group.Target,0,group.ReviewSha256);
            // Start clears workspace review, backup and revision before dispatch;
            // the native provider consumes its handle and verifies the transaction.
            return Start("apply",async token=>{
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromMinutes(3));
                ApplyOutcome result;
                try
                {
                    var actual=await provider.ExecuteOrdinarySchemaAsync(current,approval,originalSource,originalTarget,backup,writer,deadline.Token);
                    if(actual.State is not ("committed" or "rejected" or "rolled_back" or "unknown")||actual.Code is not {Length:>0 and <=128}||
                        actual.Code.Any(c=>!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or ':' or '-')))
                        result=new("unknown",0,"schema_group_execution_unknown","Native schema result could not be confirmed; verify the destination before retrying.");
                    else result=new(actual.State,actual.State=="committed"?group.Ordered.Count(n=>n.State==OrdinarySchemaState.Absent):0,actual.Code,
                        actual.State=="committed"?"Native ordinary schema group committed and verified.":"Native schema operation did not report a verified commit; recompare before another action.");
                }
                catch(Exception){result=new("unknown",0,"schema_group_execution_unknown","Native schema result could not be confirmed; verify the destination before retrying.");}
                lock(gate){outcome=result;ddl=null;ddlRows=[];ClearData();AddHistory("Native ordinary schema "+result.State,null,null,result.Changes,group.ReviewSha256);}
            });
        }
    }
    public IResult StartClusterProductPreview(ClusterProductRequest r)
    {
        lock(gate)
        {
            Idle();
            // Hard gate checked before endpoints, credentials or observations.
            if(!PostgreSqlAdapter.ClusterCapability().CanPreview)
                throw new PlanBlockedException("cluster_native_validation_pending","PostgreSQL native CLUSTER requires independent validation; preview and apply disabled.");
            Connected();
            if(ddl is not {Engine:Engine.PostgreSql} report||r.Action is not { } action||!Enum.IsDefined(action)||
                string.IsNullOrWhiteSpace(r.CatalogId)||r.CatalogId.Length>128)
                throw new PlanBlockedException("cluster_selection","Select one existing catalog constraint and explicit native operation after PostgreSQL comparison.");
            return Start("postgresql-cluster-preview",async token=>
            {
                var candidate=await PostgreSqlAdapter.PrepareClusterProductPreviewAsync(source!,target!,report,r.CatalogId,action,token);
                token.ThrowIfCancellationRequested();
                lock(gate){clusterPreview=candidate;clusterPreviewExpires=DateTimeOffset.UtcNow.Add(reviewTtl);}
            });
        }
    }
    public IResult StartClusterLogicalProductPreview(ClusterLogicalProductRequest r)
    {
        lock(gate)
        {
            Idle();
            if(!PostgreSqlAdapter.ClusterCapability().CanPreviewLogicalKey)
                throw new PlanBlockedException("cluster_logical_key_reader_pending","Native logical key review is awaiting independent qualification.");
            Connected();
            if(ddl is not {Engine:Engine.PostgreSql} report||string.IsNullOrWhiteSpace(r.CatalogId)||r.CatalogId.Length>128)
                throw new PlanBlockedException("cluster_logical_key_selection","Select one missing logical key from the current PostgreSQL catalog.");
            return Start("postgresql-cluster-preview",async token=>
            {
                var candidate=await PostgreSqlAdapter.PrepareClusterLogicalKeyProductPreviewAsync(source!,target!,report,r.CatalogId,token);
                token.ThrowIfCancellationRequested();
                lock(gate){clusterLogicalPreview=candidate;clusterPreviewExpires=DateTimeOffset.UtcNow.Add(reviewTtl);}
            });
        }
    }
    public IResult StartClusterNativeExecutionReview(ClusterNativeExecutionRequest r)
    {
        lock(gate)
        {
            Idle();
            if(!PostgreSqlAdapter.ClusterNativeProductWriterQualified)throw new PlanBlockedException("cluster_native_writer_pending","Native PostgreSQL CLUSTER writer qualification is pending.");
            Connected();
            if(ddl is not {Engine:Engine.PostgreSql} report||r.Action is not {} mode||!Enum.IsDefined(mode)||string.IsNullOrWhiteSpace(r.CatalogId)||r.CatalogId.Length>128||
                string.IsNullOrWhiteSpace(r.RestoredBackup)||r.RestoredBackup.Length>8192)throw new PlanBlockedException("cluster_execution_review","One existing key, explicit operation and restored backup required.");
            var backup=SafeEndpoint(Engine.PostgreSql,r.RestoredBackup,target!.AllowInsecureLocalLab);
            return Start("postgresql-cluster-preview",async token=>
            {
                var candidate=await PostgreSqlAdapter.PrepareClusterNativeProductExecutionAsync(source!,target!,backup,report,r.CatalogId,mode,token);
                token.ThrowIfCancellationRequested();
                lock(gate)
                {
                    clusterExecution=candidate;clusterRestored=backup;
                    clusterRevisionId=Guid.NewGuid().ToString("N");clusterConfirmation=mode+" "+candidate.Preview.TargetDatabase;
                    clusterPreviewExpires=DateTimeOffset.UtcNow.Add(reviewTtl);
                }
            });
        }
    }
    public IResult StartClusterNativeApply(ClusterNativeApplyRequest r)
    {
        lock(gate)
        {
            Idle();
            if(!PostgreSqlAdapter.ClusterNativeProductWriterQualified)throw new PlanBlockedException("cluster_native_writer_pending","Native PostgreSQL CLUSTER writer qualification is pending.");
            Connected();
            if(clusterExecution is not {} current||clusterRestored is not {} backup||clusterRevisionId is null||clusterConfirmation is null||
                clusterPreviewExpires<=DateTimeOffset.UtcNow||r.RevisionId!=clusterRevisionId||r.ReviewSha256!=current.Preview.ReviewSha256||r.Action!=current.Preview.Action||
                r.Confirmation!=clusterConfirmation||!r.Reviewed||!r.BackupConfirmed||!r.MaintenanceConfirmed||
                (current.Preview.SpaceRequired&&!r.SpaceConfirmed)||(current.Preview.PhysicalRewriteRequired&&!r.PhysicalRewriteConfirmed)||
                string.IsNullOrWhiteSpace(r.Writer)||r.Writer.Length>8192)
                throw new PlanBlockedException("cluster_execution_confirmation","A fresh exact review and all operation-specific confirmations are required.");
            var writer=SafeEndpoint(Engine.PostgreSql,r.Writer,target!.AllowInsecureLocalLab);
            var originalSource=source!;var originalTarget=target!;
            // Start clears the session's held review and restored connection before
            // dispatch; the admitted internal object is also consumed atomically.
            return Start("apply",async token=>
            {
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromMinutes(3));
                ApplyOutcome result;
                try
                {
                    var actual=await PostgreSqlAdapter.ExecuteClusterNativeProductAsync(current,r.ReviewSha256,r.Reviewed,r.BackupConfirmed,r.MaintenanceConfirmed,
                        r.SpaceConfirmed,r.PhysicalRewriteConfirmed,originalSource,originalTarget,backup,writer,deadline.Token);
                    result=new(actual.State,actual.State=="committed"?1:0,actual.Code,actual.State=="committed"?"Native CLUSTER operation confirmed.":"Native CLUSTER not confirmed; recompare before another action.");
                }
                catch(Exception){result=new("unknown",0,"cluster_execution_unknown","Native CLUSTER result could not be confirmed; verify the destination before retrying.");}
                lock(gate){outcome=result;ddl=null;ddlRows=[];ClearData();AddHistory("Native CLUSTER "+result.State,null,null,result.Changes,current.Preview.ReviewSha256);}
            });
        }
    }
    public IResult StartClusterLogicalNativeExecutionReview(ClusterLogicalNativeExecutionRequest r)
    {
        lock(gate)
        {
            Idle();if(!PostgreSqlAdapter.ClusterLogicalKeyNativeWriterQualified)throw new PlanBlockedException("cluster_logical_key_writer_pending","Native logical key writer qualification is pending.");
            Connected();
            if(ddl is not {Engine:Engine.PostgreSql} report||string.IsNullOrWhiteSpace(r.CatalogId)||r.CatalogId.Length>128||
                string.IsNullOrWhiteSpace(r.RestoredBackup)||r.RestoredBackup.Length>8192)throw new PlanBlockedException("cluster_logical_key_review","One missing native logical key and restored backup required.");
            var backup=SafeEndpoint(Engine.PostgreSql,r.RestoredBackup,target!.AllowInsecureLocalLab);
            return Start("postgresql-cluster-preview",async token=>
            {
                var candidate=await PostgreSqlAdapter.PrepareClusterLogicalKeyNativeProductExecutionAsync(source!,target!,backup,report,r.CatalogId,token);
                token.ThrowIfCancellationRequested();
                lock(gate)
                {
                    clusterLogicalExecution=candidate;clusterRestored=backup;clusterRevisionId=Guid.NewGuid().ToString("N");
                    clusterConfirmation="CreateLogicalKey "+candidate.Preview.TargetDatabase;clusterPreviewExpires=DateTimeOffset.UtcNow.Add(reviewTtl);
                }
            });
        }
    }
    public IResult StartClusterLogicalNativeApply(ClusterLogicalNativeApplyRequest r)
    {
        lock(gate)
        {
            Idle();if(!PostgreSqlAdapter.ClusterLogicalKeyNativeWriterQualified)throw new PlanBlockedException("cluster_logical_key_writer_pending","Native logical key writer qualification is pending.");
            Connected();
            if(clusterLogicalExecution is not {} current||clusterRestored is not {} backup||clusterRevisionId is null||clusterConfirmation is null||
                clusterPreviewExpires<=DateTimeOffset.UtcNow||r.RevisionId!=clusterRevisionId||r.ReviewSha256!=current.Preview.ReviewSha256||r.Confirmation!=clusterConfirmation||
                !r.Reviewed||!r.BackupConfirmed||!r.MaintenanceConfirmed||(current.Preview.ReplicaIdentityRequired&&!r.ReplicaIdentityAcknowledged)||
                string.IsNullOrWhiteSpace(r.Writer)||r.Writer.Length>8192)throw new PlanBlockedException("cluster_logical_key_confirmation","A fresh exact logical-only review and all confirmations are required.");
            var writer=SafeEndpoint(Engine.PostgreSql,r.Writer,target!.AllowInsecureLocalLab);var originalSource=source!;var originalTarget=target!;
            return Start("apply",async token=>
            {
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromMinutes(3));
                ApplyOutcome result;
                try
                {
                    var actual=await PostgreSqlAdapter.ExecuteClusterLogicalKeyNativeProductAsync(current,r.ReviewSha256,r.Reviewed,r.BackupConfirmed,r.MaintenanceConfirmed,
                        r.ReplicaIdentityAcknowledged,originalSource,originalTarget,backup,writer,deadline.Token);
                    result=new(actual.State,actual.State=="committed"?1:0,actual.Code,actual.State=="committed"?"Logical key creation confirmed. Recompare for any separate CLUSTER operation.":"Native logical key creation not confirmed; recompare before another action.");
                }
                catch(Exception){result=new("unknown",0,"cluster_logical_execution_unknown","Logical key creation result could not be confirmed; verify destination before retrying.");}
                lock(gate){outcome=result;ddl=null;ddlRows=[];ClearData();AddHistory("Native logical key "+result.State,null,null,result.Changes,current.Preview.ReviewSha256);}
            });
        }
    }
    public IResult ClusterProductPreview()
    {
        lock(gate)
        {
            if(clusterPreview is null&&clusterLogicalPreview is null&&clusterExecution is null&&clusterLogicalExecution is null)return Results.NotFound();
            if(clusterPreviewExpires<=DateTimeOffset.UtcNow)throw new PlanBlockedException("cluster_preview_expired","Recompare before a new native CLUSTER preview.");
            if(clusterExecution is not null)return Results.Json(new{preview=clusterExecution.Preview,expiresUtc=clusterPreviewExpires,revisionId=clusterRevisionId,confirmation=clusterConfirmation},ModelJson.Options);
            if(clusterLogicalExecution is not null)return Results.Json(new{preview=clusterLogicalExecution.Preview,expiresUtc=clusterPreviewExpires,revisionId=clusterRevisionId,confirmation=clusterConfirmation},ModelJson.Options);
            return Results.Json(new{preview=(object?)clusterPreview??clusterLogicalPreview,expiresUtc=clusterPreviewExpires},ModelJson.Options);
        }
    }
    async Task<ExecutionReview> BuildReview(object planValue,object report,CancellationToken token,PostgreSqlAdapter.NullFillReview? fill=null,SqlServerNullFillExecution? sqlFill=null,SqlServerExplicitAclNullability? explicitAcl=null)
    {
        string? reason;DdlExecutionSpec? ddlSpec=null;ImmutableArray<DataOperation> operations=[];string hash,mode,db;bool destructive;
        if(planValue is ExportPlan dd){hash=dd.PlanSha256;mode="ddl";db=dd.TargetEndpoint!.Database;destructive=dd.Changes.Any(c=>c.Risks.Contains(Risk.PossibleDataLoss));try{ddlSpec=DdlApply.Prepare(dd,(ComparisonReport)report,fill:fill,sqlFill:sqlFill,explicitAcl:explicitAcl);}catch{ddlSpec=null;}reason=ddlSpec is null?(PostgreSqlAdapter.IsOrdinalReorderPreview(dd)?"A revisão não permite Apply genérico. A reconstrução exige revisão própria com backup verificado e confirmação específica.":SqlServerAdapter.IsReorderPreview(dd)?"Revisão de reconstrução não executável. A operação completa ainda não está qualificada.":dd.Engine==Engine.PostgreSql&&dd.Changes.Any(c=>c.Key.Kind==ObjectKind.Type)?PostgreSqlAdapter.ExplainEnumApply(dd,(ComparisonReport)report):dd.Engine==Engine.PostgreSql&&dd.Changes.Any(c=>c.Key.Kind==ObjectKind.Index)?PostgreSqlAdapter.ExplainIndexApply(dd,(ComparisonReport)report):dd.Engine==Engine.PostgreSql&&dd.Changes.Any(c=>c.Key.Kind==ObjectKind.View)?PostgreSqlAdapter.ExplainViewApply(dd,(ComparisonReport)report):dd.Engine==Engine.PostgreSql&&dd.Changes.All(c=>c.Key.Kind==ObjectKind.Column&&c.Action==ChangeAction.Change)?PostgreSqlAdapter.ExplainColumnApply(dd,(ComparisonReport)report):dd.Engine==Engine.PostgreSql&&dd.Changes.All(c=>c.Key.Kind==ObjectKind.Constraint)?PostgreSqlAdapter.ExplainConstraintApply(dd,(ComparisonReport)report):dd.Engine==Engine.PostgreSql&&dd.Changes.Any(c=>c.Key.Kind==ObjectKind.Schema)?PostgreSqlAdapter.ExplainSchemaApply(dd,(ComparisonReport)report):null)??"This DDL is export-only. Review the generated SQL and its dependencies before manual execution.":null;}
        else{var d=(DataExportPlan)planValue;hash=d.PlanSha256;mode="data";db=d.TargetEndpoint.Database;destructive=d.Operations.Any(o=>o.Action==ChangeAction.Remove);operations=d.Operations;reason=DataApply.BlockReason(d,(DataManifest)report);}
        if(ddlSpec is null&&planValue is ExportPlan compositionPlan&&SqlServerAdapter.IsSchemaCompositionManualReview(compositionPlan))
        {
            // Diagnostic only, not an executable review. Never admit Apply on
            // the strength of a captured proof or a successful native trial.
            var compositionDigest=SqlServerSchemaCompositionClosedReview.Digest(compositionPlan);
            reason=compositionDigest is null?"Revisão comentada de schema composto: leitores independentes não comprovados. Aplicação indisponível.":
                "Revisão comentada de schema composto vinculada à observação dos leitores. Âmbito e escritor ainda não qualificados para Apply. SHA-256: "+compositionDigest;
        }
        if(ddlSpec is null&&planValue is ExportPlan explicitHistorical&&SqlServerNullableWithValuesReview.IsScope(explicitHistorical))
            reason=SqlServerNullableWithValuesReview.CapturedEffect(explicitHistorical) is null?
                "Explicit WITH VALUES review: complete positive historical row and physical evidence unavailable. No execution.":
                SqlServerNullableWithValuesReview.GateReady?
                "Explicit WITH VALUES read-only review: the exact executable approval binding is unavailable. Recompare; no execution.":
                "Explicit WITH VALUES read-only review: exact historical effect observed, native and normal Web execution admission remain closed.";
        if(ddlSpec is null&&planValue is ExportPlan pgPreservePlan&&PostgreSqlAdapter.IsPreserveHistoryDefaultWebScope(pgPreservePlan))
            reason=PostgreSqlAdapter.CapturedPreserveHistoryDefaultEffect(pgPreservePlan) is null?"Explicit preserve-historical-NULL review is closed; complete native reader evidence unavailable. No execution.":
                "Explicit PostgreSQL preserve historical NULL read-only review: exact historical row effect observed, native and normal Web execution admission remain closed.";
        var existingRowsEffect=ddlSpec?.SqlNullableWithValues?.Effect??(planValue is ExportPlan withValuesPlan?SqlServerNullableWithValuesReview.CapturedEffect(withValuesPlan):null)??ddlSpec?.SqlNativeFill?.Effect??ddlSpec?.SqlAdditionalDefault?.Effect??ddlSpec?.SqlTypedDefault?.Effect??ddlSpec?.SqlMixedMaxSuffix?.Effect??ddlSpec?.SqlMixedAdditionalSuffix?.Effect??ddlSpec?.SqlMultiDefaultAppend?.Effect??ddlSpec?.SqlIntegerDefault?.Effect??(sqlFill is not null?sqlFill.Effect:fill is not null?fill.Effect:planValue is ExportPlan requiredPlan&&report is ComparisonReport requiredReport
            ?SqlServerAddRequiredDefaultApply.ExistingRowsEffect(requiredPlan,requiredReport):null);
        if(ddlSpec?.PgScalarWiden is {} scalarWiden)existingRowsEffect=scalarWiden.RewriteEffect;
        if(ddlSpec?.PgRequiredDefaultProduct is {} pgRequiredDefault)existingRowsEffect=pgRequiredDefault.ExistingRowsEffect;
        if(ddlSpec?.PgAdditionalDefault is {} additionalDefaultEffect)existingRowsEffect=additionalDefaultEffect.ExistingRowsEffect;
        else if(planValue is ExportPlan pgPreserveEffect&&PostgreSqlAdapter.IsPreserveHistoryDefaultWebScope(pgPreserveEffect))existingRowsEffect=PostgreSqlAdapter.CapturedPreserveHistoryDefaultEffect(pgPreserveEffect);
        if(ddlSpec?.PgBroadDefault is {} broadDefaultEffect)existingRowsEffect=broadDefaultEffect.ExistingRowsEffect;
        if(ddlSpec?.PgFillProduct is {} pgFillProduct)existingRowsEffect=pgFillProduct.ExistingRowsEffect;
        if(planValue is ExportPlan requiredScope&&requiredScope.Changes.Any(c=>SqlServerAddRequiredDefaultApply.IsGranularity(c.SelectionGranularity))&&
            (existingRowsEffect is null||ddlSpec is not null&&!DdlApply.MatchesRequiredDefaultExecution(requiredScope,ddlSpec,existingRowsEffect)))
            reason="Required DEFAULT effect is not bound to the exact reviewed operation.";
        if(reason is not null&&planValue is ExportPlan addManual&&PostgreSqlAdapter.CapturedAddDefaultReviewDigest(addManual) is { } addDigest)
            reason+=" Read-only ADD DEFAULT catalog protection SHA-256: "+addDigest+". Execution remains unavailable.";
        // Future removal approval must explicitly confirm changed future
        // INSERT semantics, even though manual review has no existing-row loss.
        if(ddlSpec?.PgRemoveDefault?.RequiresExplicitDestructiveConfirmation==true)destructive=true;
        PhysicalDatabase? a=null,b=null;
        string? closedCompoundEvidence=null;
        if(reason is not null&&planValue is ExportPlan compoundPlan&&report is ComparisonReport compoundReport&&PostgreSqlAdapter.IsCompoundManualReview(compoundPlan))
        {
            // Closed review evidence only. Never create a DDL spec or clear
            // the existing ineligibility, even when physical observations match.
            reason="Revisão comentada da tabela composta PostgreSQL; a aplicação automática permanece indisponível.";
            try
            {
                var ca=await DatabaseGuard.Read(source!,token);var cb=await DatabaseGuard.Read(target!,token);DatabaseGuard.Check(ca,cb,cb);
                var proof=await PostgreSqlAdapter.CaptureClosedCompoundWebBinding(compoundPlan,compoundReport,source!,target!,
                    DdlApply.DatePhysical(ca),DdlApply.DatePhysical(cb),token);
                if(proof is not null){a=ca;b=cb;closedCompoundEvidence=proof;}
            }
            catch(OperationCanceledException){throw;}
            catch(Exception){ /* Still export-only if the exact evidence is unavailable. */ }
        }
        if(reason is null)try{
            a=await DatabaseGuard.Read(source!,token);b=await DatabaseGuard.Read(target!,token);DatabaseGuard.Check(a,b,b);
            await using var read=await DataSession.Open(target!,true,token);
            if(await read.ActualIdentity(token)!=b)throw new PlanBlockedException("endpoint_changed","Actual destination changed during review");
            if(mode=="ddl"){
                await read.CheckDdlTriggerSafety(token);
                if(ddlSpec?.SchemaComposition is { } composed&&!DdlApply.MatchesCompositionPhysical((ExportPlan)planValue,composed,a,b,ddlSpec.SchemaCompositionEvidenceSha256))
                    throw new PlanBlockedException("composition_physical","Exact original composed schema review is not bound to physical endpoints.");
                if(ddlSpec?.SqlRequiredEmptyAppend is { } requiredEmptyAppend&&
                    !DdlApply.MatchesRequiredEmptyAppendPhysical((ExportPlan)planValue,requiredEmptyAppend,a,b,ddlSpec.SqlRequiredEmptyAppendEvidenceSha256,ddlSpec.SqlRequiredEmptyAppendHistoricalRows))
                    throw new PlanBlockedException("required_empty_physical","Exact required empty append review is not bound to physical endpoints and zero target rows.");
                if(ddlSpec?.SqlNullableWithValues is { } withValues&&!DdlApply.MatchesNullableWithValuesPhysical((ExportPlan)planValue,withValues,a,b,ddlSpec))
                    throw new PlanBlockedException("nullable_with_values_physical","Exact explicit historical fill review not bound to physical endpoints and row witness.");
                if(ddlSpec?.SqlAdditionalRequiredEmptyAppend is { } additionalRequiredEmptyAppend&&
                    !DdlApply.MatchesAdditionalRequiredEmptyAppendPhysical((ExportPlan)planValue,additionalRequiredEmptyAppend,a,b,ddlSpec.SqlAdditionalRequiredEmptyAppendEvidenceSha256,ddlSpec.SqlAdditionalRequiredEmptyAppendHistoricalRows,ddlSpec.SqlAdditionalRequiredEmptyAppendPhysicalEffect))
                    throw new PlanBlockedException("additional_required_empty_physical","Exact required empty append review is not bound to physical endpoints and zero target rows.");
                if(ddlSpec?.SqlAdditionalAppend is { } additionalAppend&&
                    !DdlApply.MatchesAdditionalAppendPhysical((ExportPlan)planValue,additionalAppend,a,b,ddlSpec.SqlAdditionalAppendEvidenceSha256))
                    throw new PlanBlockedException("additional_append_physical","Exact native additional nullable append review is not bound to physical endpoints.");
                if(ddlSpec?.SqlNativeFill is { } nativeFill&&
                    !DdlApply.MatchesNativeFillPhysical((ExportPlan)planValue,nativeFill,a,b,ddlSpec.SqlNativeFillEvidenceSha256))
                    throw new PlanBlockedException("native_existing_fill_physical","Exact native existing DEFAULT fill review is not bound to physical endpoints.");
                if(ddlSpec?.SqlNativeNullability is { } nativeNullability&&
                    !DdlApply.MatchesNativeNullabilityPhysical((ExportPlan)planValue,nativeNullability,a,b,ddlSpec.SqlNativeNullabilityEvidenceSha256))
                    throw new PlanBlockedException("native_direct_nullability_physical","Exact native direct nullability review is not bound to physical endpoints.");
                if(ddlSpec?.SqlNativeWidening is { } nativeWidening&&
                    !DdlApply.MatchesNativeWideningPhysical((ExportPlan)planValue,nativeWidening,a,b,ddlSpec.SqlNativeWideningEvidenceSha256))
                    throw new PlanBlockedException("native_widen_physical","Exact native widening review is not bound to physical endpoints.");
                if(ddlSpec?.SqlMixedMaxSuffix is {} mixedMax&&
                    !DdlApply.MatchesMixedMaxPhysical((ExportPlan)planValue,mixedMax,a,b,ddlSpec))
                    throw new PlanBlockedException("mixed_max_physical","Exact mixed MAX native review not bound to independent physical endpoints and allocation effect.");
                if(ddlSpec?.SqlMixedAdditionalSuffix is { } mixedExtra&&
                    !DdlApply.MatchesMixedExtraPhysical((ExportPlan)planValue,mixedExtra,a,b,ddlSpec.SqlMixedAdditionalSuffixEvidenceSha256))
                    throw new PlanBlockedException("mixed_extra_physical","Exact mixed native suffix review not bound to independent physical endpoints.");
                if(ddlSpec?.SqlMultiDefaultAppend is { } mixedDefault&&
                    !DdlApply.MatchesMultiDefaultPhysical((ExportPlan)planValue,mixedDefault,a,b,ddlSpec.SqlMultiDefaultAppendEvidenceSha256))
                    throw new PlanBlockedException("multi_default_physical","Exact mixed DEFAULT review not bound to independent physical endpoints.");
                if(ddlSpec?.SqlAdditionalDefault is { } additionalDefault&&
                    !DdlApply.MatchesAdditionalDefaultPhysical((ExportPlan)planValue,additionalDefault,a,b,ddlSpec.SqlAdditionalDefaultEvidenceSha256))
                    throw new PlanBlockedException("additional_default_physical","Exact native additional native DEFAULT review not bound to physical endpoints.");
                if(ddlSpec?.SqlTypedDefault is { } typedDefault&&
                    !DdlApply.MatchesTypedDefaultPhysical((ExportPlan)planValue,typedDefault,a,b,ddlSpec.SqlTypedDefaultEvidenceSha256))
                    throw new PlanBlockedException("typed_default_physical","Exact native typed DEFAULT review not bound to physical endpoints.");
                if(ddlSpec?.SqlIntegerDefault is { } integerDefault&&
                    !DdlApply.MatchesIntegerDefaultPhysical((ExportPlan)planValue,integerDefault,a,b,ddlSpec.SqlIntegerDefaultEvidenceSha256))
                    throw new PlanBlockedException("integer_default_physical","Exact native integer DEFAULT review not bound to physical endpoints.");
                if(ddlSpec?.ExistingRowsDefaultEffect is not null)ddlSpec=await DdlApply.BindAddDefaultHistory(ddlSpec,(ExportPlan)planValue,source!,read,a,b,token);
                if(ddlSpec?.PgFillProduct is {} pgFill&&!pgFill.Bind((ExportPlan)planValue,DdlApply.DatePhysical(a),DdlApply.DatePhysical(b),ddlSpec.PgFillProductEvidenceSha256))
                    throw new PlanBlockedException("pg_fill_product_review","Exact reviewed NULL fill metadata is not bound to physical endpoints.");
                if(ddlSpec?.PgDirectNullProduct is {} pgDirectNull&&!pgDirectNull.Bind((ExportPlan)planValue,DdlApply.DatePhysical(a),DdlApply.DatePhysical(b),ddlSpec.PgDirectNullProductEvidenceSha256))
                    throw new PlanBlockedException("pg_direct_null_product_review","Exact reviewed direct nullability metadata is not bound to physical endpoints.");
                if(ddlSpec?.PgAdditionalDefault is {} pgAdditionalDefault&&!pgAdditionalDefault.Bind((ExportPlan)planValue,DdlApply.DatePhysical(a),DdlApply.DatePhysical(b),ddlSpec.PgAdditionalDefaultEvidenceSha256))
                    throw new PlanBlockedException("pg_additional_default_web_review","Exact reviewed additional DEFAULT metadata is not bound to physical endpoints.");
                if(ddlSpec?.PgBroadDefault is {} pgBroadDefault&&!pgBroadDefault.Bind((ExportPlan)planValue,DdlApply.DatePhysical(a),DdlApply.DatePhysical(b),ddlSpec.PgBroadDefaultEvidenceSha256))
                    throw new PlanBlockedException("pg_broad_default_web_review","Exact reviewed broad DEFAULT metadata is not bound to physical endpoints.");
                if(ddlSpec?.PgRequiredDefaultProduct is {} pgRequired&&!pgRequired.Bind((ExportPlan)planValue,DdlApply.DatePhysical(a),DdlApply.DatePhysical(b),ddlSpec.PgRequiredDefaultProductEvidenceSha256))
                    throw new PlanBlockedException("pg_required_default_product_review","Exact reviewed required DEFAULT metadata is not bound to physical endpoints.");
                if(ddlSpec?.PgScalarWiden is {} pgWiden&&!pgWiden.Bind((ExportPlan)planValue,DdlApply.DatePhysical(a),DdlApply.DatePhysical(b),ddlSpec.PgScalarWidenEvidenceSha256))
                    throw new PlanBlockedException("pg_scalar_widen_review","Exact reviewed scalar widening metadata is not bound to physical endpoints.");
                if(ddlSpec?.PgAdditionalAppend is {} pgExtraAppend&&!pgExtraAppend.Bind((ExportPlan)planValue,DdlApply.DatePhysical(a),DdlApply.DatePhysical(b),ddlSpec.PgAdditionalAppendEvidenceSha256))
                    throw new PlanBlockedException("pg_additional_nullable_append_review","Exact reviewed additional append metadata is not bound to physical endpoints.");
                if(ddlSpec?.PgEmptyRequiredAppend is {} emptyRequiredAppend&&!emptyRequiredAppend.Bind((ExportPlan)planValue,DdlApply.DatePhysical(a),DdlApply.DatePhysical(b),ddlSpec.PgEmptyRequiredAppendEvidenceSha256))
                    throw new PlanBlockedException("pg_empty_required_append_review","Exact reviewed broad append metadata is not bound to physical endpoints.");
                if(ddlSpec?.PgBroadAppend is {} broadAppend&&!broadAppend.Bind((ExportPlan)planValue,DdlApply.DatePhysical(a),DdlApply.DatePhysical(b),ddlSpec.PgBroadAppendEvidenceSha256))
                    throw new PlanBlockedException("pg_broad_nullable_append_review","Exact reviewed broad append metadata is not bound to physical endpoints.");
                if(ddlSpec?.PgNullableAppend is {} append&&!append.Bind((ExportPlan)planValue,DdlApply.DatePhysical(a),DdlApply.DatePhysical(b),ddlSpec.PgNullableAppendEvidenceSha256))
                    throw new PlanBlockedException("pg_nullable_append_review","Exact reviewed append metadata is not bound to physical endpoints.");
                if(ddlSpec?.PgCompoundCreate is { } pgCompound)
                {
                    var captured=await PostgreSqlAdapter.CaptureClosedCompoundWebBinding((ExportPlan)planValue,(ComparisonReport)report,source!,target!,
                        DdlApply.DatePhysical(a),DdlApply.DatePhysical(b),token);
                    if(captured is null||!pgCompound.Bind((ExportPlan)planValue,DdlApply.DatePhysical(a),DdlApply.DatePhysical(b),captured))
                        throw new PlanBlockedException("pg_compound_writer_protection","Exact compound reviewed Web binding unavailable.");
                    ddlSpec=ddlSpec with{PgCompoundEvidenceSha256=captured};
                }
                if(ddlSpec?.PgDefaultWriterProtection is { } defaultProtection&&
                    !defaultProtection.Bind((ExportPlan)planValue,DdlApply.DatePhysical(a),DdlApply.DatePhysical(b),ddlSpec.PgDefaultWriterProtectionSha256!))
                    throw new PlanBlockedException("pg_default_writer_protection","Exact captured DEFAULT review not bound to physical endpoints.");
                if(ddlSpec?.PgDateCreate is { } dateProtection)
                    ddlSpec=ddlSpec with{PgDateProtectionSha256=await dateProtection.CaptureProtection(source!,target!,DdlApply.DatePhysical(a),DdlApply.DatePhysical(b),token)};
            }
            else await DataApply.CheckDependencySafety(read,((DataManifest)report).Target,operations,token);
        }catch(PlanBlockedException e){reason=e.Message;}catch(OperationCanceledException){throw;}catch{reason="Actual destination identity could not be established; export only.";}
        var id=Guid.NewGuid().ToString("N");var expires=DateTimeOffset.UtcNow.Add(reviewTtl);var confirm="APLICAR "+db;var extra=destructive?"DESTRUTIVO "+db:null;
        // Keep existing review hashes byte-for-byte for all unrelated engines and scopes.
        var reviewHash=existingRowsEffect is null?ModelJson.Hash(ModelJson.Serialize(new{id,hash,mode,a,b,expires,destructive,ddlSpec,operations,confirm,extra})):
            ModelJson.Hash(ModelJson.Serialize(new{id,hash,mode,a,b,expires,destructive,ddlSpec,operations,confirm,extra,existingRowsEffect}));
        if(closedCompoundEvidence is not null)reviewHash=ModelJson.Hash(ModelJson.Serialize(new{reviewHash,ClosedCompoundEvidenceSha256=closedCompoundEvidence}));
        return new(id,reviewHash,hash,mode,a,b,expires,reason is null,reason,destructive,confirm,extra,ddlSpec,operations,existingRowsEffect)
            {ClosedCompoundEvidenceSha256=closedCompoundEvidence};
    }
    public IResult Review(){lock(gate){if(review is null)return Results.NotFound();FreshExportReview();return Results.Json(review,ModelJson.Options);}}
    public IResult StartReorderTrial(ReorderTrialRequest r)
    {
        lock(gate){Idle();Connected();var approval=review;
            if(approval is null||approval.Eligible||approval.Preparation is not {} trialReview||approval.Source is null||approval.Target is null||
                preview is not ExportPlan planValue||!SqlServerAdapter.IsReorderPreview(planValue)||adapter is not SqlServerAdapter sql||ddl is not {} report||
                approval.ExpiresUtc<=DateTimeOffset.UtcNow||approval.RevisionId!=r.RevisionId||approval.ReviewHash!=r.ReviewHash||approval.PlanHash!=r.PlanHash||
                trialReview.TrialHash!=r.TrialHash||trialReview.Confirmation!=r.Confirmation)
                throw new PlanBlockedException("reorder_trial_approval","A fresh separate preparation review is required.");
            if(!r.BackupConfirmed||!r.Reviewed||!r.MaintenanceConfirmed||!r.PreparationConfirmed||
                string.IsNullOrWhiteSpace(r.Writer)||r.Writer.Length>8192||string.IsNullOrWhiteSpace(r.RestoredBackup)||r.RestoredBackup.Length>8192)
                throw new PlanBlockedException("reorder_trial_confirmation","Confirm backup, maintenance, and rollback-only preparation; supply separate writer and restored-copy read credentials.");
            var writer=SafeEndpoint(Engine.SqlServer,r.Writer,target!.AllowInsecureLocalLab);var restored=SafeEndpoint(Engine.SqlServer,r.RestoredBackup,target.AllowInsecureLocalLab);
            var wb=new SqlConnectionStringBuilder(writer.GetConnectionString());var rb=new SqlConnectionStringBuilder(restored.GetConnectionString());
            var sb=new SqlConnectionStringBuilder(source!.GetConnectionString());var tb=new SqlConnectionStringBuilder(target.GetConnectionString());
            EndpointIdentity Identity(SqlConnectionStringBuilder b)=>new(b.DataSource,b.InitialCatalog);
            if(Identity(wb)!=planValue.TargetEndpoint||Identity(wb)==planValue.SourceEndpoint||Identity(rb)==planValue.TargetEndpoint||Identity(rb)==planValue.SourceEndpoint||
                wb.IntegratedSecurity||string.IsNullOrWhiteSpace(wb.UserID)||string.Equals(wb.UserID,sb.UserID,StringComparison.OrdinalIgnoreCase)||string.Equals(wb.UserID,tb.UserID,StringComparison.OrdinalIgnoreCase))
                throw new PlanBlockedException("reorder_trial_endpoints","Select the reviewed destination writer and a separate restored copy; no write connection opened.");
            var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,planValue.Requested,false,false,report.SourceEndpoint,report.TargetEndpoint);
            var oldSource=source;var oldTarget=target;
            // Capture only approvals, not the request record with plaintext connections.
            var trialHash=r.TrialHash;var consent=r.Confirmation;var reviewed=r.Reviewed;var backup=r.BackupConfirmed;var maintenance=r.MaintenanceConfirmed;var confirmed=r.PreparationConfirmed;
            AddHistory("Preparation started — reconcile if no terminal result",planValue.SourceEndpoint,planValue.TargetEndpoint,0,approval.ReviewHash);
            // Start consumes the review before dispatch. Fresh recovery observation
            // occurs before opening the ordinary writer; no secret is persisted.
            return Start("apply",async token=>{using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromMinutes(2));token=deadline.Token;ApplyOutcome result;
                try{
                    var trial=await sql.PrepareReorderTrialAsync(oldSource,oldTarget,restored,request,planValue,token)??throw new PlanBlockedException("reorder_trial_stale","Fresh recovery and review evidence unavailable.");
                    result=await DdlApply.ExecuteReorderPreparation(oldSource,oldTarget,writer,planValue,trial,approval.Source,approval.Target,trialHash,consent,reviewed,backup,maintenance,confirmed,token);
                }catch(PlanBlockedException e){result=new("rejected",0,e.Code,e.Message);}
                catch(OperationCanceledException){result=ApplyTerminalReceipt.Require(null);}
                catch(Exception ex){result=new("unknown",0,"trial_unconfirmed:preflight:"+RollbackOnlyTrial.FailureKind(ex),"Preparation could not be confirmed. Inspect destination; do not retry.");}
                finally {writer=null!;restored=null!;}
                lock(gate){outcome=result;AddHistory("Preparation "+result.State,planValue.SourceEndpoint,planValue.TargetEndpoint,0,approval.ReviewHash);}
            });
        }
    }
    IResult StartPgOrdinalFinal(PostgreSqlAdapter pg,ReorderFinalRequest r)
    {
        // Called only under the workspace lock, consumes the exact review
        // before any action; writer and restored credentials are transient.
        var approval=review;
        if(approval is null||approval.Eligible||approval.Reconstruction is not {SpaceRequired:true} finalReview||preview is not ExportPlan planValue||
            !PostgreSqlAdapter.IsOrdinalReorderPreview(planValue)||ddl is not {} report||approval.ExpiresUtc<=DateTimeOffset.UtcNow||approval.RevisionId!=r.RevisionId||approval.ReviewHash!=r.ReviewHash||approval.PlanHash!=r.PlanHash||
            finalReview.FinalHash!=r.FinalHash||finalReview.Confirmation!=r.Confirmation)
            throw new PlanBlockedException("pg_ordinal_final_approval","A fresh separate exact PostgreSQL reconstruction review is required.");
        if(!r.BackupConfirmed||!r.Reviewed||!r.MaintenanceConfirmed||!r.SpaceConfirmed||!r.ReplaceConfirmed||string.IsNullOrWhiteSpace(r.Writer)||r.Writer.Length>8192||string.IsNullOrWhiteSpace(r.RestoredBackup)||r.RestoredBackup.Length>8192)
            throw new PlanBlockedException("pg_ordinal_final_confirmation","Confirm exact review, backup, space, exclusive maintenance and replacement; supply distinct original owner and restored reader credentials.");
        var writer=SafeEndpoint(Engine.PostgreSql,r.Writer,target!.AllowInsecureLocalLab);var restored=SafeEndpoint(Engine.PostgreSql,r.RestoredBackup,target.AllowInsecureLocalLab);
        var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,planValue.Requested,false,false,report.SourceEndpoint,report.TargetEndpoint);
        var oldSource=source!;var oldTarget=target;var finalHash=r.FinalHash;var confirmation=r.Confirmation;var reviewed=r.Reviewed;var backup=r.BackupConfirmed;var maintenance=r.MaintenanceConfirmed;var space=r.SpaceConfirmed;var replacement=r.ReplaceConfirmed;
        AddHistory("PostgreSQL reconstruction started — reconcile if no terminal result",planValue.SourceEndpoint,planValue.TargetEndpoint,0,approval.ReviewHash);
        return Start("apply",async token=>{using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromMinutes(2));token=deadline.Token;ApplyOutcome result;
            try{var receipt=await pg.ExecuteOrdinalFinalAsync(oldSource,oldTarget,restored,writer,request,planValue,finalHash,confirmation,reviewed,backup,maintenance,space,replacement,token);result=new(receipt.State,receipt.Changes,receipt.Code,receipt.Message);}
            catch(PlanBlockedException e){result=new("rejected",0,e.Code,e.Message);}
            catch(OperationCanceledException){result=new("unknown",0,"pg_ordinal_cancelled_unconfirmed","Reconstruction result unavailable. Inspect destination; do not retry.");}
            catch(Exception){result=new("unknown",0,"pg_ordinal_unconfirmed","Reconstruction could not be confirmed. Inspect destination; do not retry.");}
            finally{writer=null!;restored=null!;}
            lock(gate){outcome=result;AddHistory("PostgreSQL reconstruction "+result.State,planValue.SourceEndpoint,planValue.TargetEndpoint,result.Changes,approval.ReviewHash);}
        });
    }
    public IResult StartReorderFinal(ReorderFinalRequest r)
    {
        lock(gate){Idle();Connected();if(adapter is PostgreSqlAdapter pg)return StartPgOrdinalFinal(pg,r);var approval=review;
            if(approval is null||approval.Eligible||approval.Reconstruction is not {} finalReview||approval.Source is null||approval.Target is null||
                preview is not ExportPlan planValue||!SqlServerAdapter.IsReorderPreview(planValue)||adapter is not SqlServerAdapter sql||ddl is not {} report||
                approval.ExpiresUtc<=DateTimeOffset.UtcNow||approval.RevisionId!=r.RevisionId||approval.ReviewHash!=r.ReviewHash||approval.PlanHash!=r.PlanHash||
                finalReview.FinalHash!=r.FinalHash||finalReview.Confirmation!=r.Confirmation)
                throw new PlanBlockedException("reorder_final_approval","A fresh separate final reconstruction review is required.");
            if(!r.BackupConfirmed||!r.Reviewed||!r.MaintenanceConfirmed||!r.ReplaceConfirmed||
                string.IsNullOrWhiteSpace(r.Writer)||r.Writer.Length>8192||string.IsNullOrWhiteSpace(r.RestoredBackup)||r.RestoredBackup.Length>8192)
                throw new PlanBlockedException("reorder_final_confirmation","Confirm backup, maintenance, and permanent replacement identity change; supply separate writer and restored-copy read credentials.");
            var writer=SafeEndpoint(Engine.SqlServer,r.Writer,target!.AllowInsecureLocalLab);var restored=SafeEndpoint(Engine.SqlServer,r.RestoredBackup,target.AllowInsecureLocalLab);
            var wb=new SqlConnectionStringBuilder(writer.GetConnectionString());var rb=new SqlConnectionStringBuilder(restored.GetConnectionString());
            var sb=new SqlConnectionStringBuilder(source!.GetConnectionString());var tb=new SqlConnectionStringBuilder(target.GetConnectionString());
            EndpointIdentity Identity(SqlConnectionStringBuilder b)=>new(b.DataSource,b.InitialCatalog);
            if(Identity(wb)!=planValue.TargetEndpoint||Identity(wb)==planValue.SourceEndpoint||Identity(rb)==planValue.TargetEndpoint||Identity(rb)==planValue.SourceEndpoint||
                wb.IntegratedSecurity||string.IsNullOrWhiteSpace(wb.UserID)||string.Equals(wb.UserID,sb.UserID,StringComparison.OrdinalIgnoreCase)||string.Equals(wb.UserID,tb.UserID,StringComparison.OrdinalIgnoreCase))
                throw new PlanBlockedException("reorder_final_endpoints","Select the reviewed destination writer and a separate restored copy; no write connection opened.");
            var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,planValue.Requested,false,false,report.SourceEndpoint,report.TargetEndpoint);
            var oldSource=source;var oldTarget=target;
            // Capture only approvals, not the request record with plaintext connections.
            var finalHash=r.FinalHash;var consent=r.Confirmation;var reviewed=r.Reviewed;var backup=r.BackupConfirmed;var maintenance=r.MaintenanceConfirmed;var confirmed=r.ReplaceConfirmed;
            AddHistory("Reconstruction started — reconcile if no terminal result",planValue.SourceEndpoint,planValue.TargetEndpoint,0,approval.ReviewHash);
            // Start consumes the review before dispatch. Fresh recovery observation
            // occurs before opening the ordinary writer; no secret is persisted.
            return Start("apply",async token=>{using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromMinutes(2));token=deadline.Token;ApplyOutcome result;
                try{
                    var trial=await sql.PrepareReorderTrialAsync(oldSource,oldTarget,restored,request,planValue,token)??throw new PlanBlockedException("reorder_final_stale","Fresh recovery and review evidence unavailable.");
                    result=await DdlApply.ExecuteReorderFinal(oldSource,oldTarget,writer,planValue,trial,approval.Source,approval.Target,finalHash,consent,reviewed,backup,maintenance,confirmed,token);
                }catch(PlanBlockedException e){result=new("rejected",0,e.Code,e.Message);}
                catch(OperationCanceledException){result=ApplyTerminalReceipt.Require(null);}
                catch(Exception ex){result=new("unknown",0,"reorder_final_unconfirmed:preflight:"+RollbackOnlyTrial.FailureKind(ex),"Reconstruction could not be confirmed. Inspect destination; do not retry.");}
                finally {writer=null!;restored=null!;}
                lock(gate){outcome=result;AddHistory("Reconstruction "+result.State,planValue.SourceEndpoint,planValue.TargetEndpoint,0,approval.ReviewHash);}
            });
        }
    }
    public IResult StartApply(ApplyRequest r)
    {
        lock(gate){Idle();Connected();var approval=review;var p=preview;
            if(approval is null||p is null||!approval.Eligible||approval.ExpiresUtc<=DateTimeOffset.UtcNow||approval.RevisionId!=r.RevisionId||approval.ReviewHash!=r.ReviewHash||approval.PlanHash!=r.PlanHash)throw new PlanBlockedException("approval_invalid","Review expired, changed, export-only, or already consumed. Generate a new comparison and preview.");
            if(!r.Reviewed||!r.BackupConfirmed||r.Confirmation!=approval.Confirmation||approval.Destructive&&r.DestructiveConfirmation!=approval.DestructiveConfirmation||approval.Mode=="ddl"&&!r.MaintenanceConfirmed||approval.Ddl?.ExistingRowsDefaultEffect is not null&&!r.ExistingRowsDefaultConfirmed)throw new PlanBlockedException("confirmation_required","Confirm exact plan, destination, verified backup and any explicitly reviewed data effects.");
            if(p is ExportPlan pgFillPlan&&PostgreSqlAdapter.IsFillProductReview(pgFillPlan)&&
                (approval.Ddl?.PgFillProduct is not {} pgFill||approval.ExistingRowsEffect!=pgFill.ExistingRowsEffect||!r.ExistingRowsConfirmed))
                throw new PlanBlockedException("pg_fill_product_confirmation","Confirm exact reviewed NULL replacement and affected row count before dispatch.");
            if(p is ExportPlan pgAdditionalDefaultPlan&&PostgreSqlAdapter.IsPgAdditionalDefaultWebReview(pgAdditionalDefaultPlan)&&
                (approval.Ddl?.PgAdditionalDefault is not {} pgAdditionalDefault||approval.ExistingRowsEffect!=pgAdditionalDefault.ExistingRowsEffect||
                    !r.ExistingRowsConfirmed||approval.Ddl.PgAdditionalDefaultOperation!=pgAdditionalDefault.Operation))
                throw new PlanBlockedException("pg_additional_default_web_confirmation","Confirm the exact reviewed historical additional DEFAULT effect before dispatch.");
            if(p is ExportPlan pgBroadPlan&&PostgreSqlAdapter.IsBroadDefaultWebReview(pgBroadPlan)&&
                (approval.Ddl?.PgBroadDefault is not {} pgBroad||approval.ExistingRowsEffect!=pgBroad.ExistingRowsEffect||
                    r.ExistingRowsConfirmed!=pgBroad.HistoricalEffect||approval.Ddl.PgBroadDefaultOperation!=pgBroad.Operation))
                throw new PlanBlockedException("pg_broad_default_web_confirmation","Confirm the exact reviewed historical effect for ADD DEFAULT; future-only SET DEFAULT must not approve a historical data change.");
            if(p is ExportPlan pgRequiredPlan&&PostgreSqlAdapter.IsRequiredDefaultProductReview(pgRequiredPlan)&&
                (approval.Ddl?.PgRequiredDefaultProduct is not {} pgRequired||approval.ExistingRowsEffect!=pgRequired.ExistingRowsEffect||!r.ExistingRowsConfirmed))
                throw new PlanBlockedException("pg_required_default_product_confirmation","Confirm exact historical row effects before dispatch.");
            if(p is ExportPlan wider&&PostgreSqlAdapter.IsScalarWidenWebReview(wider)&&
                (approval.Ddl?.PgScalarWiden is not {} pgWider||approval.ExistingRowsEffect!=pgWider.RewriteEffect||approval.Ddl.PgScalarWidenRewrite!=pgWider.ExpectedRewrite||
                    pgWider.ExpectedRewrite&&!r.ExistingRowsConfirmed))
                throw new PlanBlockedException("pg_scalar_widen_confirmation","Confirm the exact reviewed physical rewrite before dispatch.");
            if(!DdlApply.RewriteConsentAccepted(approval.Ddl,r.PhysicalRewriteConfirmed))
                throw new PlanBlockedException("physical_rewrite_confirmation_required",approval.Ddl?.SqlMixedMaxSuffixPhysicalEffectRequired==true?
                    "Confirm the explicitly reviewed LOB and ROW_OVERFLOW additions in the original heap, partition and filegroup.":(approval.Ddl?.SqlNativeFillPhysicalEffectRequired==true||approval.Ddl?.SqlNativeNullabilityPhysicalEffectRequired==true)?
                    "Confirm the explicitly reviewed ROW_OVERFLOW allocation addition in the original heap, partition and filegroup.":
                    "Confirm the explicitly reviewed potential physical rewrite; unrelated operations do not accept this confirmation.");
            if(!DdlApply.NativeFillConsentAccepted(approval.Ddl,r.SqlNativeFillEffectSha256,r.SqlNativeFillNullCount,r.ExistingRowsConfirmed))
                throw new PlanBlockedException("native_existing_fill_confirmation","Confirm the exact historical NULL fill count and effect before dispatch.");
            if(!DdlApply.MixedMaxConsentAccepted(approval.Ddl,r.SqlMixedMaxSuffixEffectSha256,r.SqlMixedMaxSuffixHistoricalRows,r.SqlMixedMaxSuffixRequiredCells,
                r.SqlMixedMaxSuffixPhysicalEffectSha256,r.ExistingRowsConfirmed,r.PhysicalRewriteConfirmed))
                throw new PlanBlockedException("mixed_max_effect_confirmation","Confirm the exact historical row/cell effect and independent physical MAX effect digest.");
            if(!DdlApply.MixedExtraConsentAccepted(approval.Ddl,r.SqlMixedAdditionalSuffixEffectSha256,r.SqlMixedAdditionalSuffixHistoricalRows,r.SqlMixedAdditionalSuffixRequiredCells,r.ExistingRowsConfirmed))
                throw new PlanBlockedException("mixed_extra_effect_confirmation","Confirm the exact reviewed row count, required historical cell count and combined per-column effect digest.");
            if(!DdlApply.MultiDefaultConsentAccepted(approval.Ddl,r.SqlMultiDefaultAppendEffectSha256,r.SqlMultiDefaultAppendHistoricalRows,r.SqlMultiDefaultAppendRequiredCells,r.ExistingRowsConfirmed))
                throw new PlanBlockedException("multi_default_effect_confirmation","Confirm the exact reviewed row count, required historical cell count and combined per-column effect digest.");
            if(!DdlApply.AdditionalDefaultConsentAccepted(approval.Ddl,r.SqlAdditionalDefaultEffectSha256,r.SqlAdditionalDefaultHistoricalRows,r.ExistingRowsConfirmed))
                throw new PlanBlockedException("additional_default_effect_confirmation","Confirm the exact reviewed historical row count and DEFAULT effect digest; future-only operations do not confirm historical changes.");
            var pgPreserveIntent=p is ExportPlan {Engine:Engine.PostgreSql}&&r.HistoricalDefaultIntent==HistoricalDefaultIntents.PreserveNewNullableRowsAsNull?r.HistoricalDefaultIntent:null;
            if(!DdlApply.PreserveHistoryDefaultConsentAccepted(approval.Ddl,pgPreserveIntent,r.PgPreserveHistoryDefaultEffectSha256,r.PgPreserveHistoryDefaultRows,r.ExistingRowsConfirmed))
                throw new PlanBlockedException("pg_preserve_history_default_confirmation","Confirm the exact approved historical NULL-preservation intent, row count and effect digest; other operations do not accept this intent.");
            if(!DdlApply.NullableWithValuesConsentAccepted(approval.Ddl,pgPreserveIntent is null?r.HistoricalDefaultIntent:null,r.SqlNullableWithValuesEffectSha256,r.SqlNullableWithValuesHistoricalRows,r.ExistingRowsConfirmed))
                throw new PlanBlockedException("nullable_with_values_confirmation","Confirm the exact approved historical intent, row count and effect digest; other operations do not accept this intent.");
            if(!DdlApply.TypedDefaultConsentAccepted(approval.Ddl,r.SqlTypedDefaultEffectSha256,r.SqlTypedDefaultHistoricalRows,r.ExistingRowsConfirmed))
                throw new PlanBlockedException("typed_default_effect_confirmation","Confirm the exact reviewed historical row count and DEFAULT effect digest; future-only operations do not confirm historical changes.");
            if(!DdlApply.IntegerDefaultConsentAccepted(approval.Ddl,r.SqlIntegerDefaultEffectSha256,r.SqlIntegerDefaultHistoricalRows,r.ExistingRowsConfirmed))
                throw new PlanBlockedException("integer_default_effect_confirmation","Confirm the exact reviewed historical row count and DEFAULT effect digest; future-only operations do not confirm historical changes.");
            if(p is ExportPlan width&&PostgreSqlAdapter.IsVarcharReview(width)&&width.PlanSha256!=r.PlanHash)
                throw new PlanBlockedException("pg_varchar_review","Confirm the exact VARCHAR preview.");
            if(p is ExportPlan requiredScope&&requiredScope.Changes.Any(c=>SqlServerAddRequiredDefaultApply.IsGranularity(c.SelectionGranularity))&&
                (approval.ExistingRowsEffect is null||!DdlApply.MatchesRequiredDefaultExecution(requiredScope,approval.Ddl,approval.ExistingRowsEffect)))
                throw new PlanBlockedException("approval_invalid","Required DEFAULT effect or execution review unavailable.");
            if(p is ExportPlan pg && pg.Changes.Any(c=>PostgreSqlAdapter.NullFillReview.Marked(c.SelectionGranularity)) &&
                (approval.Ddl?.Fill is not { } fill || pg.PlanSha256!=r.PlanHash ||
                 !fill.Accepts(pg,approval.ExistingRowsEffect,r.ExistingRowsConfirmed)))
                throw new PlanBlockedException("pg_fill_confirmation","Confirm the exact reviewed NULL replacement.");
            if(p is ExportPlan sql && sql.Changes.Any(c=>SqlServerNullFillExecution.Marked(c.SelectionGranularity)) &&
                (approval.Ddl?.SqlFill is not {} sqlFill||sql.PlanSha256!=r.PlanHash||!sqlFill.Accepts(sql,approval.ExistingRowsEffect,r.ExistingRowsConfirmed)))
                throw new PlanBlockedException("sql_fill_confirmation","Confirm exact reviewed SQL Server NULL replacement.");
            if(!SqlServerAddRequiredDefaultApply.ConfirmationAccepted(approval.ExistingRowsEffect,r.ExistingRowsConfirmed))throw new PlanBlockedException("existing_rows_confirmation_required","Confirm the reviewed effect on existing rows.");
            if(string.IsNullOrWhiteSpace(r.Writer)||r.Writer.Length>8192)throw new PlanBlockedException("writer_required","Enter separate destination write credentials");
            var writer=SafeEndpoint(target!.Engine,r.Writer,target.AllowInsecureLocalLab);
            EndpointIdentity Config(Endpoint e){if(e.Engine==Engine.SqlServer){var b=new SqlConnectionStringBuilder(e.GetConnectionString());return new(b.DataSource,b.InitialCatalog);}var pg=new NpgsqlConnectionStringBuilder(e.GetConnectionString());return new(pg.Host+":"+pg.Port,pg.Database!);}
            var approvedTarget=p is ExportPlan dp?dp.TargetEndpoint:((DataExportPlan)p).TargetEndpoint;var approvedSource=p is ExportPlan sp?sp.SourceEndpoint:((DataExportPlan)p).SourceEndpoint;
            if(Config(writer)!=approvedTarget||Config(writer)==approvedSource)throw new PlanBlockedException("destination_identity","Writing connection must specify the reviewed destination, not the source; no writing connection opened");
            string User(Endpoint e)=>e.Engine==Engine.SqlServer?new SqlConnectionStringBuilder(e.GetConnectionString()).UserID:new NpgsqlConnectionStringBuilder(e.GetConnectionString()).Username??"";
            if(writer.Engine==Engine.SqlServer&&new SqlConnectionStringBuilder(writer.GetConnectionString()).IntegratedSecurity||string.IsNullOrWhiteSpace(User(writer))||string.Equals(User(writer),User(target),StringComparison.OrdinalIgnoreCase)||string.Equals(User(writer),User(source!),StringComparison.OrdinalIgnoreCase))throw new PlanBlockedException("separate_writer","Separate named write credentials are required; do not reuse either read account");
            var currentJob=job;var oldSource=source!;var oldTarget=target;var oldAdapter=adapter!;var readLock=lockingRead;
            history.Add(new(DateTimeOffset.UtcNow,"Apply started — reconcile if no terminal result",p is ExportPlan ep?ep.SourceEndpoint:((DataExportPlan)p).SourceEndpoint,p is ExportPlan tp?tp.TargetEndpoint:((DataExportPlan)p).TargetEndpoint,0,approval.ReviewHash));
            // Consumed before dispatch; no retry on cancellation, failure, or ambiguous commit.
            return Start("apply",async token=>{using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromMinutes(2));token=deadline.Token;ApplyOutcome result;
                try{if(p is ExportPlan dd)result=await DdlApply.Execute(oldSource,oldTarget,writer,oldAdapter,dd,approval.Ddl!,approval.Source!,approval.Target!,token,approval.ExistingRowsEffect,r.ExistingRowsConfirmed,r.Reviewed,r.BackupConfirmed,r.MaintenanceConfirmed,r.PhysicalRewriteConfirmed);
                else result=await new DataApply().ExecuteAsync(oldSource,oldTarget,writer,(DataExportPlan)p,currentJob!,readLock,approval.Source!,approval.Target!,token);}
                catch(PlanBlockedException e){result=new("rejected",0,e.Code,e.Message);}
                catch(OperationCanceledException){result=ApplyTerminalReceipt.Require(null);}
                catch{result=new("unknown",0,"execution_unconfirmed","Execution could not be confirmed. Do not retry; recompare and inspect destination.");}
                lock(gate){outcome=result;AddHistory("Apply "+result.State,approval.Mode=="ddl"?((ExportPlan)p).SourceEndpoint:((DataExportPlan)p).SourceEndpoint,approval.Mode=="ddl"?((ExportPlan)p).TargetEndpoint:((DataExportPlan)p).TargetEndpoint,result.Changes,approval.ReviewHash);}
            });
        }
    }
    public IResult Invalidate(){lock(gate){Idle();ClearPreview();return Results.Ok();}}
    public IResult Preview(){lock(gate){if(preview is null)return Results.NotFound();FreshExportReview();return Results.Json(preview,ModelJson.Options);}}
    void FreshExportReview(){if(review is null||review.ExpiresUtc<=DateTimeOffset.UtcNow)throw new PlanBlockedException("approval_expired","Review expired; generate a new preview before export");}
    public IResult Export(bool json,string expectedHash){lock(gate){if(preview is null||script is null||plan is null)return Results.NotFound();FreshExportReview();if(previewHash!=expectedHash)throw new PlanBlockedException("preview_changed","Preview changed; review and export it again");return Results.File(Encoding.UTF8.GetBytes(json?plan:script),json?"application/json":"application/sql",json?"dbcompare-plan.json":"dbcompare.sql");}}
    void AddHistory(string action,EndpointIdentity? a,EndpointIdentity? b,long count,string? hash){history.Add(new(DateTimeOffset.UtcNow,action,a,b,count,hash));}
    public IResult History(){lock(gate){return Results.Json(history.Read(),ModelJson.Options);}}
    public void BeginShutdown(){lock(gate){closed=true;cts?.Cancel();connectCts?.Cancel();} }
    public void Erase() { lock(gate) {
        if (Running) throw new InvalidOperationException("Cannot erase an active workspace");
        source=null;target=null;adapter=null;ddl=null;ddlRows=[];manifest=null;job=null;outcome=null;ClearPreview();history.Clear();cts?.Dispose();cts=null;active=null;connectFinished=null;connectCts=null;
        if(Directory.Exists(path))Directory.Delete(path,true);
    } }
    public async Task DrainAndEraseAsync(){
        BeginShutdown();Task? a,c;lock(gate){a=active;c=connectFinished?.Task;}
        if(a is not null)await a;if(c is not null)await c;
        Erase();
    }
}

record HistoryEntry(DateTimeOffset Utc,string Action,EndpointIdentity? Source,EndpointIdentity? Target,long Count,string? PlanSha256);
sealed class SessionHistory
{
    readonly List<HistoryEntry> items=[];
    public HistoryEntry[] Read()=>items.ToArray();
    public void Add(HistoryEntry item){items.Add(item);if(items.Count>100)items.RemoveAt(0);}
    public void Clear()=>items.Clear();
}
