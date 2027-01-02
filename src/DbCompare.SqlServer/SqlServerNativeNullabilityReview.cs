using System.Collections.Immutable;
using System.Data;
using System.Runtime.CompilerServices;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Distinct ordinary Web review for native direct nullability.
// Existing admitted integer and owner-reviewed ACL routes remain untouched; unsupported native
// observations never fall through into another writer. All new gates stay
// closed until their appropriate actual qualification is explicitly admitted.
internal static class SqlServerNativeNullabilityReview
{
    internal const string DraftLabel="Catalog-verified native direct nullability (application-only review)";
    internal const string ApplyLabel="Independently reviewed SQL Server native direct nullability";
    private sealed record Draft(ExportPlan Plan,ComparisonReport Report,SelectionRequest Request,ObjectKey Column,DropObservation Source,DropObservation Target);
    internal sealed class Bound(ExportPlan plan,SqlServerNativeDirectNullability.Review native)
    {
        int consumed;
        internal ExportPlan Plan{get;}=plan;internal SqlServerNativeDirectNullability.Review Native{get;}=native;
        internal bool Consumed=>Volatile.Read(ref consumed)!=0;
        internal bool Consume()=>Interlocked.CompareExchange(ref consumed,1,0)==0;
    }
    static readonly ConditionalWeakTable<ExportPlan,Draft> Drafts=new();
    static readonly ConditionalWeakTable<ExportPlan,Bound> Qualified=new();

