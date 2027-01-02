using System.Collections.Immutable;
using DbCompare.Core;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Explicit, closed, newly-added nullable-column alternative. Public
    // HistoricalDefaultIntent remains the outer selection contract; this
    // native lab requires the exact reserved string and never infers it.
    internal const string PreserveNewNullableHistoryIntent=HistoricalDefaultIntents.PreserveNewNullableRowsAsNull;
    internal static bool PreserveNewNullableHistoryNativeQualified=>false;
    internal sealed record PreserveHistoryDefaultCell(ObjectKey Key,int Ordinal,string LiteralSql,string BinaryHex,string AddSql,string SetSql);
    internal sealed record PreserveHistoryDefaultDraft(string Intent,AdditionalDefaultTable Source,AdditionalDefaultTable Target,
        ImmutableArray<PreserveHistoryDefaultCell> Cells,CatalogSnapshot Intermediate,CatalogSnapshot ExpectedTarget,S.RowWitness OldRows,S.RowWitness ExpectedRows,string Digest)
    {
        internal bool CanApply=>false;
        internal bool IntermediateMatches(CatalogSnapshot catalog,AdditionalDefaultTable intermediate,AdditionalDefaultRows rows)=>
            catalog.Fingerprint==Intermediate.Fingerprint&&MatchesNative(intermediate,rows,false);
        internal bool After(CatalogSnapshot catalog,AdditionalDefaultTable after,AdditionalDefaultRows rows)=>
            catalog.Fingerprint==ExpectedTarget.Fingerprint&&MatchesNative(after,rows,true);
        private bool MatchesNative(AdditionalDefaultTable actual,AdditionalDefaultRows rows,bool withDefaults)
        {
            try
            {
                if(Intent!=PreserveNewNullableHistoryIntent||!ValidAdditionalAppendScope(actual.Scope)||actual.Scope.Columns.Length!=Source.Scope.Columns.Length||
                    actual.Columns.Length!=actual.Scope.Columns.Length||!actual.Columns.Select(c=>c.Column).SequenceEqual(actual.Scope.Columns)||
                    !SameAdditionalAppendScope(Target.Scope,actual.Scope with{Columns=actual.Scope.Columns.Take(Target.Scope.Columns.Length).ToImmutableArray()})||
                    actual.Raw!=Target.Raw||actual.Logical!=Target.Logical||actual.Permissions!=Target.Permissions||
                    !actual.Columns.Take(Target.Columns.Length).Select(DefaultColumnDigest).SequenceEqual(Target.Columns.Select(DefaultColumnDigest)))return false;
                var appended=actual.Columns.Skip(Target.Columns.Length).ToArray();var desired=Source.Columns.Skip(Target.Columns.Length).ToArray();
                if(!appended.Zip(desired).All(p=>ValidMixedDefaultColumn(p.First)&&p.First.Column.Nullable&&!p.First.Missing.Present&&p.First.Missing.BinaryHex is null&&
                    p.First.Column.Key==p.Second.Column.Key&&p.First.Column.Ordinal==p.Second.Column.Ordinal&&p.First.Column.Native==p.Second.Column.Native&&
                    (withDefaults?DefaultLogical(p.First)==DefaultLogical(p.Second):p.First.Current is null&&p.First.Sql is null&&p.First.BinaryHex is null)))return false;
                var witness=S.Capture(AdditionalAppendProjection(actual.Scope),rows.Values);
                return witness==rows.Witness&&witness==ExpectedRows&&rows.Digest==ModelJson.Hash(ModelJson.Serialize(new{actual.Digest,witness}))&&
                    S.Capture(AdditionalAppendProjection(Target.Scope),rows.Values.Select(r=>r.Take(Target.Scope.Columns.Length).ToImmutableArray()))==OldRows&&
                    rows.Values.All(r=>r.Skip(Target.Columns.Length).All(v=>v.Kind==NativeScalarValueKind.Null));
            }
            catch(Exception e) when(e is ArgumentException or InvalidOperationException or PlanBlockedException){return false;}
        }
    }
    internal static PreserveHistoryDefaultDraft? BindPreserveHistoryDefaultDraft(ComparisonReport report,SelectionRequest selection,string intent,
        AdditionalDefaultTable source,AdditionalDefaultTable target,AdditionalDefaultRows rows)
    {
        try
        {
            if(intent!=PreserveNewNullableHistoryIntent||selection.HistoricalDefaultIntent!=intent)return null;
            var a=source.Scope;var b=target.Scope;
            if(report.Engine!=Engine.PostgreSql||report.Source.Engine!=Engine.PostgreSql||report.Target.Engine!=Engine.PostgreSql||report.SourceEndpoint!=a.Endpoint||report.TargetEndpoint!=b.Endpoint||a.Endpoint==b.Endpoint||
                selection.SourceEndpoint!=a.Endpoint||selection.TargetEndpoint!=b.Endpoint||selection.SourceFingerprint!=report.SourceFingerprint||selection.TargetFingerprint!=report.TargetFingerprint||selection.AllowDestructive||selection.IncludeDependencies||
                selection.ObjectIds.Length is <1 or >64||selection.ObjectIds.Distinct(StringComparer.Ordinal).Count()!=selection.ObjectIds.Length||
                !ValidAdditionalAppendScope(a)||!ValidAdditionalAppendScope(b)||a.Table!=b.Table||a.Environment.Owner!=b.Environment.Owner||!DistinctIdentityDatabases(a.Environment.Database,b.Environment.Database)||
                !new[]{source.Logical,target.Logical,source.Permissions,target.Permissions,source.Raw,target.Raw,source.Digest,target.Digest}.All(NativeScalarContract.IsDigest)||
                source.Logical!=target.Logical||source.Permissions!=target.Permissions||(a.Toast is null)!=(b.Toast is null)||b.Columns.Length is <2 or >64||a.Columns.Length!=b.Columns.Length+selection.ObjectIds.Length||
                source.Columns.Length!=a.Columns.Length||target.Columns.Length!=b.Columns.Length||!source.Columns.Select(c=>c.Column).SequenceEqual(a.Columns)||!target.Columns.Select(c=>c.Column).SequenceEqual(b.Columns)||
                !source.Columns.Take(target.Columns.Length).Select(DefaultLogical).SequenceEqual(target.Columns.Select(DefaultLogical))||
                !source.Columns.All(ValidMixedDefaultColumn)||!target.Columns.All(ValidMixedDefaultColumn))return null;
            var tail=source.Columns.Skip(target.Columns.Length).ToArray();var selected=selection.ObjectIds.ToHashSet(StringComparer.Ordinal);
            if(!selected.SetEquals(tail.Select(c=>c.Column.Key.Id))||tail.Any(c=>!c.Column.Nullable||c.Current is null||c.Sql is null||c.BinaryHex is null))return null;
            var left=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var right=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            bool ExactColumns(AdditionalDefaultTable table,Dictionary<string,CatalogObject> objects)=>table.Columns.All(c=>
                objects.TryGetValue(c.Column.Key.Id,out var o)&&o.Supported&&o.Dependencies.SequenceEqual([table.Scope.Table.Id])&&
                Parse<ColumnDef>(o.Definition)==new ColumnDef(c.Column.Ordinal,c.Column.Canonical,"pg_catalog",!c.Column.Nullable,c.Current?.DeparsedExpression,"","",null,null,false,
                    c.Column.Native.Native.Storage,c.Column.Native.Native.Storage,"",-1,null,true,0));
            if(!left.TryGetValue(b.Table.Id,out var lt)||!right.TryGetValue(b.Table.Id,out var rt)||!lt.Supported||ModelJson.Serialize(lt)!=ModelJson.Serialize(rt)||
                left.Values.Count(o=>o.Key.Schema==a.Table.Schema&&o.Key.Parent==a.Table.Name)!=source.Columns.Length||right.Values.Count(o=>o.Key.Schema==b.Table.Schema&&o.Key.Parent==b.Table.Name)!=target.Columns.Length||
                !ExactColumns(source,left)||!ExactColumns(target,right)||target.Columns.Any(c=>ModelJson.Serialize(left[c.Column.Key.Id])!=ModelJson.Serialize(right[c.Column.Key.Id])))return null;
            var differences=report.Differences.Where(d=>selected.Contains(d.Id)).ToArray();
            if(differences.Length!=selected.Count||differences.Any(d=>d.Action!=ChangeAction.Add||d.TargetDefinition is not null||right.ContainsKey(d.Id)||
                !left.TryGetValue(d.Id,out var o)||d.SourceDefinition!=o.Definition||d.Key!=o.Key||!d.Dependencies.SequenceEqual([b.Table.Id])||d.Risks.Contains(Risk.PossibleDataLoss)))return null;
            var witness=S.Capture(AdditionalAppendProjection(b),rows.Values);
            if(witness!=rows.Witness||rows.Digest!=ModelJson.Hash(ModelJson.Serialize(new{target.Digest,witness})))return null;
            var cells=tail.Select(c=>new PreserveHistoryDefaultCell(c.Column.Key,c.Column.Ordinal,c.Sql!,c.BinaryHex!,
                "ALTER TABLE "+Name(b.Table)+" ADD COLUMN "+Q(c.Column.Key.Name)+" "+c.Column.Sql+" NULL;",
                "ALTER TABLE "+Name(b.Table)+" ALTER COLUMN "+Q(c.Column.Key.Name)+" SET DEFAULT "+MixedDefaultSql(c)+";")).ToImmutableArray();
            var emptyTail=Enumerable.Repeat(NativeScalarValue.Null,cells.Length).ToImmutableArray();
            var expectedRows=S.Capture(AdditionalAppendProjection(a),rows.Values.Select(r=>r.AddRange(emptyTail)));
            var objects=report.Target.Objects.Concat(tail.Select(c=>left[c.Column.Key.Id])).ToImmutableArray();
            var final=ProjectOrderedDefaultCoverage(report,source,target,objects);if(final is null)return null;
            var proofs=tail.Where(c=>c.Column.Common?.Type.Kind==NativeScalarKind.Int).Select(c=>DefaultEvidence(c.Column.Key,c.Current!.DeparsedExpression)).Where(x=>x is not null).ToHashSet(StringComparer.Ordinal);
            var intermediateObjects=objects.Select(o=>selected.Contains(o.Id)?o with{Definition=ModelJson.Serialize(Parse<ColumnDef>(o.Definition) with{Default=null})}:o);
            var intermediate=CatalogSnapshot.Create(Engine.PostgreSql,intermediateObjects,final.CoverageLimits.Where(m=>!proofs.Contains(m)));
            var digest=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_preserve_history_default_native_plan_v1",Intent=intent,report.SourceFingerprint,report.TargetFingerprint,selection,
                Source=source.Digest,Target=target.Digest,cells,Intermediate=intermediate.Fingerprint,Expected=final.Fingerprint,Old=witness,ExpectedRows=expectedRows,rows.Digest}));
            return new(intent,source,target,cells,intermediate,final,witness,expectedRows,digest);
        }
        catch(Exception e) when(e is ArgumentException or InvalidOperationException or KeyNotFoundException or PlanBlockedException or System.Text.Json.JsonException){return null;}
    }
}
