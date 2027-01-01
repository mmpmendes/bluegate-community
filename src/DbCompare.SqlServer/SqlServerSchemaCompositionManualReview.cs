using System.Collections.Immutable;
using System.Data;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

public sealed partial class SqlServerAdapter
{
    // One scoped, commented, catalog-derived review only. CompleteScope and
    // NativeQualified remain false. No actual DDL, grants or writer route.
    internal const string SchemaCompositionReviewLabel="Independent composed SQL Server schema (typed review)";
    private static readonly ConditionalWeakTable<ComparisonReport,SqlServerSchemaCompositionObservation.Draft> CompositionReviews=new();
    public static bool IsSchemaCompositionManualReview(ExportPlan plan)=>plan.Engine==Engine.SqlServer&&plan.Changes.Any(d=>d.SelectionGranularity==SchemaCompositionReviewLabel);
    internal static string CompositionReaderConnection(Endpoint endpoint)=>new SqlConnectionStringBuilder(ConnectionString(endpoint)){Pooling=false}.ConnectionString;
    private static async Task<SqlServerSchemaCompositionObservation.Draft?> CaptureCompositionReview(State state,ObjectKey schema,string a,string b,CancellationToken ct)
    {
        try{
            await using var ac=new SqlConnection(a);await ac.OpenAsync(ct);await using var at=(SqlTransaction)await ac.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            await using var bc=new SqlConnection(b);await bc.OpenAsync(ct);await using var bt=(SqlTransaction)await bc.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
            var left=await SqlServerSchemaCompositionObservation.Read(ac,at,schema,ct);
            var right=await SqlServerSchemaCompositionObservation.Read(bc,bt,schema,ct);
            if(left is null||right is null||left.Catalog.Fingerprint!=state.Report.SourceFingerprint||right.Catalog.Fingerprint!=state.Report.TargetFingerprint||
                !SqlServerDropExport.SameObservation(state.SourceDrop,left.Physical)||!SqlServerDropExport.SameObservation(state.TargetDrop,right.Physical))return null;
            var draft=SqlServerSchemaCompositionObservation.Bind(schema,left,right);await at.CommitAsync(ct);await bt.CommitAsync(ct);return draft;
        }catch(SqlException){ct.ThrowIfCancellationRequested();return null;}
        catch(Exception e) when(e is InvalidOperationException or ArgumentException or System.Text.Json.JsonException or PlanBlockedException){return null;}
    }
    private static async Task<State> PromoteCompositionManualReview(State state,string a,string b,CancellationToken ct)
    {
        var schemas=state.Report.Differences.Where(d=>d.Key.Kind==ObjectKind.Schema&&d.Action==ChangeAction.Add&&
            state.Report.Source.Objects.Count(o=>o.Key.Schema==d.Key.Name&&o.Key.Kind==ObjectKind.Table)==2).Take(2).ToArray();
        if(schemas.Length!=1)return state;
        var key=schemas[0].Key;
        // Do not replace another exportable operation's report-bound evidence.
        // Inventory-only differences outside the schema remain unchanged and cannot be selected.
        if(state.Report.Differences.Any(d=>d.Key.Schema!=key.Name&&d.ExportSupported))return state;
        var draft=await CaptureCompositionReview(state,key,a,b,ct);
        if(draft is null||CompositionCommands(draft) is null)return state;
        var report=state.Report with{Differences=state.Report.Differences.Select(d=>d.Key==key?d with{ExportSupported=true,UnsupportedReason=null,
            Risks=d.Risks.Where(x=>x!=Risk.Unsupported).ToImmutableArray(),SelectionGranularity=SchemaCompositionReviewLabel}:d).ToImmutableArray()};
        CompositionReviews.Add(report,draft);
        return state with{Report=report};
    }
    internal static ImmutableArray<string>? CompositionCommands(SqlServerSchemaCompositionObservation.Draft draft)
    {
        try{
            var nodes=draft.Graph.Nodes;
            var source=draft.Source.Catalog.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
            var schema=nodes.Single(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.Schema).Key;
            if(nodes.Any(n=>!source.TryGetValue(n.Key.Id,out var o)||ModelJson.Hash(o.Definition)!=n.DefinitionHash))return null;
            string Table(ObjectKey k)=>Q(k.Schema)+"."+Q(k.Parent??k.Name);
            JsonObject Def(ObjectKey k)=>JsonNode.Parse(source[k.Id].Definition)!.AsObject();
            var commands=ImmutableArray.CreateBuilder<string>();
            commands.Add("CREATE SCHEMA "+Q(schema.Name)+" AUTHORIZATION [dbo];");
            foreach(var t in nodes.Where(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.Table)){
                var columns=nodes.Where(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.Column&&n.Key.Parent==t.Key.Name)
                    .OrderBy(n=>Def(n.Key)["ordinal"]!.GetValue<int>()).ToArray();
                if(columns.Length!=2||columns.Any(c=>Def(c.Key)["typeName"]?.GetValue<string>()!="int"))return null;
                commands.Add("CREATE TABLE "+Table(t.Key)+" ("+string.Join(", ",columns.Select(c=>Q(c.Key.Name)+" int "+(Def(c.Key)["is_nullable"]!.GetValue<bool>()?"NULL":"NOT NULL")))+");");
            }
            foreach(var key in nodes.Where(n=>n.Kind is SqlServerSchemaCompositionGraph.Kind.PrimaryKey or SqlServerSchemaCompositionGraph.Kind.UniqueConstraint)){
                var ix=nodes.Single(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.BackingIndex&&n.Dependencies.Contains(key.Key.Id));
                var keys=SqlServerConstraintExport.OrderedKeys(Def(ix.Key));
                if(keys is null||keys.Length!=1)return null;
                var column=keys[0]["name"]!.GetValue<string>();var direction=keys[0]["is_descending_key"]!.GetValue<bool>()?"DESC":"ASC";
                commands.Add("ALTER TABLE "+Table(key.Key)+" ADD CONSTRAINT "+Q(key.Key.Name)+" "+(key.Kind==SqlServerSchemaCompositionGraph.Kind.PrimaryKey?"PRIMARY KEY":"UNIQUE")+" NONCLUSTERED ("+Q(column)+" "+direction+");");
            }
            foreach(var ix in nodes.Where(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.Index)){
                var json=Def(ix.Key);var keys=SqlServerConstraintExport.OrderedKeys(json);
                if(keys is null||keys.Length!=1||json["is_unique"]!.GetValue<bool>())return null;
                commands.Add("CREATE NONCLUSTERED INDEX "+Q(ix.Key.Name)+" ON "+Table(ix.Key)+" ("+Q(keys[0]["name"]!.GetValue<string>())+" "+(keys[0]["is_descending_key"]!.GetValue<bool>()?"DESC":"ASC")+");");
            }
            foreach(var fk in nodes.Where(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.ForeignKey)){
                var json=Def(fk.Key);if(json["fkColumns"] is not JsonArray {Count:1} pairs||json["referenceSchema"]!.GetValue<string>()!=schema.Name)return null;
                commands.Add("ALTER TABLE "+Table(fk.Key)+" WITH CHECK ADD CONSTRAINT "+Q(fk.Key.Name)+" FOREIGN KEY ("+Q(pairs[0]!["parentColumn"]!.GetValue<string>())+") REFERENCES "+Q(schema.Name)+"."+Q(json["referenceTable"]!.GetValue<string>())+" ("+Q(pairs[0]!["referenceColumn"]!.GetValue<string>())+") ON DELETE NO ACTION ON UPDATE NO ACTION;");
            }
            return commands.Count==7?commands.ToImmutable():null;
        }catch(Exception e) when(e is InvalidOperationException or ArgumentException or System.Text.Json.JsonException or KeyNotFoundException or NullReferenceException){return null;}
    }
    private static ExportPlan? PlanCompositionManualReview(State state,SelectionRequest request,ImmutableArray<string> selected)
    {
        if(!state.Report.Differences.Any(d=>selected.Contains(d.Id)&&d.SelectionGranularity==SchemaCompositionReviewLabel))return null;
        if(!CompositionReviews.TryGetValue(state.Report,out var draft)||selected.Length!=1||request.ObjectIds.Length!=1||request.AllowDestructive||
            selected[0]!=draft.Graph.Nodes.Single(n=>n.Kind==SqlServerSchemaCompositionGraph.Kind.Schema).Key.Id||CompositionCommands(draft) is not { } commands)
            throw new PlanBlockedException("sql_composition_manual_scope","Review the independent composed schema alone.");
        var script=SqlServerSchemaCompositionClosedReview.CommentedScript(commands);
        return Planning.CreatePlan(state.Report,request,selected,script,["Commented proposal preserves dependency order; no rows, privileges or accounts copied. Only a separately qualified typed review may be applied.",
            "Observed schema/table/index graph; application requires the separately qualified typed review. Review SHA-256: "+draft.ReviewSha256]);
    }
    private static async Task RevalidateCompositionManualReview(State state,ExportPlan plan,string a,string b,CancellationToken ct)
    {
        if(!IsSchemaCompositionManualReview(plan))return;
        if(!CompositionReviews.TryGetValue(state.Report,out var draft)||plan.Changes.Length!=1||
            (await CaptureCompositionReview(state,plan.Changes[0].Key,a,b,ct)) is not { } fresh||fresh.ReviewSha256!=draft.ReviewSha256)
            throw new PlanBlockedException("sql_composition_manual_stale","Reviewed composition observation changed; compare again.");
        SqlServerSchemaCompositionClosedReview.Remember(plan,fresh);
    }
}
