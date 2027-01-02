using System.Collections.Immutable;
using System.Text.Json.Nodes;
using DbCompare.Core;
using A=DbCompare.SqlServer.SqlServerAdditionalScalar;

namespace DbCompare.SqlServer;

// Closed additional scalar nullable append. Never extends the already
// admitted finite append route or public gate. Requires a separate native
// observer, writer and rollback/commit proof before any admission.
internal static class SqlServerAdditionalNullableAppend
{
    internal static bool NativeGatePassed=>false;
    internal sealed record Proposal(ObjectKey Table,ImmutableArray<NativeScalarColumn> Old,ImmutableArray<A.Shape> Added,
        ImmutableArray<CatalogObject> OldComponents,ImmutableArray<CatalogObject> ExpectedSelected,CatalogSnapshot ExpectedTarget,string Sql,string SourceFingerprint,string TargetFingerprint,string ReviewSha256)
    {internal bool CanApply=>false;}
    internal sealed record Bound(Proposal Proposal,ImmutableArray<A.Bound> NativeAdded,string BoundSha256)
    {internal bool CanApply=>false;}
    static string? S(JsonNode? n,string k)=>n?[k] is JsonValue v&&v.TryGetValue<string>(out var x)?x:null;
    static bool B(JsonNode? n,string k,bool expected)=>n?[k] is JsonValue v&&v.TryGetValue<bool>(out var x)&&x==expected;
    static int? I(JsonNode? n,string k)=>n?[k] is JsonValue v&&v.TryGetValue<int>(out var x)?x:null;
    static bool Null(JsonObject n,string k)=>n.ContainsKey(k)&&n[k] is null;
    static string Q(string name)=>"["+name.Replace("]","]]",StringComparison.Ordinal)+"]";
    static bool Name(string? name)=>!string.IsNullOrWhiteSpace(name)&&name.Length<=128&&!name.Any(c=>char.IsControl(c)||c is '\u2028' or '\u2029');
    static bool Same(CatalogObject a,CatalogObject b)=>a.Key==b.Key&&a.Definition==b.Definition&&a.Supported==b.Supported&&
        a.UnsupportedReason==b.UnsupportedReason&&a.Dependencies.SequenceEqual(b.Dependencies);
    static bool Child(CatalogObject o,ObjectKey t)=>o.Key.Schema.Equals(t.Schema,StringComparison.OrdinalIgnoreCase)&&
        string.Equals(o.Key.Parent,t.Name,StringComparison.OrdinalIgnoreCase);
    static JsonArray? Array(JsonObject root,string field)=>!root.ContainsKey(field)?null:root[field] is null?new JsonArray():root[field] as JsonArray;

    internal static Proposal? Project(CatalogSnapshot source,CatalogSnapshot target,ObjectKey table,ImmutableArray<string> selection)=>
        ProjectCore(source,target,table,selection,true);

    // Independent closed operation. Never admitted by nullable Apply.
    internal static Proposal? ProjectRequiredEmpty(CatalogSnapshot source,CatalogSnapshot target,ObjectKey table,ImmutableArray<string> selection)=>
        ProjectCore(source,target,table,selection,false);

