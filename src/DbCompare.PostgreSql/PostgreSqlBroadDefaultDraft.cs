using System.Collections.Immutable;
using System.Buffers.Binary;
using System.Globalization;
using DbCompare.Core;
using E=DbCompare.PostgreSql.PostgreSqlBroadDefaultEffect;
using L=DbCompare.PostgreSql.PostgreSqlBroadDefaultLiteral;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal sealed record BroadDefaultDraft(ComparisonReport Report,SelectionRequest Selection,BroadDefaultNativeTable Source,BroadDefaultNativeTable Target,
        E.Rule? Append,E.FutureRule? Future,ImmutableArray<string> Commands,CatalogSnapshot ExpectedTarget,string Digest)
    {
        internal bool CanApply=>false;
        internal ObjectKey Table=>Target.Scope.Table;
        internal string Owner=>Target.Scope.Environment.Owner;
        internal bool CreatesToast=>Append is not null&&Target.Scope.Toast is null&&Source.Scope.Toast is not null;
        internal int? FutureOrdinal=>Future is null?null:Target.Scope.Columns.Single(c=>c.Key==Future.Column).Ordinal;
        internal bool RequiresExistingRowsConfirmation=>Append?.RequiresExistingRowsConfirmation==true;
        internal bool After(CatalogSnapshot source,CatalogSnapshot target,BroadDefaultNativeTable observedSource,BroadDefaultNativeTable after,E.Rows rows)
        {
            if(source.Fingerprint!=Report.SourceFingerprint||target.Fingerprint!=ExpectedTarget.Fingerprint||!SameBroadDefaultNative(Source,observedSource)||
                after.Scope.Environment!=Target.Scope.Environment||after.Scope.Endpoint!=Target.Scope.Endpoint||after.Scope.Table!=Target.Scope.Table||
                after.Scope.RelationOid!=Target.Scope.RelationOid||after.Scope.FileNode!=Target.Scope.FileNode||after.Scope.RowTypeOid!=Target.Scope.RowTypeOid||
                after.Scope.ArrayTypeOid!=Target.Scope.ArrayTypeOid||(CreatesToast?after.Scope.Toast is null:after.Scope.Toast!=Target.Scope.Toast))return false;
            return Append is {} append?E.MatchesAfter(append,observedSource.Effect,after.Effect,rows):
                Future is {} future&&E.FutureAfter(future,observedSource.Effect,after.Effect,rows);
        }
    }
    private static bool SameBroadDefaultNative(BroadDefaultNativeTable a,BroadDefaultNativeTable b)=>SameBroadAppendScope(a.Scope,b.Scope)&&
        ModelJson.Hash(ModelJson.Serialize(a.Effect))==ModelJson.Hash(ModelJson.Serialize(b.Effect))&&
        ModelJson.Hash(ModelJson.Serialize(a.Defaults))==ModelJson.Hash(ModelJson.Serialize(b.Defaults));

    // A numeric literal parsed as int4 then cast to int2/int8 may store a
    // coercion instead of the source's native singleton CONST. Render only
    // these two proven fixed-width integer ADD defaults directly from the
    // independently bound wire bytes as a typed unknown string. Retain the
    // existing literal proof and all other admitted command forms.
    internal static string BroadDefaultAppendLiteralSql(L.Literal value)
    {
        if(value.Type.Kind is not(NativeScalarKind.SmallInt or NativeScalarKind.BigInt))return value.Sql;
        var wire=Convert.FromHexString(value.BinaryHex);var small=value.Type.Kind==NativeScalarKind.SmallInt;
        long n=small&&wire.Length==2?BinaryPrimitives.ReadInt16BigEndian(wire):!small&&wire.Length==8?BinaryPrimitives.ReadInt64BigEndian(wire):throw new ArgumentException("Invalid integer wire width.");
        return "'"+n.ToString(CultureInfo.InvariantCulture)+"'::pg_catalog."+(small?"int2":"int8");
    }

    internal static BroadDefaultDraft? BindBroadDefaultDraft(ComparisonReport report,SelectionRequest selection,E.Operation operation,
        BroadDefaultNativeTable source,BroadDefaultNativeTable target,E.Rows targetRows)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||report.Source.Engine!=Engine.PostgreSql||report.Target.Engine!=Engine.PostgreSql||
               report.SourceEndpoint!=source.Scope.Endpoint||report.TargetEndpoint!=target.Scope.Endpoint||source.Scope.Endpoint==target.Scope.Endpoint||
               selection.SourceEndpoint!=source.Scope.Endpoint||selection.TargetEndpoint!=target.Scope.Endpoint||selection.SourceFingerprint!=report.SourceFingerprint||
               selection.TargetFingerprint!=report.TargetFingerprint||selection.AllowDestructive||selection.IncludeDependencies||selection.ObjectIds.Length is <1 or >64||
               selection.ObjectIds.Distinct(StringComparer.Ordinal).Count()!=selection.ObjectIds.Length||source.Scope.Table!=target.Scope.Table||
               !DistinctIdentityDatabases(source.Scope.Environment.Database,target.Scope.Environment.Database))return null;
            var table=source.Scope.Table;var left=report.Source.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);var right=report.Target.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
            var selected=selection.ObjectIds.ToHashSet(StringComparer.Ordinal);var actual=report.Differences.Where(d=>selected.Contains(d.Id)).ToArray();
            if(actual.Length!=selected.Count||actual.Any(d=>d.Key.Kind!=ObjectKind.Column||d.Key.Schema!=table.Schema||d.Key.Parent!=table.Name||
               d.SourceDefinition!=left[d.Id].Definition||d.Risks.Contains(Risk.PossibleDataLoss)))return null;
            E.Rule? append=null;E.FutureRule? future=null;ImmutableArray<string> commands;CatalogSnapshot expected;
            // Coverage is derived from the exact independently observed
            // selected table; other objects are unchanged, never cloned from source.
            var remove=new HashSet<string>(StringComparer.Ordinal);var add=new HashSet<string>(StringComparer.Ordinal);
            if(operation is E.Operation.AddRequiredDefault or E.Operation.AddNullableDefault)
            {
                var suffix=source.Scope.Columns.Skip(target.Scope.Columns.Length).Select(c=>c.Key).ToImmutableArray();
                if(!selected.SetEquals(suffix.Select(c=>c.Id))||actual.Any(d=>d.Action!=ChangeAction.Add||right.ContainsKey(d.Id)||d.TargetDefinition is not null))return null;
                append=E.DescribeAppend(operation,source.Effect,target.Effect,suffix,targetRows);if(append is null)return null;
                // Signed int4 remains distinct; mixed int4 proof markers can
                // be qualified separately. First broad cohort has only non-int4 suffix.
                if(append.AddedColumns.Any(c=>c.Value.Type.Kind==NativeScalarKind.Int))return null;
                commands=append.AddedColumns.Select(c=>"ALTER TABLE "+Name(table)+" ADD COLUMN "+Q(c.Key.Name)+" "+
                    source.Scope.Columns[c.Ordinal-1].Declaration.Sql+" DEFAULT "+BroadDefaultAppendLiteralSql(c.Value)+(c.Nullable?" NULL;":" NOT NULL;")).ToImmutableArray();
                var toast=source.Scope.Toast is not null||target.Scope.Toast is not null;
                foreach(var c in source.Effect.Columns)
                {
                    if(NativeScalarContract.IsInteger(c.Scalar.Type.Kind))
                    {
                        var marker=IndependentDefaultColumnEvidence(c.Scalar.Key);
                        if(toast)remove.Add(marker);else if(!report.Target.CoverageLimits.Contains(marker,StringComparer.Ordinal)&&report.Source.CoverageLimits.Contains(marker,StringComparer.Ordinal))add.Add(marker);
                    }
                    if(c.Scalar.Type.Kind==NativeScalarKind.Uuid)
                    {remove.Add(StandaloneUuidIndexTargetEvidence(c.Scalar.Key));remove.Add(StandaloneNullableUuidIndexTargetEvidence(c.Scalar.Key));}
                }
                if(target.Scope.Columns.Length==1)
                {
                    var c=target.Scope.Columns[0];remove.Add(SingleTableSchemaEvidence(table.Schema,table.Name,c.Key.Name,"_"+table.Name));
                    var date=DateDefaultIdentityEvidence(c.Key,target.Scope.RelationOid,target.Scope.Environment.NamespaceOid,target.Scope.FileNode,target.Scope.RowTypeOid,target.Scope.ArrayTypeOid,1,170012,
                        ["pg_attver="+c.AttributeVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
                    if(date is not null)remove.Add(date);
                }
                expected=CatalogSnapshot.Create(Engine.PostgreSql,report.Target.Objects.Concat(suffix.Select(c=>left[c.Id])),report.Target.CoverageLimits.Where(e=>!remove.Contains(e)).Concat(add));
            }
            else if(operation==E.Operation.SetFutureDefault)
            {
                // One existing ordinary column; no single-column physical
                // date marker or legacy signed integer DEFAULT path.
                if(actual.Length!=1||actual[0].Action!=ChangeAction.Change||target.Scope.Columns.Length<2||actual[0].TargetDefinition!=right[actual[0].Id].Definition||
                    (source.Scope.Toast is null)!=(target.Scope.Toast is null))return null;
                var key=actual[0].Key;future=E.DescribeFuture(source.Effect,target.Effect,key,targetRows);
                if(future is null||future.FutureDefault.Type.Kind==NativeScalarKind.Int)return null;
                var a=Parse<ColumnDef>(left[key.Id].Definition);var b=Parse<ColumnDef>(right[key.Id].Definition);
                if(a with{Default=b.Default}!=b)return null;
                commands=["ALTER TABLE "+Name(table)+" ALTER COLUMN "+Q(key.Name)+" SET DEFAULT "+future.FutureDefault.Sql+";"];
                foreach(var c in target.Effect.Columns.Where(c=>c.Scalar.Type.Kind==NativeScalarKind.Uuid))
                {remove.Add(StandaloneUuidIndexTargetEvidence(c.Scalar.Key));remove.Add(StandaloneNullableUuidIndexTargetEvidence(c.Scalar.Key));}
                expected=CatalogSnapshot.Create(Engine.PostgreSql,report.Target.Objects.Select(o=>o.Id==key.Id?left[key.Id]:o),report.Target.CoverageLimits.Where(e=>!remove.Contains(e)));
            }
            else return null;
            var digest=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_broad_default_native_draft_v1",report.SourceFingerprint,report.TargetFingerprint,Expected=expected.Fingerprint,
                selection,Append=append?.Digest,Future=future?.Digest,commands,SourceScope=source.Scope,TargetScope=target.Scope}));
            return new(report,selection,source,target,append,future,commands,expected,digest);
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or PlanBlockedException){return null;}
    }
}
