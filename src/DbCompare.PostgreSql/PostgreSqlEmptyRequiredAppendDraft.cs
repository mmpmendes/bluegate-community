using System.Collections.Immutable;
using System.Text.Json;
using DbCompare.Core;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Closed ADD NOT NULL with no DEFAULT. Unlike nullable append, an exact
    // actual empty owner witness is mandatory; never promote generic export.
    internal static bool EmptyRequiredAppendNativeGatePassed=>false;
    internal sealed record EmptyRequiredAppendDraft(ObjectKey Table,string Owner,ImmutableArray<string> Selected,ImmutableArray<NativeScalarColumn> TypedColumns,
        ImmutableArray<string> Commands,CatalogSnapshot InitialSource,CatalogSnapshot InitialTarget,CatalogSnapshot ExpectedTarget,
        BroadAppendScope Source,BroadAppendScope Target,NativeScalarRowWitness? OriginalRows,string Digest)
    {
        internal bool CanApply=>false;
        internal bool OwnerRowsObserved=>OriginalRows is {RowCount:0,ByteCount:0};
        internal bool CreatesToast=>Target.Toast is null&&Source.Toast is not null;
        internal bool Before(CatalogSnapshot source,CatalogSnapshot target,BroadAppendScope left,BroadAppendScope right,NativeScalarRowWitness witness)=>
            OwnerRowsObserved&&source.Fingerprint==InitialSource.Fingerprint&&target.Fingerprint==InitialTarget.Fingerprint&&SameBroadAppendScope(Source,left)&&SameBroadAppendScope(Target,right)&&witness==OriginalRows;
        internal bool After(CatalogSnapshot source,CatalogSnapshot target,BroadAppendScope left,BroadAppendScope right,NativeScalarRowWitness witness)=>
            OwnerRowsObserved&&source.Fingerprint==InitialSource.Fingerprint&&target.Fingerprint==ExpectedTarget.Fingerprint&&SameBroadAppendScope(Source,left)&&ValidBroadAppendScope(right)&&
            SameBroadAppendScope(Target,right with{Columns=right.Columns.Take(Target.Columns.Length).ToImmutableArray(),Toast=Target.Toast})&&
            right.Columns.Length==Source.Columns.Length&&right.Columns.Skip(Target.Columns.Length).Select(BroadLogical).SequenceEqual(Source.Columns.Skip(Target.Columns.Length).Select(BroadLogical))&&
            (CreatesToast?right.Toast is not null:Target.Toast==right.Toast)&&witness==OriginalRows;
    }
    // Actual owner observation and metadata-only projection are intentionally
    // different values. The latter never contains an empty RowWitness.
    internal static EmptyRequiredAppendDraft? BindEmptyRequiredAppendDraft(ComparisonReport report,SelectionRequest selection,
        BroadAppendScope source,BroadAppendScope target,NativeScalarRowWitness witness)=>
        BindEmptyRequiredAppendCore(report,selection,source,target,witness,false);
    internal static EmptyRequiredAppendDraft? BindEmptyRequiredAppendMetadataDraft(ComparisonReport report,SelectionRequest selection,
        BroadAppendScope source,BroadAppendScope target)=>BindEmptyRequiredAppendCore(report,selection,source,target,null,true);
    private static EmptyRequiredAppendDraft? BindEmptyRequiredAppendCore(ComparisonReport report,SelectionRequest selection,
        BroadAppendScope source,BroadAppendScope target,NativeScalarRowWitness? witness,bool metadataOnly)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||report.Source.Engine!=Engine.PostgreSql||report.Target.Engine!=Engine.PostgreSql||
               report.SourceEndpoint!=source.Endpoint||report.TargetEndpoint!=target.Endpoint||source.Endpoint==target.Endpoint||
               selection.SourceEndpoint!=source.Endpoint||selection.TargetEndpoint!=target.Endpoint||selection.SourceFingerprint!=report.SourceFingerprint||selection.TargetFingerprint!=report.TargetFingerprint||
               selection.AllowDestructive||selection.IncludeDependencies||selection.ObjectIds.Length is <1 or >64||
               selection.ObjectIds.Distinct(StringComparer.Ordinal).Count()!=selection.ObjectIds.Length||
               !ValidBroadAppendScope(source)||!ValidBroadAppendScope(target)||source.Table!=target.Table||source.Environment.Owner!=target.Environment.Owner||
               !DistinctIdentityDatabases(source.Environment.Database,target.Environment.Database)||target.Columns.Length>64||
               source.Columns.Length!=target.Columns.Length+selection.ObjectIds.Length||
               !source.Columns.Take(target.Columns.Length).Select(BroadLogical).SequenceEqual(target.Columns.Select(BroadLogical)))return null;
            var expectedWitness=NativeScalarWitness.Capture(BroadAppendColumns(target,target.Columns.Length),Array.Empty<ImmutableArray<NativeScalarValue>>(),
                mode:NativeScalarWitnessMode.NativeStorageExact,projection:"pg_pinned_binary_send_v1");
            if(metadataOnly?witness is not null:witness is not {RowCount:0,ByteCount:0}||witness!=expectedWitness)return null;
            var table=source.Table;var schema=new ObjectKey(ObjectKind.Schema,table.Schema,table.Schema);var owner=target.Environment.Owner;
            var tp=new ObjectKey(ObjectKind.Permission,table.Schema,"Table:"+table.Name);var sp=new ObjectKey(ObjectKind.Permission,table.Schema,"Schema:"+table.Schema);
            var left=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var right=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            bool Eq(string id)=>left.TryGetValue(id,out var a)&&right.TryGetValue(id,out var b)&&ModelJson.Serialize(a)==ModelJson.Serialize(b);
            if(!Eq(table.Id)||!Eq(schema.Id)||!Eq(tp.Id)||!Eq(sp.Id)||!left[table.Id].Supported||!left[schema.Id].Supported||
               Parse<PermissionDef>(left[tp.Id].Definition)!=new PermissionDef("Table",owner,null)||Parse<PermissionDef>(left[sp.Id].Definition)!=new PermissionDef("Schema",owner,null)||
               OwnerRole(report.Source,owner) is not {} role||OwnerRole(report.Target,owner)!=role||
               Parse<TableDef>(left[table.Id].Definition)!=new TableDef("r","p",false,false,false,null,null,null,"heap",null,"d",false))return null;
            var suffix=source.Columns.Skip(target.Columns.Length).ToArray();var ordered=suffix.Select(c=>c.Key.Id).ToImmutableArray();
            if(!ordered.ToHashSet(StringComparer.Ordinal).SetEquals(selection.ObjectIds)||suffix.Any(c=>c.Nullable))return null;
            bool Shape(CatalogSnapshot snap,BroadAppendScope native)
            {
                if(SafeTypeEnvironment(snap) is not {ServerVersionNum:170012,HasActiveEventTriggers:false}||
                   !new[]{CheckEnvironmentEvidence,CheckTableEvidence(table),DefaultEnvironmentEvidence,ViewEnvironmentEvidence,ViewBaseEvidence(table),
                       UniqueEnvironmentEvidence,UniqueTableEvidence(table)}.All(x=>snap.CoverageLimits.Contains(x,StringComparer.Ordinal)))return false;
                var objects=snap.Objects.Where(o=>o.Key.Schema==table.Schema&&o.Key.Parent==table.Name).ToArray();
                if(objects.Length!=native.Columns.Length||objects.Any(o=>o.Key.Kind!=ObjectKind.Column||!o.Supported||!o.Dependencies.SequenceEqual([table.Id])))return false;
                var ids=objects.Select(o=>o.Id).Append(table.Id).ToHashSet(StringComparer.Ordinal);
                if(snap.Objects.Any(o=>!ids.Contains(o.Id)&&o.Id!=tp.Id&&o.Dependencies.Any(ids.Contains)))return false;
                foreach(var c in native.Columns)
                {
                    var o=objects.SingleOrDefault(x=>x.Id==c.Key.Id);
                    if(o is null||Parse<ColumnDef>(o.Definition)!=new ColumnDef(c.Ordinal,c.Declaration.Canonical,"pg_catalog",!c.Nullable,null,"","",null,null,false,
                        c.Native.Native.Storage,c.Native.Native.Storage,"",-1,null,true,0))return false;
                    if(NativeScalarContract.IsInteger(c.Declaration.Type.Kind)&&snap.CoverageLimits.Contains(IndependentDefaultColumnEvidence(c.Key),StringComparer.Ordinal)!=(native.Toast is null))return false;
                }
                return true;
            }
            if(!Shape(report.Source,source)||!Shape(report.Target,target)||target.Columns.Any(c=>!Eq(c.Key.Id)))return null;
            foreach(var id in ordered)
            {
                var d=report.Differences.SingleOrDefault(x=>x.Id==id);
                if(right.ContainsKey(id)||d is null||(d.ExportSupported&&(!EmptyRequiredAppendWebQualified||d.SelectionGranularity!=EmptyRequiredAppendGranularity))||d.Action!=ChangeAction.Add||d.Key!=left[id].Key||
                   d.SourceDefinition!=left[id].Definition||d.TargetDefinition is not null||!d.Dependencies.SequenceEqual([table.Id])||d.Risks.Contains(Risk.PossibleDataLoss))return null;
            }
            var typed=suffix.Select(c=>NativeScalarContract.ValidateColumn(new NativeScalarColumn(c.Key,c.Ordinal,c.Declaration.Type,false,c.NativeSha256))).ToImmutableArray();
            var commands=suffix.Select(c=>"ALTER TABLE "+Name(table)+" ADD COLUMN "+Q(c.Key.Name)+" "+c.Declaration.Sql+" NOT NULL;").ToImmutableArray();

            // Existing independent integer/UUID coverage is a structural
            // claim, not permission. Creating toast adds a native incoming
            // dependency and removes independent DEFAULT markers. Keep all
            // unrelated catalog objects and proof markers byte-for-byte.
            var resultingToast=target.Toast is not null||source.Toast is not null;
            var remove=new HashSet<string>(StringComparer.Ordinal);var add=new HashSet<string>(StringComparer.Ordinal);
            foreach(var c in source.Columns)
            {
                if(NativeScalarContract.IsInteger(c.Declaration.Type.Kind))
                {
                    var marker=IndependentDefaultColumnEvidence(c.Key);
                    if(resultingToast)remove.Add(marker);else if(!report.Target.CoverageLimits.Contains(marker,StringComparer.Ordinal))add.Add(marker);
                }
                if(c.Declaration.Type.Kind==NativeScalarKind.Uuid)
                {
                    var marker=c.Nullable?StandaloneNullableUuidIndexTargetEvidence(c.Key):StandaloneUuidIndexTargetEvidence(c.Key);
                    if(resultingToast||source.Columns.Any(o=>o.Key!=c.Key&&!NativeScalarContract.IsInteger(o.Declaration.Type.Kind)))remove.Add(marker);
                    else if(report.Source.CoverageLimits.Contains(marker,StringComparer.Ordinal)&&!report.Target.CoverageLimits.Contains(marker,StringComparer.Ordinal))add.Add(marker);
                }
            }
            if(target.Columns.Length==1)
            {
                var c=target.Columns[0];remove.Add(SingleTableSchemaEvidence(table.Schema,table.Name,c.Key.Name,"_"+table.Name));
                var date=DateDefaultIdentityEvidence(c.Key,target.RelationOid,target.Environment.NamespaceOid,target.FileNode,target.RowTypeOid,target.ArrayTypeOid,1,170012,
                    ["pg_attver="+c.AttributeVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
                if(date is not null)remove.Add(date);
            }
            var expected=CatalogSnapshot.Create(Engine.PostgreSql,report.Target.Objects.Concat(ordered.Select(id=>left[id])),report.Target.CoverageLimits.Where(e=>!remove.Contains(e)).Concat(add));
            var digest=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_empty_required_append_v1",report.SourceFingerprint,report.TargetFingerprint,Expected=expected.Fingerprint,source,target,typed,commands,OwnerRowsObserved=!metadataOnly,witness}));
            return new(table,owner,ordered,typed,commands,report.Source,report.Target,expected,source,target,witness,digest);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or PlanBlockedException){return null;}
    }
}
