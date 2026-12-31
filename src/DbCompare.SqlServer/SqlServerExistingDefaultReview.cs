using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DbCompare.Core;

namespace DbCompare.SqlServer;

// Catalog-only proposal, never an ExportPlan or execution capability. It does
// not establish physical identity, writer authorization, dependency absence,
// lock safety, or preservation across SQL Server's DROP/ADD. In particular,
// it must not be fed to the generic destructive export or apply paths.
internal sealed record ExistingDefaultProposal(ObjectKey Table,ObjectKey Column,ObjectKey Constraint,
    long OldValue,long NewValue,string OldDefinition,string NewDefinition,
    ImmutableArray<CatalogObject> ExpectedSelected,CatalogSnapshot ExpectedTarget)
{
    private static string Q(string value)=>"["+value.Replace("]","]]",StringComparison.Ordinal)+"]";
    // Internal review representation only; never offered for download or execution.
    internal string DropSql=>"ALTER TABLE "+Q(Table.Schema)+"."+Q(Table.Name)+" DROP CONSTRAINT "+Q(Constraint.Name)+";";
    internal string AddSql=>"ALTER TABLE "+Q(Table.Schema)+"."+Q(Table.Name)+" ADD CONSTRAINT "+Q(Constraint.Name)+" DEFAULT ("+
        NewValue.ToString(CultureInfo.InvariantCulture)+") FOR "+Q(Column.Name)+";";
    internal string ProposedSql=>DropSql+"\n"+AddSql;
}

internal static partial class SqlServerExistingDefaultReview
{
    internal const string Blocked="Named integer DEFAULT replacement candidate; catalog review only. Physical observation recorded; writer, external dependencies, locks and engine validation are unproven; export and execution blocked";
    private static string? S(JsonNode? n,string key)=>n?[key]?.GetValue<string>();
    private static bool Flag(JsonNode? n,string key,bool expected)=>n?[key] is JsonValue v&&v.TryGetValue<bool>(out var b)&&b==expected;
    private static bool Zero(JsonNode? n,string key)=>n?[key] is JsonValue v&&v.TryGetValue<int>(out var i)&&i==0;
    private static bool Null(JsonObject n,string key)=>n.ContainsKey(key)&&n[key] is null;
    private static bool Empty(JsonObject n,string key)=>n.ContainsKey(key)&&(n[key] is null||n[key] is JsonArray {Count:0});
    private static bool Literal(string text,string type,out long value)
    {
        value=0; var s=text.Trim();
        while(s.Length>=2&&s[0]=='('&&s[^1]==')')s=s[1..^1].Trim();
        if(!Regex.IsMatch(s,@"^[+-]?[0-9]{1,19}$",RegexOptions.CultureInvariant)||
           !BigInteger.TryParse(s,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var number)||
           number<long.MinValue||number>long.MaxValue||type=="int"&&(number<int.MinValue||number>int.MaxValue))return false;
        value=(long)number;return true;
    }
    internal static bool OrdinaryTable(JsonObject t)=>S(t,"objectType")=="USER_TABLE"&&
        new[]{"has_explicit_owner","has_security_policy","is_memory_optimized","is_filetable","is_external","is_node","is_edge","is_dropped_ledger_table","has_change_tracking","has_fulltext_index","has_extended_properties","is_replicated","is_merge_published","is_sync_tran_subscribed","has_replication_filter","is_tracked_by_cdc","large_value_types_out_of_row","is_remote_data_archive_enabled"}.All(x=>Flag(t,x,false))&&
        Zero(t,"temporal_type")&&Zero(t,"ledger_type")&&Zero(t,"text_in_row_limit")&&Zero(t,"durability")&&
        Flag(t,"uses_ansi_nulls",true)&&S(t,"lock_escalation_desc")=="TABLE"&&
        !string.IsNullOrEmpty(S(t,"databaseCollation"))&&!string.IsNullOrEmpty(S(t,"defaultTableFilegroup"))&&Empty(t,"indexes");
    internal static bool OrdinaryColumn(JsonObject c,string type,int ordinal=1)=>S(c,"typeSchema")=="sys"&&S(c,"typeName")==type&&
        c["ordinal"]?.GetValue<int>()==ordinal&&c["max_length"]?.GetValue<int>()==(type=="int"?4:8)&&
        c["precision"]?.GetValue<int>()==(type=="int"?10:19)&&Zero(c,"scale")&&
        (Flag(c,"is_nullable",true)||Flag(c,"is_nullable",false))&&(Flag(c,"is_ansi_padded",true)||Flag(c,"is_ansi_padded",false))&&
        new[]{"is_identity","is_computed","is_sparse","is_hidden","is_rowguidcol","is_filestream","is_column_set","is_masked","is_sensitive","has_user_statistics","has_legacy_default","has_bound_rule"}.All(x=>Flag(c,x,false))&&
        Zero(c,"generated_always_type")&&Zero(c,"xml_collection_id")&&
        new[]{"encryption_type","collation_name","computedDefinition","identitySeed","identityIncrement","identityNotForReplication"}.All(x=>Null(c,x));

