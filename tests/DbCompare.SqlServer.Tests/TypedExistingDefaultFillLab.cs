using System.Text.Json;
using System.Text.RegularExpressions;
using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.Data;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;

// Explicitly disposable closed native qualification; never a public Apply
// bypass. Names, selections, principals, endpoints and fresh markers pinned.
internal static class TypedExistingDefaultFillLab
{
    sealed record Input(string Source,string Target,string Writer,string Table,string SourceMarker,string TargetMarker,string? Owner=null,int ExpectedNulls=0,bool ExpectRejected=false);
    sealed record Case(NativeScalarSpec Type,string Literal,bool Reject=false,bool NoNulls=false);
    static NativeScalarSpec T(NativeScalarKind k,int? length=null,int? precision=null,int? scale=null,NativeScalarCollation? coll=null)=>new(Engine.SqlServer,k,Length:length,Precision:precision,Scale:scale,Collation:coll);
    static readonly NativeScalarCollation Collation=new("","Latin1_General_100_CI_AS_SC");
    static readonly NativeScalarCollation Utf8Collation=new("","Latin1_General_100_CI_AS_SC_UTF8");
    static readonly Dictionary<string,Case> Tables=new(StringComparer.Ordinal)
    {
        ["bg_tf_bit"]=new(T(NativeScalarKind.Bit),"(1)"),
        ["bg_tf_guid"]=new(T(NativeScalarKind.UniqueIdentifier),"('ffffffff-ffff-ffff-ffff-ffffffffffff')"),
        ["bg_tf_nv"]=new(T(NativeScalarKind.NVarChar,8,coll:Collation),"(N'Å漢𝄞 ')"),
        ["bg_tf_bin"]=new(T(NativeScalarKind.VarBinary,8),"(0x00AF)"),
        ["bg_tf_dec"]=new(T(NativeScalarKind.Decimal,precision:38,scale:4),"(-9999999999999999999999999999999999.9999)"),
        ["bg_tf_time"]=new(T(NativeScalarKind.Time,scale:7),"('23:59:59.9999999')"),
        ["bg_tf_date"]=new(T(NativeScalarKind.Date),"('20240229')"),
        ["bg_tf_dt"]=new(T(NativeScalarKind.DateTime2,scale:3),"('2024-02-29T12:30:41.123')"),
        ["bg_tf_dto"]=new(T(NativeScalarKind.DateTimeOffset,scale:6),"('2024-02-29T12:30:41.123456+05:30')"),
        ["bg_tf_tiny"]=new(T(NativeScalarKind.TinyInt),"(255)"),
        ["bg_tf_small"]=new(T(NativeScalarKind.SmallInt),"(-32768)"),
        ["bg_tf_vc"]=new(T(NativeScalarKind.VarChar,8,coll:Collation),"('ASCII ')"),
        ["bg_tf_vc_utf8"]=new(T(NativeScalarKind.VarChar,8,coll:Utf8Collation),"('ASCII ')"),
        ["bg_tf_char"]=new(T(NativeScalarKind.Char,4,coll:Collation),"('A''B ')"),
        ["bg_tf_char_utf8"]=new(T(NativeScalarKind.Char,4,coll:Utf8Collation),"('A''B ')"),
        ["bg_tf_nchar"]=new(T(NativeScalarKind.NChar,6,coll:Collation),"(N'Å漢𝄞  ')"),
        ["bg_tf_fixedbin"]=new(T(NativeScalarKind.Binary,4),"(0x00AF00FF)"),
        ["bg_tf_numeric"]=new(T(NativeScalarKind.Numeric,precision:12,scale:3),"(-123.450)"),
        ["bg_tf_pad_char"]=new(T(NativeScalarKind.Char,4,coll:Collation),"('A')",true),
        ["bg_tf_pad_nchar"]=new(T(NativeScalarKind.NChar,6,coll:Collation),"(N'X')",true),
        ["bg_tf_pad_bin"]=new(T(NativeScalarKind.Binary,4),"(0xAB)",true),
        ["bg_tf_round_num"]=new(T(NativeScalarKind.Numeric,precision:6,scale:2),"(1.234)",true),
        ["bg_tf_nonascii"]=new(T(NativeScalarKind.VarChar,8,coll:Collation),"('é')",true),
        ["bg_tf_missing"]=new(T(NativeScalarKind.Bit),"(1)",true),
        ["bg_tf_expr"]=new(T(NativeScalarKind.Bit),"(ABS(-1))",true),
        ["bg_tf_no_null"]=new(T(NativeScalarKind.Bit),"(1)",true,true),
        ["bg_tf_changed"]=new(T(NativeScalarKind.Bit),"(1)",true)
    };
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
    static async Task<SqlServerTypedNullFill.Review?> Capture(Endpoint src,Endpoint dst,Endpoint owner,Input i,CancellationToken token)
    {
        var report=await new SqlServerAdapter().CompareAsync(src,dst,token);
        var column=new ObjectKey(ObjectKind.Column,"dbo","payload",i.Table);
        var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[column.Id],SourceEndpoint:report.SourceEndpoint,TargetEndpoint:report.TargetEndpoint);
        await using var a=await DataSession.Open(src,true,token);await Marker(a,i.SourceMarker,token);await a.CheckDdlTriggerSafety(token);
        await using var b=await DataSession.Open(owner,true,token);await Marker(b,i.TargetMarker,token);await b.CheckDdlTriggerSafety(token);
        var review=await SqlServerTypedNullFill.Capture(report,request,column,(SqlConnection)a.Connection,(SqlTransaction)a.Transaction,
            (SqlConnection)b.Connection,(SqlTransaction)b.Transaction,token);
        // The global family gate is already true for earlier proven types.
        // This isolated pinned native driver is not a Web dispatcher and
        // cannot turn the opaque proposal into an Apply capability.
        Need(review is null||review.Proposal.CanApply==false,"opaque_native_fill_review_required");
        return review;
    }
    static async Task Attempt(SqlServerTypedNullFill.Review r,Endpoint src,Endpoint dst,Endpoint owner,Endpoint writer,Input i,bool rollback,CancellationToken token)
    {
        var sa=await DatabaseGuard.Read(src,token);var tb=await DatabaseGuard.Read(dst,token);
        var principal=await DatabaseGuard.CheckWriterPrincipal(src,dst,writer,token);
        await using var w=await DataSession.Open(writer,true,token,write:true);
        SqlServerTypedNullFill.Witness? witness=null;bool completed=false;
        try
        {
            await w.PrepareWrite(token);DatabaseGuard.Check(sa,tb,await w.ActualIdentity(token));
            Need(await w.ActualPrincipal(token)==principal&&await w.ActualDatabasePrincipal(token)=="dbcmp_writer","ordinary_writer_required");
            await Marker(w,i.TargetMarker,token);await w.CheckDdlTriggerSafety(token);await w.LockTable(new("dbo",i.Table),token);
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                witness=await SqlServerTypedNullFill.VerifyBefore(r,new(r.Digest,r.Effect.EffectSha256,r.Effect.NullCount,true,true,true,true),(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
            }
            await w.CheckDdlTriggerSafety(token);
            var affected=await w.ExecuteApproved(r.Proposal.Update,[],token);
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                await SqlServerTypedNullFill.VerifyUpdated(r,witness!,affected,(SqlConnection)read.Connection,(SqlTransaction)read.Transaction,
                    (SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
            }
            await w.CheckDdlTriggerSafety(token);
            await w.ExecuteApproved(r.Proposal.Tighten,[],token);
            await using(var read=await DataSession.Open(src,true,token))
            {
                Need(await read.ActualIdentity(token)==sa,"source_identity_changed");await Marker(read,i.SourceMarker,token);await read.CheckDdlTriggerSafety(token);
                await SqlServerTypedNullFill.VerifyAfter(r,witness!, (SqlConnection)read.Connection,(SqlTransaction)read.Transaction,(SqlConnection)w.Connection,(SqlTransaction)w.Transaction,token);
            }
            await w.CheckDdlTriggerSafety(token);
            if(rollback)await w.Rollback(CancellationToken.None);else await w.Commit(token);
            completed=true;
        }
        finally{if(!completed&&w.Transaction.Connection is not null)await w.Rollback(CancellationToken.None);}
        await using var targetRead=await DataSession.Open(owner,true,token);
        Need(await targetRead.ActualIdentity(token)==tb,"target_identity_changed");await Marker(targetRead,i.TargetMarker,token);await targetRead.CheckDdlTriggerSafety(token);
        if(rollback)await SqlServerTypedNullFill.VerifyRolledBack(r,witness!,(SqlConnection)targetRead.Connection,(SqlTransaction)targetRead.Transaction,token);
        else await SqlServerTypedNullFill.VerifyCommitted(r,witness!,(SqlConnection)targetRead.Connection,(SqlTransaction)targetRead.Transaction,token);
    }
    internal static async Task<int> Run()
    {
        if(Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")!="1"||
            Environment.GetEnvironmentVariable("BLUEGATE_SQL_TYPED_NULL_FILL_ONLY")!="1")return 2;
        try
        {
            var i=JsonSerializer.Deserialize<Input>(Console.ReadLine()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            if(i is null||!MarkerText(i.SourceMarker)||!MarkerText(i.TargetMarker)||i.SourceMarker==i.TargetMarker||
                !Tables.TryGetValue(i.Table,out var expected)||expected.Reject!=i.ExpectRejected||
                i.ExpectedNulls!=(expected.NoNulls?0:2))return 2;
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
            if(expected.Reject)
            {
                Need(r is null,"negative_typed_fill_admitted");
                Pass("missing/changed/nonliteral DEFAULT or no historical NULLs stays closed");
                var sf=await Observe(src,i.SourceMarker,token);var tf=await Observe(dst,i.TargetMarker,token);
                Need(sf.Snapshot.Fingerprint==beforeSource.Snapshot.Fingerprint&&tf.Snapshot.Fingerprint==beforeTarget.Snapshot.Fingerprint&&
                    SqlServerDropExport.SameObservation(sf.Drop,beforeSource.Drop)&&SqlServerDropExport.SameObservation(tf.Drop,beforeTarget.Drop),"negative_state_changed");
                Pass("independent source and target native catalogue unchanged");return 0;
            }
            var literal=SqlServerTypedLiteralDefault.Parse(expected.Type,true,expected.Literal);
            Need(r is not null&&r.Digest.Length==64&&r.Effect.NullCount==i.ExpectedNulls&&literal is not null&&
                r.Proposal.Literal.Type==expected.Type&&r.Proposal.Literal.ValueSha256==literal.ValueSha256,"native_exact_typed_fill_review_required");
            Pass("exact source/target physical, typed literal association, ACL and complete reviewed tuples");
            Need(!SqlServerTypedNullFill.Accepts(r!,new(r!.Digest,r.Effect.EffectSha256,r.Effect.NullCount,true,false,true,true))&&
                !SqlServerTypedNullFill.Accepts(r,new(r.Digest,r.Effect.EffectSha256,r.Effect.NullCount+1,true,true,true,true))&&
                !SqlServerTypedNullFill.Accepts(r,new(r.Digest,"wrong_effect",r.Effect.NullCount,true,true,true,true))&&
                SqlServerTypedNullFill.Accepts(r,new(r.Digest,r.Effect.EffectSha256,r.Effect.NullCount,true,true,true,true)),"native_typed_fill_consent_exact");
            Pass("exact review digest, typed effect digest, affected count and independent historical confirmation required");
            await Attempt(r!,src,dst,owner,writer,i,true,token);
            Pass("actual typed existing DEFAULT fill + NOT NULL then complete independently verified rollback including old row multiset");
            var fresh=await Capture(src,dst,owner,i,token);
            Need(fresh is not null&&fresh.Effect==r!.Effect&&fresh.Source==r.Source&&fresh.Target==r.Target&&
                fresh.SourceRows==r.SourceRows&&fresh.SourceCounters==r.SourceCounters&&fresh.TargetCounters==r.TargetCounters&&
                fresh.Native.Contract.ReviewSha256==r.Native.Contract.ReviewSha256&&
                SqlServerNativeDirectNullability.Same(r.Native.Source,fresh.Native.Source)&&
                SqlServerNativeDirectNullability.PhysicalAfterExistingFillUpdate(r.Proposal.Direct,r.Native.Target.PhysicalInventory,fresh.Native.Target.PhysicalInventory)&&
                SqlServerNativeDirectNullability.Same(r.Native.Target,fresh.Native.Target with{PhysicalInventory=r.Native.Target.PhysicalInventory})&&
                (fresh.Digest==r.Digest)==(fresh.Native.Target.PhysicalInventory==r.Native.Target.PhysicalInventory),"fresh_review_changed_after_rollback");
            Pass("fresh independent native review after rollback");
            await Attempt(fresh!,src,dst,owner,writer,i,false,token);
            Pass("actual typed existing DEFAULT fill + NOT NULL committed; independent native projection and full expected filled tuple multiset preserved");
            var final=await new SqlServerAdapter().CompareAsync(src,dst,token);
            Need(final.TargetFingerprint==fresh!.Proposal.Direct.ExpectedTarget.Fingerprint&&
                !final.Differences.Any(d=>d.Key==fresh.Proposal.Direct.Column),"committed_recompare_differences");
            Pass("fresh actual comparison reproduces exact target projection");return 0;
        }
        catch(SqlException e){Console.WriteLine("native_fill_sql:"+e.Number);return 2;}
        catch(PlanBlockedException e){Console.WriteLine("native_fill_blocked:"+e.Code);return 2;}
        catch(Exception e){Console.WriteLine("native_fill_failed:"+(e is InvalidOperationException&&Regex.IsMatch(e.Message,"^[a-z_]+$")?e.Message:e.GetType().Name));return 2;}
    }
}
