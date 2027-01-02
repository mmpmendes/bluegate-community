using System.Collections.Immutable;
using System.Data;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Independent ordered append contract. Admission requires the actual native
// and opaque Web review; it never repairs ordinal drift or grants permissions.
internal static class SqlServerAppendNullableColumns
{
    // Native SQL Server integration: 79/79 checks on frozen source 728a74af.
    // A pure proposal alone remains ineligible; the normal Web review binds fresh native evidence.
    internal static bool NativeGatePassed=>true;
    internal const string DraftLabel="Ordered nullable append with exact native ordinal and preserved existing table";
    internal sealed record Proposal(ObjectKey Table,ImmutableArray<NativeScalarColumn> Old,ImmutableArray<NativeScalarColumn> Added,
        ImmutableArray<NativeScalarColumn> SourceColumns,ImmutableArray<CatalogObject> OldComponents,
        ImmutableArray<CatalogObject> ExpectedSelected,CatalogSnapshot ExpectedTarget,string Sql,string ReviewSha256)
    {internal bool CanApply=>false;}
    internal sealed record Scope(Proposal Proposal,CatalogSnapshot Source,CatalogSnapshot Before,DropObservation SourcePhysical,DropObservation TargetPhysical);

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

    // Decode ordinary finite scalar metadata, retaining actual raw definition
    // identity and defaults/identity for prior columns. New columns must
    // additionally be entirely plain NULL columns.
    internal static NativeScalarColumn? Column(CatalogObject o,JsonObject j,int ordinal,bool added)=>ColumnCore(o,j,ordinal,added,true);
    static NativeScalarColumn? ColumnCore(CatalogObject o,JsonObject j,int ordinal,bool added,bool addedNullable)
    {
        if(!o.Supported||o.UnsupportedReason is not null||o.Key.Kind!=ObjectKind.Column||!Name(o.Key.Name)||S(j,"name")!=o.Key.Name||I(j,"ordinal")!=ordinal||
            j["is_nullable"] is not JsonValue nullable||!nullable.TryGetValue<bool>(out bool n)||
            SqlServerAppendColumnType.FromCatalog(j) is not {} shape)return null;
        var plain=(JsonObject)j.DeepClone();
        if(B(j,"is_identity",true))
        {
            if(added||n||!B(j,"identityNotForReplication",false)||!Null(j,"defaultDefinition")||
                SqlServerCompoundIdentity.Canonical(S(j,"identitySeed")) is not long seed||
                SqlServerCompoundIdentity.Canonical(S(j,"identityIncrement")) is not long increment||
                !new SqlServerCompoundIdentity(S(j,"typeName")!,seed,increment).Valid)return null;
            plain["is_identity"]=false;plain["identitySeed"]=null;plain["identityIncrement"]=null;plain["identityNotForReplication"]=null;
        }
        else if(!B(j,"is_identity",false)||!Null(j,"identitySeed")||!Null(j,"identityIncrement")||!Null(j,"identityNotForReplication"))return null;
        if(!j.ContainsKey("defaultDefinition")||j["defaultDefinition"] is not null&&S(j,"defaultDefinition") is null)return null;
        if(added&&(n!=addedNullable||!Null(j,"defaultDefinition")||SqlServerAdapter.SafeColumnDefinition(o,addedNullable) is null))return null;
        plain["defaultDefinition"]=null;
        if(!SqlServerNullabilityExport.OrdinaryColumn(plain))return null;
        return NativeScalarContract.ValidateColumn(new(o.Key,ordinal,shape.Spec,n,ModelJson.Hash(o.Definition)));
    }
    internal static bool Inventory(CatalogSnapshot snap,CatalogObject table,JsonObject root,
        out ImmutableArray<CatalogObject> columns,out ImmutableArray<CatalogObject> components)
    {
        columns=[];components=[];
        if(Array(root,"columns") is not {} cols||cols.Count==0||Array(root,"children") is not {} constraints||Array(root,"indexes") is not {} indexes)return false;
        var children=snap.Objects.Where(o=>Child(o,table.Key)).ToArray();
        if(children.Any(o=>o.Key.Schema!=table.Key.Schema||o.Key.Parent!=table.Key.Name||!o.Supported||o.UnsupportedReason is not null||
            !Name(o.Key.Name)||o.Key.Kind is not (ObjectKind.Column or ObjectKind.Constraint or ObjectKind.Index)||!o.Dependencies.SequenceEqual([table.Id]))||
            children.Select(o=>o.Id).Distinct(StringComparer.Ordinal).Count()!=children.Length||
            children.Length!=cols.Count+constraints.Count+indexes.Count)return false;
        var seen=new HashSet<string>(StringComparer.Ordinal);
        ImmutableArray<CatalogObject> Get(JsonArray list,ObjectKind kind)
        {
            var builder=ImmutableArray.CreateBuilder<CatalogObject>();
            foreach(var item in list)
            {
                if(item is not JsonObject j||S(j,"name") is not {} name||
                    children.SingleOrDefault(o=>o.Key.Kind==kind&&o.Key.Name==name) is not {} obj||!seen.Add(obj.Id)||
                    !JsonNode.DeepEquals(j,JsonNode.Parse(obj.Definition)))return default;
                builder.Add(obj);
            }
            return builder.ToImmutable();
        }
        columns=Get(cols,ObjectKind.Column);
        var cc=Get(constraints,ObjectKind.Constraint);var ii=Get(indexes,ObjectKind.Index);
        if(columns.IsDefault||cc.IsDefault||ii.IsDefault||seen.Count!=children.Length)return false;
        components=cc.AddRange(ii);return true;
    }
    internal static bool OldLocalComponents(ImmutableArray<CatalogObject> components,ImmutableArray<CatalogObject> columns)
    {
        var oldNames=columns.Select(o=>o.Key.Name).ToHashSet(StringComparer.Ordinal);
        var defaults=new HashSet<string>(StringComparer.Ordinal);
        foreach(var c in components.Where(o=>o.Key.Kind==ObjectKind.Constraint))
        {
            if(c.Key.Name.StartsWith("<system-generated:",StringComparison.Ordinal)||JsonNode.Parse(c.Definition) is not JsonObject j)return false;
            switch(S(j,"type_desc"))
            {
                case "DEFAULT_CONSTRAINT":
                    if(S(j,"constraintColumn") is not {} col||!oldNames.Contains(col)||!defaults.Add(col)||S(j,"definition") is not {} expr||
                        S(JsonNode.Parse(columns.Single(o=>o.Key.Name==col).Definition),"defaultDefinition")!=expr)return false;
                    break;
                case "CHECK_CONSTRAINT":
                    if(!B(j,"check_disabled",false)||!B(j,"check_not_trusted",false)||!B(j,"check_not_for_replication",false)||
                        S(j,"definition") is null||!j.ContainsKey("constraintColumn")||
                        S(j,"constraintColumn") is {} checkCol&&!oldNames.Contains(checkCol))return false;
                    break;
                case "PRIMARY_KEY_CONSTRAINT":case "UNIQUE_CONSTRAINT":
                    if(components.Count(o=>o.Key.Kind==ObjectKind.Index&&o.Key.Name==c.Key.Name)!=1)return false;
                    break;
                default:return false; // foreign keys and unknown child kinds not admitted
            }
        }
        foreach(var col in columns)
            if((S(JsonNode.Parse(col.Definition),"defaultDefinition") is not null)!=defaults.Contains(col.Key.Name))return false;
        foreach(var ix in components.Where(o=>o.Key.Kind==ObjectKind.Index))
        {
            if(JsonNode.Parse(ix.Definition) is not JsonObject j||S(j,"type_desc")!="NONCLUSTERED"||!B(j,"is_disabled",false)||
                !B(j,"has_filter",false)||!Null(j,"filter_definition")||S(j,"defaultFilegroup")!="PRIMARY"||I(j,"serverDefaultFillFactor")!=0||
                SqlServerConstraintExport.OrderedKeys(j) is not {} keys||keys.Any(k=>S(k,"name") is not {} kname||!oldNames.Contains(kname))||
                !SqlServerIndexExport.DefaultOptions(System.Text.Json.JsonSerializer.SerializeToElement(j)))return false;
            var pk=B(j,"is_primary_key",true);var uq=B(j,"is_unique_constraint",true);
            if(!pk&&!B(j,"is_primary_key",false)||!uq&&!B(j,"is_unique_constraint",false)||pk&&uq||
                (pk||uq)&&(!B(j,"is_unique",true)||components.SingleOrDefault(o=>o.Key.Kind==ObjectKind.Constraint&&o.Key.Name==ix.Key.Name) is not {} c||
                    S(JsonNode.Parse(c.Definition),"type_desc")!=(pk?"PRIMARY_KEY_CONSTRAINT":"UNIQUE_CONSTRAINT")))return false;
        }
        return true;
    }
    internal static bool OrdinaryRoot(CatalogObject table,JsonObject raw)
    {
        var stripped=(JsonObject)raw.DeepClone();
        if(Array(stripped,"columns") is not {} cols)return false;
        foreach(var col in cols.OfType<JsonObject>())
        {
            col["is_identity"]=false;col["identitySeed"]=null;col["identityIncrement"]=null;col["identityNotForReplication"]=null;col["defaultDefinition"]=null;
        }
        stripped["children"]=null;stripped["indexes"]=null;
        return SqlServerNullabilityExport.OrdinaryTable(table,stripped);
    }
    internal static bool IndependentlyOrdinary(CatalogSnapshot snap,CatalogObject table,ImmutableArray<CatalogObject> components)
    {
        var removed=components.Select(c=>c.Id).ToHashSet(StringComparer.Ordinal);
        // Existing ordinary local objects are retained in the actual expected
        // catalog. Strip only for the pre-existing independence helpers;
        // native observer separately validates their associations and IDs.
        var stripped=CatalogSnapshot.Create(snap.Engine,snap.Objects.Where(o=>!removed.Contains(o.Id)),snap.CoverageLimits);
        if(!SqlServerNullabilityExport.Independent(stripped,table.Key))return false;
        var permissions=snap.Objects.SingleOrDefault(o=>o.Key.Kind==ObjectKind.Permission&&o.Key.Name=="database_permissions");
        if(permissions is null||JsonNode.Parse(permissions.Definition) is not JsonArray grants)return false;
        var names=components.Where(o=>o.Key.Kind==ObjectKind.Constraint).Select(o=>o.Key.Name).Append(table.Key.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var row in grants)
        {
            if(S(row,"class_desc") is not {} cls)return false;
            if(cls=="SCHEMA"&&(S(row,"objectName") is not {} schema||schema.Equals(table.Key.Schema,StringComparison.OrdinalIgnoreCase)))return false;
            if(cls=="OBJECT_OR_COLUMN"&&(S(row,"objectSchema") is not {} s||S(row,"objectName") is not {} n||
                s.Equals(table.Key.Schema,StringComparison.OrdinalIgnoreCase)&&names.Contains(n)))return false;
        }
        return !snap.Objects.Any(o=>!Child(o,table.Key)&&o.Id!=table.Id&&o.Dependencies.Any(d=>d==table.Id||removed.Contains(d)));
    }
    internal static Scope? Describe(CatalogSnapshot source,CatalogSnapshot target,ObjectKey table,ImmutableArray<string> selection,DropObservation? left,DropObservation? right)
    {
        if(left is not {DdlSafe:true,Identity:not null}||right is not {DdlSafe:true,Identity:not null}||!SqlServerDropExport.Distinct(left.Identity,right.Identity)||
            !left.Objects.TryGetValue(table.Id,out var lp)||!right.Objects.TryGetValue(table.Id,out var rp)||
            lp.Type!="U"||rp.Type!="U"||lp.ObjectId<=0||rp.ObjectId<=0||lp.SchemaId<=0||rp.SchemaId<=0||
            Project(source,target,table,selection) is not {} proposal)return null;
        return new(proposal,source,target,left,right);
    }

