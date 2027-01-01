using System.Collections.Immutable;
using System.Text.Json;
using DbCompare.Core;
using W=DbCompare.PostgreSql.PostgreSqlNativeWidening;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    internal sealed record ScalarWidenDraft(ObjectKey Table,ObjectKey Column,string Owner,string Sql,W.Rule Rule,
        CatalogSnapshot InitialSource,CatalogSnapshot InitialTarget,CatalogSnapshot ExpectedTarget,ScalarWidenScope Source,ScalarWidenScope Target,
        NativeScalarRowWitness OriginalRows,string Digest)
    {
        internal bool CanApply=>false;
        // For the closed numeric scope, a scale change is deliberately
        // qualified only with explicit rewrite consent and observed new file.
        // The descriptor's broader "may" is never treated as no-rewrite proof.
        internal bool ExpectedRewrite=>ScalarWidenRequiresRewrite(Rule);
        internal bool MatchesBefore(CatalogSnapshot source,CatalogSnapshot target,ScalarWidenScope a,ScalarWidenScope b,NativeScalarRowWitness rows)=>
            source.Fingerprint==InitialSource.Fingerprint&&target.Fingerprint==InitialTarget.Fingerprint&&SameScalarWidenScope(Source,a)&&SameScalarWidenScope(Target,b)&&OriginalRows==rows;
        internal bool MatchesAfter(CatalogSnapshot source,CatalogSnapshot target,ScalarWidenScope a,ScalarWidenScope b,NativeScalarRowWitness rows)
        {
            if(source.Fingerprint!=InitialSource.Fingerprint||target.Fingerprint!=ExpectedTarget.Fingerprint||!SameScalarWidenScope(Source,a)||
                Target.Environment!=b.Environment||Target.Endpoint!=b.Endpoint||Target.Table!=b.Table||Target.RelationOid!=b.RelationOid||
                Target.RowTypeOid!=b.RowTypeOid||Target.ArrayTypeOid!=b.ArrayTypeOid||Target.Columns.Length!=b.Columns.Length||
                ExpectedRewrite==(Target.FileNode==b.FileNode)||!NativeScalarWitness.SameValues(OriginalRows,rows))return false;
            for(int i=0;i<b.Columns.Length;i++)
            {
                var old=Target.Columns[i];var actual=b.Columns[i];
                if(actual.RelationFileNode!=b.FileNode)return false;
                if(old.Column!=Column)
                {
                    if(actual!=old with{RelationFileNode=b.FileNode})return false;
                }
                else
                {
                    var desired=Source.Columns[i];
                    if(actual.Native!=desired.Native||actual.AttributeVersion<=old.AttributeVersion||
                       actual!=(old with{Native=desired.Native,AttributeVersion=actual.AttributeVersion,NativeEvidenceSha256=actual.NativeEvidenceSha256,RelationFileNode=b.FileNode})||
                       !NativeScalarContract.IsDigest(actual.NativeEvidenceSha256))return false;
                }
            }
            var columns=ScalarWidenColumns(b);
            var expectedShape=NativeScalarWitness.Capture(columns,Array.Empty<ImmutableArray<NativeScalarValue>>()).ShapeSha256;
            return rows.ShapeSha256==expectedShape;
        }
    }
    private static bool ScalarWidenRequiresRewrite(W.Rule rule)=>rule.Physical is
        W.PhysicalExpectation.IntegerRewriteRequired or W.PhysicalExpectation.RewriteMayBeRequired;
    private static bool SameScalarWidenScope(ScalarWidenScope a,ScalarWidenScope b)=>
        a.Environment==b.Environment&&a.Endpoint==b.Endpoint&&a.Table==b.Table&&a.RelationOid==b.RelationOid&&a.FileNode==b.FileNode&&
        a.RowTypeOid==b.RowTypeOid&&a.ArrayTypeOid==b.ArrayTypeOid&&a.Columns.SequenceEqual(b.Columns);

    internal static ScalarWidenDraft? BindScalarWidenDraft(ComparisonReport report,SelectionRequest selection,ScalarWidenScope source,ScalarWidenScope target,NativeScalarRowWitness rows)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||report.Source.Engine!=Engine.PostgreSql||report.Target.Engine!=Engine.PostgreSql||
               report.SourceEndpoint!=source.Endpoint||report.TargetEndpoint!=target.Endpoint||source.Endpoint==target.Endpoint||
               selection.SourceEndpoint!=source.Endpoint||selection.TargetEndpoint!=target.Endpoint||selection.SourceFingerprint!=report.SourceFingerprint||selection.TargetFingerprint!=report.TargetFingerprint||
               selection.ObjectIds.Length!=1||selection.AllowDestructive||selection.IncludeDependencies||source.Table!=target.Table||
               source.Columns.Length!=target.Columns.Length||source.Columns.Length is <2 or >32||source.Environment.Owner!=target.Environment.Owner||
               !DistinctIdentityDatabases(source.Environment.Database,target.Environment.Database)||source.RelationOid==0||target.RelationOid==0||
               source.FileNode==0||target.FileNode==0||source.RowTypeOid==0||target.RowTypeOid==0||source.ArrayTypeOid==0||target.ArrayTypeOid==0)return null;
            var table=source.Table;var schema=new ObjectKey(ObjectKind.Schema,table.Schema,table.Schema);
            var owner=target.Environment.Owner;var tp=new ObjectKey(ObjectKind.Permission,table.Schema,"Table:"+table.Name);var sp=new ObjectKey(ObjectKind.Permission,table.Schema,"Schema:"+table.Schema);
            var left=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var right=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            bool Eq(string id)=>left.TryGetValue(id,out var a)&&right.TryGetValue(id,out var b)&&ModelJson.Serialize(a)==ModelJson.Serialize(b);
            if(!Eq(table.Id)||!Eq(schema.Id)||!Eq(tp.Id)||!Eq(sp.Id)||!left[table.Id].Supported||!left[schema.Id].Supported||
               Parse<PermissionDef>(left[tp.Id].Definition)!=new PermissionDef("Table",owner,null)||Parse<PermissionDef>(left[sp.Id].Definition)!=new PermissionDef("Schema",owner,null)||
               OwnerRole(report.Source,owner) is not {} role||OwnerRole(report.Target,owner)!=role||
               Parse<TableDef>(left[table.Id].Definition)!=new TableDef("r","p",false,false,false,null,null,null,"heap",null,"d",false))return null;
            var id=selection.ObjectIds[0];var actual=report.Differences.SingleOrDefault(x=>x.Id==id);
            var fresh=Compare(report.Source,report.Target).Differences.SingleOrDefault(x=>x.Id==id);
            if(actual is null||fresh is null||actual.Action!=ChangeAction.Change||ModelJson.Serialize(actual)!=ModelJson.Serialize(fresh)||!left.ContainsKey(id)||!right.ContainsKey(id))return null;
            var column=actual.Key;
            if(column.Kind!=ObjectKind.Column||column.Schema!=table.Schema||column.Parent!=table.Name)return null;
            bool Shape(CatalogSnapshot snap,ScalarWidenScope native)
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
                    var item=cols.SingleOrDefault(x=>x.Id==n.Column.Id);if(item is null||ScalarWidenSpec(n.Native) is not {} spec)return false;
                    var c=Parse<ColumnDef>(item.Definition);
                    if(c!=new ColumnDef(n.Position,n.Native.FormatType,"pg_catalog",!n.Nullable,null,"","",null,null,false,n.Native.Storage,n.Native.Storage,"",-1,null,true,0)||
                       n.RelationOid!=native.RelationOid||n.RelationFileNode!=native.FileNode||n.NamespaceOid!=native.Environment.NamespaceOid||n.DatabaseOid!=native.Environment.Database.Oid||
                       n.AttributeStorage!=n.Native.Storage||n.Compression!=""||n.Identity||n.Generated||n.HasDefault||n.HasMissingValue||n.OwnedSequence||!n.Local||n.InheritanceCount!=0||
                       n.AttributeVersion==0||!NativeScalarContract.IsDigest(n.NativeEvidenceSha256)||
                       NativeScalarContract.IsInteger(spec.Kind)&&!snap.CoverageLimits.Contains(IndependentDefaultColumnEvidence(n.Column),StringComparer.Ordinal))return false;
                }
                return native.Columns.Select(c=>c.Position).SequenceEqual(Enumerable.Range(1,native.Columns.Length));
            }
            if(!Shape(report.Source,source)||!Shape(report.Target,target))return null;
            var position=target.Columns.Single(c=>c.Column==column).Position;
            for(int i=0;i<source.Columns.Length;i++)
            {
                var a=source.Columns[i];var b=target.Columns[i];
                if(a.Column!=b.Column||a.Position!=b.Position||a.Nullable!=b.Nullable||a.Position!=position&&(!Eq(a.Column.Id)||a.Native!=b.Native))return null;
            }
            var s=source.Columns[position-1];var t=target.Columns[position-1];
            var rule=W.Describe(s,t);if(rule is null||ScalarWidenSpec(s.Native) is not {} newType||ScalarWidenSpec(t.Native) is not {} oldType||
              !NativeScalarContract.IsWidening(oldType,newType)||rule.Physical is not(W.PhysicalExpectation.IntegerRewriteRequired or W.PhysicalExpectation.SameRepresentationTrialRequired or W.PhysicalExpectation.RewriteMayBeRequired))return null;
            var sourceCol=Parse<ColumnDef>(left[id].Definition);var targetCol=Parse<ColumnDef>(right[id].Definition);
            if(sourceCol with{Type=targetCol.Type}!=targetCol||rows.RowCount is <0 or >10000||rows.ByteCount is <0 or >16777216||
                !NativeScalarContract.IsDigest(rows.ValueSha256)||rows.ShapeSha256!=NativeScalarWitness.Capture(ScalarWidenColumns(target),Array.Empty<ImmutableArray<NativeScalarValue>>()).ShapeSha256)return null;
            static string N(int value)=>value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var sqlType=rule.NewType.Kind switch{
                W.Kind.VarChar=>"pg_catalog.varchar("+rule.NewType.Length!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)+")",
                W.Kind.Int=>"pg_catalog.int4",W.Kind.BigInt=>"pg_catalog.int8",
                W.Kind.Numeric=>"pg_catalog.numeric("+N(rule.NewType.Precision!.Value)+","+N(rule.NewType.Scale!.Value)+")",
                W.Kind.Time=>"pg_catalog.time("+N(rule.NewType.Scale!.Value)+")",
                W.Kind.Timestamp=>"pg_catalog.timestamp("+N(rule.NewType.Scale!.Value)+")",
                W.Kind.TimestampTz=>"pg_catalog.timestamptz("+N(rule.NewType.Scale!.Value)+")",_=>null};
            if(sqlType is null)return null;
            var sql="ALTER TABLE "+Name(table)+" ALTER COLUMN "+Q(column.Name)+" TYPE "+sqlType+";";
            var expected=CatalogSnapshot.Create(Engine.PostgreSql,report.Target.Objects.Select(o=>o.Id==id?left[id]:o),report.Target.CoverageLimits);
            var digest=ModelJson.Hash(ModelJson.Serialize(new{Scope="pg_scalar_widen_v1",report.SourceFingerprint,report.TargetFingerprint,Expected=expected.Fingerprint,Source=source,Target=target,rule,sql,rows}));
            return new(table,column,owner,sql,rule,report.Source,report.Target,expected,source,target,rows,digest);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or PlanBlockedException){return null;}
    }
}
