using System.Collections.Immutable;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Pure typed review contract, independent of the dedicated final operation.
    // Never a generic Apply or standalone executable SQL artifact.
    internal readonly record struct OrdinalIntRow(int First,int Second);
    internal sealed record OrdinalMapping(string Name,int From,int To)
    {
        internal int Read(OrdinalIntRow row)=>From switch {1=>row.First,2=>row.Second,_=>throw new InvalidOperationException()};
    }
    internal sealed record OrdinalReaderAcl(string Reader,string TableAcl,string SchemaAcl,bool ExactOrdinaryReadOnlyAssignment);
    internal sealed record OrdinalReorderNative(EndpointIdentity Endpoint,ObjectKey Table,string Owner,ulong SystemIdentifier,uint DatabaseOid,
        uint NamespaceOid,uint OwnerOid,uint TableOid,uint FileNode,uint RowTypeOid,uint ArrayTypeOid,
        ImmutableArray<string> Columns, string CatalogFingerprint, bool OrdinaryIndependentHeap,bool CompleteReadObservation,
        int ServerVersionNumber,string ObservedAclDigest,OrdinalReaderAcl? ReaderAcl=null,ImmutableArray<ulong> AttributeVersions=default);
    internal sealed record OrdinalReorderDraft(ObjectKey Table,OrdinalMapping First,OrdinalMapping Second,int Count,string TargetRowsDigest,
        string ExpectedRowsDigest,string ExpectedCatalogFingerprint,string ExpectedLogicalObjectsDigest,string ReviewDigest,OrdinalReorderNative Source,OrdinalReorderNative Target)
    {
        internal string Preview=>"Non-executable review only. Existing PostgreSQL heap column ordinal change requires reconstruction by name. " +
            $"{First.Name}: {First.From} → {First.To}; {Second.Name}: {Second.From} → {Second.To}. " +
            $"Preserve all {Count} destination rows, including duplicates. New OID/file and row type are expected. " +
            "Consumers using ordinal position, dependencies, grants, exact native owner, restored backup, space, exclusive maintenance and specific confirmation must be reviewed. " +
            "No general Apply or standalone SQL execution is available. The separate final operation requires a verified independent recovery review.";
        internal OrdinalIntRow Map(OrdinalIntRow row)=>new(First.Read(row),Second.Read(row));
        internal bool MatchesMappedRows(ImmutableArray<OrdinalIntRow> rows)=>!rows.IsDefault&&rows.Length==Count&&OrdinalRowsDigest(rows)==ExpectedRowsDigest;
    }
    private static string OrdinalRowsDigest(ImmutableArray<OrdinalIntRow> rows)=>ModelJson.Hash(ModelJson.Serialize(rows.OrderBy(r=>r.First).ThenBy(r=>r.Second).ToArray()));
    private static bool OrdinalOrdinaryColumn(ColumnDef c)=>c.Position is 1 or 2&&c.Type=="integer"&&c.TypeSchema=="pg_catalog"&&c.NotNull&&
        c.Default is null&&c.Identity==""&&c.Generated==""&&!c.OwnedSequence&&c.Collation is null&&c.CollationSchema is null&&
        c.Storage==c.TypeStorage&&c.Storage=="p"&&c.Compression==""&&c.StatisticsTarget==-1&&c.Options is null&&c.IsLocal&&c.InheritanceCount==0;
    internal static OrdinalReorderDraft? DescribeOrdinalReorderDraft(CatalogSnapshot source,CatalogSnapshot target,SelectionRequest request,ObjectKey table,
        OrdinalReorderNative from,OrdinalReorderNative to,ImmutableArray<OrdinalIntRow> destination)
    {
        try
        {
            if(source.Engine!=Engine.PostgreSql||target.Engine!=source.Engine||table.Kind!=ObjectKind.Table||table.Parent is not null||
                !PlainViewName(table.Schema)||!PlainViewName(table.Name)||table.Schema is "public" or "information_schema"||table.Schema.StartsWith("pg_",StringComparison.Ordinal)||
                request.SourceFingerprint!=source.Fingerprint||request.TargetFingerprint!=target.Fingerprint||request.SourceEndpoint!=from.Endpoint||
                request.TargetEndpoint!=to.Endpoint||from.Endpoint==to.Endpoint||request.ObjectIds.Length!=1||request.ObjectIds[0]!=table.Id||request.IncludeDependencies||request.AllowDestructive||
                destination.IsDefault||destination.Length>10000)return null;
            var schema=new ObjectKey(ObjectKind.Schema,table.Schema,table.Schema);
            var tp=new ObjectKey(ObjectKind.Permission,table.Schema,"Table:"+table.Name);
            var sp=new ObjectKey(ObjectKind.Permission,table.Schema,"Schema:"+table.Schema);
            var left=source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var right=target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            CatalogObject? Same(ObjectKey k)=>left.TryGetValue(k.Id,out var a)&&right.TryGetValue(k.Id,out var b)&&ModelJson.Serialize(a)==ModelJson.Serialize(b)?a:null;
            if(Same(table) is not {Supported:true} t||Same(schema) is not {Supported:true}||Same(tp) is not { } tablePerm||Same(sp) is not { } schemaPerm)return null;
            var td=Parse<TableDef>(t.Definition);
            if(td.Kind!="r"||td.Persistence!="p"||td.Partition||td.Rls||td.ForceRls||td.Inheritance||td.Options is not null||td.PartitionKey is not null||td.PartitionBound is not null||td.Tablespace is not null||td.AccessMethod!="heap"||td.ReplicaIdentity!="d")return null;
            var perm=Parse<PermissionDef>(tablePerm.Definition);var sch=Parse<PermissionDef>(schemaPerm.Definition);
            if(perm.Kind!="Table"||sch.Kind!="Schema"||perm.Owner!=sch.Owner||string.IsNullOrEmpty(perm.Owner)||
                OwnerRole(source,perm.Owner) is not {} role||OwnerRole(target,perm.Owner)!=role)return null;
            // Separate native ordinary read-only assignment witness, not a generic
            // ACL copy or a permission grant. Owner-only references remain distinct.
            if(perm.Acl is null||sch.Acl is null)
            {
                if(perm.Acl is not null||sch.Acl is not null||from.ReaderAcl is not null||to.ReaderAcl is not null)return null;
            }
            else if(from.ReaderAcl is not {ExactOrdinaryReadOnlyAssignment:true} reader||to.ReaderAcl!=reader||
                !PlainViewName(reader.Reader)||reader.Reader==perm.Owner||reader.TableAcl!=perm.Acl||reader.SchemaAcl!=sch.Acl||
                OwnerRole(source,reader.Reader) is not {} readerRole||OwnerRole(target,reader.Reader)!=readerRole)return null;
            bool Child(CatalogObject o)=>o.Key.Schema==table.Schema&&o.Key.Parent==table.Name;
            var sc=source.Objects.Where(Child).ToArray();var tc=target.Objects.Where(Child).ToArray();
            if(sc.Length!=2||tc.Length!=2||sc.Concat(tc).Any(o=>o.Key.Kind!=ObjectKind.Column||!o.Supported||!PlainViewName(o.Key.Name)||!o.Dependencies.SequenceEqual([table.Id])))return null;
            var aCol=sc.ToDictionary(o=>o.Key.Name,o=>Parse<ColumnDef>(o.Definition),StringComparer.Ordinal);
            var bCol=tc.ToDictionary(o=>o.Key.Name,o=>Parse<ColumnDef>(o.Definition),StringComparer.Ordinal);
            if(aCol.Count!=2||bCol.Count!=2||!aCol.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(bCol.Keys)||
                aCol.Values.Concat(bCol.Values).Any(c=>!OrdinalOrdinaryColumn(c))||aCol.Values.Select(c=>c.Position).Distinct().Count()!=2||bCol.Values.Select(c=>c.Position).Distinct().Count()!=2||
                aCol.Any(x=>x.Value.Position==bCol[x.Key].Position||(x.Value with{Position=bCol[x.Key].Position})!=bCol[x.Key]))return null;
            var selected=sc.Select(o=>o.Id).Append(table.Id).ToHashSet(StringComparer.Ordinal);
            bool Shape(CatalogSnapshot snap)=>SafeTypeEnvironment(snap) is {ServerVersionNum:170012,HasActiveEventTriggers:false}&&
                new[]{CheckEnvironmentEvidence,CheckTableEvidence(table),ViewEnvironmentEvidence,ViewBaseEvidence(table),UniqueEnvironmentEvidence,UniqueTableEvidence(table)}.All(x=>snap.CoverageLimits.Contains(x,StringComparer.Ordinal))&&
                !snap.Objects.Any(o=>!selected.Contains(o.Id)&&o.Id!=tp.Id&&o.Dependencies.Any(selected.Contains));
            bool Native(OrdinalReorderNative n,CatalogSnapshot snap,Dictionary<string,ColumnDef> columns)=>
                n.Table==table&&n.Owner==perm.Owner&&n.SystemIdentifier>0&&n.DatabaseOid>0&&n.NamespaceOid>0&&n.OwnerOid>0&&n.TableOid>0&&n.FileNode>0&&n.RowTypeOid>0&&n.ArrayTypeOid>0&&n.RowTypeOid!=n.ArrayTypeOid&&
                n.ServerVersionNumber==170012&&n.OrdinaryIndependentHeap&&n.CompleteReadObservation&&n.CatalogFingerprint==snap.Fingerprint&&n.ObservedAclDigest.Length==64&&
                (!n.AttributeVersions.IsDefault&&(n.ReaderAcl is null||n.AttributeVersions.Length==2&&n.AttributeVersions.All(x=>x>0)))&&
                !n.Columns.IsDefault&&n.Columns.SequenceEqual(columns.OrderBy(c=>c.Value.Position).Select(c=>c.Key));
            if(!Shape(source)||!Shape(target)||!Native(from,source,aCol)||!Native(to,target,bCol)||(from.SystemIdentifier,from.DatabaseOid)==(to.SystemIdentifier,to.DatabaseOid))return null;
            var ordered=aCol.OrderBy(x=>x.Value.Position).ToArray();var first=new OrdinalMapping(ordered[0].Key,bCol[ordered[0].Key].Position,1);var second=new OrdinalMapping(ordered[1].Key,bCol[ordered[1].Key].Position,2);
            var expected=CatalogSnapshot.Create(Engine.PostgreSql,target.Objects.Select(o=>sc.SingleOrDefault(x=>x.Id==o.Id)??o),target.CoverageLimits);
            var orig=OrdinalRowsDigest(destination);var mapped=OrdinalRowsDigest(destination.Select(r=>new OrdinalIntRow(first.Read(r),second.Read(r))).ToImmutableArray());
            var hash=ModelJson.Hash(ModelJson.Serialize(new{Operation="pg17-ordinal-non-executable-review-v1",request,from,to,First=first,Second=second,Count=destination.Length,orig,mapped,Expected=expected.Fingerprint}));
            return new(table,first,second,destination.Length,orig,mapped,expected.Fingerprint,ModelJson.Hash(ModelJson.Serialize(expected.Objects)),hash,from,to);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or NullReferenceException){return null;}
    }
}