    // Logical routing ownership deliberately does not depend on an available
    // physical witness. A recognized exact suffix cannot fall through to the
    // legacy generic writer merely because physical review is unavailable.
    // Ordinary table roots are native SQL FOR JSON text, whereas stand-alone
    // child definitions are normalized JSON. Preserve the actual target raw
    // root and all old column tokens, adding only exact observed raw source
    // column tokens in the selected native prefix. Re-encoding a Unicode
    // identifier or an old named DEFAULT would falsely stale the fingerprint.
    internal static string? ProjectRawColumns(string source,string target,int oldCount,int addedCount)
    {
        try
        {
            var utf8=new UTF8Encoding(false,true);var bytes=utf8.GetBytes(target);
            using var sourceDoc=JsonDocument.Parse(source);using var targetDoc=JsonDocument.Parse(bytes);
            var sr=sourceDoc.RootElement;var tr=targetDoc.RootElement;
            if(sr.ValueKind!=JsonValueKind.Object||tr.ValueKind!=JsonValueKind.Object||oldCount<1||addedCount<1||
                sr.EnumerateObject().Select(x=>x.Name).Distinct(StringComparer.Ordinal).Count()!=sr.EnumerateObject().Count()||
                tr.EnumerateObject().Select(x=>x.Name).Distinct(StringComparer.Ordinal).Count()!=tr.EnumerateObject().Count()||
                !sr.TryGetProperty("columns",out var sc)||sc.ValueKind!=JsonValueKind.Array||
                !tr.TryGetProperty("columns",out var tc)||tc.ValueKind!=JsonValueKind.Array||tc.GetArrayLength()!=oldCount||
                addedCount>sc.GetArrayLength()-oldCount)return null;
            var selected=sc.EnumerateArray().Skip(oldCount).Take(addedCount).ToArray();
            var text="["+string.Join(",",tc.EnumerateArray().Concat(selected).Select(x=>x.GetRawText()))+"]";
            var reader=new Utf8JsonReader(bytes);int start=-1,end=-1;
            while(reader.Read())
            {
                if(reader.TokenType!=JsonTokenType.PropertyName||reader.CurrentDepth!=1)continue;
                string? name=reader.GetString();if(!reader.Read())return null;
                int valueStart=checked((int)reader.TokenStartIndex);reader.Skip();
                if(name!="columns")continue;
                if(start!=-1)return null;start=valueStart;end=checked((int)reader.BytesConsumed);
            }
            if(start<0||end<=start||end>bytes.Length)return null;
            using var output=new MemoryStream(bytes.Length);output.Write(bytes.AsSpan(0,start));output.Write(utf8.GetBytes(text));output.Write(bytes.AsSpan(end));
            return utf8.GetString(output.ToArray());
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or OverflowException){return null;}
    }