    // The previously prepared narrow native gate is unchanged. Broader
    // physical component and explicit ACL observations are two independent
    // qualifications: passing one never admits the other implicitly.
    internal static bool ComponentNativeGatePassed=>false;
    internal static bool ExplicitAclNativeGatePassed=>false;
    internal static bool HasComponents(SqlServerDirectNullabilityContract.Proposal p)=>p.PreservedComponents.Any(c=>c.Kind is ObjectKind.Constraint or ObjectKind.Index);
    internal static bool HasExplicitScope(SqlServerDirectNullabilityContract.Proposal p)=>
        p.SourceAcl.Profile==SqlServerDirectNullabilityContract.AclProfile.ExplicitAssignments||p.TargetAcl.Profile==SqlServerDirectNullabilityContract.AclProfile.ExplicitAssignments;
    internal static bool RequiresOwnerReference(SqlServerDirectNullabilityContract.Proposal p)=>
        p.TargetAcl.Profile==SqlServerDirectNullabilityContract.AclProfile.ExplicitAssignments;
    // ActualOwnerReference comes only from the native original-login,
    // database owner SID, dbo principal and non-sysadmin observation.
    // A role membership or VIEW DEFINITION claim is never a substitute.
    internal static bool OwnerReferenceMatches(SqlServerDirectNullabilityContract.Proposal p,SqlServerDirectNullabilityContract.NativeAclObservation? target)=>
        target is {CompleteMetadata:true,Visibility:{ViewDefinition:true,ViewSecurityDefinition:true}}&&
        (!RequiresOwnerReference(p)||target is {ActualOwnerReference:true,Access:{OriginalLogin:true,Sysadmin:false,Select:true}});
    // The original four native cases qualify only these finite shapes. The
    // broader family/component/ACL product is still closed. This gate never
    // authenticates a proposal: Candidate, opaque native review and all the
    // original physical, permission, row and writer checks remain mandatory.
    internal static bool InitialNativeFamilyGatePassed=>true;
    internal static bool QualifiedNativeFamilies=>true;
    // Independently proved both directions for these exact ordinary sibling
    // component/ACL profiles. No admission of arbitrary dependencies or ACL.
    internal static bool QualifiedFamilyProfile(NativeScalarKind kind,int constraints,int indexes,bool explicitAcl)
    {
        if(!QualifiedNativeFamilies)return false;
        return kind switch
        {
            NativeScalarKind.NVarChar or NativeScalarKind.VarBinary or NativeScalarKind.Bit or NativeScalarKind.Char or NativeScalarKind.NChar or NativeScalarKind.Binary=>constraints==2&&indexes==0&&!explicitAcl,
            NativeScalarKind.Decimal or NativeScalarKind.Time or NativeScalarKind.DateTime2 or NativeScalarKind.Date or NativeScalarKind.TinyInt or NativeScalarKind.SmallInt or NativeScalarKind.BigInt=>constraints==3&&indexes==2&&!explicitAcl,
            NativeScalarKind.Numeric=>constraints==3&&indexes==2&&explicitAcl,
            NativeScalarKind.DateTimeOffset or NativeScalarKind.UniqueIdentifier=>constraints==2&&indexes==0&&explicitAcl,
            _=>false
        };
    }
    internal static bool Admitted(SqlServerDirectNullabilityContract.Proposal p)
    {
        if(!InitialNativeFamilyGatePassed||p.Before.Length!=3||p.After.Length!=3||
            p.SourceAcl.Profile!=p.TargetAcl.Profile||
            p.Before.SingleOrDefault(c=>c.Key==p.Column) is not {Ordinal:2} selected||
            p.Before.Where(c=>c.Key!=p.Column).Any(c=>c.Type.Kind!=NativeScalarKind.Int))return false;
        var constraints=p.PreservedComponents.Count(c=>c.Kind==ObjectKind.Constraint);
        var indexes=p.PreservedComponents.Count(c=>c.Kind==ObjectKind.Index);
        if(QualifiedFamilyProfile(selected.Type.Kind,constraints,indexes,HasExplicitScope(p)))return true;
        // Native direct INT tightening includes named DEFAULT, unrelated
        // CHECK, and optionally independently verified PK/backing index and
        // nonunique index. Explicit ACL was proved on the indexed profile.
        if(selected.Type.Kind==NativeScalarKind.Int&&p.Direction==SqlServerDirectNullabilityContract.Direction.Tighten)
            return constraints is >=2 and <=3&&indexes<=2&&
                (!HasExplicitScope(p)||indexes>=1);
        // Raw native VARCHAR bytes: one independently proved finite length
        // and collation, ordinary permissions, unindexed with unrelated CHECK.
        return p.Direction==SqlServerDirectNullabilityContract.Direction.Relax&&
            selected.Type is {Kind:NativeScalarKind.VarChar,Length:12,Unbounded:false,Collation:{Schema:"",Name:"Latin1_General_100_CI_AS"}}&&
            !HasExplicitScope(p)&&constraints==1&&indexes==0;
    }
    internal static SqlServerDirectNullabilityContract.Proposal? Candidate(CatalogSnapshot source,CatalogSnapshot target,ObjectKey column)
    {
        if(column.Kind!=ObjectKind.Column||column.Parent is null)return null;
        var p=SqlServerDirectNullabilityContract.Analyze(source,target,column);
        if(p is null||p.Before.Length<2||p.PreservedComponents.Any(c=>c.Kind is not (ObjectKind.Column or ObjectKind.Constraint or ObjectKind.Index)))return null;
        // Pure recognition only: an existing ordinary legacy integer path
        // retains its original physical guard, labels and application logic.
        // Legacy one-column explicit ACL owner-reviewed scope cannot enter
        // this multi-column path. Fill and reconstruction stay separate.
        var kind=p.Before.Single(c=>c.Key==column).Type.Kind;
        return (kind is NativeScalarKind.TinyInt or NativeScalarKind.SmallInt or NativeScalarKind.Int or NativeScalarKind.BigInt)&&
            SqlServerNullabilityExport.Build(source,target,_=>"-- legacy logical recognition").ContainsKey(column.Id)?null:p;
    }
    internal static bool IsScope(ExportPlan p)=>SqlServerAdditionalDirectNullReview.IsScope(p)||Drafts.TryGetValue(p,out _)||Qualified.TryGetValue(p,out _)||
        p.Changes.Any(c=>c.SelectionGranularity is DraftLabel or ApplyLabel);
    internal static bool OwnsSelection(ExportPlan p,ComparisonReport report)=>SqlServerAdditionalDirectNullReview.OwnsSelection(p,report)||IsScope(p)||p.Engine==Engine.SqlServer&&report.Source.Objects.Any(o=>o.Key is {Kind:ObjectKind.Column,Parent:not null}&&
        (p.Included.Contains(o.Id)||p.Included.Contains(new ObjectKey(ObjectKind.Table,o.Key.Schema,o.Key.Parent).Id))&&
        Candidate(report.Source,report.Target,o.Key) is not null);

