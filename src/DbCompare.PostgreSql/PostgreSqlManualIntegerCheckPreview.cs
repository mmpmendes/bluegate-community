using System.Globalization;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // This renderer is only used for an already selectable manual export.
    // It neither emits CHECK execution evidence nor participates in the
    // automatic candidate policy. Other manual definitions retain their
    // existing catalog-deparsed SQL and eligibility.
    private static string? ManualIntegerCheckPreview(ComparisonReport report,ObjectKey key)
    {
        try
        {
            if(key.Kind!=ObjectKind.Constraint||key.Parent is null)return null;
            var a=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            var b=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent);
            if(!a.TryGetValue(key.Id,out var check)||!check.Supported||b.ContainsKey(key.Id)||
                !a.TryGetValue(table.Id,out var left)||!b.TryGetValue(table.Id,out var right)||
                !left.Supported||!right.Supported||left.Definition!=right.Definition)return null;
            var t=Parse<TableDef>(left.Definition);
            if(t.Kind!="r"||t.Persistence!="p"||t.Partition||t.Inheritance||t.Rls||t.ForceRls||
                t.AccessMethod!="heap")return null;
            var definition=Parse<ConstraintDef>(check.Definition);
            if(definition.Type!="c"||!definition.Valid||!definition.Sql.StartsWith("CHECK (",StringComparison.Ordinal)||
                !definition.Sql.EndsWith(')'))return null;
            var expression=definition.Sql[7..^1];
            var dependencies=check.Dependencies.ToHashSet(StringComparer.Ordinal);
            var columns=a.Values.Where(o=>o.Key.Kind==ObjectKind.Column&&o.Key.Schema==key.Schema&&
                o.Key.Parent==key.Parent&&dependencies.SetEquals([table.Id,o.Id])).ToArray();
            if(columns.Length!=1)return null;
            var column=columns[0];
            if(!column.Supported||!b.TryGetValue(column.Id,out var target)||!target.Supported||column.Definition!=target.Definition)return null;
            var c=Parse<ColumnDef>(column.Definition);
            if(c.TypeSchema!="pg_catalog"||c.Type!="integer"||c.Generated!=""||c.Identity!="")return null;
            var quoted=Q(column.Key.Name);
            var bare=column.Key.Name;
            // PostgreSQL deparses ordinary identifiers bare; all other names
            // must have the exact catalog identifier quoting. Never guess a
            // reference from arbitrary expression text.
            var plain=bare.Length>0&&(bare[0] is >= 'a' and <= 'z' or '_')&&
                bare.All(ch=>ch is >= 'a' and <= 'z' or >= '0' and <= '9' or '_');
            foreach(var identifier in plain?new[]{quoted,bare}:new[]{quoted})
            foreach(var op in new[]{">=","<=","<>","=","<",">"})
            {
                var prefix=identifier+" "+op+" ";
                if(!expression.StartsWith(prefix,StringComparison.Ordinal))continue;
                var literal=expression[prefix.Length..];
                var numeric=literal;
                // Native pg_get_constraintdef may spell signed int4 constants
                // as a quoted literal with an explicit integer cast. Preserve
                // that spelling instead of inferring a different SQL type.
                const string cast="'::integer";
                if(literal.StartsWith("'",StringComparison.Ordinal)&&literal.EndsWith(cast,StringComparison.Ordinal))
                    numeric=literal[1..^cast.Length];
                if(!int.TryParse(numeric,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var n)||
                    n.ToString(CultureInfo.InvariantCulture)!=numeric||(n>=0&&op!="<>"))continue;
                return "ALTER TABLE "+Parent(key)+" ADD CONSTRAINT "+Q(key.Name)+" CHECK ("+quoted+" "+op+" "+literal+");";
            }
            return null;
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException){return null;}
    }
}