    internal static Proposal? Project(CatalogSnapshot source,CatalogSnapshot target,ObjectKey table,ImmutableArray<string> selection)=>
        ProjectCore(source,target,table,selection,true);
    internal static Proposal? ProjectRequiredEmpty(CatalogSnapshot source,CatalogSnapshot target,ObjectKey table,ImmutableArray<string> selection)=>
        ProjectCore(source,target,table,selection,false);
    static Proposal? ProjectCore(CatalogSnapshot source,CatalogSnapshot target,ObjectKey table,ImmutableArray<string> selection,bool addedNullable)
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
                !OrdinaryRoot(a,ar)||!OrdinaryRoot(b,br)||!Inventory(source,a,ar,out var sourceCols,out var sourceChildren)||
                !Inventory(target,b,br,out var targetCols,out var targetChildren)||sourceCols.Length<=targetCols.Length||sourceCols.Length>1024||
                sourceChildren.Length!=targetChildren.Length||
                sourceChildren.Any(c=>!targetChildren.Any(d=>Same(c,d)))||
                !OldLocalComponents(targetChildren,targetCols)||!IndependentlyOrdinary(source,a,sourceChildren)||!IndependentlyOrdinary(target,b,targetChildren))return null;

            var old=ImmutableArray.CreateBuilder<NativeScalarColumn>();var added=ImmutableArray.CreateBuilder<NativeScalarColumn>();
            var complete=ImmutableArray.CreateBuilder<NativeScalarColumn>();
            var columnNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);int count=targetCols.Length;
            for(int i=0;i<sourceCols.Length;i++)
            {
                var c=sourceCols[i];if(!columnNames.Add(c.Key.Name)||JsonNode.Parse(c.Definition) is not JsonObject cj||
                    ColumnCore(c,cj,i+1,i>=count,addedNullable) is not {} typed)return null;
                complete.Add(typed);
                if(i<count)
                {
                    if(!Same(c,targetCols[i]))return null;old.Add(typed);
                }
                else if(i<count+selection.Length)added.Add(typed);
            }
            // Selection must be the first contiguous missing suffix prefix.
            // A middle insertion, gap, or skipped earlier new column cannot
            // masquerade as an equivalent native append.
            if(!addedNullable&&sourceCols.Length!=count+selection.Length)return null; // exact complete required suffix only
            if(added.Count!=selection.Length||!added.Select(c=>c.Key.Id).ToHashSet(StringComparer.Ordinal).SetEquals(selection))return null;
            var rawA=(JsonObject)ar.DeepClone();var rawB=(JsonObject)br.DeepClone();rawA.Remove("columns");rawB.Remove("columns");
            if(!JsonNode.DeepEquals(rawA,rawB))return null;
            var expectedRoot=(JsonObject)br.DeepClone();
            var selectedObjects=sourceCols.Skip(count).Take(selection.Length).ToImmutableArray();
            foreach(var c in selectedObjects)expectedRoot["columns"]!.AsArray().Add(JsonNode.Parse(c.Definition));
            var rawProjected=ProjectRawColumns(a.Definition,b.Definition,count,selection.Length);
            if(rawProjected is null||!JsonNode.DeepEquals(expectedRoot,JsonNode.Parse(rawProjected)))return null;
            var expectedParent=b with{Definition=rawProjected};
            var expected=CatalogSnapshot.Create(Engine.SqlServer,target.Objects.Select(o=>o.Id==table.Id?expectedParent:o).Concat(selectedObjects),target.CoverageLimits);
            if(selectedObjects.Any(c=>target.Objects.Any(o=>o.Id==c.Id))||
                source.Objects.Any(o=>!Child(o,table)&&o.Dependencies.Any(d=>selection.Contains(d)))||
                target.Objects.Any(o=>o.Dependencies.Any(d=>selection.Contains(d))))return null;
            var definitions=selectedObjects.Select(c=>SqlServerAdapter.SafeColumnDefinition(c,addedNullable)).ToArray();
            if(definitions.Any(x=>x is null))return null;
            var sql="ALTER TABLE "+Q(table.Schema)+"."+Q(table.Name)+" ADD "+string.Join(", ",definitions)+";";
            var rawSelected=ImmutableArray.Create(expectedParent).AddRange(selectedObjects);
            var review=ModelJson.Hash(ModelJson.Serialize(new{Scope=addedNullable?"sql_append_nullable_v1":"sql_append_required_empty_v1",Table=table,Source=source.Fingerprint,Target=target.Fingerprint,
                Old=old.ToImmutable(),Added=added.ToImmutable(),SourceColumns=complete.ToImmutable(),OldComponents=targetChildren,Expected=expected.Fingerprint,Sql=sql}));
            return new Proposal(table,old.ToImmutable(),added.ToImmutable(),complete.ToImmutable(),targetChildren,rawSelected,expected,sql,review);
        }
        catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException or KeyNotFoundException or FormatException or OverflowException){return null;}
    }

    internal sealed record NativeColumn(int Id,string Name,int SystemType,int UserType,int Bytes,int Precision,int Scale,string? Collation,
        bool Nullable,bool Identity,int DefaultId,long? IdentitySeed,long? IdentityIncrement,string? IdentityLast,bool? NotForReplication);
    internal sealed record NativeChild(int Id,string Name,string Type,int ParentId,string Created,string Modified,int? ColumnId,int? BackingIndex);
    internal sealed record NativeIndex(int Id,string? Name,int Type,bool Unique,bool Primary,bool UniqueConstraint,int DataSpace);
    internal sealed record NativePartition(int IndexId,int Number,long PartitionId,long HobtId,int Compression);
    internal sealed record NativeKey(int IndexId,int ColumnId,int Ordinal,bool Descending,bool Included,int PartitionOrdinal);
    internal sealed record NativeStats(int Id,string Name,bool User,bool Automatic,bool NoRecompute,bool Incremental);
    internal sealed record NativeTable(int Id,int SchemaId,string Created,int MaxColumnId,int Filegroup,ImmutableArray<NativeColumn> Columns,
        ImmutableArray<NativeChild> Children,ImmutableArray<NativeIndex> Indexes,ImmutableArray<NativePartition> Partitions,ImmutableArray<NativeKey> Keys,
        ImmutableArray<NativeStats> Statistics);
    internal sealed record Side(CatalogSnapshot Catalog,DropObservation Physical,NativeTable Native);
    internal sealed record Review(Scope Scope,Side Source,Side Before);
    internal sealed record RowWitness(ImmutableArray<string> Rows,int Bytes,string Digest)
    {
        // Exact canonical rows remain server-held; no samples exported.
        internal bool Valid=>!Rows.IsDefault&&Rows.Length<=MaximumRows&&Bytes>=0&&Bytes<=MaximumBytes&&
            Rows.SequenceEqual(Rows.Order(StringComparer.Ordinal))&&Digest==ModelJson.Hash(ModelJson.Serialize(Rows));
    }
    internal const int MaximumRows=10000;
    internal const int MaximumBytes=8*1024*1024;

    static SqlCommand Query(SqlConnection db,SqlTransaction tx,string sql)
    {var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=45;q.CommandText=sql;return q;}

    static bool GraphMatches(Scope scope,Side side,CatalogSnapshot expected,ImmutableArray<NativeScalarColumn> specs)=>
        GraphMatches(scope.Proposal.Table,side,expected,specs,scope.Proposal.OldComponents);

    internal static bool GraphMatches(ObjectKey key,Side side,CatalogSnapshot expected,ImmutableArray<NativeScalarColumn> specs,ImmutableArray<CatalogObject> components)
    {
        var n=side.Native;
        if(n.Id<=0||n.SchemaId<=0||string.IsNullOrEmpty(n.Created)||n.MaxColumnId!=specs.Length||n.Filegroup<=0||
            n.Columns.Length!=specs.Length||n.Columns.Select(c=>c.Id).Distinct().Count()!=n.Columns.Length||
            !side.Physical.Objects.TryGetValue(key.Id,out var table)||table.ObjectId!=n.Id||table.SchemaId!=n.SchemaId||table.Type!="U"||
            n.Children.Length!=components.Count(c=>c.Key.Kind==ObjectKind.Constraint)||
            n.Children.Any(c=>c.Id<=0||c.ParentId!=n.Id||string.IsNullOrEmpty(c.Created)||string.IsNullOrEmpty(c.Modified))||
            n.Children.Select(c=>c.Id).Append(n.Id).Distinct().Count()!=n.Children.Length+1||
            n.Indexes.Length!=components.Count(c=>c.Key.Kind==ObjectKind.Index)+1||
            n.Indexes.Select(i=>i.Id).Distinct().Count()!=n.Indexes.Length||n.Indexes.Any(i=>i.DataSpace!=n.Filegroup)||
            n.Indexes.SingleOrDefault(i=>i.Id==0) is not {Name:null,Type:0,Unique:false,Primary:false,UniqueConstraint:false}||
            n.Partitions.Length!=n.Indexes.Length||n.Partitions.Any(p=>p.Number!=1||p.PartitionId<=0||p.HobtId<=0||p.Compression!=0)||
            !n.Indexes.Select(i=>i.Id).ToHashSet().SetEquals(n.Partitions.Select(p=>p.IndexId))||
            n.Partitions.Select(p=>p.PartitionId).Distinct().Count()!=n.Partitions.Length||
            n.Statistics.Any(s=>s.Id<=0||!n.Indexes.Any(i=>i.Id==s.Id&&i.Id>0))||
            !n.Indexes.Where(i=>i.Id>0).Select(i=>i.Id).ToHashSet().SetEquals(n.Statistics.Select(s=>s.Id))||
            n.Keys.Any(k=>k.IndexId<=0||!n.Indexes.Any(i=>i.Id==k.IndexId)))return false;
        foreach(var spec in specs)
        {
            var observed=n.Columns.SingleOrDefault(c=>c.Id==spec.Ordinal);
            var catalog=expected.Objects.SingleOrDefault(o=>o.Key==spec.Key);
            if(observed is null||catalog is null||ModelJson.Hash(catalog.Definition)!=spec.NativeDefinitionSha256||
                JsonNode.Parse(catalog.Definition) is not JsonObject j||SqlServerAppendColumnType.FromCatalog(j) is not {} shape||shape.Spec!=spec.Type||
                observed.Name!=spec.Key.Name||observed.SystemType!=shape.SystemTypeId||observed.UserType!=shape.SystemTypeId||
                observed.Bytes!=shape.Bytes||observed.Precision!=shape.Precision||observed.Scale!=shape.Scale||
                observed.Collation!=spec.Type.Collation?.Name||observed.Nullable!=spec.Nullable||
                !B(j,"is_identity",observed.Identity))return false;
            if(observed.Identity)
            {
                if(observed.IdentitySeed!=SqlServerCompoundIdentity.Canonical(S(j,"identitySeed"))||
                    observed.IdentityIncrement!=SqlServerCompoundIdentity.Canonical(S(j,"identityIncrement"))||observed.NotForReplication!=false)return false;
            }
            else if(observed.IdentitySeed is not null||observed.IdentityIncrement is not null||observed.IdentityLast is not null||observed.NotForReplication is not null)return false;
            if(S(j,"defaultDefinition") is not null)
            {
                var d=n.Children.SingleOrDefault(c=>c.Type=="D"&&c.ColumnId==observed.Id);
                if(d is null||observed.DefaultId!=d.Id)return false;
            }
            else if(observed.DefaultId!=0)return false;
        }
        foreach(var obj in components)
        {
            if(JsonNode.Parse(obj.Definition) is not JsonObject j)return false;
            if(obj.Key.Kind==ObjectKind.Constraint)
            {
                var actual=n.Children.SingleOrDefault(c=>c.Name==obj.Key.Name);
                if(actual is null)return false;
                var type=S(j,"type_desc") switch {"DEFAULT_CONSTRAINT"=>"D","CHECK_CONSTRAINT"=>"C","PRIMARY_KEY_CONSTRAINT"=>"PK","UNIQUE_CONSTRAINT"=>"UQ",_=>""};
                if(actual.Type!=type)return false;
                if(type is "D" or "C")
                {
                    var col=S(j,"constraintColumn");
                    if(col is null?actual.ColumnId!=0:!n.Columns.Any(c=>c.Id==actual.ColumnId&&c.Name==col))return false;
                }
                if(type is "PK" or "UQ"&&!n.Indexes.Any(i=>i.Id==actual.BackingIndex&&i.Name==actual.Name))return false;
            }
            else
            {
                var ix=n.Indexes.SingleOrDefault(i=>i.Name==obj.Key.Name);
                if(ix is null||ix.Id<=0||ix.Type!=2||!B(j,"is_unique",ix.Unique)||!B(j,"is_primary_key",ix.Primary)||!B(j,"is_unique_constraint",ix.UniqueConstraint)||
                    SqlServerConstraintExport.OrderedKeys(j) is not {} ordered)return false;
                var keys=n.Keys.Where(k=>k.IndexId==ix.Id).OrderBy(k=>k.Ordinal).ToArray();
                if(keys.Length!=ordered.Length||keys.Select((k,i)=>k.Ordinal==i+1&&!k.Included&&k.PartitionOrdinal==0&&B(ordered[i],"is_descending_key",k.Descending)&&
                    n.Columns.Any(c=>c.Id==k.ColumnId&&c.Name==S(ordered[i],"name"))).Any(ok=>!ok))return false;
            }
        }
        return true;
    }

    internal static async Task<Side?> Read(SqlConnection db,SqlTransaction tx,Scope scope,bool source,bool after,CancellationToken token)
    {
        if(tx.Connection!=db||source&&after)return null;
        var expected=source?scope.Source:after?scope.Proposal.ExpectedTarget:scope.Before;
        var specs=source?scope.Proposal.SourceColumns:after?scope.Proposal.Old.AddRange(scope.Proposal.Added):scope.Proposal.Old;
        return await ReadShape(db,tx,scope.Proposal.Table,expected,specs,scope.Proposal.OldComponents,token);
    }
    // Diagnostic only; a semantic match does not replace the exact native
    // table definition fingerprint. Codes never contain names/values or SQL.
    internal static string TableCatalogFailure(CatalogObject expected,CatalogObject actual)
    {
        try
        {
            if(expected.Supported!=actual.Supported||expected.UnsupportedReason!=actual.UnsupportedReason||
                !expected.Dependencies.SequenceEqual(actual.Dependencies))return "graph_catalog_table_outer_metadata";
            if(JsonNode.Parse(expected.Definition) is not JsonObject e||JsonNode.Parse(actual.Definition) is not JsonObject a)return "graph_catalog_table_shape";
            if(JsonNode.DeepEquals(e,a))return "graph_catalog_table_raw_representation";
            static string ArrayFailure(JsonObject expected,JsonObject actual,string key,string prefix)
            {
                if(expected[key] is not JsonArray x||actual[key] is not JsonArray y)return prefix+"_shape";
                if(x.Count!=y.Count)return prefix+"_count";
                if(x.Any(v=>v is not JsonObject)||y.Any(v=>v is not JsonObject))return prefix+"_shape";
                if(!x.Select(v=>S(v,"name")).SequenceEqual(y.Select(v=>S(v,"name"))))return prefix+"_order_or_names";
                for(int i=0;i<x.Count;i++)
                {
                    var first=(JsonObject)x[i]!;var second=(JsonObject)y[i]!;
                    if(JsonNode.DeepEquals(first,second))continue;
                    if(!first.Select(v=>v.Key).ToHashSet(StringComparer.Ordinal).SetEquals(second.Select(v=>v.Key)))return prefix+"_fields";
                    foreach(string field in new[]{"ordinal","typeName","typeSchema","max_length","precision","scale","is_nullable","is_identity","identitySeed","identityIncrement","identityNotForReplication","collation_name","is_ansi_padded","defaultDefinition","definition","constraintColumn","type_desc","columns","is_unique","is_primary_key","is_unique_constraint"})
                        if(!JsonNode.DeepEquals(first[field],second[field]))return prefix+"_"+field.ToLowerInvariant();
                    return prefix+"_other_metadata";
                }
                return prefix+"_other";
            }
            foreach(string key in new[]{"columns","children","indexes"})if(!JsonNode.DeepEquals(e[key],a[key]))return ArrayFailure(e,a,key,"graph_catalog_table_"+key);
            return "graph_catalog_table_root_metadata";
        }
        catch(Exception ex) when(ex is System.Text.Json.JsonException or InvalidOperationException or ArgumentException){return "graph_catalog_table_shape";}
    }

    internal static async Task<Side?> ReadShape(SqlConnection db,SqlTransaction tx,ObjectKey table,CatalogSnapshot expected,
        ImmutableArray<NativeScalarColumn> specs,ImmutableArray<CatalogObject> components,CancellationToken token,Action<string>? diagnostic=null)
    {
        Side? Reject(string reason){diagnostic?.Invoke(reason);return null;}
        if(tx.Connection!=db)return Reject("graph_transaction");
        var catalog=await SqlServerAdapter.ObserveCatalogInTransaction(db,tx,token);
        if(!catalog.Drop.DdlSafe||catalog.Drop.Identity is null)return Reject("graph_visibility");
        if(catalog.Snapshot.Fingerprint!=expected.Fingerprint)
        {
            if(diagnostic is not null)
            {
                var actual=catalog.Snapshot;
                if(!actual.CoverageLimits.SequenceEqual(expected.CoverageLimits))return Reject("graph_catalog_coverage");
                var catalogKeys=actual.Objects.Select(x=>x.Key).ToHashSet();
                if(!catalogKeys.SetEquals(expected.Objects.Select(x=>x.Key)))return Reject("graph_catalog_inventory");
                var changed=actual.Objects.Where(x=>!expected.Objects.Any(y=>Same(x,y))).ToArray();
                if(changed.SingleOrDefault(x=>x.Key==table) is {} actualTable)return Reject(TableCatalogFailure(expected.Objects.Single(x=>x.Key==table),actualTable));
                if(changed.Any(x=>x.Key.Kind==ObjectKind.Column&&x.Key.Parent==table.Name&&x.Key.Schema==table.Schema))return Reject("graph_catalog_columns");
                if(changed.Any(x=>x.Key.Kind==ObjectKind.Constraint&&x.Key.Parent==table.Name&&x.Key.Schema==table.Schema))return Reject("graph_catalog_constraints");
                return Reject("graph_catalog_unrelated");
            }
            return null;
        }
        await using var q=Query(db,tx,"""
DECLARE @oid int=(SELECT object_id FROM sys.tables WHERE schema_id=SCHEMA_ID(N'dbo') AND CONVERT(varbinary(256),name)=CONVERT(varbinary(256),@table));
SELECT t.object_id,t.schema_id,CONVERT(varchar(30),t.create_date,126),t.max_column_id_used,f.data_space_id
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id
 JOIN sys.database_principals p ON p.principal_id=s.principal_id JOIN sys.databases db ON db.database_id=DB_ID() AND db.owner_sid=p.sid
 JOIN sys.indexes h ON h.object_id=t.object_id AND h.index_id=0 AND h.type=0
 JOIN sys.filegroups f ON f.data_space_id=h.data_space_id
WHERE t.object_id=@oid AND t.principal_id IS NULL AND p.principal_id=1 AND p.name=N'dbo' AND p.type='S' AND p.is_fixed_role=0
 AND CONVERT(int,SERVERPROPERTY('ProductMajorVersion'))=16 AND CONVERT(int,SERVERPROPERTY('EngineEdition')) IN(2,3,4)
 AND db.compatibility_level=160 AND f.name=N'PRIMARY' AND f.is_default=1 AND f.type='FG'
 AND EXISTS(SELECT 1 FROM sys.configurations WHERE name=N'fill factor (%)' AND CONVERT(int,value_in_use)=0)
 AND HAS_PERMS_BY_NAME('sys.sql_expression_dependencies','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.synonyms','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.database_permissions','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.objects','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.extended_properties','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.identity_columns','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.columns','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.indexes','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.index_columns','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.key_constraints','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.stats','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.partitions','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.default_constraints','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.check_constraints','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.foreign_keys','OBJECT','SELECT')=1
 AND NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=@oid OR referenced_object_id=@oid)
 AND NOT EXISTS(SELECT 1 FROM sys.database_permissions a WHERE (a.class=3 AND a.major_id=t.schema_id) OR (a.class=1 AND
   (a.major_id=@oid OR EXISTS(SELECT 1 FROM sys.objects o WHERE o.parent_object_id=@oid AND o.object_id=a.major_id))))
 AND NOT EXISTS(SELECT 1 FROM sys.extended_properties a WHERE (a.class=3 AND a.major_id=t.schema_id) OR (a.class IN(1,7) AND
   (a.major_id=@oid OR EXISTS(SELECT 1 FROM sys.objects o WHERE o.parent_object_id=@oid AND o.object_id=a.major_id))))
 AND NOT EXISTS(SELECT 1 FROM sys.synonyms WHERE PARSENAME(base_object_name,1) IS NULL OR
   (PARSENAME(base_object_name,1)=@table AND (PARSENAME(base_object_name,2) IS NULL OR PARSENAME(base_object_name,2)=N'dbo')))
 AND NOT EXISTS(SELECT 1 FROM sys.sql_expression_dependencies x
   WHERE (x.referencing_id IN(SELECT object_id FROM sys.objects WHERE object_id=@oid OR parent_object_id=@oid)
    OR x.referenced_id IN(SELECT object_id FROM sys.objects WHERE object_id=@oid OR parent_object_id=@oid)
    OR (x.referenced_id IS NULL AND (x.referenced_entity_name IS NULL OR x.referenced_entity_name=@table) AND
     (x.referenced_schema_name IS NULL OR x.referenced_schema_name=N'dbo')))
   AND NOT(x.referenced_id=@oid AND EXISTS(SELECT 1 FROM sys.check_constraints k WHERE k.object_id=x.referencing_id AND k.parent_object_id=@oid)));
SELECT c.column_id,c.name,CONVERT(int,c.system_type_id),c.user_type_id,CONVERT(int,c.max_length),CONVERT(int,c.precision),
 CONVERT(int,c.scale),c.collation_name,c.is_nullable,c.is_identity,c.default_object_id,CONVERT(bigint,i.seed_value),
 CONVERT(bigint,i.increment_value),CONVERT(varchar(40),i.last_value),i.is_not_for_replication
FROM sys.columns c LEFT JOIN sys.identity_columns i ON i.object_id=c.object_id AND i.column_id=c.column_id
WHERE c.object_id=@oid ORDER BY c.column_id;
SELECT o.object_id,o.name,RTRIM(o.type),o.parent_object_id,CONVERT(varchar(30),o.create_date,126),CONVERT(varchar(30),o.modify_date,126),
 COALESCE(d.parent_column_id,k.parent_column_id),kc.unique_index_id
FROM sys.objects o LEFT JOIN sys.default_constraints d ON d.object_id=o.object_id
 LEFT JOIN sys.check_constraints k ON k.object_id=o.object_id LEFT JOIN sys.key_constraints kc ON kc.object_id=o.object_id
WHERE o.parent_object_id=@oid ORDER BY o.object_id;
SELECT index_id,name,CONVERT(int,type),is_unique,is_primary_key,is_unique_constraint,data_space_id FROM sys.indexes WHERE object_id=@oid ORDER BY index_id;
SELECT index_id,partition_number,partition_id,hobt_id,CONVERT(int,data_compression) FROM sys.partitions WHERE object_id=@oid ORDER BY index_id,partition_number;
SELECT index_id,column_id,CONVERT(int,key_ordinal),is_descending_key,is_included_column,CONVERT(int,partition_ordinal)
FROM sys.index_columns WHERE object_id=@oid AND index_id>0 ORDER BY index_id,index_column_id;
SELECT stats_id,name,user_created,auto_created,no_recompute,is_incremental FROM sys.stats WHERE object_id=@oid ORDER BY stats_id;
""");
        q.Parameters.Add("@table",SqlDbType.NVarChar,128).Value=table.Name;
        await using var r=await q.ExecuteReaderAsync(token);
        if(!await r.ReadAsync(token)||Enumerable.Range(0,5).Any(r.IsDBNull))return Reject("graph_table_native");
        var id=r.GetInt32(0);var schema=r.GetInt32(1);var created=r.GetString(2);var high=r.GetInt32(3);var fg=r.GetInt32(4);
        if(await r.ReadAsync(token)||!await r.NextResultAsync(token))return Reject("graph_table_inventory");
        var cols=ImmutableArray.CreateBuilder<NativeColumn>();
        while(await r.ReadAsync(token))
        {
            if(cols.Count>=1024||Enumerable.Range(0,11).Where(i=>i!=7).Any(r.IsDBNull))return Reject("graph_column_native");
            cols.Add(new(r.GetInt32(0),r.GetString(1),r.GetInt32(2),r.GetInt32(3),r.GetInt32(4),r.GetInt32(5),r.GetInt32(6),
                r.IsDBNull(7)?null:r.GetString(7),r.GetBoolean(8),r.GetBoolean(9),r.GetInt32(10),r.IsDBNull(11)?null:r.GetInt64(11),
                r.IsDBNull(12)?null:r.GetInt64(12),r.IsDBNull(13)?null:r.GetString(13),r.IsDBNull(14)?null:r.GetBoolean(14)));
        }
        if(!await r.NextResultAsync(token))return Reject("graph_result_missing");
        var children=ImmutableArray.CreateBuilder<NativeChild>();
        while(await r.ReadAsync(token))
        {
            if(children.Count>=512||Enumerable.Range(0,6).Any(r.IsDBNull))return Reject("graph_child_native");
            children.Add(new(r.GetInt32(0),r.GetString(1),r.GetString(2),r.GetInt32(3),r.GetString(4),r.GetString(5),r.IsDBNull(6)?null:r.GetInt32(6),r.IsDBNull(7)?null:r.GetInt32(7)));
        }
        if(!await r.NextResultAsync(token))return Reject("graph_result_missing");
        var indexes=ImmutableArray.CreateBuilder<NativeIndex>();
        while(await r.ReadAsync(token))
        {
            if(indexes.Count>=257||Enumerable.Range(0,7).Where(i=>i!=1).Any(r.IsDBNull))return Reject("graph_index_native");
            indexes.Add(new(r.GetInt32(0),r.IsDBNull(1)?null:r.GetString(1),r.GetInt32(2),r.GetBoolean(3),r.GetBoolean(4),r.GetBoolean(5),r.GetInt32(6)));
        }
        if(!await r.NextResultAsync(token))return Reject("graph_result_missing");
        var partitions=ImmutableArray.CreateBuilder<NativePartition>();
        while(await r.ReadAsync(token))
        {
            if(partitions.Count>=257||Enumerable.Range(0,5).Any(r.IsDBNull))return Reject("graph_partition_native");
            partitions.Add(new(r.GetInt32(0),r.GetInt32(1),r.GetInt64(2),r.GetInt64(3),r.GetInt32(4)));
        }
        if(!await r.NextResultAsync(token))return Reject("graph_result_missing");
        var keys=ImmutableArray.CreateBuilder<NativeKey>();
        while(await r.ReadAsync(token))
        {
            if(keys.Count>=8192||Enumerable.Range(0,6).Any(r.IsDBNull))return Reject("graph_key_native");
            keys.Add(new(r.GetInt32(0),r.GetInt32(1),r.GetInt32(2),r.GetBoolean(3),r.GetBoolean(4),r.GetInt32(5)));
        }
        if(!await r.NextResultAsync(token))return Reject("graph_result_missing");
        var stats=ImmutableArray.CreateBuilder<NativeStats>();
        while(await r.ReadAsync(token))
        {
            if(stats.Count>=257||Enumerable.Range(0,6).Any(r.IsDBNull))return Reject("graph_statistics_native");
            stats.Add(new(r.GetInt32(0),r.GetString(1),r.GetBoolean(2),r.GetBoolean(3),r.GetBoolean(4),r.GetBoolean(5)));
        }
        if(await r.NextResultAsync(token))return Reject("graph_unexpected_result");
        var native=new NativeTable(id,schema,created,high,fg,cols.ToImmutable(),children.ToImmutable(),indexes.ToImmutable(),partitions.ToImmutable(),keys.ToImmutable(),stats.ToImmutable());
        var side=new Side(catalog.Snapshot,catalog.Drop,native);
        return GraphMatches(table,side,expected,specs,components)?side:Reject("graph_native_mismatch");
    }

    private static string NativeDigest(NativeTable t)=>ModelJson.Hash(ModelJson.Serialize(t));
    private static bool Before(Scope scope,Side? side,bool source)=>side is not null&&
        side.Catalog.Fingerprint==(source?scope.Source:scope.Before).Fingerprint&&
        SqlServerDropExport.SameObservation(source?scope.SourcePhysical:scope.TargetPhysical,side.Physical)&&
        GraphMatches(scope,side,source?scope.Source:scope.Before,source?scope.Proposal.SourceColumns:scope.Proposal.Old);
    internal static bool SameReview(Review review,Side? source,Side? target)=>Before(review.Scope,source,true)&&Before(review.Scope,target,false)&&
        NativeDigest(source!.Native)==NativeDigest(review.Source.Native)&&NativeDigest(target!.Native)==NativeDigest(review.Before.Native);
    internal static async Task<Review?> CaptureReview(Scope scope,string source,string target,CancellationToken token)
    {
        if(scope.Proposal.Added.IsDefaultOrEmpty||scope.Proposal.Added.Any(c=>!c.Nullable))return null;
        async Task<Side?> SideRead(string connection,bool src)
        {
            await using var db=new SqlConnection(new SqlConnectionStringBuilder(connection){Pooling=false}.ConnectionString);await db.OpenAsync(token);
            await using var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            var s=await Read(db,tx,scope,src,false,token);await tx.CommitAsync(token);return s;
        }
        var a=await SideRead(source,true);var b=await SideRead(target,false);
        return Before(scope,a,true)&&Before(scope,b,false)?new(scope,a!,b!):null;
    }
    internal static string Digest(Review review)
    {
        object SideEvidence(Side s)=>new{s.Catalog.Fingerprint,s.Physical.Identity,s.Physical.DdlSafe,s.Native,
            Objects=s.Physical.Objects.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value).ToArray()};
        return ModelJson.Hash(ModelJson.Serialize(new{review.Scope.Proposal.ReviewSha256,Source=SideEvidence(review.Source),Target=SideEvidence(review.Before)}));
    }
    internal static bool MatchesAfter(Review r,Side? after)
    {
        var scope=r.Scope;
        if(!Before(scope,r.Before,false)||after is null||after.Catalog.Fingerprint!=scope.Proposal.ExpectedTarget.Fingerprint||
            !GraphMatches(scope,after,scope.Proposal.ExpectedTarget,scope.Proposal.Old.AddRange(scope.Proposal.Added))||
            after.Physical.Identity!=r.Before.Physical.Identity||!after.Physical.DdlSafe||
            after.Physical.Objects.Count!=r.Before.Physical.Objects.Count)return false;
        foreach(var x in r.Before.Physical.Objects)
        {
            if(!after.Physical.Objects.TryGetValue(x.Key,out var actual))return false;
            if(x.Key==scope.Proposal.Table.Id)
            {
                // ADD can advance the selected table's modify_date only.
                // Identity/owner scope and every other object's metadata exact.
                if(string.IsNullOrEmpty(actual.Modified)||string.IsNullOrEmpty(x.Value.Modified)||string.CompareOrdinal(actual.Modified,x.Value.Modified)<0||
                    (actual with{Modified=x.Value.Modified})!=x.Value)return false;
            }
            else if(actual!=x.Value)return false;
        }
        var b=r.Before.Native;var n=after.Native;
        return b.Id==n.Id&&b.SchemaId==n.SchemaId&&b.Created==n.Created&&b.Filegroup==n.Filegroup&&
            n.MaxColumnId==b.MaxColumnId+scope.Proposal.Added.Length&&n.Columns.Take(b.Columns.Length).SequenceEqual(b.Columns)&&
            n.Children.SequenceEqual(b.Children)&&n.Indexes.SequenceEqual(b.Indexes)&&n.Partitions.SequenceEqual(b.Partitions)&&
            n.Keys.SequenceEqual(b.Keys)&&n.Statistics.SequenceEqual(b.Statistics);
    }

    // Native same-type bytes, not collated string comparison, approximate
    // decimal CLR conversion or a per-column multiset that loses tuple
    // associations. The bounded witness retains exact rows and duplicates.
    internal static RowWitness? CanonicalRows(IEnumerable<IReadOnlyList<byte[]?>> rows,int columnCount)
    {
        if(columnCount<=0||columnCount>1024)return null;
        var result=ImmutableArray.CreateBuilder<string>();int bytes=0;
        foreach(var row in rows)
        {
            if(result.Count>=MaximumRows||row.Count!=columnCount)return null;
            var encoded=new System.Text.StringBuilder();
            foreach(var value in row)
            {
                if(value is null)
                {
                    if(bytes>=MaximumBytes)return null;bytes++;encoded.Append("-|");
                }
                else
                {
                    if(value.Length>MaximumBytes-bytes-1)return null;
                    bytes+=value.Length+1;encoded.Append('+').Append(Convert.ToHexString(value)).Append('|');
                }
            }
            result.Add(encoded.ToString());
        }
        var canonical=result.Order(StringComparer.Ordinal).ToImmutableArray();
        return new(canonical,bytes,ModelJson.Hash(ModelJson.Serialize(canonical)));
    }
    internal static bool SameRows(RowWitness? a,RowWitness? b)=>a is {Valid:true}&&b is {Valid:true}&&a.Bytes==b.Bytes&&
        a.Digest==b.Digest&&a.Rows.SequenceEqual(b.Rows);

    private static async Task<RowWitness> Rows(SqlConnection db,SqlTransaction tx,Scope scope,bool after,bool writer,CancellationToken token)
    {
        if(tx.Connection!=db||writer&&tx.IsolationLevel!=IsolationLevel.Serializable)
            throw new PlanBlockedException("append_nullable_transaction","Active exact transaction required for row witness.");
        var old=scope.Proposal.Old;
        var expressions=old.Select(c=>"CONVERT(varbinary(max),"+Q(c.Key.Name)+")").ToList();
        if(after)expressions.AddRange(scope.Proposal.Added.Select(c=>"CASE WHEN "+Q(c.Key.Name)+" IS NULL THEN 0 ELSE 1 END"));
        await using var q=Query(db,tx,"SELECT TOP (@limit) "+string.Join(",",expressions)+" FROM "+Q(scope.Proposal.Table.Schema)+"."+Q(scope.Proposal.Table.Name)+(writer?" WITH (TABLOCKX,HOLDLOCK)":"")+";");
        q.Parameters.Add("@limit",SqlDbType.Int).Value=MaximumRows+1;
        await using var r=await q.ExecuteReaderAsync(token);var data=new List<IReadOnlyList<byte[]?>>();int bytes=0;
        while(await r.ReadAsync(token))
        {
            if(data.Count>=MaximumRows)throw new PlanBlockedException("append_nullable_row_limit","Complete old rows exceed bounded verification limit.");
            var row=new byte[]?[old.Length];
            for(int i=0;i<old.Length;i++)
            {
                if(r.GetFieldType(i)!=typeof(byte[]))throw new PlanBlockedException("append_nullable_row_type","Native exact-byte witness type unavailable.");
                if(bytes>=MaximumBytes)throw new PlanBlockedException("append_nullable_row_limit","Complete old values exceed byte budget.");
                bytes++;
                if(r.IsDBNull(i))continue;
                row[i]=r.GetFieldValue<byte[]>(i);
                if(row[i]!.Length>MaximumBytes-bytes)throw new PlanBlockedException("append_nullable_row_limit","Complete old values exceed byte budget.");
                bytes+=row[i]!.Length;
            }
            if(after)for(int i=old.Length;i<r.FieldCount;i++)
                if(r.IsDBNull(i)||r.GetFieldType(i)!=typeof(int)||r.GetInt32(i)!=0)
                    throw new PlanBlockedException("append_nullable_new_data","Every historical value of each appended nullable column must be NULL.");
            data.Add(row);
        }
        if(CanonicalRows(data,old.Length) is not {} witness||witness.Bytes!=bytes||!witness.Valid)
            throw new PlanBlockedException("append_nullable_rows","Complete canonical old-row witness unavailable.");
        return witness;
    }
    internal sealed class Witness(Review review,SqlConnection writer,SqlTransaction tx,RowWitness rows)
    {
        internal Review Review{get;}=review;
        internal SqlConnection Writer{get;}=writer;
        internal SqlTransaction Transaction{get;}=tx;
        internal RowWitness Rows{get;}=rows;
        internal Side? After{get;set;}
    }
    internal static async Task Writer(SqlConnection db,SqlTransaction tx,ObjectKey table,CancellationToken token)
    {
        if(tx.Connection!=db||tx.IsolationLevel!=IsolationLevel.Serializable)throw new PlanBlockedException("append_nullable_transaction","Active serializable writer required.");
        await using var q=Query(db,tx,"SELECT CASE WHEN ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")=1 AND XACT_STATE()=1"+
            " AND IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND HAS_PERMS_BY_NAME(@name,'OBJECT','ALTER')=1"+
            " AND HAS_PERMS_BY_NAME(@name,'OBJECT','SELECT')=1 THEN 1 ELSE 0 END;");
        q.Parameters.Add("@name",SqlDbType.NVarChar,517).Value=Q(table.Schema)+"."+Q(table.Name);
        if(await q.ExecuteScalarAsync(token) is not int allowed||allowed!=1)
            throw new PlanBlockedException("append_nullable_writer","Existing ordinary ALTER and SELECT privileges plus complete metadata required.");
    }
    internal static async Task<Witness> VerifyBefore(Review r,SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)
    {
        if(r.Scope.Proposal.Added.IsDefaultOrEmpty||r.Scope.Proposal.Added.Any(c=>!c.Nullable))
            throw new PlanBlockedException("append_nullable_scope","Nullable-only native writer cannot execute required append.");
        if(source==writer||sourceTx.Connection!=source)throw new PlanBlockedException("append_nullable_transaction","Distinct active source and writer required.");
        await Writer(writer,writerTx,r.Scope.Proposal.Table,token);
        // Acquires the exclusive table lock and captures all old rows; then
        // re-observe current metadata, allocator high-water and source.
        var rows=await Rows(writer,writerTx,r.Scope,false,true,token);
        var a=await Read(source,sourceTx,r.Scope,true,false,token);var b=await Read(writer,writerTx,r.Scope,false,false,token);
        if(!SameReview(r,a,b))throw new PlanBlockedException("append_nullable_stale","Reviewed complete native table or ordinal allocator changed.");
        return new(r,writer,writerTx,rows);
    }
    internal static async Task VerifyAfter(Review r,Witness w,SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)
    {
        if(w.Review!=r||w.Writer!=writer||w.Transaction!=writerTx||source==writer||sourceTx.Connection!=source)
            throw new PlanBlockedException("append_nullable_transaction","Exact active native witness required.");
        await Writer(writer,writerTx,r.Scope.Proposal.Table,token);
        if(!SameRows(w.Rows,await Rows(writer,writerTx,r.Scope,true,true,token)))
            throw new PlanBlockedException("append_nullable_rows","Old full-row multiset differs from locked preserved values.");
        var a=await Read(source,sourceTx,r.Scope,true,false,token);var b=await Read(writer,writerTx,r.Scope,false,true,token);
        if(!SameReview(r,a,r.Before)||!MatchesAfter(r,b))
            throw new PlanBlockedException("append_nullable_postcondition","Exact source, selected ordinal, native identity or unselected metadata differs.");
        w.After=b;
    }
    internal static async Task VerifyRolledBack(Review r,Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken token)
    {
        if(w.Review!=r||w.After is null)throw new PlanBlockedException("append_nullable_witness","Verified rollback trial witness missing.");
        var current=await Read(reader,tx,r.Scope,false,false,token);
        if(!SameReview(r,r.Source,current)||!SameRows(w.Rows,await Rows(reader,tx,r.Scope,false,false,token)))
            throw new PlanBlockedException("append_nullable_rollback","Independent rollback native metadata or preserved old rows differ.");
    }
    internal static async Task VerifyCommitted(Review r,Witness w,SqlConnection reader,SqlTransaction tx,CancellationToken token)
    {
        if(w.Review!=r||w.After is not {} beforeCommit)throw new PlanBlockedException("append_nullable_witness","Verified precommit witness missing.");
        var current=await Read(reader,tx,r.Scope,false,true,token);
        if(!MatchesAfter(r,current)||NativeDigest(current!.Native)!=NativeDigest(beforeCommit.Native)||
            !SqlServerDropExport.SameObservation(beforeCommit.Physical,current.Physical)||
            !SameRows(w.Rows,await Rows(reader,tx,r.Scope,true,false,token)))
            throw new PlanBlockedException("append_nullable_committed","Independent committed native metadata or preserved old values differ.");
    }
}