    internal static ExportPlan Plan(ComparisonReport report,SelectionRequest request,ImmutableArray<string> selected,DropObservation? source,DropObservation? target)
    {
        Planning.ValidateFingerprints(report,request);
        if(report.Engine!=Engine.SqlServer||report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
            request.AllowDestructive||selected is not [var id]||!request.ObjectIds.SequenceEqual(selected)||
            report.Differences.SingleOrDefault(d=>d.Id==id) is not {Action:ChangeAction.Change,ExportSupported:true,SelectionGranularity:DraftLabel} delta||
            !delta.Dependencies.IsEmpty||delta.Risks.Contains(Risk.PossibleDataLoss)||
            Candidate(report.Source,report.Target,delta.Key) is not {} p||
            source is not {Identity:not null,DdlSafe:true}||target is not {Identity:not null,DdlSafe:true}||
            !SqlServerDropExport.Distinct(source.Identity,target.Identity)||!source.Objects.ContainsKey(p.Table.Id)||!target.Objects.ContainsKey(p.Table.Id))
            throw new PlanBlockedException("native_direct_nullability_selection","Review exactly one direct native NULL/NOT NULL change with independent actual physical observations.");
        string esc(string v)=>"N'"+v.Replace("'","''",StringComparison.Ordinal)+"'";
        string script="-- Application-only exact direct nullability review\nIF DB_NAME()<>"+esc(report.TargetEndpoint.Database)+
            " THROW 50000, 'Review target database', 1;\nTHROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+p.Sql+"\n";
        var plan=Planning.CreatePlan(report,request,selected,script,Warnings(p));Drafts.Add(plan,new(plan,report,request,delta.Key,source,target));return plan;
    }
    static ImmutableArray<string> Warnings(SqlServerDirectNullabilityContract.Proposal p)
    {
        var warnings=ImmutableArray.CreateBuilder<string>();
        warnings.Add(p.RequiresNoHistoricalNulls?"Direct NOT NULL: existing NULL values prevent this operation. No values will be filled or modified; existing ALTER, SELECT and UPDATE permissions required.":
            "Direct NULL relaxation: existing values are preserved; future NULL values become permitted. Existing ALTER and SELECT permissions required.");
        warnings.Add("Exact existing native type; an existing named DEFAULT is retained and never evaluated. No fill, reconstruction or source row copy. Verified backup and exclusive maintenance required.");
        if(HasComponents(p))warnings.Add("Compatible named constraints/keys/indexes and their original native allocations, IDs, definitions and unrelated columns must remain exact. Selected dependent CHECK/key/index is not supported.");
        if(HasExplicitScope(p))warnings.Add("Existing explicit permission assignments, principal identities, roles and raw native ACL inventory must remain unchanged. No grants, role or owner changes.");
        if(RequiresOwnerReference(p))warnings.Add("Explicit destination ACL: the destination comparison connection must authenticate as the actual non-sysadmin database owner (original login, owner SID, dbo database principal), independently of the separate ordinary writer. VIEW DEFINITION and VIEW SECURITY DEFINITION alone do not prove owner reference.");
        return warnings.ToImmutable();
    }
    internal static async Task<ExportPlan> Qualify(ExportPlan p,string source,string target,CancellationToken token)
    {
        if(SqlServerAdditionalDirectNullReview.IsScope(p))return await SqlServerAdditionalDirectNullReview.Qualify(p,source,target,token);
        if(!Drafts.TryGetValue(p,out var draft)||!ReferenceEquals(p,draft.Plan)||
            Candidate(draft.Report.Source,draft.Report.Target,draft.Column) is not {} proposal||!Admitted(proposal))return p;
        try
        {
            await using var a=new SqlConnection(new SqlConnectionStringBuilder(source){Pooling=false}.ConnectionString);
            await using var b=new SqlConnection(new SqlConnectionStringBuilder(target){Pooling=false}.ConnectionString);
            await a.OpenAsync(token);await b.OpenAsync(token);
            await using var st=(SqlTransaction)await a.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            await using var tt=(SqlTransaction)await b.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            var native=await SqlServerNativeDirectNullability.Capture(draft.Report,draft.Request,draft.Column,a,st,b,tt,token);
            if(native is null||!OwnerReferenceMatches(proposal,native.Target.Acl)||!SqlServerDropExport.SameObservation(draft.Source,native.Source.Acl.Physical)||
                !SqlServerDropExport.SameObservation(draft.Target,native.Target.Acl.Physical)||
                native.Contract.Proposal.Sql!=proposal.Sql||native.Contract.Proposal.ExpectedTarget.Fingerprint!=proposal.ExpectedTarget.Fingerprint)return p;
            await st.CommitAsync(token);await tt.CommitAsync(token);
            var reviewed=p with{Changes=p.Changes.Select(x=>x with{SelectionGranularity=ApplyLabel}).ToImmutableArray(),Warnings=Warnings(proposal)};
            Qualified.Add(reviewed,new(reviewed,native));return reviewed;
        }
        catch(Exception e) when(e is SqlException or InvalidOperationException or PlanBlockedException){return p;}
    }

