using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.Data;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;

// Explicitly disposable closed native qualification; never a public Apply
// bypass. Names, selections, principals, endpoints and fresh markers pinned.
internal static class NativeDirectNullabilityLab
{
    sealed record Input(string Source,string Target,string Writer,string Table,string SourceMarker,string TargetMarker,string? Owner=null,bool ExpectRejected=false);
    static readonly Dictionary<string,NativeScalarKind> Families=new(StringComparer.Ordinal)
    {
        ["nvarchar"]=NativeScalarKind.NVarChar,["varbinary"]=NativeScalarKind.VarBinary,["decimal"]=NativeScalarKind.Decimal,["numeric"]=NativeScalarKind.Numeric,
        ["time"]=NativeScalarKind.Time,["datetime2"]=NativeScalarKind.DateTime2,["offset"]=NativeScalarKind.DateTimeOffset,["date"]=NativeScalarKind.Date,
        ["bit"]=NativeScalarKind.Bit,["guid"]=NativeScalarKind.UniqueIdentifier,["char"]=NativeScalarKind.Char,["nchar"]=NativeScalarKind.NChar,
        ["binary"]=NativeScalarKind.Binary,["tinyint"]=NativeScalarKind.TinyInt,["smallint"]=NativeScalarKind.SmallInt,["bigint"]=NativeScalarKind.BigInt,
        ["empty"]=NativeScalarKind.Int
    };
    static readonly HashSet<string> Tables=new[]{"bg_sql_null_tighten","bg_sql_null_relax","bg_sql_null_acl","bg_sql_null_incompatible"}
        .Concat(Families.Keys.SelectMany(x=>new[]{"bg_sql_null_"+x,"bg_sql_null_"+x+"_relax"})).ToHashSet(StringComparer.Ordinal);
    static void Need(bool ok,string code){if(!ok)throw new InvalidOperationException(code);}
    static void Pass(string label)=>Console.WriteLine("PASS "+label);
    static bool MarkerText(string x)=>Regex.IsMatch(x,"^[0-9a-f]{32,64}$",RegexOptions.CultureInvariant);
    static Endpoint Local(string raw,string user)
    {
        var b=new SqlConnectionStringBuilder(raw);var p=b.DataSource.Split(',');
        Need(p.Length==2&&p[0]=="127.0.0.1"&&int.TryParse(p[1],out int port)&&port is >=1024 and <=65535&&
            b.InitialCatalog=="dbcmp"&&b.UserID==user&&!b.IntegratedSecurity&&string.IsNullOrEmpty(b.AttachDBFilename)&&!string.IsNullOrEmpty(b.Password),"disposable_endpoint_required");
        return new(Engine.SqlServer,b.ConnectionString,true);
    }
    static async Task Marker(DataSession s,string expected,CancellationToken token)
    {
        await using var q=s.Connection.CreateCommand();q.Transaction=s.Transaction;q.CommandText="SELECT marker FROM dbo.bg_identity_lab_marker;";
        await using var r=await q.ExecuteReaderAsync(token);
        Need(await r.ReadAsync(token)&&!r.IsDBNull(0)&&r.GetString(0)==expected&&!await r.ReadAsync(token),"fixture_marker_mismatch");
    }
    static async Task<SqlServerAdapter.ObservedCatalog> Observe(Endpoint e,string marker,CancellationToken token)
    {
        await using var s=await DataSession.Open(e,true,token);await Marker(s,marker,token);await s.CheckDdlTriggerSafety(token);
        return await SqlServerAdapter.ObserveCatalogInTransaction((SqlConnection)s.Connection,(SqlTransaction)s.Transaction,token);
    }
    static async Task<SqlServerNativeDirectNullability.Review?> Capture(Endpoint src,Endpoint dst,Endpoint owner,Input i,CancellationToken token)
    {
        var report=await new SqlServerAdapter().CompareAsync(src,dst,token);
        Console.WriteLine("DIAG capture_comparison_complete");
        var column=new ObjectKey(ObjectKind.Column,"dbo","payload",i.Table);
        var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[column.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
        await using var a=await DataSession.Open(src,true,token);await Marker(a,i.SourceMarker,token);await a.CheckDdlTriggerSafety(token);
        await using var b=await DataSession.Open(owner,true,token);await Marker(b,i.TargetMarker,token);await b.CheckDdlTriggerSafety(token);
        Console.WriteLine("DIAG capture_native_begin");
        var review=await SqlServerNativeDirectNullability.Capture(report,request,column,(SqlConnection)a.Connection,(SqlTransaction)a.Transaction,
            (SqlConnection)b.Connection,(SqlTransaction)b.Transaction,token);
        Console.WriteLine("DIAG capture_native_complete="+(review is not null));
        if(review is null)
        {
            // Test-only, read-only feedback for a rejected disposable lab.
            // No catalog definitions, identities, credentials or values sent
            // to the log, only aggregate completeness and phase flags.
            static void Inventory(string side,CatalogSnapshot c)
            {
                var principals=c.Objects.SingleOrDefault(o=>o.Key.Kind==ObjectKind.Principal&&o.Key.Name=="database_principals");
                var permissions=c.Objects.SingleOrDefault(o=>o.Key.Kind==ObjectKind.Permission&&o.Key.Name=="database_permissions");
                var names=principals is null?null:JsonNode.Parse(principals.Definition) as JsonArray;
                var rows=permissions is null?null:JsonNode.Parse(permissions.Definition) as JsonArray;
                var seen=(names??new JsonArray()).Select(n=>n?["name"]?.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
                var missing=(rows??new JsonArray()).Count(n=>!seen.Contains(n?["grantee"]?.GetValue<string>())||!seen.Contains(n?["grantor"]?.GetValue<string>()));
                var publicGrants=(rows??new JsonArray()).Count(n=>n?["grantee"]?.GetValue<string>()=="public");
                Console.WriteLine("DIAG "+side+" principals="+(names?.Count??-1)+" permissions="+(rows?.Count??-1)+" public="+seen.Contains("public")+" publicGrants="+publicGrants+" missingPrincipals="+missing);
            }
            Inventory("source",report.Source);Inventory("target",report.Target);
            var proposal=SqlServerDirectNullabilityContract.Analyze(report.Source,report.Target,column);
            Console.WriteLine("DIAG logicalProposal="+(proposal is not null));
            if(proposal is not null)
            {
                var left=await SqlServerNativeDirectNullability.Read((SqlConnection)a.Connection,(SqlTransaction)a.Transaction,proposal,report.Source,proposal.After,token);
                var right=await SqlServerNativeDirectNullability.Read((SqlConnection)b.Connection,(SqlTransaction)b.Transaction,proposal,report.Target,proposal.Before,token);
                Console.WriteLine("DIAG nativeSource="+(left is not null)+" nativeTarget="+(right is not null));
                var bound=SqlServerDirectNullabilityContract.Bind(report,request,column,left?.Acl,right?.Acl);
                Console.WriteLine("DIAG bound="+(bound is not null)+" targetOwner="+(right?.Acl.ActualOwnerReference==true));
                var delta=report.Differences.SingleOrDefault(x=>x.Key==column);
                Console.WriteLine("DIAG directCandidate="+(SqlServerNativeNullabilityReview.Candidate(report.Source,report.Target,column)is not null)+
                    " delta="+(delta is not null)+" dependencies="+(delta?.Dependencies.Length??-1)+" dataLoss="+(delta?.Risks.Contains(Risk.PossibleDataLoss)==true)+
                    " sourceDefinition="+(delta?.SourceDefinition==report.Source.Objects.Single(x=>x.Key==column).Definition)+" sourceSql="+(delta?.SourceDefinition==proposal.Sql)+
                    " targetDefinition="+(delta?.TargetDefinition==report.Target.Objects.Single(x=>x.Key==column).Definition)+
                    " legacy="+SqlServerNullabilityExport.Build(report.Source,report.Target,_=>"-- legacy").ContainsKey(column.Id));
            }
        }
        Need(!SqlServerNativeDirectNullability.NativeGatePassed&&review is not null&&review.Contract.CanApply==false,"closed_native_nullability_review_required");
        const string prefix="bg_sql_null_";
        var family=i.Table[prefix.Length..];var relax=family.EndsWith("_relax",StringComparison.Ordinal);
        if(relax)family=family[..^6];
        if(Families.TryGetValue(family,out var expected))
        {
            Need(review!.Contract.Proposal.Before.Single(c=>c.Key==column).Type.Kind==expected&&
                 review.Contract.Proposal.Direction==(relax?SqlServerDirectNullabilityContract.Direction.Relax:SqlServerDirectNullabilityContract.Direction.Tighten),
                 "exact_fixture_native_family_and_direction");
        }
        return review;
    }
    static async Task Attempt(SqlServerNativeDirectNullability.Review r,Endpoint src,Endpoint dst,Endpoint owner,Endpoint writer,Input i,bool rollback,CancellationToken token)
    {
        var sa=await DatabaseGuard.Read(src,token);var tb=await DatabaseGuard.Read(dst,token);
        var principal=await DatabaseGuard.CheckWriterPrincipal(src,dst,writer,token);
        await using var w=await DataSession.Open(writer,true,token,write:true);
        SqlServerNativeDirectNullability.Witness? witness=null;bool completed=false;
        try
        {
            await w.PrepareWrite(token);DatabaseGuard.Check(sa,tb,await w.ActualIdentity(token));
            Need(await w.ActualPrincipal(token)==principal&&await w.ActualDatabasePrincipal(token)=="dbcmp_writer","ordinary_writer_required");
            await Marker(w,i.TargetMarker,token);await w.CheckDdlTriggerSafety(token);
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                witness=await SqlServerNativeDirectNullability.VerifyBefore(r,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
            }
            await w.CheckDdlTriggerSafety(token);
            await w.ExecuteApproved(r.Contract.Proposal.Sql,[],token);
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                await SqlServerNativeDirectNullability.VerifyAfter(r,witness!, (SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
            }
            await w.CheckDdlTriggerSafety(token);
            if(rollback)await w.Rollback(CancellationToken.None);else await w.Commit(token);
            completed=true;
        }
        finally{if(!completed&&w.Transaction.Connection is not null)await w.Rollback(CancellationToken.None);}
        await using var targetRead=await DataSession.Open(owner,true,token);
        Need(await targetRead.ActualIdentity(token)==tb,"target_identity_changed");await Marker(targetRead,i.TargetMarker,token);await targetRead.CheckDdlTriggerSafety(token);
        if(rollback)await SqlServerNativeDirectNullability.VerifyRolledBack(r,witness!,(SqlConnection)targetRead.Connection,(SqlTransaction)targetRead.Transaction,token);
        else await SqlServerNativeDirectNullability.VerifyCommitted(r,witness!,(SqlConnection)targetRead.Connection,(SqlTransaction)targetRead.Transaction,token);
    }
    internal static async Task<int> Run()
    {
        if(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")!="1"||
            Environment.GetEnvironmentVariable("BLUEGATE_SQL_NATIVE_NULLABILITY_ONLY")!="1")return 2;
        try
        {
            var i=JsonSerializer.Deserialize<Input>(Console.ReadLine()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            if(i is null||!MarkerText(i.SourceMarker)||!MarkerText(i.TargetMarker)||i.SourceMarker==i.TargetMarker||!Tables.Contains(i.Table)||
                i.ExpectRejected!=(i.Table=="bg_sql_null_incompatible")||i.Table=="bg_sql_null_acl"&&i.Owner is null)return 2;
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(240));var token=timeout.Token;
            var src=Local(i.Source,"dbcmp_reader");var dst=Local(i.Target,"dbcmp_reader");var writer=Local(i.Writer,"dbcmp_writer");
            var owner=i.Owner is null?dst:Local(i.Owner,"dbcmp_owner");
            var a=new SqlConnectionStringBuilder(i.Source);var b=new SqlConnectionStringBuilder(i.Target);var c=new SqlConnectionStringBuilder(i.Writer);
            var o=new SqlConnectionStringBuilder(owner.GetConnectionString());
            Need(o.DataSource==b.DataSource,"fixture_owner_endpoint");
            Need(a.DataSource!=b.DataSource&&b.DataSource==c.DataSource,"fixture_endpoints_distinct");
            var beforeSource=await Observe(src,i.SourceMarker,token);var beforeTarget=await Observe(dst,i.TargetMarker,token);
            Pass("distinct actual native fixture identities and marker");
            var r=await Capture(src,dst,owner,i,token);
            Need(r is not null&&SqlServerNativeDirectNullability.Digest(r).Length==64,"native_exact_nullability_review_required");
            Pass("exact source/target physical, declared shape, native ACL and deterministic typed nullability review, public gate closed");
            if(i.ExpectRejected)
            {
                var p=r!.Contract.Proposal;
                ImmutableArray<ImmutableArray<NativeScalarValue>> old;
                await using(var read=await DataSession.Open(owner,true,token))
                    old=await SqlServerNativeDirectNullability.Rows((SqlConnection)read.Connection,(SqlTransaction)read.Transaction,p,false,false,token);
                bool blocked=false;
                try{await Attempt(r,src,dst,owner,writer,i,true,token);}
                catch(PlanBlockedException e) when(e.Code=="native_nullability_historical_null"){blocked=true;}
                Need(blocked,"incompatible_null_unexpectedly_dispatched");
                await using var after=await DataSession.Open(owner,true,token);
                var current=await SqlServerNativeDirectNullability.Read((SqlConnection)after.Connection,(SqlTransaction)after.Transaction,p,r.TargetCatalog,p.Before,token);
                var rows=await SqlServerNativeDirectNullability.Rows((SqlConnection)after.Connection,(SqlTransaction)after.Transaction,p,false,false,token);
                Need(SqlServerNativeDirectNullability.Same(r.Target,current)&&SqlServerNativeDirectNullability.SameRows(p.Before,old,rows),"rejected_native_state_changed");
                Pass("historical NULL rejected before dispatch; native catalog and full rows preserved");return 0;
            }
            await Attempt(r!,src,dst,owner,writer,i,true,token);
            Pass("actual typed direct nullability then complete independently verified rollback including old row multiset");
            var fresh=await Capture(src,dst,owner,i,token);
            Need(fresh is not null&&SqlServerNativeDirectNullability.Digest(fresh)==SqlServerNativeDirectNullability.Digest(r!),"fresh_review_changed_after_rollback");
            Pass("fresh independent native review after rollback");
            await Attempt(fresh!,src,dst,owner,writer,i,false,token);
            Pass("actual typed direct nullability committed; independent native projection and old row multiset preserved");
            var final=await new SqlServerAdapter().CompareAsync(src,dst,token);
            Need(final.TargetFingerprint==fresh!.Contract.Proposal.ExpectedTarget.Fingerprint&&
                !final.Differences.Any(d=>d.Key==fresh.Contract.Proposal.Column),"committed_recompare_differences");
            Pass("fresh actual comparison reproduces exact target projection");return 0;
        }
        catch(SqlException e){Console.WriteLine("native_nullability_sql:"+e.Number);return 2;}
        catch(PlanBlockedException e){Console.WriteLine("native_nullability_blocked:"+e.Code);return 2;}
        catch(Exception e){Console.WriteLine("native_nullability_failed:"+(e is InvalidOperationException&&Regex.IsMatch(e.Message,"^[a-z_]+$")?e.Message:e.GetType().Name));return 2;}
    }
}
