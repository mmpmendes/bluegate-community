using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Synthetic, offline contract only. No collector, execution route, or gate.
    // Completeness/same-snapshot flags are assumptions in this model, NOT native evidence.
    internal static class GlobalDefaultProjectionContract
    {
        internal sealed record Pair(ImmutableArray<PostgreSqlAddDefaultCatalogWitness.Cell> Normal,
            ImmutableArray<PostgreSqlAddDefaultCatalogWitness.Cell> Raw);
        internal sealed record Column(ObjectKey Key,Pair Projection);
        internal sealed record Input(IdentityDatabase Physical,EndpointIdentity Endpoint,CatalogSnapshot Catalog,
            ImmutableArray<Column> Columns,ImmutableArray<Pair> LiteralProofRows,
            bool SameSnapshot,bool ColumnProjectionComplete,bool LiteralProjectionComplete);
        internal sealed record Observation(IdentityDatabase Physical,EndpointIdentity Endpoint,string Fingerprint,
            ImmutableArray<Column> Columns,ImmutableArray<Pair> LiteralProofRows,string Digest);
        internal sealed record Bound(string SourceFingerprint,string TargetFingerprint,string SourceDigest,string TargetDigest,string Digest);
        private static bool Positive(string? text,out long value)=>long.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out value)&&value>0;
        private static bool Match(Pair pair,int index,int count)
        {
            if(pair is null||pair.Normal.IsDefault||pair.Raw.IsDefault||pair.Normal.Length!=count||pair.Raw.Length!=count)return false;
            for(var i=0;i<count;i++)
            {
                var a=pair.Normal[i];var b=pair.Raw[i];
                if(a is null||b is null||a.Type!=b.Type)return false;
                if(i==index)
                {
                    if(a.Type!="text"||(a.Value is null)!=(b.Value is null)||a.Value is not null&&(a.Value.Length==0||b.Value!.Length==0))return false;
                }
                else if(a.Value!=b.Value)return false;
            }
            return true;
        }
        private static (long Relation,int Position)? Key(Pair row)
        {
            if(!Positive(row.Normal[0].Value,out var relation)||!Positive(row.Normal[1].Value,out var position)||position>int.MaxValue)return null;
            return(relation,(int)position);
        }
        internal static Observation? ObserveSynthetic(Input? input)
        {
            if(input is null||!input.SameSnapshot||!input.ColumnProjectionComplete||!input.LiteralProjectionComplete)return null;
            return MatchObserved(input.Physical,input.Endpoint,input.Catalog,input.Columns,input.LiteralProofRows);
        }
        // Pure correspondence check only; it does not establish provenance or authorize a plan.
        internal static Observation? MatchObserved(IdentityDatabase physical,EndpointIdentity endpoint,CatalogSnapshot catalog,
            ImmutableArray<Column> observedColumns,ImmutableArray<Pair> literalRows)
        {
            if(!ValidIdentityDatabase(physical)||string.IsNullOrWhiteSpace(endpoint.Server)||endpoint.Database!=physical.Name||
               catalog.Engine!=Engine.PostgreSql||observedColumns.IsDefault||literalRows.IsDefault||
               observedColumns.Length>4096||literalRows.Length>4096)return null;
            try
            {
                var objects=catalog.Objects.Where(x=>x.Key.Kind==ObjectKind.Column).ToDictionary(x=>x.Id,StringComparer.Ordinal);
                var columns=new Dictionary<(long,int),Column>();var ids=new HashSet<string>(StringComparer.Ordinal);var defaultIds=new HashSet<long>();
                foreach(var c in observedColumns)
                {
                    if(c is null||c.Key.Kind!=ObjectKind.Column||!Match(c.Projection,6,23)||Key(c.Projection) is not {} key||
                       !ids.Add(c.Key.Id)||!columns.TryAdd(key,c)||!objects.TryGetValue(c.Key.Id,out var obj))return null;
                    var def=Parse<ColumnDef>(obj.Definition);var n=c.Projection.Normal;
                    if(c.Key.Name!=n[2].Value||def.Position!=key.Position||def.Default!=n[6].Value)return null;
                    if(n[6].Value is null){if(n[12].Value is not null)return null;}
                    else if(!Positive(n[12].Value,out var oid)||!defaultIds.Add(oid))return null;
                }
                if(ids.Count!=objects.Count)return null;
                var evidence=new HashSet<(long,int)>();
                foreach(var row in literalRows)
                {
                    if(!Match(row,2,3)||Key(row) is not {} key||!evidence.Add(key)||!columns.TryGetValue(key,out var col)||
                       row.Normal[2].Value is null||row.Normal[2].Value!=col.Projection.Normal[6].Value||
                       row.Raw[2].Value!=col.Projection.Raw[6].Value)return null;
                }
                // Canonical ordering: the second catalog query has no ORDER BY.
                var ordered=columns.OrderBy(x=>x.Key.Item1).ThenBy(x=>x.Key.Item2).Select(x=>x.Value).ToImmutableArray();
                var proofs=literalRows.OrderBy(x=>Key(x)!.Value.Relation).ThenBy(x=>Key(x)!.Value.Position).ToImmutableArray();
                var fingerprint=catalog.Fingerprint;
                var digest=ModelJson.Hash(ModelJson.Serialize(new{Kind="pg_global_default_projection_observed_v1",Physical=physical,Endpoint=endpoint,Fingerprint=fingerprint,Columns=ordered,LiteralProofRows=proofs}));
                return new(physical,endpoint,fingerprint,ordered,proofs,digest);
            }
            catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
        }
        internal static Bound? BindSynthetic(ComparisonReport report,Input source,Input target)
        {
            var a=ObserveSynthetic(source);var b=ObserveSynthetic(target);
            if(a is null||b is null||report.Engine!=Engine.PostgreSql||report.SourceEndpoint!=a.Endpoint||report.TargetEndpoint!=b.Endpoint||
               report.SourceFingerprint!=a.Fingerprint||report.TargetFingerprint!=b.Fingerprint||!DistinctIdentityDatabases(a.Physical,b.Physical))return null;
            var digest=ModelJson.Hash(ModelJson.Serialize(new{Kind="pg_global_default_projection_pair_synthetic_v1",Source=a,Target=b}));
            return new(a.Fingerprint,b.Fingerprint,a.Digest,b.Digest,digest);
        }
    }
}