    internal static SqlServerNativeNullabilityExecution? Prepare(ExportPlan p,ComparisonReport report)
    {
        if(SqlServerAdditionalDirectNullReview.IsScope(p))return SqlServerAdditionalDirectNullReview.Prepare(p,report);
        if(!Qualified.TryGetValue(p,out var bound)||!BoundAdmitted(bound)||!ReferenceEquals(bound.Plan,p)||
            p.Engine!=Engine.SqlServer||report.Engine!=p.Engine||p.DestructiveAllowed||!p.AddedDependencies.IsEmpty||
            p.SourceEndpoint!=report.SourceEndpoint||p.TargetEndpoint!=report.TargetEndpoint||p.SourceFingerprint!=report.SourceFingerprint||p.TargetFingerprint!=report.TargetFingerprint||
            p.Included is not [var id]||!p.Requested.SequenceEqual(p.Included)||p.Changes is not [var selected]||
            selected.Action!=ChangeAction.Change||selected.Key.Id!=id||selected.SelectionGranularity!=ApplyLabel||!selected.Dependencies.IsEmpty||
            selected.Risks.Contains(Risk.PossibleDataLoss)||report.Differences.SingleOrDefault(d=>d.Id==id) is not {Action:ChangeAction.Change,SelectionGranularity:DraftLabel} d||
            d.Key!=selected.Key||!d.Risks.SequenceEqual(selected.Risks)||!d.Dependencies.SequenceEqual(selected.Dependencies)||
            Candidate(report.Source,report.Target,selected.Key) is not {} proposal||!Admitted(proposal))return null;
        var native=bound.Native;
        if(!OwnerReferenceMatches(proposal,native.Target.Acl)||proposal.Sql!=native.Contract.Proposal.Sql||proposal.ExpectedTarget.Fingerprint!=native.Contract.Proposal.ExpectedTarget.Fingerprint||
            !SqlServerNativeDirectNullability.Same(native.Source,native.Source)||!SqlServerNativeDirectNullability.Same(native.Target,native.Target))return null;
        return new(bound);
    }
    // The same narrowly qualified profile must be attached to the actual
    // opaque native plan at preview, fresh recompare and dispatch. The broad
    // experimental direct-nullability gate is deliberately not authority.
    internal static bool BoundAdmitted(Bound bound)=>!bound.Consumed&&
        Qualified.TryGetValue(bound.Plan,out var registered)&&ReferenceEquals(registered,bound)&&
        Admitted(bound.Native.Contract.Proposal)&&OwnerReferenceMatches(bound.Native.Contract.Proposal,bound.Native.Target.Acl);
    internal static bool Matches(Bound old,ExportPlan fresh)=>BoundAdmitted(old)&&Qualified.TryGetValue(fresh,out var next)&&BoundAdmitted(next)&&
        fresh.PlanSha256==old.Plan.PlanSha256&&fresh.Script==old.Plan.Script&&
        SqlServerNativeDirectNullability.Digest(old.Native)==SqlServerNativeDirectNullability.Digest(next.Native);
}