    internal static ExistingDefaultProposal? Analyze(CatalogSnapshot source,CatalogSnapshot target,CatalogObject selected,ExistingDefaultReviewEvidence? evidence)
    {
        try
        {
            if(source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||
                !source.CoverageLimits.Contains("SQL Server catalog major version: 16",StringComparer.Ordinal)||
                !target.CoverageLimits.Contains("SQL Server catalog major version: 16",StringComparer.Ordinal)||
                selected.Key.Kind!=ObjectKind.Constraint||selected.Key.Parent is null||!selected.Supported||
                selected.Key.Name.StartsWith("<system-generated:",StringComparison.Ordinal))return null;
            var old=target.Objects.SingleOrDefault(x=>x.Id==selected.Id);
            var table=new ObjectKey(ObjectKind.Table,selected.Key.Schema,selected.Key.Parent);
            var a=source.Objects.SingleOrDefault(x=>x.Id==table.Id);var b=target.Objects.SingleOrDefault(x=>x.Id==table.Id);
            if(old is null||!old.Supported||a is null||b is null||!a.Supported||!b.Supported||
                JsonNode.Parse(selected.Definition) is not JsonObject dc||JsonNode.Parse(old.Definition) is not JsonObject od||
                JsonNode.Parse(a.Definition) is not JsonObject st||JsonNode.Parse(b.Definition) is not JsonObject tt||
                !OrdinaryTable(st)||!OrdinaryTable(tt)||S(dc,"type_desc")!="DEFAULT_CONSTRAINT"||S(od,"type_desc")!="DEFAULT_CONSTRAINT"||
                S(dc,"name")!=selected.Key.Name||S(od,"name")!=selected.Key.Name||S(dc,"constraintColumn") is not {Length:>0} name||S(od,"constraintColumn")!=name||
                S(dc,"definition") is not { } newText||S(od,"definition") is not { } oldText||
                st["columns"] is not JsonArray {Count:1} sc||tt["columns"] is not JsonArray {Count:1} tc||
                sc[0] is not JsonObject scol||tc[0] is not JsonObject tcol||S(scol,"name")!=name||S(tcol,"name")!=name||
                S(scol,"typeName") is not { } type||type is not ("int" or "bigint")||!OrdinaryColumn(scol,type)||!OrdinaryColumn(tcol,type)||
                S(scol,"defaultDefinition")!=newText||S(tcol,"defaultDefinition")!=oldText||
                !Literal(newText,type,out var newValue)||!Literal(oldText,type,out var oldValue)||newValue==oldValue||
                st["children"] is not JsonArray {Count:1} sd||tt["children"] is not JsonArray {Count:1} td||
                !JsonNode.DeepEquals(sd[0],dc)||!JsonNode.DeepEquals(td[0],od))return null;
            var column=new ObjectKey(ObjectKind.Column,table.Schema,name,table.Name);
            var sourceCol=source.Objects.SingleOrDefault(x=>x.Id==column.Id);var targetCol=target.Objects.SingleOrDefault(x=>x.Id==column.Id);
            if(sourceCol is null||targetCol is null||!sourceCol.Supported||!targetCol.Supported||
                !JsonNode.DeepEquals(JsonNode.Parse(sourceCol.Definition),scol)||!JsonNode.DeepEquals(JsonNode.Parse(targetCol.Definition),tcol)||
                !selected.Dependencies.SequenceEqual([table.Id])||!old.Dependencies.SequenceEqual([table.Id])||
                !sourceCol.Dependencies.SequenceEqual([table.Id])||!targetCol.Dependencies.SequenceEqual([table.Id]))return null;
            if(!SqlServerExistingDefaultEvidence.Matches(evidence,source,target,selected.Key,column,newText,oldText))return null;
            // Normalize only the one permitted difference in all three views.
            od["definition"]=newText;tcol["defaultDefinition"]=newText;
            if(!JsonNode.DeepEquals(dc,od)||!JsonNode.DeepEquals(scol,tcol))return null;
            td[0]!["definition"]=newText;
            if(!JsonNode.DeepEquals(st,tt))return null;
            // The proposed post-state replaces only these three catalog views;
            // every other target object and coverage marker is retained exactly.
            // This is an expectation for future validation, not proof it will
            // match the engine after replacing the physical constraint object.
            var expected=new[]{selected,sourceCol,a}.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            var expectedTarget=CatalogSnapshot.Create(Engine.SqlServer,
                target.Objects.Select(x=>expected.TryGetValue(x.Id,out var replacement)?replacement:x),target.CoverageLimits);
            return new(table,column,selected.Key,oldValue,newValue,oldText,newText,[selected,sourceCol,a],expectedTarget);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or OverflowException){return null;}
    }
}
