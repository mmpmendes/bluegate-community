using System.Data;
using DbCompare.Core;
using Microsoft.Data.SqlClient;

namespace DbCompare.SqlServer;

// Required ADD review evidence, distinct from the nullable path. Reuses the
// scoped native reader without inheriting the nullable operation's approval or gate.
internal static class SqlServerAddRequiredDefaultEvidence
{
    internal sealed record Review(SqlServerAddNullableDefaultEvidence.Bound Source,SqlServerAddNullableDefaultEvidence.Bound Target,
        SqlServerAddRequiredDefaultProposal Proposal,string Digest);
    internal static Review? Bind(SqlServerAddNullableDefaultEvidence.Bound? source,SqlServerAddNullableDefaultEvidence.Bound? target,ObjectKey column,ObjectKey constraint)
    {
        if(source is null||target is null||!source.Physical.DdlSafe||!target.Physical.DdlSafe||
            !SqlServerDropExport.Distinct(source.Physical.Identity,target.Physical.Identity))return null;
        var p=SqlServerAddRequiredDefaultProposal.AnalyzeReviewed(source.Catalog,target.Catalog,column,constraint);
        if(p is null||source.Shape.SeedId!=1||target.Shape.SeedId!=1||source.Shape.TableId<=0||target.Shape.TableId<=0||source.Shape.SchemaId<=0||target.Shape.SchemaId<=0||
            string.IsNullOrWhiteSpace(source.Shape.TableCreated)||string.IsNullOrWhiteSpace(target.Shape.TableCreated)||
            source.Shape.ColumnId!=2||source.Shape.DefaultId is not >0||string.IsNullOrWhiteSpace(source.Shape.DefaultCreated)||
            target.Shape.ColumnId is not null||target.Shape.DefaultId is not null||target.Shape.DefaultCreated is not null||target.Shape.Definition is not null||
            source.Shape.Definition!=System.Text.Json.Nodes.JsonNode.Parse(p.ExpectedSelected.Single(x=>x.Id==constraint.Id).Definition)?["definition"]?.GetValue<string>()||
            !SqlServerWideningStatistics.Empty(source.Statistics,p.Table)||!SqlServerWideningStatistics.Empty(target.Statistics,p.Table)||
            source.Statistics.ObjectId!=source.Shape.TableId||target.Statistics.ObjectId!=target.Shape.TableId||
            !source.Physical.Objects.TryGetValue(p.Table.Id,out var a)||!target.Physical.Objects.TryGetValue(p.Table.Id,out var b)||
            a.ObjectId!=source.Shape.TableId||b.ObjectId!=target.Shape.TableId||a.SchemaId!=source.Shape.SchemaId||b.SchemaId!=target.Shape.SchemaId||
            a.Type!="U"||b.Type!="U"||string.IsNullOrWhiteSpace(a.Modified)||string.IsNullOrWhiteSpace(b.Modified))return null;
        object Evidence(SqlServerAddNullableDefaultEvidence.Bound side)=>new{Fingerprint=side.Catalog.Fingerprint,side.Physical.Identity,side.Physical.DdlSafe,Objects=side.Physical.Objects.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value).ToArray(),side.Statistics,side.Shape};
        var digest=p.ValueType==RequiredDefaultValueType.Int32?
            ModelJson.Hash(ModelJson.Serialize(new{Version=1,Policy="int-not-null-default",Source=Evidence(source),Target=Evidence(target),p.Column,p.Constraint,p.Sql,Expected=p.ExpectedTarget.Fingerprint})):
            ModelJson.Hash(ModelJson.Serialize(new{Version=2,Policy="bigint-not-null-default",p.ValueType,p.Literal,Source=Evidence(source),Target=Evidence(target),p.Column,p.Constraint,p.Sql,Expected=p.ExpectedTarget.Fingerprint}));
        return new(source,target,p,digest);
    }
    internal static bool MatchesAfter(Review review,SqlServerAddNullableDefaultEvidence.Bound? source,SqlServerAddNullableDefaultEvidence.Bound? writer)
    {
        var p=review.Proposal;var prior=review.Target;
        if(!SqlServerAddNullableDefaultEvidence.MatchesBefore(review.Source,source,p.Table)||writer is null||writer.Catalog.Fingerprint!=p.ExpectedTarget.Fingerprint||
            !writer.Physical.DdlSafe||writer.Physical.Identity!=prior.Physical.Identity||writer.Physical.Objects.Count!=prior.Physical.Objects.Count||
            !SqlServerWideningStatistics.SameEmptyTable(prior.Statistics,writer.Statistics,p.Table)||writer.Shape.TableId!=prior.Shape.TableId||
            writer.Shape.SchemaId!=prior.Shape.SchemaId||writer.Shape.TableCreated!=prior.Shape.TableCreated||writer.Shape.SeedId!=prior.Shape.SeedId||
            writer.Shape.ColumnId!=2||writer.Shape.DefaultId is not >0||string.IsNullOrWhiteSpace(writer.Shape.DefaultCreated)||writer.Shape.Definition!=review.Source.Shape.Definition)return false;
        return prior.Physical.Objects.All(x=>writer.Physical.Objects.TryGetValue(x.Key,out var actual)&&
            (x.Key==p.Table.Id?!string.IsNullOrWhiteSpace(actual.Modified)&&actual==x.Value with{Modified=actual.Modified}:actual==x.Value));
    }
    // Restricted count oracle is not a full data-preservation proof. It must not
    // be used to activate the operation or replace the independent real oracle.
    internal static async Task<bool> AllRowsExposeLiteral(SqlConnection db,SqlTransaction tx,Review review,long expectedRows,CancellationToken token)
    {
        if(!ReferenceEquals(tx.Connection,db)||tx.IsolationLevel!=IsolationLevel.Serializable||expectedRows<0)return false;
        static string Q(string value)=>"["+value.Replace("]","]]",StringComparison.Ordinal)+"]";
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;
        var p=review.Proposal;q.CommandText="SELECT COUNT_BIG(*),COUNT_BIG(CASE WHEN "+Q(p.Column.Name)+"=@literal THEN 1 END) FROM "+Q(p.Table.Schema)+"."+Q(p.Table.Name)+";";
        if(p.ValueType==RequiredDefaultValueType.Int64)q.Parameters.Add("@literal",SqlDbType.BigInt).Value=p.Literal;
        else q.Parameters.Add("@literal",SqlDbType.Int).Value=checked((int)p.Literal);
        await using var r=await q.ExecuteReaderAsync(token);
        return await r.ReadAsync(token)&&!r.IsDBNull(0)&&!r.IsDBNull(1)&&r.GetInt64(0)==expectedRows&&r.GetInt64(1)==expectedRows&&!await r.ReadAsync(token);
    }
}