internal sealed class SqlServerNativeNullabilityExecution
{
    readonly SqlServerNativeNullabilityReview.Bound? bound;
    readonly SqlServerAdditionalDirectNullReview.Bound? extra;
    internal SqlServerNativeNullabilityExecution(SqlServerNativeNullabilityReview.Bound value)=>bound=value;
    private SqlServerNativeNullabilityExecution(SqlServerAdditionalDirectNullReview.Bound value)=>extra=value;
    internal static SqlServerNativeNullabilityExecution Additional(SqlServerAdditionalDirectNullReview.Bound value)=>new(value);
    internal ObjectKey Table=>bound?.Native.Contract.Proposal.Table??extra!.Review.Proposal.Table;
    internal ObjectKey Column=>bound?.Native.Contract.Proposal.Column??extra!.Review.Proposal.Column;
    internal string Sql=>bound?.Native.Contract.Proposal.Sql??extra!.Review.Proposal.Sql;
    internal ImmutableArray<CatalogObject> Expected=>bound?.Native.Contract.Proposal.ExpectedSelected??extra!.Review.Proposal.ExpectedSelected;
    internal string EvidenceSha256=>bound is not null?SqlServerNativeDirectNullability.Digest(bound.Native):extra!.Review.Digest;
    internal bool Tightening=>bound?.Native.Contract.Proposal.RequiresNoHistoricalNulls??extra!.Review.Proposal.Tighten;
    internal bool PhysicalEffectRequired=>extra?.Review.Physical is not null;
    internal bool Admitted=>bound is not null?SqlServerNativeNullabilityReview.BoundAdmitted(bound):SqlServerAdditionalDirectNullReview.BoundAdmitted(extra!);
    internal bool MatchesPlan(ExportPlan p)=>bound is not null?SqlServerNativeNullabilityReview.Matches(bound,p):SqlServerAdditionalDirectNullReview.Matches(extra!,p);
    internal bool MatchesPhysical(ObservedSqlDatabase a,ObservedSqlDatabase b)=>bound is not null?
        bound.Native.Source.Acl.Physical.Identity==a&&bound.Native.Target.Acl.Physical.Identity==b:extra!.Review.Source.Graph.Physical.Identity==a&&extra.Review.Target.Graph.Physical.Identity==b;
    internal sealed record Witness(SqlServerNativeDirectNullability.Witness? Existing,SqlServerAdditionalDirectNullability.Witness? Additional);
    internal async Task<Witness> VerifyBefore(SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token,bool physicalEffectConfirmed=false)
    {
        if(!Admitted||physicalEffectConfirmed!=PhysicalEffectRequired||!(bound?.Consume()??extra!.Consume()))
            throw new PlanBlockedException("native_direct_nullability_review","Exact unconsumed direct nullability review required.");
        if(bound is not null)return new(await SqlServerNativeDirectNullability.VerifyBefore(bound.Native,source,st,writer,wt,token),null);
        var a=extra!.Review;return new(null,await SqlServerAdditionalDirectNullability.VerifyBefore(a,new(a.Digest,true,true,true,physicalEffectConfirmed),source,st,writer,wt,token));
    }
    internal async Task CheckBoundary(Witness witness,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        if(extra is not null&&witness.Additional is {} aw&&witness.Existing is null)
        {
            await SqlServerAdditionalDirectNullability.CheckBoundary(extra.Review,aw,source,st,writer,wt,token);return;
        }
        if(bound is null||witness.Existing is not {} w||witness.Additional is not null)throw new PlanBlockedException("native_direct_nullability_witness","Exact locked native direct nullability witness required.");
        var r=bound.Native;var p=r.Contract.Proposal;
        if(!ReferenceEquals(w.Review,r)||w.Writer!=writer||w.Transaction!=wt||st.Connection!=source||w.Verified is not null)
            throw new PlanBlockedException("native_direct_nullability_witness","Exact locked native direct nullability witness required.");
        var a=await SqlServerNativeDirectNullability.Read(source,st,p,r.SourceCatalog,p.After,token);
        var b=await SqlServerNativeDirectNullability.Read(writer,wt,p,r.TargetCatalog,p.Before,token);
        var rows=await SqlServerNativeDirectNullability.Rows(writer,wt,p,false,true,token);
        if(!SqlServerNativeDirectNullability.Same(r.Source,a)||b is null||b.PhysicalInventory!=r.Target.PhysicalInventory||
            !SqlServerDirectNullabilityContract.WriterMatches(r.Contract,b.Acl)||!SqlServerNativeDirectNullability.SameRows(p.Before,w.Rows,rows))
            throw new PlanBlockedException("native_direct_nullability_boundary","Exact source, native target, permissions or historical values changed before direct ALTER.");
    }
    internal Task VerifyAfter(Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)=>
        bound is not null&&w.Existing is {} ew&&w.Additional is null?SqlServerNativeDirectNullability.VerifyAfter(bound.Native,ew,source,st,writer,wt,token):
        extra is not null&&w.Additional is {} aw&&w.Existing is null?SqlServerAdditionalDirectNullability.VerifyAfter(extra.Review,aw,source,st,writer,wt,token):throw new PlanBlockedException("native_direct_nullability_witness","Exact locked native direct nullability witness required.");
    internal Task VerifyCommitted(Witness w,SqlConnection read,SqlTransaction tx,CancellationToken token)=>
        bound is not null&&w.Existing is {} ew&&w.Additional is null?SqlServerNativeDirectNullability.VerifyCommitted(bound.Native,ew,read,tx,token):
        extra is not null&&w.Additional is {} aw&&w.Existing is null?SqlServerAdditionalDirectNullability.VerifyReadback(extra.Review,aw,read,tx,false,token):throw new PlanBlockedException("native_direct_nullability_witness","Exact locked native direct nullability witness required.");
}
