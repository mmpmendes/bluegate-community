using System.Collections.Immutable;
using System.Buffers.Binary;
using System.Globalization;
using DbCompare.Core;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;
using X=DbCompare.PostgreSql.PostgreSqlAdditionalDefaultLiteral;
using L=DbCompare.PostgreSql.PostgreSqlBroadDefaultLiteral;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Closed composition proof only. No planner/dispatch integration. The
    // exact coverage projection and actual mixed native/Web qualification
    // must be independent before this can become an executable contract.
    internal static bool MixedAdditionalDefaultNativeQualified=>false;
    internal sealed record MixedAppendCell(ObjectKey Key,int Ordinal,bool Nullable,string? LiteralSql,string? BinaryHex,string Command)
    {
        internal bool HasDefault=>LiteralSql is not null;
        internal NativeScalarValue ExpectedValue=>HasDefault?NativeScalarValue.NativeBytes(Convert.FromHexString(BinaryHex!).ToImmutableArray()):NativeScalarValue.Null;
    }
    internal sealed record MixedAdditionalDefaultDraft(AdditionalDefaultTable Source,AdditionalDefaultTable Target,ImmutableArray<MixedAppendCell> Cells,
        ImmutableArray<CatalogObject> ExpectedObjects,S.RowWitness OldRows,S.RowWitness ExpectedRows,string Digest)
    {
        internal bool CanApply=>false;
        internal bool NeedsEmpty=>Cells.Any(c=>!c.Nullable&&!c.HasDefault);
        internal bool HasHistoricalEffect=>Cells.Any(c=>c.HasDefault)&&OldRows.RowCount>0;
        internal bool MatchesNativeAfter(AdditionalDefaultTable after,AdditionalDefaultRows rows)
        {
            try
            {
                if(!ValidAdditionalAppendScope(after.Scope)||after.Scope.Columns.Length!=Source.Scope.Columns.Length||after.Columns.Length!=after.Scope.Columns.Length||!after.Columns.Select(c=>c.Column).SequenceEqual(after.Scope.Columns)||
                    !SameAdditionalAppendScope(Target.Scope,after.Scope with{Columns=after.Scope.Columns.Take(Target.Scope.Columns.Length).ToImmutableArray()})||
                    after.Raw!=Target.Raw||after.Logical!=Target.Logical||after.Permissions!=Target.Permissions||
                    !after.Columns.Take(Target.Columns.Length).Select(DefaultColumnDigest).SequenceEqual(Target.Columns.Select(DefaultColumnDigest))||
                    !after.Columns.Select(DefaultLogical).SequenceEqual(Source.Columns.Select(DefaultLogical)))return false;
                var tail=after.Columns.Skip(Target.Columns.Length).ToArray();
                if(!tail.Zip(Cells).All(p=>ValidMixedDefaultColumn(p.First)&&p.First.Column.Key==p.Second.Key&&
                    (p.Second.HasDefault?p.First.Missing.Present&&p.First.Missing.BinaryHex==p.Second.BinaryHex:!p.First.Missing.Present&&p.First.Missing.BinaryHex is null)))return false;
                var witness=S.Capture(AdditionalAppendProjection(after.Scope),rows.Values);
                return witness==rows.Witness&&witness==ExpectedRows&&rows.Digest==ModelJson.Hash(ModelJson.Serialize(new{after.Digest,witness}))&&
                    S.Capture(AdditionalAppendProjection(Target.Scope),rows.Values.Select(r=>r.Take(Target.Scope.Columns.Length).ToImmutableArray()))==OldRows;
            }
            catch(Exception e) when(e is ArgumentException or InvalidOperationException or PlanBlockedException){return false;}
        }
    }
    private static bool ValidMixedDefaultColumn(DefaultColumn c)
    {
        var col=c.Column;
        var missing=col.Extra is not null?X.DecodeMissing(col.Native,c.Historical):L.DecodeMissing(col.Native,c.Historical);
        if(missing is null||missing!=c.Missing||!NativeScalarContract.IsDigest(c.Digest))return false;
        if(c.Current is null)return c.Sql is null&&c.BinaryHex is null;
        if(col.Extra is not null)return X.Bind(col.Native,c.Current) is {} x&&x.Value.Sql==c.Sql&&x.Value.BinaryHex==c.BinaryHex;
        return L.Bind(col.Native,c.Current) is {} l&&l.Value.Sql==c.Sql&&l.Value.BinaryHex==c.BinaryHex;
    }
    // Numeric casts to int2/int8 can introduce a coercion node in a stored
    // DEFAULT expression. Render an unknown string from the independently
    // proven integer bytes, then cast directly to its actual native type;
    // this forms a singleton CONST instead of relying on optimizer folding.
    private static string? MixedDefaultSql(DefaultColumn c)
    {
        if(c.Sql is null)return null;
        if(c.Column.Common is not {} common||!NativeScalarContract.IsInteger(common.Type.Kind))return c.Sql;
        var wire=Convert.FromHexString(c.BinaryHex!);
        var value=wire.Length switch{2=>BinaryPrimitives.ReadInt16BigEndian(wire),4=>BinaryPrimitives.ReadInt32BigEndian(wire),8=>BinaryPrimitives.ReadInt64BigEndian(wire),_=>throw new ArgumentException("Invalid integer wire width.")};
        return "'"+value.ToString(CultureInfo.InvariantCulture)+"'::"+c.Column.Sql;
    }
    internal static MixedAdditionalDefaultDraft? BindMixedAdditionalDefaultDraft(ComparisonReport report,SelectionRequest selection,
        AdditionalDefaultTable source,AdditionalDefaultTable target,AdditionalDefaultRows rows)
    {
        try
        {
            var a=source.Scope;var b=target.Scope;
            if(report.Engine!=Engine.PostgreSql||report.Source.Engine!=Engine.PostgreSql||report.Target.Engine!=Engine.PostgreSql||report.SourceEndpoint!=a.Endpoint||report.TargetEndpoint!=b.Endpoint||a.Endpoint==b.Endpoint||
                selection.SourceEndpoint!=a.Endpoint||selection.TargetEndpoint!=b.Endpoint||selection.SourceFingerprint!=report.SourceFingerprint||selection.TargetFingerprint!=report.TargetFingerprint||selection.AllowDestructive||selection.IncludeDependencies||
                selection.ObjectIds.Length is <2 or >64||selection.ObjectIds.Distinct(StringComparer.Ordinal).Count()!=selection.ObjectIds.Length||
                !ValidAdditionalAppendScope(a)||!ValidAdditionalAppendScope(b)||a.Table!=b.Table||a.Environment.Owner!=b.Environment.Owner||!DistinctIdentityDatabases(a.Environment.Database,b.Environment.Database)||
                !new[]{source.Logical,target.Logical,source.Permissions,target.Permissions,source.Raw,target.Raw,source.Digest,target.Digest}.All(NativeScalarContract.IsDigest)||
                source.Logical!=target.Logical||source.Permissions!=target.Permissions||(a.Toast is null)!=(b.Toast is null)||b.Columns.Length is <2 or >64||a.Columns.Length!=b.Columns.Length+selection.ObjectIds.Length||
                source.Columns.Length!=a.Columns.Length||target.Columns.Length!=b.Columns.Length||!source.Columns.Select(c=>c.Column).SequenceEqual(a.Columns)||!target.Columns.Select(c=>c.Column).SequenceEqual(b.Columns)||
                !source.Columns.Take(target.Columns.Length).Select(DefaultLogical).SequenceEqual(target.Columns.Select(DefaultLogical))||
                !source.Columns.All(ValidMixedDefaultColumn)||!target.Columns.All(ValidMixedDefaultColumn))return null;
            var tail=source.Columns.Skip(target.Columns.Length).ToArray();var selected=selection.ObjectIds.ToHashSet(StringComparer.Ordinal);
            if(!selected.SetEquals(tail.Select(c=>c.Column.Key.Id))||!tail.Any(c=>c.Column.Extra is not null)||!tail.Any(c=>c.Current is not null)||
                tail.Select(c=>(Extra:c.Column.Extra is not null,c.Column.Nullable,HasDefault:c.Current is not null)).Distinct().Count()<2)return null;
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
            if(witness.RowCount!=0&&tail.Any(c=>!c.Column.Nullable&&c.Current is null))return null;
            var cells=tail.Select(c=>new MixedAppendCell(c.Column.Key,c.Column.Ordinal,c.Column.Nullable,c.Sql,c.BinaryHex,
                "ALTER TABLE "+Name(b.Table)+" ADD COLUMN "+Q(c.Column.Key.Name)+" "+c.Column.Sql+(c.Sql is null?"":" DEFAULT "+MixedDefaultSql(c))+(c.Column.Nullable?" NULL;":" NOT NULL;"))).ToImmutableArray();
            var values=cells.Select(c=>c.ExpectedValue).ToImmutableArray();
            var expected=S.Capture(AdditionalAppendProjection(a),rows.Values.Select(r=>r.AddRange(values)));
            var objects=report.Target.Objects.Concat(tail.Select(c=>left[c.Column.Key.Id])).OrderBy(o=>o.Id,StringComparer.Ordinal).ToImmutableArray();
            var digest=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_mixed_additional_default_plan_v1",report.SourceFingerprint,report.TargetFingerprint,selection,
                Source=source.Digest,Target=target.Digest,cells,Objects=objects,Old=witness,ExpectedRows=expected,rows.Digest}));
            return new(source,target,cells,objects,witness,expected,digest);
        }
        catch(Exception e) when(e is ArgumentException or InvalidOperationException or KeyNotFoundException or PlanBlockedException or System.Text.Json.JsonException){return null;}
    }
}
