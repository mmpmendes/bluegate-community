using System.Collections.Immutable;
using DbCompare.Core;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;

namespace DbCompare.PostgreSql;
public sealed partial class PostgreSqlAdapter
{
    internal sealed record AdditionalDefaultDraft(ComparisonReport Report,SelectionRequest Selection,AdditionalDefaultTable Source,AdditionalDefaultTable Target,
        bool Required,ImmutableArray<string> Commands,CatalogSnapshot ExpectedTarget,S.RowWitness OldRows,S.RowWitness ExpectedRows,string OwnerRowsDigest,string Digest)
    {
        internal ObjectKey Table=>Target.Scope.Table;
        internal string Owner=>Target.Scope.Environment.Owner;
        internal bool CanApply=>false;
        internal bool After(CatalogSnapshot catalog,AdditionalDefaultTable after,AdditionalDefaultRows rows)=>AfterFailure(catalog,after,rows) is null;
        // Fixed categories only: no literals, rows, endpoints or raw catalog
        // values are emitted when a native postcondition rejects the ADD.
        internal string? AfterFailure(CatalogSnapshot catalog,AdditionalDefaultTable after,AdditionalDefaultRows rows)
        {
            if(catalog.Fingerprint!=ExpectedTarget.Fingerprint)return "catalog";
            if(!ValidAdditionalAppendScope(after.Scope)||
                !SameAdditionalAppendScope(Target.Scope,after.Scope with{Columns=after.Scope.Columns.Take(Target.Columns.Length).ToImmutableArray()}))return "physical";
            if(after.Raw!=Target.Raw)return "raw";
            if(after.Logical!=Target.Logical||after.Permissions!=Target.Permissions)return "logical_permissions";
            if(after.Columns.Length!=Source.Columns.Length||
                !after.Columns.Take(Target.Columns.Length).Select(DefaultColumnDigest).SequenceEqual(Target.Columns.Select(DefaultColumnDigest)))return "prefix";
            if(!after.Columns.Select(DefaultLogical).SequenceEqual(Source.Columns.Select(DefaultLogical)))return "default_declaration";
            foreach(var c in after.Columns.Skip(Target.Columns.Length))
                if(c.Current is null||c.BinaryHex is null||!c.Missing.Present||c.Missing.BinaryHex!=c.BinaryHex)return "historical_missing";
            if(rows.Witness!=ExpectedRows||S.Capture(AdditionalAppendProjection(Target.Scope),
                rows.Values.Select(row=>row.Take(Target.Columns.Length).ToImmutableArray()))!=OldRows)return "rows";
            return null;
        }
    }
    private static string DefaultColumnDigest(DefaultColumn c)=>ModelJson.Hash(ModelJson.Serialize(c));
    private static (ObjectKey,int,bool,PostgreSqlBroadAppendType.Observation,string?,string?) DefaultLogical(DefaultColumn c)=>
        (c.Column.Key,c.Column.Ordinal,c.Column.Nullable,c.Column.Native,c.Current?.DeparsedExpression,c.BinaryHex);
    internal static AdditionalDefaultDraft? BindAdditionalDefaultDraft(ComparisonReport report,SelectionRequest selection,
        AdditionalDefaultTable source,AdditionalDefaultTable target,AdditionalDefaultRows rows,bool required)
    {
        try
        {
            var a=source.Scope;var b=target.Scope;
            if(report.Engine!=Engine.PostgreSql||report.SourceEndpoint!=a.Endpoint||report.TargetEndpoint!=b.Endpoint||a.Endpoint==b.Endpoint||
                selection.SourceEndpoint!=a.Endpoint||selection.TargetEndpoint!=b.Endpoint||selection.SourceFingerprint!=report.SourceFingerprint||
                selection.TargetFingerprint!=report.TargetFingerprint||selection.AllowDestructive||selection.IncludeDependencies||
                selection.ObjectIds.Length is <1 or >64||selection.ObjectIds.Distinct(StringComparer.Ordinal).Count()!=selection.ObjectIds.Length||
                !ValidAdditionalAppendScope(a)||!ValidAdditionalAppendScope(b)||a.Table!=b.Table||a.Environment.Owner!=b.Environment.Owner||
                !DistinctIdentityDatabases(a.Environment.Database,b.Environment.Database)||source.Logical!=target.Logical||source.Permissions!=target.Permissions||
                (a.Toast is null)!=(b.Toast is null)||b.Columns.Length is <2 or >64||a.Columns.Length!=b.Columns.Length+selection.ObjectIds.Length||
                source.Columns.Length!=a.Columns.Length||target.Columns.Length!=b.Columns.Length||
                !source.Columns.Take(target.Columns.Length).Select(DefaultLogical).SequenceEqual(target.Columns.Select(DefaultLogical)))return null;
            var suffix=source.Columns.Skip(target.Columns.Length).ToArray();var selected=selection.ObjectIds.ToHashSet(StringComparer.Ordinal);
            if(!selected.SetEquals(suffix.Select(c=>c.Column.Key.Id))||suffix.Any(c=>c.Column.Extra is null||c.Column.Nullable==required||
                c.Current is null||c.Sql is null||c.BinaryHex is null||
                PostgreSqlAdditionalDefaultLiteral.Bind(c.Column.Native,c.Current) is not {} proof||proof.Value.Sql!=c.Sql||proof.Value.BinaryHex!=c.BinaryHex))return null;
            var left=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var right=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            if(target.Columns.Any(c=>!left.TryGetValue(c.Column.Key.Id,out var l)||!right.TryGetValue(c.Column.Key.Id,out var r)||ModelJson.Serialize(l)!=ModelJson.Serialize(r)))return null;
            var differences=report.Differences.Where(d=>selected.Contains(d.Id)).ToArray();
            if(differences.Length!=selected.Count||differences.Any(d=>d.Action!=ChangeAction.Add||d.TargetDefinition is not null||right.ContainsKey(d.Id)||
                !left.TryGetValue(d.Id,out var obj)||d.SourceDefinition!=obj.Definition||d.Key!=obj.Key||d.Risks.Contains(Risk.PossibleDataLoss)))return null;
            var old=S.Capture(AdditionalAppendProjection(b),rows.Values);
            if(old!=rows.Witness||rows.Digest!=ModelJson.Hash(ModelJson.Serialize(new{target.Digest,witness=old})))return null;
            var literals=suffix.Select(c=>NativeScalarValue.NativeBytes(Convert.FromHexString(c.BinaryHex!).ToImmutableArray())).ToImmutableArray();
            var expectedRows=S.Capture(AdditionalAppendProjection(a),rows.Values.Select(row=>row.AddRange(literals)));
            var commands=suffix.Select(c=>"ALTER TABLE "+Name(b.Table)+" ADD COLUMN "+Q(c.Column.Key.Name)+" "+c.Column.Sql+" DEFAULT "+c.Sql+(required?" NOT NULL;":" NULL;")).ToImmutableArray();
            var remove=target.Columns.Where(c=>c.Column.Common?.Type.Kind==NativeScalarKind.Uuid).SelectMany(c=>new[]{
                StandaloneUuidIndexTargetEvidence(c.Column.Key),StandaloneNullableUuidIndexTargetEvidence(c.Column.Key)}).ToHashSet(StringComparer.Ordinal);
            var expected=CatalogSnapshot.Create(Engine.PostgreSql,report.Target.Objects.Concat(suffix.Select(c=>left[c.Column.Key.Id])),
                report.Target.CoverageLimits.Where(c=>!remove.Contains(c)));
            var digest=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_additional_default_draft_v1",report.SourceFingerprint,report.TargetFingerprint,selection,
                Source=source.Digest,Target=target.Digest,required,commands,Expected=expected.Fingerprint,Old=old,ExpectedRows=expectedRows,rows.Digest}));
            return new(report,selection,source,target,required,commands,expected,old,expectedRows,rows.Digest,digest);
        }
        catch(Exception e) when(e is ArgumentException or InvalidOperationException or KeyNotFoundException or PlanBlockedException or System.Text.Json.JsonException){return null;}
    }
}
