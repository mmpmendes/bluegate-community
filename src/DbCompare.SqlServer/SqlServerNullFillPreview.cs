using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Observational only: no export plan, writer capability or execution marker.
// A visible aggregate never proves that all destination rows are visible.
public static class SqlServerNullFillPreview
{
    public sealed record Candidate(ObjectKey Column,ObjectKey Constraint,int Literal,string DefaultDefinition);
    private static string? S(JsonNode? n,string key)=>n?[key]?.GetValue<string>();
    static bool Literal(string text,out int value)
    {
        var s=text.Trim();
        while(s.Length>=2&&s[0]=='('&&s[^1]==')')s=s[1..^1].Trim();
        value=0;
        return s.Length is >0 and <=10 && s.All(c=>c is >= '0' and <= '9') &&
            int.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out value);
    }
    public static Candidate? Observe(ComparisonReport report,SelectionRequest selection)
    {
        if(report.Engine!=Engine.SqlServer||report.Source.Engine!=report.Engine||report.Target.Engine!=report.Engine||
            report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
            selection.SourceEndpoint!=report.SourceEndpoint||selection.TargetEndpoint!=report.TargetEndpoint||
            selection.SourceFingerprint!=report.SourceFingerprint||selection.TargetFingerprint!=report.TargetFingerprint||
            selection.IncludeDependencies||selection.AllowDestructive||selection.ObjectIds is not [var id])return null;
        try
        {
            var delta=report.Differences.SingleOrDefault(x=>x.Id==id);
            if(delta is null||delta.Key.Kind!=ObjectKind.Column||delta.Key.Parent is null||delta.Action!=ChangeAction.Change||delta.ExportSupported&&!SqlServerNullFillExecution.Marked(delta.SelectionGranularity))return null;
            var key=delta.Key;var table=new ObjectKey(ObjectKind.Table,key.Schema,key.Parent);
            var a=report.Source.Objects.SingleOrDefault(o=>o.Id==id);var b=report.Target.Objects.SingleOrDefault(o=>o.Id==id);
            var at=report.Source.Objects.SingleOrDefault(o=>o.Id==table.Id);var bt=report.Target.Objects.SingleOrDefault(o=>o.Id==table.Id);
            if(a is not {Supported:true}||b is not {Supported:true}||at is not {Supported:true}||bt is not {Supported:true}||
                delta.SourceDefinition!=a.Definition||delta.TargetDefinition!=b.Definition||
                JsonNode.Parse(a.Definition) is not JsonObject ac||JsonNode.Parse(b.Definition) is not JsonObject bc||
                JsonNode.Parse(at.Definition) is not JsonObject ap||JsonNode.Parse(bt.Definition) is not JsonObject bp||
                !SqlServerExistingDefaultReview.OrdinaryTable(ap)||!SqlServerExistingDefaultReview.OrdinaryTable(bp)||
                !SqlServerExistingDefaultReview.OrdinaryColumn(ac,"int")||!SqlServerExistingDefaultReview.OrdinaryColumn(bc,"int")||
                ac["is_nullable"]?.GetValue<bool>()!=false||bc["is_nullable"]?.GetValue<bool>()!=true||
                S(ac,"name")!=key.Name||S(bc,"name")!=key.Name||
                S(ac,"defaultDefinition") is not {} literal||S(bc,"defaultDefinition")!=literal||!Literal(literal,out var value)||
                ap["columns"] is not JsonArray {Count:1} aa||bp["columns"] is not JsonArray {Count:1} ba||
                !JsonNode.DeepEquals(aa[0],ac)||!JsonNode.DeepEquals(ba[0],bc)||
                ap["children"] is not JsonArray {Count:1} ach||bp["children"] is not JsonArray {Count:1} bch||
                !JsonNode.DeepEquals(ach[0],bch[0])||ach[0] is not JsonObject child||S(child,"type_desc")!="DEFAULT_CONSTRAINT"||
                S(child,"constraintColumn")!=key.Name||S(child,"definition")!=literal||S(child,"name") is not {Length:>0} name||
                name.StartsWith("<system-generated:",StringComparison.Ordinal))return null;
            var constraint=new ObjectKey(ObjectKind.Constraint,key.Schema,name,key.Parent);
            if(new[]{key.Schema,key.Parent,key.Name,name}.Any(n=>string.IsNullOrWhiteSpace(n)||n.Length>128||n.Any(char.IsControl)))return null;
            foreach(var snap in new[]{report.Source,report.Target})
            {
                if(!snap.CoverageLimits.Contains("SQL Server catalog major version: 16")||
                    snap.Objects.SingleOrDefault(o=>o.Id==constraint.Id) is not {Supported:true} co||
                    !JsonNode.DeepEquals(JsonNode.Parse(co.Definition),child)||!co.Dependencies.SequenceEqual([table.Id])||
                    snap.Objects.Count(o=>o.Key.Kind==ObjectKind.Column&&o.Key.Schema==key.Schema&&o.Key.Parent==key.Parent)!=1)return null;
            }
            ac["is_nullable"]=true;aa[0]!["is_nullable"]=true;
            return JsonNode.DeepEquals(ac,bc)&&JsonNode.DeepEquals(ap,bp)?new(key,constraint,value,literal):null;
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or ArgumentException or FormatException or OverflowException){return null;}
    }
    public static async Task<string> Read(ComparisonReport report,SelectionRequest request,SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        const string unavailable="Estimativa indisponível. Não foi possível confirmar o DEFAULT, o catálogo ou o acesso de leitura.";
        if(Observe(report,request) is not {} candidate||tx.Connection!=db||tx.IsolationLevel is not (IsolationLevel.Serializable or IsolationLevel.Snapshot))return unavailable;
        // Existing scoped native observer; do not change its ACL, metadata or dependency conditions.
        var native=await SqlServerExistingDefaultEvidence.Read(db,tx,candidate.Constraint,token);
        if(native is null||native.Column!=candidate.Column||native.Definition!=candidate.DefaultDefinition)return unavailable;
        static string Q(string n)=>"["+n.Replace("]","]]",StringComparison.Ordinal)+"]";
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=10;
        var col=Q(candidate.Column.Name);var table=Q(candidate.Column.Schema)+"."+Q(candidate.Column.Parent!);
        q.CommandText=$"SELECT COUNT_BIG(*), COUNT_BIG(CASE WHEN missing=1 THEN 1 END) FROM (SELECT TOP (10001) CASE WHEN {col} IS NULL THEN 1 ELSE 0 END AS missing FROM {table}) AS observed";
        long rows,missing;
        await using(var reader=await q.ExecuteReaderAsync(token))
        {
            if(!await reader.ReadAsync(token)||reader.IsDBNull(0)||reader.IsDBNull(1))return unavailable;
            rows=reader.GetInt64(0);missing=reader.GetInt64(1);
            if(await reader.ReadAsync(token))return unavailable;
        }
        if(await SqlServerExistingDefaultEvidence.Read(db,tx,candidate.Constraint,token)!=native)return unavailable;
        return Summary(candidate.Literal,rows,missing);
    }
    internal static string Summary(int literal,long rows,long missing)
    {
        if(rows<0||missing<0||missing>rows)return "Estimativa indisponível.";
        if(rows>10000)return "Estimativa indisponível. O destino ultrapassa 10 000 linhas.";
        return $"Estimativa não executável. DEFAULT: {literal.ToString(CultureInfo.InvariantCulture)}. Linhas visíveis no destino: {rows}. Com NULL: {missing}. "+
            "Não comprova completude, consentimento ou autorização de escrita. Esta estimativa não autoriza aplicação automática.";
    }
}
