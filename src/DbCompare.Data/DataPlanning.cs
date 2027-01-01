using System.Collections.Immutable;
using System.Text;
using DbCompare.Core;

namespace DbCompare.Data;
public sealed class DataPlanning
{
    private sealed class Pick(AlignedDataRow row)
    {
        public AlignedDataRow Row{get;}=row;public bool Whole{get;set;}public HashSet<string> Columns{get;}=new(StringComparer.Ordinal);
    }
    private sealed record Work(Pick Pick,ChangeAction Action,ImmutableArray<Cell> NewCells,ImmutableArray<string> Columns,HashSet<string> Dependencies);
    public async Task<DataExportPlan> ExportAsync(Endpoint source,Endpoint target,string job,ImmutableArray<string> selected,bool allowDestructive,
        bool allowIdentity,bool allowLockingRead,CancellationToken token)
    {
        Planning.ValidateEndpoints(source.Engine,source,target);
        var (manifest,store)=RowStore.Open(job,true);using var ownedStore=store;
        if(manifest.Engine!=source.Engine)throw new PlanBlockedException("cross_engine","Data comparison engine differs");
        if(manifest.ReportOnly)throw new PlanBlockedException("report_only",manifest.ReportOnlyReason??"Data comparison is report-only");
        if(!RelationIdentityGuard.ManifestIdentitiesComplete(manifest))
            throw new PlanBlockedException("relation_identity_unavailable","Table identity cannot be established; recompare with sufficient metadata visibility.");
        if(selected.IsEmpty)throw new PlanBlockedException("empty_selection","Select at least one row or cell difference");
        var selectedIds=selected.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToImmutableArray();
        if(selectedIds.Length>100_000)throw new PlanBlockedException("selection_limit","Data preview selection exceeds 100,000 differences; create reviewed batches");
        var grouped=new Dictionary<string,Pick>(StringComparer.Ordinal);long previewInputBytes=0;
        foreach(var id in selectedIds)
        {
            token.ThrowIfCancellationRequested();
            var (row,col)=store.Resolve(manifest,id);
            if(row.State is AlignmentState.Equal or AlignmentState.Indeterminate)throw new PlanBlockedException("not_a_difference","Equal/indeterminate data rows cannot be selected");
            if(!grouped.TryGetValue(row.Id,out var pick))
            {
                grouped[row.Id]=pick=new(row);
                foreach(var side in new[]{row.Source,row.Target})
                    if(side is not null)foreach(var c in side.Cells)previewInputBytes+=5+(c.Value is null?0:Encoding.UTF8.GetByteCount(c.Value));
                if(previewInputBytes>16L*1024*1024)throw new PlanBlockedException("preview_size_limit","Selected original values exceed 16 MiB; review smaller batches");
            }
            if(col is null)pick.Whole=true;else pick.Columns.Add(col);
        }
        await using var a=await DataSession.Open(source,allowLockingRead,token);
        await using var b=await DataSession.Open(target,allowLockingRead,token);
        if(a.Identity!=manifest.SourceEndpoint||b.Identity!=manifest.TargetEndpoint)throw new PlanBlockedException("endpoint_changed","Data comparison endpoints changed");
        var shapeA=await a.Inspect(manifest.Source.Table,token);var shapeB=await b.Inspect(manifest.Target.Table,token);
        RelationIdentityGuard.Check(manifest.SourceRelation,await a.ObserveRelation(manifest.Source.Table,token));
        RelationIdentityGuard.Check(manifest.TargetRelation,await b.ObserveRelation(manifest.Target.Table,token));
        if(shapeA.Fingerprint!=manifest.Source.Fingerprint||shapeB.Fingerprint!=manifest.Target.Fingerprint)
            throw new PlanBlockedException("stale_schema","Data table schema changed since comparison");
        if(shapeA.HasTriggers||shapeB.HasTriggers||shapeA.SpecialTable||shapeB.SpecialTable)
            throw new PlanBlockedException("trigger_or_special_table","Triggers or special table features require explicit future policy");
        if(manifest.UserMappedKey){await a.ValidateKey(shapeA.Table,manifest.Key,token);await b.ValidateKey(shapeB.Table,manifest.Key,token);}
        // Fresh, full, typed streaming snapshot check before creating any preview artifact.
        var fa=await DataComparison.Fingerprint(a,shapeA,manifest.Key,token);var fb=await DataComparison.Fingerprint(b,shapeB,manifest.Key,token);
        if(fa.Count!=manifest.SourceRows||fb.Count!=manifest.TargetRows||fa.Fingerprint!=manifest.SourceDataFingerprint||fb.Fingerprint!=manifest.TargetDataFingerprint)
            throw new PlanBlockedException("stale_data","Source or target data changed since comparison; recompare before exporting");
        var columns=shapeB.Columns.ToDictionary(c=>c.Name,StringComparer.Ordinal);
        int Index(string name)=>shapeB.Columns.FindIndex(c=>c.Name==name);
        var work=new Dictionary<string,Work>(StringComparer.Ordinal);
        var warnings=ImmutableArray.CreateBuilder<string>();
        warnings.Add("Review exact SQL, templates and bound values. No changes were applied.");
        warnings.Add("All original compared values are optimistic preconditions; expected affected rows = 1. M4 must revalidate/execute only approved plan in a transaction.");
        warnings.Add("Independent read-only snapshots refreshed before preview; future writes invalidate approval.");
        warnings.Add("Multi-table operations remain separate reviewed plans; missing FK parents or visible referencing children block this plan. Automatic apply additionally requires safe referential actions and related-table visibility.");
        var incompleteDependencies=!shapeA.CompleteDependencyMetadata||!shapeB.CompleteDependencyMetadata;
        if(incompleteDependencies)warnings.Add("Dependency metadata is incomplete: SQL Server VIEW DEFINITION required for automatic application. Export for manual review only; unknown FKs/constraints may exist.");
        if(manifest.UserMappedKey)warnings.Add("User-mapped key validated unique/non-null in both current snapshots; execution requires revalidation and exact row count.");
        foreach(var pick in grouped.Values)
        {
            var row=pick.Row;
            if(row.State==AlignmentState.SourceOnly)
            {
                if(!pick.Whole||pick.Columns.Count!=0||!row.RowSelectable)throw new PlanBlockedException("invalid_insert_selection","Select the source-only row, not cells");
                var writable=shapeB.Columns.Where(c=>!c.Generated).ToArray();
                if(writable.Any(c=>c.Identity)&&!allowIdentity)throw new PlanBlockedException("identity_not_approved","Preserving identity keys requires explicit identity-insert preview approval");
                if(writable.Length==0)throw new PlanBlockedException("no_writable_columns","No writable insert columns");
                var keyValues=manifest.Key.Select(k=>(columns[k],row.Source!.Cells[Index(k)])).ToArray();
                if(await b.Exists(shapeB.Table,keyValues,token))throw new PlanBlockedException("key_collation_conflict","Target contains a database-equal key different from the source byte-exact key");
                work[row.Id]=new(pick,ChangeAction.Add,row.Source!.Cells,writable.Select(c=>c.Name).ToImmutableArray(),[]);
            }
            else if(row.State==AlignmentState.TargetOnly)
            {
                if(!allowDestructive)throw new PlanBlockedException("destructive_not_approved","Deleting a target-only row requires explicit approval");
                if(!pick.Whole||pick.Columns.Count!=0||!row.RowSelectable)throw new PlanBlockedException("invalid_delete_selection","Select the target-only row");
                work[row.Id]=new(pick,ChangeAction.Remove,[],[],[]);
            }
            else
            {
                var changes=row.Changes.ToDictionary(c=>c.Column,StringComparer.Ordinal);
                if(pick.Whole)
                {
                    if(row.Changes.Any(c=>!c.Selectable))throw new PlanBlockedException("partially_unsupported_row","Select individually supported cells instead of a whole row containing generated/unsupported changes");
                    foreach(var c in row.Changes)pick.Columns.Add(c.Column);
                }
                if(pick.Columns.Count==0)throw new PlanBlockedException("empty_update","No changed cells selected");
                var cells=row.Target!.Cells.ToBuilder();
                foreach(var name in pick.Columns)
                {
                    if(!changes.TryGetValue(name,out var change)||!change.Selectable||manifest.Key.Contains(name,StringComparer.Ordinal))
                        throw new PlanBlockedException("unsupported_cell","A key/generated/unsupported/unchanged cell cannot be updated");
                    cells[Index(name)]=row.Source!.Cells[Index(name)];
                }
                work[row.Id]=new(pick,ChangeAction.Change,cells.ToImmutable(),pick.Columns.Order(StringComparer.Ordinal).ToImmutableArray(),[]);
            }
        }
        // FK checks on the actual reviewed target snapshot. No implicit cascade,
        // missing parents, or change of referenced values behind a user's back.
        if(incompleteDependencies&&work.Values.Any(w=>w.Action!=ChangeAction.Change||
            w.Columns.Any(c=>shapeB.Keys.Any(k=>k.Columns.Contains(c,StringComparer.Ordinal)))))
            throw new PlanBlockedException("incomplete_dependency_metadata","Inserts, deletes and key changes require complete dependency metadata; compare only or provide sufficient catalog visibility.");
        var related=new Dictionary<TableRef,TableShape>();
        async Task<TableShape> Related(TableRef t)
        {if(t==shapeB.Table)return shapeB;if(!related.TryGetValue(t,out var s)){s=await b.Inspect(t,token);related.Add(t,s);}return s;}
        foreach(var op in work.Values)
        {
            token.ThrowIfCancellationRequested();
            foreach(var fk in shapeB.ForeignKeys)
            {
                if(fk.Incoming)
                {
                    if(op.Action!=ChangeAction.Remove&&!(op.Action==ChangeAction.Change&&op.Columns.Any(c=>fk.Columns.Contains(c,StringComparer.Ordinal))))continue;
                    var child=await Related(fk.RelatedTable);
                    var values=fk.Columns.Select((name,i)=>(child.Columns.Single(c=>c.Name==fk.RelatedColumns[i]),op.Pick.Row.Target!.Cells[Index(name)])).ToArray();
                    if(values.All(x=>!x.Item2.IsNull)&&await b.Exists(child.Table,values,token))
                        throw new PlanBlockedException("dependent_rows","Referenced target row has dependent rows; review/delete dependent records first (no cascade or implicit updates)");
                }
                else
                {
                    if(op.Action==ChangeAction.Remove||op.Action==ChangeAction.Change&&!op.Columns.Any(c=>fk.Columns.Contains(c,StringComparer.Ordinal)))continue;
                    var parent=await Related(fk.RelatedTable);
                    var values=fk.Columns.Select((name,i)=>(parent.Columns.Single(c=>c.Name==fk.RelatedColumns[i]),op.NewCells[Index(name)])).ToArray();
                    if(values.All(x=>x.Item2.IsNull))continue;
                    if(values.Any(x=>x.Item2.IsNull))throw new PlanBlockedException("fk_null_mixed","Mixed NULL FK tuple requires MATCH semantics not yet proven");
                    if(await b.Exists(parent.Table,values,token))continue;
                    if(parent.Table==shapeB.Table)
                    {
                        var candidates=work.Values.Where(w=>w.Action==ChangeAction.Add&&fk.RelatedColumns.Select((name,i)=>w.NewCells[Index(name)]==values[i].Item2).All(x=>x)).ToArray();
                        if(candidates.Length==1){if(candidates[0].Pick.Row.Id!=op.Pick.Row.Id)op.Dependencies.Add(candidates[0].Pick.Row.Id);continue;}
                    }
                    throw new PlanBlockedException("missing_fk_parent","Foreign key parent absent from destination and selected same-table inserts; review parent plan first");
                }
            }
        }
        var pending=work.Values.OrderBy(w=>w.Action==ChangeAction.Add?0:w.Action==ChangeAction.Change?1:2).ThenBy(w=>w.Pick.Row.Id,StringComparer.Ordinal).ToList();
        var ordered=new List<Work>();var finished=new HashSet<string>(StringComparer.Ordinal);
        while(pending.Count!=0)
        {
            var next=pending.Find(w=>w.Dependencies.All(finished.Contains));
            if(next is null)throw new PlanBlockedException("fk_cycle","Selected data operations have an unproven dependency cycle");
            pending.Remove(next);ordered.Add(next);finished.Add(next.Pick.Row.Id);
        }
        var operations=ordered.Select(w=>RenderOperation(b,shapeB,w,manifest.Key)).ToImmutableArray();
        var cascadeWarning=DataApply.CascadeBlockReason(shapeB,operations);
        if(cascadeWarning is not null)warnings.Add(cascadeWarning);
        var relatedWarning=related.Values.Any(x=>!DataApply.RelatedShapeSafe(x))||
            shapeB.ForeignKeys.Any(f=>related.TryGetValue(f.RelatedTable,out var t)&&f.RelatedColumns.Any(n=>!t.Columns.Any(c=>c.Name==n&&c.Supported)));
        if(relatedWarning)warnings.Add("Related FK table visibility or execution safety is unproven (including row security); manual review only, and hidden rows or unselected effects may exist.");
        if(ordered.Any(w=>w.Action==ChangeAction.Add&&shapeB.Columns.Any(c=>c.Identity)))warnings.Add("Identity values explicitly retained; sequence/identity allocation after copy needs review. No automatic reseed.");
        if(ordered.Any(w=>w.Action==ChangeAction.Add&&shapeB.Columns.Any(c=>c.Generated)))warnings.Add("Generated/computed columns are not inserted; recompute/verify values afterwards.");
        var preview=new StringBuilder("-- DbCompare reviewed data preview; no execution by this application\n");
        if(cascadeWarning is not null)preview.AppendLine("-- WARNING: FK cascade/SET NULL/SET DEFAULT or unknown action may affect unselected rows. Manual review only; automatic apply blocked.");
        if(relatedWarning)preview.AppendLine("-- WARNING: Related FK visibility or execution safety is unproven. Hidden rows/effects may exist; manual review only.");
        if(incompleteDependencies)preview.AppendLine("-- WARNING: incomplete dependency metadata. Manual review only; DB Compare will not apply this plan.");
        if(source.Engine==Engine.SqlServer)
        {
            preview.AppendLine("SET XACT_ABORT ON;\nSET TRANSACTION ISOLATION LEVEL SERIALIZABLE;");
            preview.AppendLine("IF DB_NAME() <> "+SqlLiteral(manifest.TargetEndpoint.Database)+" THROW 50000, 'Review destination database', 1;");
            preview.AppendLine("BEGIN TRANSACTION;");
            foreach(var op in operations)
            {
                var identity=op.Action==ChangeAction.Add&&shapeB.Columns.Any(c=>c.Identity);
                if(identity)preview.AppendLine("SET IDENTITY_INSERT "+b.Name(shapeB.Table)+" ON;");
                preview.AppendLine(op.PreviewSql+";");
                preview.AppendLine("IF @@ROWCOUNT <> 1 THROW 50001, 'Expected exactly one affected row', 1;");
                if(identity)preview.AppendLine("SET IDENTITY_INSERT "+b.Name(shapeB.Table)+" OFF;");
            }
            preview.AppendLine("COMMIT;");
        }
        else
        {
            preview.AppendLine("BEGIN TRANSACTION ISOLATION LEVEL SERIALIZABLE;\nSET LOCAL standard_conforming_strings=on;\nSET LOCAL TIME ZONE 'UTC';\nSET LOCAL DateStyle TO 'ISO,YMD';");
            var targetLiteral=PgLiteral(manifest.TargetEndpoint.Database);var destinationTag="$dbcompare_target$";
            while(targetLiteral.Contains(destinationTag,StringComparison.Ordinal))destinationTag=destinationTag.Insert(destinationTag.Length-1,"x");
            preview.AppendLine("DO "+destinationTag+" BEGIN IF current_database() <> "+targetLiteral+" THEN RAISE EXCEPTION 'Review destination database'; END IF; END; "+destinationTag+";");
            foreach(var op in operations)
            {
                var tag="$dbcmp_"+ModelJson.Hash(op.RowId)[..16]+"$";
                while(op.PreviewSql.Contains(tag,StringComparison.Ordinal))tag=tag.Insert(tag.Length-1,"x");
                preview.AppendLine("DO "+tag+"\nDECLARE n bigint;\nBEGIN\n"+op.PreviewSql+";\nGET DIAGNOSTICS n = ROW_COUNT;\nIF n <> 1 THEN RAISE EXCEPTION 'Expected exactly one affected row'; END IF;\nEND;\n"+tag+";");
            }
            preview.AppendLine("COMMIT;");
        }
        if(Encoding.UTF8.GetByteCount(preview.ToString())>64L*1024*1024)throw new PlanBlockedException("preview_size_limit","Literal SQL preview exceeds 64 MiB; review smaller batches");
        return new(source.Engine,a.Identity,b.Identity,shapeB.Table,manifest.Id,manifest.SourceDataFingerprint,manifest.TargetDataFingerprint,
            manifest.Source.Fingerprint,manifest.Target.Fingerprint,manifest.SpoolSha256,selectedIds,operations,warnings.ToImmutable(),allowDestructive,allowIdentity,preview.ToString());
    }
    private static string SqlLiteral(string value)=>"N'"+value.Replace("'","''")+"'";
    private static string PgLiteral(string value)=>"'"+value.Replace("'","''")+"'";
    private static string CastType(Engine engine,DataColumn c)=>engine==Engine.SqlServer&&c.NativeType is "rowversion" or "timestamp"?"varbinary(8)":c.NativeType;
    private static string Literal(Engine engine,DataColumn col,Cell value)
    {
        var type=CastType(engine,col);
        if(value.IsNull)return "CAST(NULL AS "+type+")";
        var text=value.Value!;
        if(value.Kind==DataKind.Binary)
        {
            var hex=Convert.ToHexString(Convert.FromBase64String(text));
            return "CAST("+(engine==Engine.SqlServer?"0x"+hex:"decode("+PgLiteral(hex)+",'hex')")+" AS "+type+")";
        }
        if(value.Kind==DataKind.Boolean)return engine==Engine.SqlServer?(text=="true"?"CAST(1 AS bit)":"CAST(0 AS bit)"):(text=="true"?"TRUE":"FALSE");
        if(engine==Engine.SqlServer&&value.Kind==DataKind.Text)
        {
            // Conversion from UTF-16LE bytes preserves quotes, trailing spaces,
            // supplementary characters and embedded NUL without interpolation.
            return "CAST(CONVERT(nvarchar(max),0x"+Convert.ToHexString(Encoding.Unicode.GetBytes(text))+") AS "+type+")";
        }
        return "CAST("+(engine==Engine.SqlServer?SqlLiteral(text):PgLiteral(text))+" AS "+type+")";
    }
    private static DataOperation RenderOperation(DataSession provider,TableShape shape,Work work,ImmutableArray<string> key)
    {
        var row=work.Pick.Row;var action=work.Action;var bound=ImmutableArray.CreateBuilder<BoundValue>();
        int Index(string name)=>shape.Columns.FindIndex(c=>c.Name==name);
        var columns=shape.Columns.ToDictionary(c=>c.Name,StringComparer.Ordinal);
        string Render(bool preview)
        {
            var n=0;
            string Arg(DataColumn c,Cell value)
            {
                var name="p"+n++;
                if(preview)return Literal(provider.Engine,c,value);
                bound.Add(new(name,c.Name,value.Kind,CastType(provider.Engine,c),value.Value));
                return "CAST(@"+name+" AS "+CastType(provider.Engine,c)+")";
            }
            var table=provider.Name(shape.Table);
            if(action==ChangeAction.Add)
            {
                var names=work.Columns.Select(provider.Q);var values=work.Columns.Select(name=>Arg(columns[name],work.NewCells[Index(name)])).ToArray();
                var identity=shape.Columns.Any(c=>c.Identity);
                // Recheck semantic key absence at execution too, including user
                // mappings without a persistent unique constraint. Row count 0
                // is a conflict, not an invitation to overwrite.
                var absent=string.Join(" AND ",key.Select(name=>provider.Q(name)+"="+Arg(columns[name],work.NewCells[Index(name)])));
                return "INSERT INTO "+table+" ("+string.Join(",",names)+")"+
                    (provider.Engine==Engine.PostgreSql&&identity?" OVERRIDING SYSTEM VALUE":"")+" SELECT "+string.Join(",",values)+" WHERE NOT EXISTS (SELECT 1 FROM "+table+" WHERE "+absent+")";
            }
            var set=action==ChangeAction.Change?"UPDATE "+table+" SET "+string.Join(",",work.Columns.Select(name=>provider.Q(name)+"="+Arg(columns[name],work.NewCells[Index(name)]))):"DELETE FROM "+table;
            var expected=row.Target!.Cells;
            var predicates=new List<string>();
            // Use all compared original values, including the key, as optimistic
            // preconditions. Binary/text comparisons are exact, not collation guesses.
            foreach(var col in shape.Columns)
            {
                var q=provider.Q(col.Name);var old=expected[Index(col.Name)];var p=Arg(col,old);
                if(provider.Engine==Engine.PostgreSql)
                {
                    if(col.Kind is DataKind.Text or DataKind.Json)predicates.Add("convert_to("+q+"::text,'UTF8') IS NOT DISTINCT FROM convert_to(("+p+")::text,'UTF8')");
                    else predicates.Add(q+" IS NOT DISTINCT FROM "+p);
                }
                else
                {
                    if(col.Kind==DataKind.Text)
                    {
                        var qbin="CONVERT(varbinary(max),CONVERT(nvarchar(max),"+q+"))";var pbin="CONVERT(varbinary(max),CONVERT(nvarchar(max),"+p+"))";
                        predicates.Add("(("+qbin+"="+pbin+" AND DATALENGTH("+qbin+")=DATALENGTH("+pbin+")) OR ("+q+" IS NULL AND "+p+" IS NULL))");
                    }
                    else if(col.Kind==DataKind.Binary)predicates.Add("(("+q+"="+p+" AND DATALENGTH("+q+")=DATALENGTH("+p+")) OR ("+q+" IS NULL AND "+p+" IS NULL))");
                    else predicates.Add("("+q+"="+p+" OR ("+q+" IS NULL AND "+p+" IS NULL))");
                }
            }
            // Recheck inbound dependencies in the actual preview predicate as
            // well: a child inserted after planning must not be cascaded away.
            foreach(var fk in shape.ForeignKeys.Where(f=>f.Incoming&&(action==ChangeAction.Remove||work.Columns.Any(c=>f.Columns.Contains(c,StringComparer.Ordinal)))))
            {
                var condition=string.Join(" AND ",fk.Columns.Select((name,i)=>provider.Q(fk.RelatedColumns[i])+"="+Arg(columns[name],expected[Index(name)])));
                predicates.Add("NOT EXISTS (SELECT 1 FROM "+provider.Name(fk.RelatedTable)+" WHERE "+condition+")");
            }
            return set+" WHERE "+string.Join(" AND ",predicates);
        }
        var template=Render(false);var previewSql=Render(true);
        var risks=ImmutableArray.CreateBuilder<Risk>();risks.Add(Risk.Locking);if(action==ChangeAction.Remove)risks.Add(Risk.PossibleDataLoss);if(work.Dependencies.Count!=0||shape.ForeignKeys.Length!=0)risks.Add(Risk.Dependency);
        return new(row.Id,action,action==ChangeAction.Change?work.Columns.Select(c=>DataRules.ColumnId(row.Id,c)).ToImmutableArray():[],template,bound.ToImmutable(),previewSql,1,risks.ToImmutable());
    }
}
