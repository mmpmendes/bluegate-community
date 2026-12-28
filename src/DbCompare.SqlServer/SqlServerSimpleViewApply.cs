using System.Collections.Immutable;
using System.Text.Json;
using DbCompare.Core;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DbCompare.SqlServer;

public sealed record SimpleViewExecution(string Sql,ImmutableArray<ObjectKey> Tables,ImmutableArray<CatalogObject> Expected);

public static class SqlServerSimpleViewApply
{
    internal sealed record Candidate(string Sql,ObjectKey Table);
    private static bool PermissionSafe(CatalogSnapshot snapshot,ObjectKey table,ObjectKey view,bool source)
    {
        var permission=snapshot.Objects.SingleOrDefault(o=>o.Key.Kind==ObjectKind.Permission&&o.Key.Name=="database_permissions");
        if(permission is null)return false;
        using var j=JsonDocument.Parse(permission.Definition);
        if(j.RootElement.ValueKind!=JsonValueKind.Array)return false;
        string? S(JsonElement p,string n)=>p.TryGetProperty(n,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
        foreach(var p in j.RootElement.EnumerateArray())
        {
            var scope=S(p,"class_desc");var schema=S(p,"objectSchema");var name=S(p,"objectName");
            // No explicit grants/denials on new view are copied. Reject source
            // view grants rather than imply permissions are synchronized.
            if(source&&scope=="OBJECT_OR_COLUMN"&&schema==view.Schema&&name==view.Name)return false;
            if(S(p,"state_desc") is not ("DENY" or "REVOKE"))continue;
            if(scope=="DATABASE"||scope=="SCHEMA"&&name==table.Schema||scope=="OBJECT_OR_COLUMN"&&schema==table.Schema&&name==table.Name)return false;
        }
        return true;
    }
    internal static Candidate? TryCandidate(CatalogObject view,string normalized,CatalogSnapshot source,CatalogSnapshot target)
    {
        if(view.Key.Kind!=ObjectKind.View||!view.Supported||target.Objects.Any(o=>o.Key.Parent is null&&o.Key.Schema.Equals(view.Key.Schema,StringComparison.OrdinalIgnoreCase)&&o.Key.Name.Equals(view.Key.Name,StringComparison.OrdinalIgnoreCase)))return null;
        using var vr=JsonDocument.Parse(view.Definition);var v=vr.RootElement;
        if(!v.TryGetProperty("explicitOwner",out var owner)||owner.ValueKind!=JsonValueKind.Null||!v.TryGetProperty("has_explicit_owner",out var hasOwner)||hasOwner.ValueKind!=JsonValueKind.False)return null;
        using var reader=new StringReader(normalized);
        var parsed=new TSql160Parser(true).Parse(reader,out var errors);
        if(errors.Count!=0||parsed is not TSqlScript s||s.Batches.Count!=1||s.Batches[0].Statements.Count!=1||
            s.Batches[0].Statements[0] is not ViewStatementBody body||body.ViewOptions.Count!=0||body.WithCheckOption||body.IsMaterialized||body.Columns.Count!=0)return null;
        var select=body.SelectStatement;
        if(select.WithCtesAndXmlNamespaces is not null||select.OptimizerHints.Count!=0||select.Into is not null||select.On is not null||select.ComputeClauses.Count!=0||
            select.QueryExpression is not QuerySpecification query||query.UniqueRowFilter!=UniqueRowFilter.NotSpecified||query.TopRowFilter is not null||
            query.WhereClause is not null||query.GroupByClause is not null||query.HavingClause is not null||query.WindowClause is not null||
            query.OrderByClause is not null||query.OffsetClause is not null||query.ForClause is not null||
            query.FromClause?.TableReferences.Count!=1||query.FromClause.TableReferences[0] is not NamedTableReference table||
            table.SchemaObject.Identifiers.Count!=2||table.Alias is not null||table.TableHints.Count!=0||table.TableSampleClause is not null||table.TemporalClause is not null||table.ForPath)return null;
        var key=new ObjectKey(ObjectKind.Table,table.SchemaObject.SchemaIdentifier!.Value,table.SchemaObject.BaseIdentifier.Value);
        if(key.Schema!=view.Key.Schema)return null; // existing same-schema owner only
        var a=source.Objects.SingleOrDefault(o=>o.Id==key.Id);var b=target.Objects.SingleOrDefault(o=>o.Id==key.Id);
        if(a is null||b is null||!a.Supported||!b.Supported||a.Definition!=b.Definition||!PermissionSafe(source,key,view.Key,true)||!PermissionSafe(target,key,view.Key,false))return null;
        using var jt=JsonDocument.Parse(a.Definition);var t=jt.RootElement;
        if(t.GetProperty("explicitOwner").ValueKind!=JsonValueKind.Null||t.GetProperty("has_explicit_owner").ValueKind!=JsonValueKind.False||t.GetProperty("has_security_policy").ValueKind!=JsonValueKind.False)return null;
        var columns=t.GetProperty("columns").EnumerateArray().ToDictionary(c=>c.GetProperty("name").GetString()!,StringComparer.Ordinal);
        var names=new HashSet<string>(StringComparer.Ordinal);
        foreach(var e in query.SelectElements)
        {
            if(e is not SelectScalarExpression scalar||scalar.ColumnName is not null||
                scalar.Expression is not ColumnReferenceExpression c||c.ColumnType!=ColumnType.Regular||c.MultiPartIdentifier?.Identifiers.Count!=1)return null;
            var name=c.MultiPartIdentifier.Identifiers[0].Value;
            if(!names.Add(name)||!columns.TryGetValue(name,out var col)||
                col.GetProperty("is_computed").GetBoolean()||col.GetProperty("is_hidden").GetBoolean()||col.GetProperty("is_masked").GetBoolean()||
                col.GetProperty("is_sensitive").GetBoolean()||col.GetProperty("encryption_type").ValueKind!=JsonValueKind.Null||col.GetProperty("generated_always_type").GetInt32()!=0||
                col.GetProperty("typeSchema").GetString()!="sys")return null;
        }
        if(names.Count==0)return null;
        var refs=v.GetProperty("moduleMeta").GetProperty("refs");
        if(refs.ValueKind!=JsonValueKind.Array||refs.GetArrayLength()==0||refs.EnumerateArray().Any(r=>r.GetProperty("refType").GetString()!="U"||
            r.GetProperty("refSchema").GetString()!=key.Schema||r.GetProperty("refName").GetString()!=key.Name))return null;
        // Never CREATE OR ALTER in auto policy: a concurrent name collision must
        // fail and rollback, never replace an object the operator didn't select.
        const string verb="CREATE OR ALTER";
        var offset=body.StartOffset;
        if(!normalized.AsSpan(offset).StartsWith(verb,StringComparison.Ordinal))return null;
        return new(normalized[..offset]+"CREATE"+normalized[(offset+verb.Length)..],key);
    }
    public static SimpleViewExecution? Prepare(ExportPlan plan,ComparisonReport report)
    {
        if(plan.Engine!=Engine.SqlServer||plan.TargetEndpoint is null||plan.Included.Length==0||plan.Changes.Any(c=>c.Key.Kind!=ObjectKind.View||c.Action!=ChangeAction.Add))return null;
        var modules=SqlServerModuleExport.Build(report.Source,report.Target);
        if(plan.Included.Any(id=>!modules.TryGetValue(id,out var m)||m.AutoViewTable is null||m.Dependencies.Length!=0))return null;
        if(plan.Script!=SqlServerModuleExport.Script(plan.TargetEndpoint.Database,plan.Included,modules))return null;
        var selected=plan.Included.Order(StringComparer.Ordinal).ToArray();
        // Body is regenerated from the same exact validated statements, not a
        // substring or arbitrary SQL supplied by the client. Existing DdlApply
        // adds transaction, physical endpoint/auth, locks and postcondition.
        string Literal(string x)=>"N'"+x.Replace("'","''")+"'";
        var sql="SET ANSI_NULLS ON;\nSET ANSI_PADDING ON;\nSET ANSI_WARNINGS ON;\nSET ARITHABORT ON;\nSET CONCAT_NULL_YIELDS_NULL ON;\nSET QUOTED_IDENTIFIER ON;\nSET NUMERIC_ROUNDABORT OFF;\n"+
            string.Join("\n",selected.Select(id=>"EXEC sys.sp_executesql "+Literal(modules[id].Sql)+";"));
        return new(sql,selected.Select(id=>modules[id].AutoViewTable!).Distinct().OrderBy(t=>t.Schema,StringComparer.Ordinal).ThenBy(t=>t.Name,StringComparer.Ordinal).ToImmutableArray(),
            selected.Select(id=>report.Source.Objects.Single(o=>o.Id==id)).ToImmutableArray());
    }
}