    private static Proposal? ProjectCore(CatalogSnapshot source,CatalogSnapshot target,ObjectKey table,ImmutableArray<string> selection,bool nullable)
    {
        try
        {
            if(source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||table is not {Kind:ObjectKind.Table,Schema:"dbo",Parent:null}||!Name(table.Name)||
                selection.IsDefaultOrEmpty||selection.Distinct(StringComparer.Ordinal).Count()!=selection.Length)return null;
            var marker=SqlServerSimpleIndexApply.UniqueTableEvidence(table);
            if(!new[]{source,target}.All(c=>c.CoverageLimits.Contains("SQL Server catalog major version: 16")&&
                c.CoverageLimits.Contains(SqlServerEmptySchemaApply.DboPrincipalEvidence)&&c.CoverageLimits.Contains(marker)))return null;
            var schema=new ObjectKey(ObjectKind.Schema,"dbo","dbo");
            var sa=source.Objects.SingleOrDefault(o=>o.Key==schema);var sb=target.Objects.SingleOrDefault(o=>o.Key==schema);
            if(sa is null||sb is null||!Same(sa,sb)||!SqlServerNullabilityExport.DboSchema(sa)||!SqlServerNullabilityExport.DboSchema(sb))return null;
            var ac=source.CoverageLimits.Single(x=>x.StartsWith(SqlServerExtendedTableExport.ContextPrefix,StringComparison.Ordinal));
            var bc=target.CoverageLimits.Single(x=>x.StartsWith(SqlServerExtendedTableExport.ContextPrefix,StringComparison.Ordinal));
            if(ac!=bc||JsonNode.Parse(ac[SqlServerExtendedTableExport.ContextPrefix.Length..]) is not JsonObject ctx||
                I(ctx,"compatibilityLevel")!=160||I(ctx,"serverDefaultFillFactor")!=0||S(ctx,"defaultTableFilegroup")!="PRIMARY"||S(ctx,"databaseCollation") is not {Length:>0} coll)return null;
            var a=source.Objects.SingleOrDefault(o=>o.Key==table);var b=target.Objects.SingleOrDefault(o=>o.Key==table);
            if(a is null||b is null||!a.Supported||!b.Supported||a.UnsupportedReason is not null||b.UnsupportedReason is not null||
                !a.Dependencies.SequenceEqual(b.Dependencies)||!a.Dependencies.IsEmpty||
                JsonNode.Parse(a.Definition) is not JsonObject ar||JsonNode.Parse(b.Definition) is not JsonObject br||
                S(ar,"databaseCollation")!=coll||S(br,"databaseCollation")!=coll||S(ar,"defaultTableFilegroup")!="PRIMARY"||
                S(br,"defaultTableFilegroup")!="PRIMARY"||I(ar,"serverDefaultFillFactor")!=0||I(br,"serverDefaultFillFactor")!=0||
                !SqlServerAppendNullableColumns.OrdinaryRoot(a,ar)||!SqlServerAppendNullableColumns.OrdinaryRoot(b,br)||!SqlServerAppendNullableColumns.Inventory(source,a,ar,out var sourceCols,out var sourceChildren)||
                !SqlServerAppendNullableColumns.Inventory(target,b,br,out var targetCols,out var targetChildren)||sourceCols.Length<=targetCols.Length||sourceCols.Length>1024||
                sourceChildren.Length!=targetChildren.Length||
                sourceChildren.Any(c=>!targetChildren.Any(d=>Same(c,d)))||
                !SqlServerAppendNullableColumns.OldLocalComponents(targetChildren,targetCols)||!SqlServerAppendNullableColumns.IndependentlyOrdinary(source,a,sourceChildren)||!SqlServerAppendNullableColumns.IndependentlyOrdinary(target,b,targetChildren))return null;

            var old=ImmutableArray.CreateBuilder<NativeScalarColumn>();var added=ImmutableArray.CreateBuilder<A.Shape>();
            var columnNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);int count=targetCols.Length;
            for(int i=0;i<sourceCols.Length;i++)
            {
                var c=sourceCols[i];if(!columnNames.Add(c.Key.Name)||JsonNode.Parse(c.Definition) is not JsonObject cj)return null;
                if(i<count)
                {
                    if(!Same(c,targetCols[i])||SqlServerAppendNullableColumns.Column(c,cj,i+1,false) is not {} prior)return null;old.Add(prior);
                }
                else
                {
                    // Only this additional native family suffix. All missing
                    // columns must be exact ordinary native shapes of the selected nullability.
                    if(A.Describe(c) is not {} shape||shape.Nullable!=nullable||shape.Ordinal!=i+1||A.Declaration(shape) is null)return null;
                    if(i<count+selection.Length)added.Add(shape);
                }
            }
            // Selection must be the first contiguous missing suffix prefix.
            // A middle insertion, gap, or skipped earlier new column cannot
            // masquerade as an equivalent native append.
            if(added.Count!=selection.Length||!added.Select(c=>c.Key.Id).ToHashSet(StringComparer.Ordinal).SetEquals(selection))return null;
            var rawA=(JsonObject)ar.DeepClone();var rawB=(JsonObject)br.DeepClone();rawA.Remove("columns");rawB.Remove("columns");
            if(!JsonNode.DeepEquals(rawA,rawB))return null;
            var expectedRoot=(JsonObject)br.DeepClone();
            var selectedObjects=sourceCols.Skip(count).Take(selection.Length).ToImmutableArray();
            foreach(var c in selectedObjects)expectedRoot["columns"]!.AsArray().Add(JsonNode.Parse(c.Definition));
            var rawProjected=SqlServerAppendNullableColumns.ProjectRawColumns(a.Definition,b.Definition,count,selection.Length);
            if(rawProjected is null||!JsonNode.DeepEquals(expectedRoot,JsonNode.Parse(rawProjected)))return null;
            var expectedParent=b with{Definition=rawProjected};
            var expected=CatalogSnapshot.Create(Engine.SqlServer,target.Objects.Select(o=>o.Id==table.Id?expectedParent:o).Concat(selectedObjects),target.CoverageLimits);
            if(selectedObjects.Any(c=>target.Objects.Any(o=>o.Id==c.Id))||
                source.Objects.Any(o=>!Child(o,table)&&o.Dependencies.Any(d=>selection.Contains(d)))||
                target.Objects.Any(o=>o.Dependencies.Any(d=>selection.Contains(d))))return null;
            var definitions=added.Select(c=>Q(c.Key.Name)+" "+A.Declaration(c)+(nullable?" NULL":" NOT NULL")).ToArray();
            if(definitions.Any(x=>x is null))return null;
            var sql="ALTER TABLE "+Q(table.Schema)+"."+Q(table.Name)+" ADD "+string.Join(", ",definitions)+";";
            var rawSelected=ImmutableArray.Create(expectedParent).AddRange(selectedObjects);
            var draft=new Proposal(table,old.ToImmutable(),added.ToImmutable(),targetChildren,rawSelected,expected,sql,source.Fingerprint,target.Fingerprint,"");
            return draft with{ReviewSha256=Digest(draft)};
        }
        catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException or KeyNotFoundException or FormatException or OverflowException){return null;}
    }


    private static string Digest(Proposal p)=>ModelJson.Hash(ModelJson.Serialize(new{Scope=p.Added.All(c=>!c.Nullable)?"sql_additional_append_required_empty_v1":"sql_additional_append_nullable_v1",p.Table,p.SourceFingerprint,p.TargetFingerprint,p.Old,p.Added,p.OldComponents,p.ExpectedSelected,Expected=p.ExpectedTarget.Fingerprint,p.Sql}));

    internal static bool HasExactDigest(Proposal p)=>p is not null&&!p.Added.IsDefaultOrEmpty&&NativeScalarContract.IsDigest(p.ReviewSha256)&&p.ExpectedTarget is not null&&p.ReviewSha256==Digest(p);

    // Source native metadata, independent of raw catalogue, must be the exact
    // selected suffix in order. Unbounded lengths/codepages remain observed.
    internal static Bound? Bind(Proposal p,ImmutableArray<A.NativeMetadata> metadata)=>BindCore(p,metadata,true);
    internal static Bound? BindRequiredEmpty(Proposal p,ImmutableArray<A.NativeMetadata> metadata)=>BindCore(p,metadata,false);
    private static Bound? BindCore(Proposal p,ImmutableArray<A.NativeMetadata> metadata,bool nullable)
    {
        if(p is null||p.Added.IsDefaultOrEmpty||metadata.IsDefault||metadata.Length!=p.Added.Length||!NativeScalarContract.IsDigest(p.ReviewSha256)||!NativeScalarContract.IsDigest(p.SourceFingerprint)||!NativeScalarContract.IsDigest(p.TargetFingerprint)||
            p.ExpectedTarget is null||p.Old.IsDefaultOrEmpty||p.ExpectedSelected.IsDefault||p.OldComponents.IsDefault||p.ReviewSha256!=Digest(p))return null;
        var cols=ImmutableArray.CreateBuilder<A.Bound>();
        for(int i=0;i<metadata.Length;i++)
        {
            var c=p.Added[i];
            if(c.Nullable!=nullable||A.Bind(c,metadata[i],c.IsMax?A.Representation.MaxCompleteBytes:A.Representation.NativeStorageBytes,
                ModelJson.Hash(nullable?"sql_additional_append_full_native_bytes_v1":"sql_additional_append_required_empty_no_historical_rows_v1")) is not {} b)return null;
            cols.Add(b);
        }
        var arr=cols.ToImmutable();
        return new(p,arr,ModelJson.Hash(ModelJson.Serialize(new{p.ReviewSha256,Native=arr})));
    }

    // Independent old full-byte tuple projection required; suffix must be NULL
    // for every historical row. Any future non-NULL insert belongs to separate
    // tests, not proof that ADD had the correct historical effect.
    internal static bool PreservesHistoricalRows(Bound b,IEnumerable<IReadOnlyList<byte[]?>> before,IEnumerable<IReadOnlyList<byte[]?>> after)
    {
        if(b is null||before is null||after is null||b.Proposal.Old.IsDefaultOrEmpty||b.NativeAdded.IsDefaultOrEmpty||
            Bind(b.Proposal,b.NativeAdded.Select(c=>c.Native).ToImmutableArray()) is not {} rebound||rebound.BoundSha256!=b.BoundSha256||!rebound.NativeAdded.SequenceEqual(b.NativeAdded))return false;
        var n=b.Proposal.Old.Length;var width=n+b.NativeAdded.Length;
        var old=SqlServerAppendNullableColumns.CanonicalRows(before,n);
        if(old is not {Valid:true})return false;
        var projected=new List<IReadOnlyList<byte[]?>>();
        foreach(var row in after)
        {
            if(row is null||projected.Count>=10000||row.Count!=width||row.Skip(n).Any(c=>c is not null))return false;
            projected.Add(row.Take(n).ToArray());
        }
        return SqlServerAppendNullableColumns.SameRows(old,SqlServerAppendNullableColumns.CanonicalRows(projected,n));
    }
}
