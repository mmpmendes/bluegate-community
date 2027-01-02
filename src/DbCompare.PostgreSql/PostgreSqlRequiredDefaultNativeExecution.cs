using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using DbCompare.Core;
using Npgsql;
using E=DbCompare.PostgreSql.PostgreSqlRequiredDefaultEffect;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal sealed record RequiredDefaultRead(CatalogSnapshot Catalog,RequiredDefaultNative Native,string Principal,E.RowCapture? Rows,
        ReadOnlyCatalogJournal? Journal=null);
    internal sealed record RequiredDefaultApproval(string Hash,bool Reviewed,bool BackupConfirmed,bool MaintenanceConfirmed,bool ExistingRowsConfirmed);
    internal sealed record RequiredDefaultResult(string State,string Code);
    internal sealed class RequiredDefaultReview
    {
        private int consumed;
        internal RequiredDefaultReview(ComparisonReport report,SelectionRequest selection,E.Rule effect,ImmutableArray<string> commands,
            CatalogSnapshot expected,RequiredDefaultRead source,RequiredDefaultRead target,RequiredDefaultRead owner,
            RequiredDefaultRead restore,RequiredDefaultRead restoreOwner)
        {
            Report=report;Selection=selection;Effect=effect;Commands=commands;ExpectedTarget=expected;Source=source;Target=target;
            Owner=owner;Restore=restore;RestoreOwner=restoreOwner;
            Hash=RequiredHash(new{Scope="pg_required_default_native_v1",Report.SourceFingerprint,Report.TargetFingerprint,
                Report.SourceEndpoint,Report.TargetEndpoint,selection,effect.Digest,Commands,Expected=expected.Fingerprint,
                Source=ReadDigest(source),Target=ReadDigest(target),Owner=ReadDigest(owner),
                Restore=ReadDigest(restore),RestoreOwner=ReadDigest(restoreOwner),TargetJournal=target.Journal?.Digest});
        }
        internal ComparisonReport Report{get;}
        internal SelectionRequest Selection{get;}
        internal E.Rule Effect{get;}
        internal ImmutableArray<string> Commands{get;}
        internal CatalogSnapshot ExpectedTarget{get;}
        internal RequiredDefaultRead Source{get;}
        internal RequiredDefaultRead Target{get;}
        internal RequiredDefaultRead Owner{get;}
        internal RequiredDefaultRead Restore{get;}
        internal RequiredDefaultRead RestoreOwner{get;}
        internal string Hash{get;}
        internal bool CanApply=>false;
        internal bool Consume()=>Interlocked.Exchange(ref consumed,1)==0;
        public override string ToString()=>"PostgreSQL required default native qualification review (redacted)";
    }
    private static void RequireRequiredDefault(bool condition,string code)
    {if(!condition)throw new PlanBlockedException(code,"Exact independent native required default proof required. Recompare.");}
    private static string ReadDigest(RequiredDefaultRead r)=>RequiredHash(new{r.Catalog.Fingerprint,r.Native.Environment,r.Native.Endpoint,r.Native.Table,r.Principal,Rows=r.Rows?.NativeEvidenceSha256});
    private static bool SameRequiredMetadata(RequiredDefaultRead a,RequiredDefaultRead b)=>a.Catalog.Fingerprint==b.Catalog.Fingerprint&&RequiredHash(a.Native)==RequiredHash(b.Native);
    private static bool SameRequiredRead(RequiredDefaultRead a,RequiredDefaultRead b)=>ReadDigest(a)==ReadDigest(b);
    private static NativeScalarRowWitness RowWitness(RequiredDefaultRead r)=>NativeScalarWitness.Capture(r.Native.Table.Columns.Select(c=>c.Scalar).ToImmutableArray(),r.Rows!.Values);

    private static async Task<RequiredDefaultRead> ReadRequiredDefaultEndpoint(NpgsqlConnectionStringBuilder b,ObjectKey table,int? original,bool ownerRows,CancellationToken ct,bool captureJournal=false)
    {
        await using var db=new NpgsqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);await ClusterExecSetup(db,tx,true,ct);
        var principal=await RelatedSchemaPrincipal(db,tx,false,ct);RequireRequiredDefault(principal==b.Username,"pg_required_default_reader");
        var catalog=await CatalogInTransaction(db,tx,ct);
        var native=await ReadRequiredDefaultNative(db,tx,table,catalog,original,ct);
        RequireRequiredDefault(native is not null&&native.Endpoint==ClusterEndpoint(b)&&(!ownerRows||principal==native.Environment.Owner),"pg_required_default_native_observation");
        var rows=ownerRows?await ReadRequiredDefaultRows(db,tx,native!,ct):null;
        RequireRequiredDefault(!ownerRows||rows is not null,"pg_required_default_row_witness");
        // Capture the exact ordinary catalogue query path in this same
        // read-only snapshot. This is not a new generic admission gate.
        var journal=captureJournal?await CaptureReadOnlyCatalogJournal(db,tx,ct):null;
        RequireRequiredDefault(!captureJournal||journal is not null&&journal.Fingerprint==catalog.Fingerprint&&
            journal.Endpoint==native!.Endpoint&&journal.Physical==native.Environment.Database&&NativeScalarContract.IsDigest(journal.Digest),
            "pg_required_default_target_journal");
        await tx.CommitAsync(ct);return new(catalog,native!,principal!,rows,journal);
    }

    internal static async Task<bool> MatchesLockedRequiredDefaultTarget(NpgsqlConnectionStringBuilder target,RequiredDefaultRead expected,CancellationToken ct)
    {
        var journal=expected.Journal;
        if(journal is null||expected.Principal!=target.Username||expected.Principal==expected.Native.Environment.Owner||
           expected.Native.Endpoint!=ClusterEndpoint(target)||journal.Endpoint!=expected.Native.Endpoint||
           journal.Physical!=expected.Native.Environment.Database||journal.Fingerprint!=expected.Catalog.Fingerprint||
           !NativeScalarContract.IsDigest(journal.Digest))return false;
        await using var db=new NpgsqlConnection(target.ConnectionString);await db.OpenAsync(ct);
        await using var tx=await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await ClusterExecSetup(db,tx,true,ct);
        if(await RelatedSchemaPrincipal(db,tx,false,ct)!=expected.Principal)return false;
        // Replay every captured normal catalog query using the existing
        // fixed raw DEFAULT projections, with the original physical endpoint,
        // rows and observation hashes still bound. Direct pg_get_expr would
        // need the table lock already held by the other session.
        if(!await journal.Matches(db,tx,ct))return false;
        var raw=await ReadRequiredDefaultLockedRaw(db,tx,expected.Native.Table.Key,ct);
        if(raw is null||!MatchesRequiredDefaultLockedRaw(expected.Native,raw))return false;
        await tx.CommitAsync(ct);return true;
    }

    private static bool SameRestoredShape(RequiredDefaultRead target,RequiredDefaultRead restore)
        =>DistinctIdentityDatabases(target.Native.Environment.Database,restore.Native.Environment.Database)&&
            target.Native.Table.Key==restore.Native.Table.Key&&target.Native.Table.Owner==restore.Native.Table.Owner&&
            target.Native.Table.LogicalNonColumnShapeSha256==restore.Native.Table.LogicalNonColumnShapeSha256&&
            target.Native.Table.Columns.Select(x=>(x.Scalar,x.CurrentDefault?.Literal)).SequenceEqual(restore.Native.Table.Columns.Select(x=>(x.Scalar,x.CurrentDefault?.Literal)))&&
            NativeScalarWitness.SameValues(RowWitness(target),RowWitness(restore));
    // Expected generic inventory changes only by the exact selected suffix and
    // its actual ordinary coverage. Negative default proof marker is not
    // manufactured: legacy generic coverage only emits nonnegative literals.
    private static CatalogSnapshot? RequiredDefaultExpected(ComparisonReport report,E.Rule effect)
    {
        var l=report.Source.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);var r=report.Target.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
        var selected=effect.AddedColumns.Select(x=>x.Key.Id).ToHashSet(StringComparer.Ordinal);
        var entries=new List<CatalogObject>();var markers=new List<string>();
        foreach(var added in effect.AddedColumns)
        {
            var id=added.Key.Id;
            if(!l.TryGetValue(id,out var obj)||r.ContainsKey(id)||!obj.Supported||obj.Key!=added.Key||
                obj.Definition is null||ModelJson.Hash(obj.Definition)!=effect.Source.Columns[added.Position-1].Scalar.NativeDefinitionSha256||
                !obj.Dependencies.SequenceEqual([effect.Source.Key.Id]))return null;
            var diff=report.Differences.SingleOrDefault(d=>d.Id==id);
            if(diff is null||diff.Action!=ChangeAction.Add||diff.Key!=added.Key||diff.TargetDefinition is not null||
                diff.SourceDefinition!=obj.Definition||diff.Risks.Contains(Risk.PossibleDataLoss)||!diff.Dependencies.SequenceEqual(obj.Dependencies))return null;
            entries.Add(obj);markers.Add(IndependentDefaultColumnEvidence(added.Key));
            if(DefaultEvidence(added.Key,Parse<ColumnDef>(obj.Definition).Default) is {} proof)markers.Add(proof);
        }
        if(markers.Any(m=>report.Source.CoverageLimits.Count(x=>x==m)!=1||report.Target.CoverageLimits.Contains(m,StringComparer.Ordinal))||
            report.Target.Objects.Any(o=>o.Dependencies.Any(selected.Contains))||
            report.Source.Objects.Any(o=>!selected.Contains(o.Id)&&o.Dependencies.Any(selected.Contains)))return null;
        var obsolete=effect.Target.ColumnCount==1?SingleTableSchemaEvidence(effect.Target.Key.Schema,effect.Target.Key.Name,effect.Target.Columns[0].Scalar.Key.Name,"_"+effect.Target.Key.Name):null;
        return CatalogSnapshot.Create(Engine.PostgreSql,report.Target.Objects.Concat(entries),report.Target.CoverageLimits.Where(x=>x!=obsolete).Concat(markers));
    }
    private static ImmutableArray<string> RequiredDefaultCommands(E.Rule effect)=>effect.AddedColumns.Select(c=>
        "ALTER TABLE "+Name(effect.Target.Key)+" ADD COLUMN "+Q(c.Key.Name)+" pg_catalog.int4 DEFAULT "+
        (c.FutureDefault<0?"'"+c.FutureDefault.ToString(CultureInfo.InvariantCulture)+"'::pg_catalog.int4":c.FutureDefault.ToString(CultureInfo.InvariantCulture))+" NOT NULL;").ToImmutableArray();

    internal static async Task<RequiredDefaultReview> PrepareRequiredDefaultReviewAsync(Endpoint source,Endpoint target,Endpoint owner,
        Endpoint restore,Endpoint restoreOwner,ComparisonReport report,SelectionRequest selection,CancellationToken ct)
    {
        var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(owner);var b=ClusterConnection(restore);var bw=ClusterConnection(restoreOwner);
        RequireRequiredDefault(report.Engine==Engine.PostgreSql&&ClusterEndpoint(s)==report.SourceEndpoint&&ClusterEndpoint(t)==report.TargetEndpoint&&
            ClusterEndpoint(w)==ClusterEndpoint(t)&&ClusterEndpoint(b)==ClusterEndpoint(bw)&&ClusterEndpoint(b)!=ClusterEndpoint(t)&&ClusterEndpoint(b)!=ClusterEndpoint(s)&&
            ClusterEndpoint(s)!=ClusterEndpoint(t)&&w.Username!=s.Username&&w.Username!=t.Username&&b.Username!=bw.Username&&
            selection.SourceEndpoint==report.SourceEndpoint&&selection.TargetEndpoint==report.TargetEndpoint&&selection.SourceFingerprint==report.SourceFingerprint&&
            selection.TargetFingerprint==report.TargetFingerprint&&!selection.AllowDestructive&&!selection.IncludeDependencies&&selection.ObjectIds.Length is >=1 and <=8&&
            selection.ObjectIds.Distinct(StringComparer.Ordinal).Count()==selection.ObjectIds.Length,"pg_required_default_endpoint");
        var keys=selection.ObjectIds.Select(id=>report.Source.Objects.SingleOrDefault(o=>o.Id==id)?.Key).ToArray();
        RequireRequiredDefault(keys.All(k=>k is {Kind:ObjectKind.Column,Parent:not null})&&keys.Select(k=>(k!.Schema,k.Parent)).Distinct().Count()==1,"pg_required_default_selection");
        var table=new ObjectKey(ObjectKind.Table,keys[0]!.Schema,keys[0]!.Parent!);
        var left=await ReadRequiredDefaultEndpoint(s,table,null,false,ct);var right=await ReadRequiredDefaultEndpoint(t,table,null,false,ct,captureJournal:true);
        var ownerRead=await ReadRequiredDefaultEndpoint(w,table,right.Native.Table.ColumnCount,true,ct);
        var restored=await ReadRequiredDefaultEndpoint(b,table,null,false,ct);var restoredOwner=await ReadRequiredDefaultEndpoint(bw,table,null,true,ct);
        RequireRequiredDefault(SameRequiredMetadata(right,ownerRead)&&SameRequiredMetadata(restored,restoredOwner)&&
            left.Catalog.Fingerprint==report.SourceFingerprint&&right.Catalog.Fingerprint==report.TargetFingerprint&&
            left.Principal!=left.Native.Environment.Owner&&right.Principal!=right.Native.Environment.Owner&&ownerRead.Principal==right.Native.Environment.Owner&&
            restored.Principal!=restored.Native.Environment.Owner&&restoredOwner.Principal==restored.Native.Environment.Owner&&
            DistinctIdentityDatabases(left.Native.Environment.Database,restored.Native.Environment.Database)&&SameRestoredShape(ownerRead,restoredOwner),
            "pg_required_default_restore_review");
        var ordered=left.Native.Table.Columns.Skip(right.Native.Table.ColumnCount).Select(c=>c.Scalar.Key).ToImmutableArray();
        RequireRequiredDefault(ordered.Select(k=>k.Id).ToHashSet(StringComparer.Ordinal).SetEquals(selection.ObjectIds),"pg_required_default_suffix");
        var effect=E.Describe(left.Native.Table,right.Native.Table,ordered,ownerRead.Rows!);
        RequireRequiredDefault(effect is not null,"pg_required_default_effect");
        var expected=RequiredDefaultExpected(report,effect!);
        RequireRequiredDefault(expected is not null,"pg_required_default_expected");
        return new(report,selection,effect!,RequiredDefaultCommands(effect!),expected!,left,right,ownerRead,restored,restoredOwner);
    }

    internal static async Task<RequiredDefaultResult> ExecuteRequiredDefaultNativeAsync(RequiredDefaultReview review,RequiredDefaultApproval approval,
        Endpoint source,Endpoint target,Endpoint writer,Endpoint restore,Endpoint restoreOwner,bool rollbackForQualification,CancellationToken ct)
    {
        bool sent=false;var effect=review.Effect;
        if(!review.Consume()||approval.Hash!=review.Hash||!approval.Reviewed||!approval.BackupConfirmed||!approval.MaintenanceConfirmed||
            effect.RequiresExistingRowsConfirmation&&!approval.ExistingRowsConfirmed)return new("rejected","pg_required_default_consumed_or_confirmation");
        try
        {
            var s=ClusterConnection(source);var t=ClusterConnection(target);var w=ClusterConnection(writer);var b=ClusterConnection(restore);var bw=ClusterConnection(restoreOwner);
            var table=effect.Target.Key;var original=effect.Target.ColumnCount;
            RequireRequiredDefault(ClusterEndpoint(s)==review.Source.Native.Endpoint&&ClusterEndpoint(t)==review.Target.Native.Endpoint&&ClusterEndpoint(w)==review.Target.Native.Endpoint&&
                ClusterEndpoint(b)==review.Restore.Native.Endpoint&&ClusterEndpoint(bw)==review.RestoreOwner.Native.Endpoint&&
                s.Username==review.Source.Principal&&t.Username==review.Target.Principal&&w.Username==review.Owner.Principal&&
                b.Username==review.Restore.Principal&&bw.Username==review.RestoreOwner.Principal&&w.Username!=s.Username&&w.Username!=t.Username,
                "pg_required_default_writer_endpoint");
            async Task<bool> SourceUnchanged(CancellationToken token)=>SameRequiredRead(review.Source,await ReadRequiredDefaultEndpoint(s,table,null,false,token));
            async Task<bool> RestoreUnchanged(CancellationToken token)=>SameRequiredRead(review.Restore,await ReadRequiredDefaultEndpoint(b,table,null,false,token))&&
                SameRequiredRead(review.RestoreOwner,await ReadRequiredDefaultEndpoint(bw,table,null,true,token));
            async Task<bool> OriginalTarget(CancellationToken token,bool includeRows)=>SameRequiredRead(review.Target,await ReadRequiredDefaultEndpoint(t,table,original,false,token))&&
                (!includeRows||SameRequiredRead(review.Owner,await ReadRequiredDefaultEndpoint(w,table,original,true,token)));
            if(!await SourceUnchanged(ct)||!await RestoreUnchanged(ct)||!await OriginalTarget(ct,true))return new("rejected","pg_required_default_stale_review");
            await using var db=new NpgsqlConnection(w.ConnectionString);await db.OpenAsync(ct);
            await using var tx=await db.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var completion=new TransactionCompletion();string stage="setup";
            try
            {
                await ClusterExecSetup(db,tx,false,ct);
                // Lock first, before native row snapshot. A fresh independent
                // reader after lock detects same-name replacement while waiting.
                stage="lock";await using(var q=new NpgsqlCommand("LOCK TABLE ONLY "+Name(table)+" IN ACCESS EXCLUSIVE MODE",db,tx){CommandTimeout=12})await q.ExecuteNonQueryAsync(ct);
                stage="locked_owner";
                RequireRequiredDefault(await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Native.Environment,table.Schema,ct)==effect.Target.Owner,
                    "pg_required_default_owner");
                stage="locked_catalog";
                var writerCatalog=await CatalogInTransaction(db,tx,ct);
                stage="locked_native";
                var native=await ReadRequiredDefaultNative(db,tx,table,writerCatalog,original,ct);
                stage="locked_rows";
                var values=native is null?null:await ReadRequiredDefaultRows(db,tx,native,ct);
                stage="locked_writer_match";
                RequireRequiredDefault(native is not null&&values is not null&&writerCatalog.Fingerprint==review.Target.Catalog.Fingerprint&&
                    RequiredHash(native)==RequiredHash(review.Target.Native),"pg_required_default_locked_before");
                stage="locked_source";
                RequireRequiredDefault(await SourceUnchanged(ct),"pg_required_default_locked_source");
                stage="locked_restore";
                RequireRequiredDefault(await RestoreUnchanged(ct),"pg_required_default_locked_restore");
                stage="locked_independent_target";
                // The writer already matched the full logical and native catalog,
                // its actual owner and old rows. Independently replay the
                // previously captured reader query path without deparsing a
                // DEFAULT under the writer's ACCESS EXCLUSIVE lock.
                RequireRequiredDefault(await MatchesLockedRequiredDefaultTarget(t,review.Target,ct),"pg_required_default_locked_target");
                stage="locked_canonical";
                var canonical=E.Describe(effect.Source,native!.Table,effect.AddedColumns.Select(x=>x.Key).ToImmutableArray(),values!);
                RequireRequiredDefault(canonical is not null&&canonical.Digest==effect.Digest&&RequiredDefaultCommands(canonical).SequenceEqual(review.Commands),"pg_required_default_canonical");
                stage="locked_transaction";
                var transaction=await MissingKeyTransaction(db,tx,ct);
                stage="native";
                foreach(var sql in review.Commands)
                {
                    sent=true;await using var q=new NpgsqlCommand(sql,db,tx){CommandTimeout=45};await q.ExecuteNonQueryAsync(ct);
                }
                stage="postcondition";
                var targetCatalog=await CatalogInTransaction(db,tx,ct);var after=await ReadRequiredDefaultNative(db,tx,table,targetCatalog,original,ct);
                var final=after is null?null:await ReadRequiredDefaultRows(db,tx,after,ct);
                RequireRequiredDefault(after is not null&&final is not null&&targetCatalog.Fingerprint==review.ExpectedTarget.Fingerprint&&
                    E.MatchesAfter(effect,effect.Source,after.Table,final)&&await ParameterizedCompoundWriterPrincipal(db,tx,review.Target.Native.Environment,table.Schema,ct)==effect.Target.Owner&&
                    await MissingKeyTransaction(db,tx,ct)==transaction&&await SourceUnchanged(ct)&&await RestoreUnchanged(ct),"pg_required_default_postcondition");
                ct.ThrowIfCancellationRequested();
                if(rollbackForQualification){stage="qualification_rollback";RequireRequiredDefault(await completion.OnFailure(tx.RollbackAsync)==FailedTransactionDisposition.RollbackConfirmed,"pg_required_default_rollback_unconfirmed");}
                else{stage="commit";await completion.Commit(tx.CommitAsync);}
                stage="readback";using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));var token=deadline.Token;
                if(!await SourceUnchanged(token)||!await RestoreUnchanged(token))return new("unknown","pg_required_default_baseline_readback");
                if(rollbackForQualification)return await OriginalTarget(token,true)?new("rolled_back","pg_required_default_rollback_verified"):new("unknown","pg_required_default_rollback_readback");
                var actual=await ReadRequiredDefaultEndpoint(t,table,original,false,token);
                var actualOwner=await ReadRequiredDefaultEndpoint(w,table,original,true,token);
                return actual.Principal==review.Target.Principal&&actualOwner.Principal==review.Owner.Principal&&SameRequiredMetadata(actual,actualOwner)&&
                    actual.Catalog.Fingerprint==review.ExpectedTarget.Fingerprint&&RequiredHash(actual.Native)==RequiredHash(after!)&&
                    E.MatchesAfter(effect,effect.Source,actual.Native.Table,actualOwner.Rows!)
                    ?new("committed","pg_required_default_commit_verified"):new("unknown","pg_required_default_commit_readback");
            }
            catch(Exception error)
            {
                if(await completion.OnFailure(tx.RollbackAsync)!=FailedTransactionDisposition.RollbackConfirmed)return new("unknown","pg_required_default_completion_unconfirmed:"+stage);
                if(!sent)
                {
                    // Fixed server stage and standard five-character SQLSTATE;
                    // never include native exception message, SQL or credentials.
                    var sqlstate=error is PostgresException p&&p.SqlState.Length==5&&p.SqlState.All(char.IsAsciiLetterOrDigit)?":"+p.SqlState:"";
                    return new("rejected","pg_required_default_preflight:"+stage+sqlstate);
                }
                try{using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));return await SourceUnchanged(deadline.Token)&&await RestoreUnchanged(deadline.Token)&&await OriginalTarget(deadline.Token,true)?
                    new("rolled_back","pg_required_default_rollback_verified:"+stage):new("unknown","pg_required_default_rollback_readback:"+stage);}
                catch{return new("unknown","pg_required_default_rollback_readback:"+stage);}
            }
        }
        catch{return sent?new("unknown","pg_required_default_completion_unconfirmed"):new("rejected","pg_required_default_preflight");}
    }
}
