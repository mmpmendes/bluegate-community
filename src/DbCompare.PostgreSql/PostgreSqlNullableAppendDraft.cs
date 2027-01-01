using System.Collections.Immutable;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Dedicated F1-03.2 candidate. No existing generic ADD path is altered.
    // This describes only native independent heap append operations, not writer authority.
    // Native lab 5abb550 (9 typed +16 independent checks), receipt
    // a619e0d1b27b1ac255819baf83c1a6490376bc34156f7f5d4886ce0f7fec7359.
    // Admits only the exact ordinary int2/int4/int8 appended suffix to the
    // opaque reviewed Web route. The broad type families remain unqualified.
    internal static bool NullableAppendNativeGatePassed=>true;
    internal sealed record NullableAppendColumn(string Name,int Position,long TypeOid,string NativeType,bool NotNull,ulong Version);
    internal sealed record NullableAppendNative(IdentityEnvironment Environment,EndpointIdentity Endpoint,ObjectKey Table,long RelationOid,long FileNode,long RowTypeOid,long ArrayTypeOid,
        ImmutableArray<NullableAppendColumn> Columns);
    internal sealed record NullableAppendRows(int Count,string Digest,bool AppendedAllNull);
    internal sealed record NullableAppendDraft(ObjectKey Table,string Owner,ImmutableArray<string> Selected,ImmutableArray<NativeScalarColumn> TypedColumns,ImmutableArray<string> Commands,
        EndpointIdentity SourceEndpoint,EndpointIdentity TargetEndpoint,CatalogSnapshot InitialSource,CatalogSnapshot InitialTarget,CatalogSnapshot ExpectedTarget,
        NullableAppendNative Source,NullableAppendNative Target,NullableAppendRows OriginalRows,string Digest)
    {
        internal bool CanApply=>false;
        internal bool MatchesBefore(CatalogSnapshot source,CatalogSnapshot target,NullableAppendNative observedSource,NullableAppendNative observedTarget,NullableAppendRows rows)=>
            source.Fingerprint==InitialSource.Fingerprint&&target.Fingerprint==InitialTarget.Fingerprint&&
            SameNullableAppendNative(Source,observedSource)&&SameNullableAppendNative(Target,observedTarget)&&rows==OriginalRows;
        internal bool MatchesAfter(CatalogSnapshot source,CatalogSnapshot target,NullableAppendNative observedSource,NullableAppendNative observedTarget,NullableAppendRows rows)=>
            source.Fingerprint==InitialSource.Fingerprint&&target.Fingerprint==ExpectedTarget.Fingerprint&&
            SameNullableAppendNative(Source,observedSource)&&ValidNullableAppendNative(observedTarget)&&
            SameNullableAppendNative(Target,observedTarget with{Columns=observedTarget.Columns.Take(Target.Columns.Length).ToImmutableArray()})&&
            observedTarget.Columns.Length==Source.Columns.Length&&observedTarget.Columns.Skip(Target.Columns.Length).Select(AppendLogical).SequenceEqual(Source.Columns.Skip(Target.Columns.Length).Select(AppendLogical))&&
            rows==OriginalRows&&rows.AppendedAllNull;
    }

    private static (string,int,long,string,bool) AppendLogical(NullableAppendColumn col)=>(col.Name,col.Position,col.TypeOid,col.NativeType,col.NotNull);
    private static bool SameNullableAppendNative(NullableAppendNative a,NullableAppendNative b)=>
        a.Table==b.Table&&a.Environment==b.Environment&&a.Endpoint==b.Endpoint&&a.RelationOid==b.RelationOid&&a.FileNode==b.FileNode&&a.RowTypeOid==b.RowTypeOid&&a.ArrayTypeOid==b.ArrayTypeOid&&
        a.Columns.SequenceEqual(b.Columns);
    private static NativeScalarSpec? AppendScalar(long oid,string name)=>(oid,name) switch{
        (21,"smallint")=>new(Engine.PostgreSql,NativeScalarKind.SmallInt),
        (23,"integer")=>new(Engine.PostgreSql,NativeScalarKind.Int),
        (20,"bigint")=>new(Engine.PostgreSql,NativeScalarKind.BigInt),_=>null};
    private static string? AppendTypeSql(long oid,string name)=>(oid,name) switch{
        (21,"smallint")=>"pg_catalog.int2",(23,"integer")=>"pg_catalog.int4",(20,"bigint")=>"pg_catalog.int8",_=>null};
    private static bool ValidNullableAppendNative(NullableAppendNative native)=>
        native.Table.Kind==ObjectKind.Table&&native.Table.Parent is null&&ValidIdentityName(native.Table.Name)&&ValidIdentityName(native.Table.Schema)&&
        ValidIdentityDatabase(native.Environment.Database)&&native.Endpoint.Database==native.Environment.Database.Name&&!string.IsNullOrWhiteSpace(native.Endpoint.Server)&&native.Environment.NamespaceOid>0&&!string.IsNullOrWhiteSpace(native.Environment.Owner)&&
        native.RelationOid>0&&native.FileNode>0&&native.RowTypeOid>0&&native.ArrayTypeOid>0&&native.RowTypeOid!=native.ArrayTypeOid&&
        native.Columns.Length is >=1 and <=40&&native.Columns.Select(x=>x.Name).Distinct(StringComparer.Ordinal).Count()==native.Columns.Length&&
        native.Columns.Select((x,i)=>x.Position==i+1&&ValidIdentityName(x.Name)&&x.Version>0&&AppendTypeSql(x.TypeOid,x.NativeType) is not null).All(x=>x);

    // Multiset, not a set: duplicates, NULLs and the column order are part of
    // the witness. Source and destination values are deliberately not equated.
    internal static NullableAppendRows? MakeNullableAppendRows(ImmutableArray<ImmutableArray<long?>> rows,ImmutableArray<NullableAppendColumn> original,int appended)
    {
        if(rows.IsDefault||original.IsDefaultOrEmpty||rows.Length>10000||original.Length>32||appended is <0 or >8)return null;
        var serialized=new List<string>(rows.Length);
        foreach(var row in rows)
        {
            if(row.IsDefault||row.Length!=original.Length+appended||row.Skip(original.Length).Any(x=>x is not null))return null;
            for(var i=0;i<original.Length;i++)
            {
                var c=original[i];var v=row[i];
                if(v is null&&c.NotNull||v is not null&&(c.TypeOid==21&&(v<short.MinValue||v>short.MaxValue)||c.TypeOid==23&&(v<int.MinValue||v>int.MaxValue))||AppendTypeSql(c.TypeOid,c.NativeType) is null)return null;
            }
            serialized.Add(ModelJson.Serialize(row.Take(original.Length).ToArray()));
        }
        return new(rows.Length,ModelJson.Hash(ModelJson.Serialize(serialized.Order(StringComparer.Ordinal).ToArray())),true);
    }

    internal static NullableAppendDraft? BindNullableAppendDraft(ComparisonReport report,SelectionRequest selection,NullableAppendNative source,
        NullableAppendNative target,NullableAppendRows targetRows)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||report.Source.Engine!=Engine.PostgreSql||report.Target.Engine!=Engine.PostgreSql||
               report.SourceEndpoint is not {} se||report.TargetEndpoint is not {} te||se==te||
               selection.SourceEndpoint!=se||selection.TargetEndpoint!=te||selection.SourceFingerprint!=report.SourceFingerprint||selection.TargetFingerprint!=report.TargetFingerprint||
               selection.AllowDestructive||selection.IncludeDependencies||selection.ObjectIds.Length is <1 or >8||selection.ObjectIds.Distinct(StringComparer.Ordinal).Count()!=selection.ObjectIds.Length||
               !ValidNullableAppendNative(source)||!ValidNullableAppendNative(target)||source.Table!=target.Table||source.Environment.Owner!=target.Environment.Owner||
               !DistinctIdentityDatabases(source.Environment.Database,target.Environment.Database)||source.Endpoint!=se||target.Endpoint!=te||
               target.Columns.Length>32||source.Columns.Length!=target.Columns.Length+selection.ObjectIds.Length||
               !source.Columns.Take(target.Columns.Length).Select(AppendLogical).SequenceEqual(target.Columns.Select(AppendLogical))||
               targetRows.Count is <0 or >10000||!targetRows.AppendedAllNull||!NativeScalarContract.IsDigest(targetRows.Digest))return null;
            var table=source.Table;var schema=new ObjectKey(ObjectKind.Schema,table.Schema,table.Schema);
            var owner=target.Environment.Owner;var tp=new ObjectKey(ObjectKind.Permission,table.Schema,"Table:"+table.Name);var sp=new ObjectKey(ObjectKind.Permission,table.Schema,"Schema:"+table.Schema);
            var left=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var right=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            bool Eq(string id)=>left.TryGetValue(id,out var a)&&right.TryGetValue(id,out var b)&&ModelJson.Serialize(a)==ModelJson.Serialize(b);
            if(!Eq(table.Id)||!Eq(schema.Id)||!Eq(tp.Id)||!Eq(sp.Id)||!left[table.Id].Supported||!left[schema.Id].Supported||
               Parse<PermissionDef>(left[tp.Id].Definition)!=new PermissionDef("Table",owner,null)||Parse<PermissionDef>(left[sp.Id].Definition)!=new PermissionDef("Schema",owner,null)||
               OwnerRole(report.Source,owner) is not {} role||OwnerRole(report.Target,owner)!=role)return null;
            var t=Parse<TableDef>(left[table.Id].Definition);
            if(t!=new TableDef("r","p",false,false,false,null,null,null,"heap",null,"d",false))return null;
            var ordered=source.Columns.Skip(target.Columns.Length).Select(c=>new ObjectKey(ObjectKind.Column,table.Schema,c.Name,table.Name).Id).ToImmutableArray();
            if(!ordered.ToHashSet(StringComparer.Ordinal).SetEquals(selection.ObjectIds)||source.Columns.Skip(target.Columns.Length).Any(c=>c.NotNull))return null;
            bool Shape(CatalogSnapshot snap,NullableAppendNative native)
            {
                if(SafeTypeEnvironment(snap) is not {ServerVersionNum:170012,HasActiveEventTriggers:false}||
                   !new[]{CheckEnvironmentEvidence,CheckTableEvidence(table),DefaultEnvironmentEvidence,ViewEnvironmentEvidence,ViewBaseEvidence(table),
                       UniqueEnvironmentEvidence,UniqueTableEvidence(table)}.All(x=>snap.CoverageLimits.Contains(x,StringComparer.Ordinal)))return false;
                var cols=snap.Objects.Where(o=>o.Key.Schema==table.Schema&&o.Key.Parent==table.Name).ToArray();
                if(cols.Length!=native.Columns.Length||cols.Any(o=>o.Key.Kind!=ObjectKind.Column||!o.Supported||!o.Dependencies.SequenceEqual([table.Id])))return false;
                var ids=cols.Select(x=>x.Id).Append(table.Id).ToHashSet(StringComparer.Ordinal);
                if(snap.Objects.Any(o=>!ids.Contains(o.Id)&&o.Id!=tp.Id&&o.Dependencies.Any(ids.Contains)))return false;
                foreach(var n in native.Columns)
                {
                    var key=new ObjectKey(ObjectKind.Column,table.Schema,n.Name,table.Name);
                    var item=cols.SingleOrDefault(x=>x.Id==key.Id);if(item is null)return false;
                    var c=Parse<ColumnDef>(item.Definition);
                    if(!OrdinaryIntegerIndexColumn(c)||c.Storage!="p"||c.Default is not null||c.Position!=n.Position||c.Type!=n.NativeType||c.NotNull!=n.NotNull||
                       !snap.CoverageLimits.Contains(IndependentDefaultColumnEvidence(key),StringComparer.Ordinal))return false;
                }
                return true;
            }
            if(!Shape(report.Source,source)||!Shape(report.Target,target))return null;
            foreach(var col in target.Columns)
                if(!Eq(new ObjectKey(ObjectKind.Column,table.Schema,col.Name,table.Name).Id))return null;
            foreach(var id in ordered)
            {
                var actual=report.Differences.SingleOrDefault(d=>d.Id==id);
                if(right.ContainsKey(id)||actual is null||actual.Action!=ChangeAction.Add||actual.Key!=left[id].Key||
                   actual.SourceDefinition!=left[id].Definition||actual.TargetDefinition is not null||actual.Risks.Contains(Risk.PossibleDataLoss)||!actual.ExportSupported)return null;
            }
            var typed=source.Columns.Skip(target.Columns.Length).Zip(ordered).Select(pair=>NativeScalarContract.ValidateColumn(
                new NativeScalarColumn(left[pair.Second].Key,pair.First.Position,AppendScalar(pair.First.TypeOid,pair.First.NativeType)!,true,ModelJson.Hash(left[pair.Second].Definition)))).ToImmutableArray();
            var commands=source.Columns.Skip(target.Columns.Length).Select(c=>"ALTER TABLE "+Name(table)+" ADD COLUMN "+Q(c.Name)+" "+AppendTypeSql(c.TypeOid,c.NativeType)+" NULL;").ToImmutableArray();
            // Coverage is projected by native integer independent-column rule,
            // not copied from source (other source objects are not selected).
            var addedCoverage=ordered.Select(id=>IndependentDefaultColumnEvidence(left[id].Key));
            // Appending to a one-column schema invalidates its legacy single-table
            // proof, if observed. Other schemas and their coverage stay unchanged.
            var obsolete=target.Columns.Length==1?SingleTableSchemaEvidence(table.Schema,table.Name,target.Columns[0].Name,"_"+table.Name):null;
            var expected=CatalogSnapshot.Create(Engine.PostgreSql,report.Target.Objects.Concat(ordered.Select(id=>left[id])),
                report.Target.CoverageLimits.Where(x=>x!=obsolete).Concat(addedCoverage));
            var digest=ModelJson.Hash(ModelJson.Serialize(new{Version=1,Source=report.SourceFingerprint,Target=report.TargetFingerprint,Expected=expected.Fingerprint,se,te,
                Ordered=ordered,Typed=typed,Commands=commands,SourceNative=source,TargetNative=target,Rows=targetRows}));
            return new(table,owner,ordered,typed,commands,se,te,report.Source,report.Target,expected,source,target,targetRows,digest);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or PlanBlockedException){return null;}
    }
}
