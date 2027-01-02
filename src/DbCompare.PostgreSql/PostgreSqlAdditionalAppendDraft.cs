using System.Collections.Immutable;
using System.Text.Json;
using DbCompare.Core;
using S=DbCompare.PostgreSql.PostgreSqlAdditionalScalar;
using T=DbCompare.PostgreSql.PostgreSqlBroadAppendType;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal sealed record AdditionalAppendDraft(ObjectKey Table,string Owner,ImmutableArray<string> Selected,ImmutableArray<S.Column> TypedColumns,
        ImmutableArray<string> Commands,CatalogSnapshot InitialSource,CatalogSnapshot InitialTarget,CatalogSnapshot ExpectedTarget,
        AdditionalAppendScope Source,AdditionalAppendScope Target,S.RowWitness OriginalRows,string Digest,bool EmptyRequired=false)
    {
        internal bool CanApply=>false;
        internal bool CreatesToast=>Target.Toast is null&&Source.Toast is not null;
        internal bool Before(CatalogSnapshot source,CatalogSnapshot target,AdditionalAppendScope left,AdditionalAppendScope right,S.RowWitness witness)=>
            source.Fingerprint==InitialSource.Fingerprint&&target.Fingerprint==InitialTarget.Fingerprint&&SameAdditionalAppendScope(Source,left)&&SameAdditionalAppendScope(Target,right)&&witness==OriginalRows;
        internal bool After(CatalogSnapshot source,CatalogSnapshot target,AdditionalAppendScope left,AdditionalAppendScope right,S.RowWitness witness)=>
            source.Fingerprint==InitialSource.Fingerprint&&target.Fingerprint==ExpectedTarget.Fingerprint&&SameAdditionalAppendScope(Source,left)&&ValidAdditionalAppendScope(right)&&
            SameAdditionalAppendScope(Target,right with{Columns=right.Columns.Take(Target.Columns.Length).ToImmutableArray(),Toast=Target.Toast})&&
            right.Columns.Length==Source.Columns.Length&&right.Columns.Skip(Target.Columns.Length).Select(AdditionalLogical).SequenceEqual(Source.Columns.Skip(Target.Columns.Length).Select(AdditionalLogical))&&
            (CreatesToast?right.Toast is not null:Target.Toast==right.Toast)&&witness==OriginalRows;
    }
    private static bool SameAdditionalAppendScope(AdditionalAppendScope a,AdditionalAppendScope b)=>
        a.Environment==b.Environment&&a.Endpoint==b.Endpoint&&a.Table==b.Table&&a.RelationOid==b.RelationOid&&a.FileNode==b.FileNode&&a.RowTypeOid==b.RowTypeOid&&
        a.ArrayTypeOid==b.ArrayTypeOid&&a.Toast==b.Toast&&a.Columns.SequenceEqual(b.Columns);
    private static (ObjectKey,int,bool,T.Observation,T.Declaration?,S.Descriptor?) AdditionalLogical(AdditionalAppendColumn c)=>(c.Key,c.Ordinal,c.Nullable,c.Native,c.Common,c.Extra);
    internal static bool ValidAdditionalAppendScope(AdditionalAppendScope scope)=>
        scope.Table.Kind==ObjectKind.Table&&scope.Table.Parent is null&&ValidIdentityName(scope.Table.Name)&&ValidIdentityName(scope.Table.Schema)&&
        ValidIdentityDatabase(scope.Environment.Database)&&scope.Endpoint.Database==scope.Environment.Database.Name&&scope.Environment.NamespaceOid>0&&
        scope.RelationOid>0&&scope.FileNode>0&&scope.RowTypeOid>0&&scope.ArrayTypeOid>0&&scope.RowTypeOid!=scope.ArrayTypeOid&&
        (scope.Toast is null||scope.Toast.Oid>0&&scope.Toast.IndexOid>0&&scope.Toast.File>0&&scope.Toast.IndexFile>0&&scope.Toast.Oid!=scope.Toast.IndexOid&&
            scope.Toast.Oid!=scope.RelationOid&&scope.Toast.IndexOid!=scope.RelationOid&&NativeScalarContract.IsDigest(scope.Toast.NativeDigest))&&
        scope.Columns.Length is >=1 and <=128&&scope.Columns.Select(c=>c.Key.Id).Distinct(StringComparer.Ordinal).Count()==scope.Columns.Length&&
        scope.Columns.Select((c,i)=>c.Key.Kind==ObjectKind.Column&&c.Key.Schema==scope.Table.Schema&&c.Key.Parent==scope.Table.Name&&c.Ordinal==i+1&&
            ValidIdentityName(c.Key.Name)&&c.AttributeVersion>0&&NativeScalarContract.IsDigest(c.NativeSha256)&&T.Describe(c.Native)==c.Common&&S.Describe(c.Native)==c.Extra&&(c.Common is null)!=(c.Extra is null)).All(v=>v);
    internal static AdditionalAppendDraft? BindAdditionalAppendDraft(ComparisonReport report,SelectionRequest selection,AdditionalAppendScope source,AdditionalAppendScope target,S.RowWitness witness,bool emptyRequired=false)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||report.Source.Engine!=Engine.PostgreSql||report.Target.Engine!=Engine.PostgreSql||
               report.SourceEndpoint!=source.Endpoint||report.TargetEndpoint!=target.Endpoint||source.Endpoint==target.Endpoint||
               selection.SourceEndpoint!=source.Endpoint||selection.TargetEndpoint!=target.Endpoint||selection.SourceFingerprint!=report.SourceFingerprint||selection.TargetFingerprint!=report.TargetFingerprint||
               selection.AllowDestructive||selection.IncludeDependencies||selection.ObjectIds.Length is <1 or >64||
               selection.ObjectIds.Distinct(StringComparer.Ordinal).Count()!=selection.ObjectIds.Length||
               !ValidAdditionalAppendScope(source)||!ValidAdditionalAppendScope(target)||source.Table!=target.Table||source.Environment.Owner!=target.Environment.Owner||
               !DistinctIdentityDatabases(source.Environment.Database,target.Environment.Database)||target.Columns.Length>64||
               source.Columns.Length!=target.Columns.Length+selection.ObjectIds.Length||
               !source.Columns.Take(target.Columns.Length).Select(AdditionalLogical).SequenceEqual(target.Columns.Select(AdditionalLogical)))return null;
            var expectedWitness=S.Capture(AdditionalAppendProjection(source),Array.Empty<ImmutableArray<NativeScalarValue>>());
            if(emptyRequired&&witness!=expectedWitness)return null;
            if(witness.ShapeSha256!=expectedWitness.ShapeSha256||witness.SemanticsSha256!=expectedWitness.SemanticsSha256||
                !NativeScalarContract.IsDigest(witness.ValueSha256)||witness.RowCount is <0 or >10000||witness.ByteCount is <0 or >16777216)return null;
            var table=source.Table;var schema=new ObjectKey(ObjectKind.Schema,table.Schema,table.Schema);var owner=target.Environment.Owner;
            var tp=new ObjectKey(ObjectKind.Permission,table.Schema,"Table:"+table.Name);var sp=new ObjectKey(ObjectKind.Permission,table.Schema,"Schema:"+table.Schema);
            var left=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var right=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            bool Eq(string id)=>left.TryGetValue(id,out var a)&&right.TryGetValue(id,out var b)&&ModelJson.Serialize(a)==ModelJson.Serialize(b);
            if(!Eq(table.Id)||!Eq(schema.Id)||!Eq(tp.Id)||!Eq(sp.Id)||!left[table.Id].Supported||!left[schema.Id].Supported||
               Parse<PermissionDef>(left[tp.Id].Definition)!=new PermissionDef("Table",owner,null)||Parse<PermissionDef>(left[sp.Id].Definition)!=new PermissionDef("Schema",owner,null)||
               OwnerRole(report.Source,owner) is not {} role||OwnerRole(report.Target,owner)!=role||
               Parse<TableDef>(left[table.Id].Definition)!=new TableDef("r","p",false,false,false,null,null,null,"heap",null,"d",false))return null;
            var suffix=source.Columns.Skip(target.Columns.Length).ToArray();var ordered=suffix.Select(c=>c.Key.Id).ToImmutableArray();
            if(!ordered.ToHashSet(StringComparer.Ordinal).SetEquals(selection.ObjectIds)||suffix.Any(c=>c.Nullable==emptyRequired)||
               suffix.All(c=>c.Extra is null))return null; // separate proven integer path remains unchanged
            bool Shape(CatalogSnapshot snap,AdditionalAppendScope native)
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
                    if(o is null||Parse<ColumnDef>(o.Definition)!=new ColumnDef(c.Ordinal,c.Canonical,"pg_catalog",!c.Nullable,null,"","",null,null,false,
                        c.Native.Native.Storage,c.Native.Native.Storage,"",-1,null,true,0))return false;
                    if(c.Common is {} common&&NativeScalarContract.IsInteger(common.Type.Kind)&&snap.CoverageLimits.Contains(IndependentDefaultColumnEvidence(c.Key),StringComparer.Ordinal)!=(native.Toast is null))return false;
                }
                return true;
            }
            if(!Shape(report.Source,source)||!Shape(report.Target,target)||target.Columns.Any(c=>!Eq(c.Key.Id)))return null;
            foreach(var id in ordered)
            {
                var d=report.Differences.SingleOrDefault(x=>x.Id==id);
                if(right.ContainsKey(id)||d is null||(!emptyRequired&&!d.ExportSupported)||(emptyRequired&&d.ExportSupported&&(!AdditionalEmptyRequiredAppendWebQualified||d.SelectionGranularity!=AdditionalEmptyRequiredAppendGranularity))||d.Action!=ChangeAction.Add||d.Key!=left[id].Key||
                   d.SourceDefinition!=left[id].Definition||d.TargetDefinition is not null||d.Risks.Contains(Risk.PossibleDataLoss)||emptyRequired&&!d.Dependencies.SequenceEqual([table.Id]))return null;
            }
            var typed=AdditionalAppendProjection(source).Skip(target.Columns.Length).ToImmutableArray();
            var commands=suffix.Select(c=>"ALTER TABLE "+Name(table)+" ADD COLUMN "+Q(c.Key.Name)+" "+c.Sql+(emptyRequired?" NOT NULL;":" NULL;")).ToImmutableArray();

            // Existing independent integer/UUID coverage is a structural
            // claim, not permission. Creating toast adds a native incoming
            // dependency and removes independent DEFAULT markers. Keep all
            // unrelated catalog objects and proof markers byte-for-byte.
            var resultingToast=target.Toast is not null||source.Toast is not null;
            var remove=new HashSet<string>(StringComparer.Ordinal);var add=new HashSet<string>(StringComparer.Ordinal);
            foreach(var c in source.Columns)
            {
                if(c.Common is {} common&&NativeScalarContract.IsInteger(common.Type.Kind))
                {
                    var marker=IndependentDefaultColumnEvidence(c.Key);
                    if(resultingToast)remove.Add(marker);else if(!report.Target.CoverageLimits.Contains(marker,StringComparer.Ordinal))add.Add(marker);
                }
                if(c.Common?.Type.Kind==NativeScalarKind.Uuid)
                {
                    var marker=c.Nullable?StandaloneNullableUuidIndexTargetEvidence(c.Key):StandaloneUuidIndexTargetEvidence(c.Key);
                    if(resultingToast||source.Columns.Any(o=>o.Key!=c.Key&&(o.Common is null||!NativeScalarContract.IsInteger(o.Common.Type.Kind))))remove.Add(marker);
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
            var digest=ModelJson.Hash(ModelJson.Serialize(new{Scope=emptyRequired?"pg_additional_empty_required_append_v1":"pg_additional_nullable_append_v1",report.SourceFingerprint,report.TargetFingerprint,Expected=expected.Fingerprint,source,target,typed,commands,witness}));
            return new(table,owner,ordered,typed,commands,report.Source,report.Target,expected,source,target,witness,digest,emptyRequired);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or PlanBlockedException){return null;}
    }
}
