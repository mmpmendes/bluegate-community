using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DbCompare.SqlServer;

internal static partial class SqlServerConstraintExport
{
    private static bool True(JsonNode? n,string p)=>n?[p] is JsonValue v&&v.TryGetValue<bool>(out var b)&&b;
    private static bool IntIs(JsonNode? n,string p,int expected)=>n?[p] is JsonValue v&&v.TryGetValue<int>(out var i)&&i==expected;
    internal static JsonObject[]? OrderedKeys(JsonObject i)
    {
        if(i["columns"] is not JsonArray columns)return null;
        var keys=columns.OfType<JsonObject>().OrderBy(c=>c["key_ordinal"]?.GetValue<int>()??-1).ToArray();
        if(keys.Length==0||keys.Length!=columns.Count||keys.Where((k,n)=>!IntIs(k,"key_ordinal",n+1)||!IntIs(k,"partition_ordinal",0)||!False(k,"is_included_column")||Text(k,"name") is null||k["is_descending_key"] is not JsonValue).Any())return null;
        return keys;
    }
    // KeyOrForeign has already validated trusted NO ACTION FK or the exact
    // ordinary key/index candidate. Only nonclustered keys are auto eligible;
    // clustered heap creation remains a physical-reorganization manual export.
    private static bool AutoKeyOrForeign(CatalogObject o,CatalogObject parent)
    {
        var c=JsonNode.Parse(o.Definition);
        if(Text(c,"type_desc")=="FOREIGN_KEY_CONSTRAINT")return true;
        if(Text(c,"type_desc") is not ("PRIMARY_KEY_CONSTRAINT" or "UNIQUE_CONSTRAINT"))return false;
        var root=JsonNode.Parse(parent.Definition)?.AsObject();
        return root is not null&&KnownArray(root,"indexes") is { } indexes&&indexes.OfType<JsonObject>().SingleOrDefault(x=>Text(x,"name")==o.Key.Name) is { } i&&Text(i,"type_desc")=="NONCLUSTERED";
    }
    private static string? KeyOrForeign(CatalogObject o,CatalogObject sourceTable,CatalogObject targetTable,CatalogSnapshot source,CatalogSnapshot target)
    {
        var a=JsonNode.Parse(sourceTable.Definition)?.AsObject();var b=JsonNode.Parse(targetTable.Definition)?.AsObject();var c=JsonNode.Parse(o.Definition)?.AsObject();
        if(a is null||b is null||c is null||!Ordinary(sourceTable,a)||!Ordinary(targetTable,b)||
            a["columns"] is not JsonArray ac||b["columns"] is not JsonArray bc||!JsonNode.DeepEquals(ac,bc)||
            KnownArray(a,"children") is not JsonArray ach||KnownArray(b,"children") is not JsonArray bch||
            KnownArray(a,"indexes") is not JsonArray ai||KnownArray(b,"indexes") is not JsonArray bi||
            !SameTargetSubset(ach,bch)||!SameTargetSubset(ai,bi)||o.Key.Name.StartsWith("<system-generated:",StringComparison.Ordinal)||Text(c,"name")!=o.Key.Name)return null;
        a.Remove("children");b.Remove("children");a.Remove("indexes");b.Remove("indexes");if(!JsonNode.DeepEquals(a,b))return null;
        var kind=Text(c,"type_desc");
        var cols=ac.OfType<JsonObject>().Where(OrdinaryColumn).ToDictionary(i=>Text(i,"name")!,StringComparer.Ordinal);
        if(kind is "PRIMARY_KEY_CONSTRAINT" or "UNIQUE_CONSTRAINT")
        {
            var pk=kind=="PRIMARY_KEY_CONSTRAINT";
            if(bi.Any(i=>Text(i,"name")?.Equals(o.Key.Name,StringComparison.OrdinalIgnoreCase)==true||pk&&True(i,"is_primary_key")))return null;
            var index=ai.OfType<JsonObject>().SingleOrDefault(i=>Text(i,"name")==o.Key.Name);
            if(index is null||Text(index,"type_desc") is not ("CLUSTERED" or "NONCLUSTERED")||!True(index,"is_unique")||
                (pk?!(True(index,"is_primary_key")&&False(index,"is_unique_constraint")):!(False(index,"is_primary_key")&&True(index,"is_unique_constraint")))||
                !False(index,"is_disabled")||!False(index,"has_filter")||index["filter_definition"] is not null||!IntIs(index,"serverDefaultFillFactor",0)||!IntIs(b,"serverDefaultFillFactor",0))return null;
            var clustered=Text(index,"type_desc")=="CLUSTERED";
            // Creating a clustered key changes heap storage. Never infer a
            // replacement/rebuild with existing indexes or move filegroups.
            if(clustered&&bi.Count!=0)return null;
            using var raw=JsonDocument.Parse(index.ToJsonString());if(!SqlServerIndexExport.DefaultOptions(raw.RootElement))return null;
            var fg=Text(index,"defaultFilegroup");if(fg is null||fg!=Text(a,"defaultTableFilegroup")||fg!=Text(b,"defaultTableFilegroup"))return null;
            var keys=OrderedKeys(index);if(keys is null||keys.Any(k=>!cols.ContainsKey(Text(k,"name")!)||pk&&!False(cols[Text(k,"name")!],"is_nullable")))return null;
            var sql="ALTER TABLE "+Qualified(o.Key)+" ADD CONSTRAINT "+Q(o.Key.Name)+" "+(pk?"PRIMARY KEY":"UNIQUE")+(clustered?" CLUSTERED (":" NONCLUSTERED (")+
                string.Join(", ",keys.Select(k=>Q(Text(k,"name")!)+(True(k,"is_descending_key")?" DESC":" ASC")))+") "+
                "WITH (PAD_INDEX=OFF, IGNORE_DUP_KEY=OFF, STATISTICS_NORECOMPUTE=OFF, ALLOW_ROW_LOCKS=ON, ALLOW_PAGE_LOCKS=ON, OPTIMIZE_FOR_SEQUENTIAL_KEY=OFF) ON "+Q(fg)+";";
            return ParseConstraint(sql,o.Key.Name) is UniqueConstraintDefinition u&&u.IsPrimaryKey==pk&&u.Clustered==clustered?sql:null;
        }
        if(kind!="FOREIGN_KEY_CONSTRAINT"||!False(c,"is_disabled")||!False(c,"is_not_trusted")||!False(c,"fk_not_for_replication")||
            Text(c,"delete_referential_action_desc")!="NO_ACTION"||Text(c,"update_referential_action_desc")!="NO_ACTION")return null;
        var rs=Text(c,"referenceSchema");var rt=Text(c,"referenceTable");var ri=Text(c,"referenceIndex");
        if(rs is null||rt is null||ri is null||rs==o.Key.Schema&&rt==o.Key.Parent)return null;
        var rSid=new ObjectKey(ObjectKind.Schema,rs,rs).Id;
        var rsSource=source.Objects.SingleOrDefault(x=>x.Id==rSid);var rsTarget=target.Objects.SingleOrDefault(x=>x.Id==rSid);
        if(rsSource is null||rsTarget is null||!rsSource.Supported||!rsTarget.Supported||rsSource.Definition!=rsTarget.Definition)return null;
        var rid=new ObjectKey(ObjectKind.Table,rs,rt).Id;
        var ra=source.Objects.SingleOrDefault(x=>x.Id==rid);var rb=target.Objects.SingleOrDefault(x=>x.Id==rid);
        if(ra is null||rb is null||ra.Definition!=rb.Definition)return null;
        var rpa=JsonNode.Parse(ra.Definition)?.AsObject();var rpb=JsonNode.Parse(rb.Definition)?.AsObject();
        if(rpa is null||rpb is null||!Ordinary(ra,rpa)||!Ordinary(rb,rpb)||rpa["columns"] is not JsonArray refCols||rpa["indexes"] is not JsonArray refIndexes)return null;
        var rcols=refCols.OfType<JsonObject>().Where(OrdinaryColumn).Select(x=>Text(x,"name")!).ToHashSet(StringComparer.Ordinal);
        var rindex=refIndexes.OfType<JsonObject>().SingleOrDefault(x=>Text(x,"name")==ri);
        if(rindex is null||Text(rindex,"type_desc") is not ("CLUSTERED" or "NONCLUSTERED")||!True(rindex,"is_unique")||!False(rindex,"is_disabled")||!False(rindex,"is_hypothetical")||!False(rindex,"has_filter"))return null;
        var rkeys=OrderedKeys(rindex);
        if(rkeys is null||c["fkColumns"] is not JsonArray pairs||pairs.Count!=rkeys.Length||pairs.Count==0)return null;
        var parent=new List<string>();var referenced=new List<string>();
        for(int n=0;n<pairs.Count;n++)
        {
            var p=Text(pairs[n],"parentColumn");var r=Text(pairs[n],"referenceColumn");
            if(p is null||r is null||!cols.ContainsKey(p)||!rcols.Contains(r)||r!=Text(rkeys[n],"name"))return null;
            parent.Add(Q(p));referenced.Add(Q(r));
        }
        var fk="ALTER TABLE "+Qualified(o.Key)+" WITH CHECK ADD CONSTRAINT "+Q(o.Key.Name)+" FOREIGN KEY ("+string.Join(", ",parent)+") REFERENCES "+Q(rs)+"."+Q(rt)+" ("+string.Join(", ",referenced)+") ON DELETE NO ACTION ON UPDATE NO ACTION;";
        return ParseConstraint(fk,o.Key.Name) is ForeignKeyConstraintDefinition?fk:null;
    }
}
