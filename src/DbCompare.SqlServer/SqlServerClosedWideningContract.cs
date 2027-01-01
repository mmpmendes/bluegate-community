using System.Collections.Immutable;
using System.Data.SqlTypes;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DbCompare.Core;

namespace DbCompare.SqlServer;

// F1-03 typed shape, logical catalogue and row-witness contract only. No
// writer, activation, physical equivalence claim, or general DDL policy.
// Real provider must bind the observations to actual native connections and
// transactions, take appropriate locks, prove permission and physical scope,
// and verify exact postcondition before commit.
internal static class SqlServerClosedWideningContract
{
    internal enum RewriteClass { MetadataOnlyCandidate, MayRewrite }
    internal enum RowFormat { ExactBytes, NativeInteger, SqlDecimal, NativeTime, NativeLocalDateTime, NativeOffsetDateTime }
    internal sealed record Shape(NativeScalarColumn Column,int StorageBytes,int NativePrecision,int NativeScale,RowFormat RowFormat);
    internal sealed record Proposal(ObjectKey Table,Shape Before,Shape After,ImmutableArray<string> ChangedMetadata,
        RewriteClass Rewrite,bool StorageWidthChanges,string Sql,ImmutableArray<CatalogObject> ExpectedSelected,CatalogSnapshot ExpectedTarget)
    {
        internal bool CanApply=>false;
        internal bool RequiresNativePhysicalProof=>true;
        // StorageWidthChanges describes sys.columns.max_length only, not
        // actual DATALENGTH, physical rewrite, pages, or engine allocation.
    }
    internal sealed record Review(Proposal Proposal,string StatisticsSha256,string ReviewSha256)
    { internal bool CanApply=>false; }
    internal sealed record RowProof(NativeScalarRowWitness Before,NativeScalarRowWitness After)
    { internal bool CanApply=>false; }

    private static readonly StringComparer Ordinal=StringComparer.Ordinal;
    private static readonly StringComparer Fold=StringComparer.OrdinalIgnoreCase;
    private static string Q(string value)=>"["+value.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static string N(int value)=>value.ToString(CultureInfo.InvariantCulture);
    private static string? S(JsonNode? n,string p)=>n?[p]?.GetValue<string>();
    private static bool Num(JsonObject n,string p,out int value){value=0;return n[p] is JsonValue v&&v.TryGetValue<int>(out value);}
    private static bool Boolean(JsonObject n,string p,out bool value){value=false;return n[p] is JsonValue v&&v.TryGetValue<bool>(out value);}
    private static bool Name(string? value)
    {
        if(string.IsNullOrWhiteSpace(value)||value.Length>128||value.Any(c=>char.IsControl(c)||c is '\u2028' or '\u2029'))return false;
        try{_ = new UTF8Encoding(false,true).GetByteCount(value);return true;}catch(EncoderFallbackException){return false;}
    }
    private static bool Ordinary(CatalogObject o,ObjectKey table,JsonObject c)=>o.Supported&&o.Key.Kind==ObjectKind.Column&&
        o.Key.Schema==table.Schema&&o.Key.Parent==table.Name&&Name(o.Key.Name)&&Name(table.Schema)&&Name(table.Name)&&
        S(c,"name")==o.Key.Name&&o.Dependencies.SequenceEqual([table.Id])&&SqlServerNullabilityExport.OrdinaryColumn(c);

    internal static Shape? Observe(CatalogObject o)
    {
        try
        {
            if(o.Key.Parent is not {} name||JsonNode.Parse(o.Definition) is not JsonObject c||
                !Ordinary(o,new(ObjectKind.Table,o.Key.Schema,name),c)||
                !Num(c,"ordinal",out var ordinal)||ordinal<1||
                !Num(c,"max_length",out var bytes)||!Num(c,"precision",out var precision)||!Num(c,"scale",out var scale)||
                !Boolean(c,"is_nullable",out var nullable)||!c.ContainsKey("collation_name"))return null;
            NativeScalarSpec spec;
            RowFormat format;
            var type=S(c,"typeName");
            switch(type)
            {
                case "varchar":case "nvarchar":case "varbinary":
                    if(bytes is <1 or >8000||precision!=0||scale!=0||type=="nvarchar"&&bytes%2!=0||
                        !Boolean(c,"is_ansi_padded",out var padded)||!padded)return null;
                    var coll=S(c,"collation_name");
                    if(type=="varbinary"?c["collation_name"] is not null:coll is null||coll.Length>128||!Regex.IsMatch(coll,@"\A[A-Za-z0-9_]+\z",RegexOptions.CultureInvariant))return null;
                    spec=new(Engine.SqlServer,type=="varchar"?NativeScalarKind.VarChar:type=="nvarchar"?NativeScalarKind.NVarChar:NativeScalarKind.VarBinary,
                        Length:type=="nvarchar"?bytes/2:bytes,Collation:coll is null?null:new("",coll));
                    format=RowFormat.ExactBytes;break;
                case "tinyint":case "smallint":case "int":case "bigint":
                    var integer=type switch{"tinyint"=>(1,3,NativeScalarKind.TinyInt),"smallint"=>(2,5,NativeScalarKind.SmallInt),
                        "int"=>(4,10,NativeScalarKind.Int),_=>(8,19,NativeScalarKind.BigInt)};
                    if(bytes!=integer.Item1||precision!=integer.Item2||scale!=0||c["collation_name"] is not null)return null;
                    spec=new(Engine.SqlServer,integer.Item3);format=RowFormat.NativeInteger;break;
                case "decimal":case "numeric":
                    if(precision is <1 or >38||scale<0||scale>precision||
                        bytes!=(precision<=9?5:precision<=19?9:precision<=28?13:17)||c["collation_name"] is not null)return null;
                    spec=new(Engine.SqlServer,type=="decimal"?NativeScalarKind.Decimal:NativeScalarKind.Numeric,Precision:precision,Scale:scale);
                    format=RowFormat.SqlDecimal;break;
                case "time":case "datetime2":case "datetimeoffset":
                    var temporal=type switch{"time"=>(8,0,NativeScalarKind.Time,RowFormat.NativeTime),
                        "datetime2"=>(19,3,NativeScalarKind.DateTime2,RowFormat.NativeLocalDateTime),
                        _=>(26,5,NativeScalarKind.DateTimeOffset,RowFormat.NativeOffsetDateTime)};
                    if(scale is <0 or >7||precision!=temporal.Item1+(scale==0?0:scale+1)||
                        bytes!=temporal.Item2+(scale<=2?3:scale<=4?4:5)||c["collation_name"] is not null)return null;
                    spec=new(Engine.SqlServer,temporal.Item3,Scale:scale);format=temporal.Item4;break;
                default:return null;
            }
            return new(NativeScalarContract.ValidateColumn(new(o.Key,ordinal,spec,nullable,ModelJson.Hash(o.Definition))),bytes,precision,scale,format);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or PlanBlockedException){return null;}
    }

    private static bool Same(CatalogObject a,CatalogObject b)=>a.Key==b.Key&&a.Definition==b.Definition&&
        a.Supported==b.Supported&&a.UnsupportedReason==b.UnsupportedReason&&a.Dependencies.SequenceEqual(b.Dependencies);
    private static CatalogObject? One(CatalogSnapshot s,ObjectKey key)=>s.Objects.SingleOrDefault(x=>x.Key==key);
    private static bool Inventory(CatalogSnapshot snapshot,ObjectKey table,ObjectKey column)=>
        snapshot.Objects.Count(o=>Fold.Equals(o.Key.Schema,table.Schema)&&Fold.Equals(o.Key.Parent,table.Name))==1&&
        !snapshot.Objects.Any(o=>o.Key!=table&&o.Key.Kind==ObjectKind.Table&&Fold.Equals(o.Key.Schema,table.Schema)&&Fold.Equals(o.Key.Name,table.Name))&&
        !snapshot.Objects.Any(o=>o.Key!=table&&o.Key!=column&&o.Dependencies.Any(d=>d==table.Id||d==column.Id));

    private static string TypeSql(NativeScalarSpec type)=>type.Kind switch
    {
        NativeScalarKind.VarChar=>"varchar("+N(type.Length!.Value)+") COLLATE "+type.Collation!.Name,
        NativeScalarKind.NVarChar=>"nvarchar("+N(type.Length!.Value)+") COLLATE "+type.Collation!.Name,
        NativeScalarKind.VarBinary=>"varbinary("+N(type.Length!.Value)+")",
        NativeScalarKind.TinyInt=>"tinyint",NativeScalarKind.SmallInt=>"smallint",NativeScalarKind.Int=>"int",NativeScalarKind.BigInt=>"bigint",
        NativeScalarKind.Decimal=>"decimal("+N(type.Precision!.Value)+","+N(type.Scale!.Value)+")",
        NativeScalarKind.Numeric=>"numeric("+N(type.Precision!.Value)+","+N(type.Scale!.Value)+")",
        NativeScalarKind.Time=>"time("+N(type.Scale!.Value)+")",
        NativeScalarKind.DateTime2=>"datetime2("+N(type.Scale!.Value)+")",
        NativeScalarKind.DateTimeOffset=>"datetimeoffset("+N(type.Scale!.Value)+")",
        _=>throw new ArgumentException("Unmodelled widening shape.")
    };

    internal static Proposal? Analyze(CatalogSnapshot source,CatalogSnapshot target,ObjectKey column)
    {
        try
        {
            if(source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||column.Kind!=ObjectKind.Column||column.Parent is not {} parent||
                source.Objects.Select(o=>o.Id).Distinct(Ordinal).Count()!=source.Objects.Length||target.Objects.Select(o=>o.Id).Distinct(Ordinal).Count()!=target.Objects.Length)return null;
            var table=new ObjectKey(ObjectKind.Table,column.Schema,parent);var schema=new ObjectKey(ObjectKind.Schema,column.Schema,column.Schema);
            const string version="SQL Server catalog major version: 16";
            var marker=SqlServerSimpleIndexApply.UniqueTableEvidence(table);
            if(!source.CoverageLimits.Contains(version)||!target.CoverageLimits.Contains(version)||!source.CoverageLimits.Contains(marker)||!target.CoverageLimits.Contains(marker))return null;
            var a=One(source,column);var b=One(target,column);var st=One(source,table);var tt=One(target,table);
            var ss=One(source,schema);var ts=One(target,schema);
            if(a is null||b is null||st is null||tt is null||ss is null||ts is null||!Same(ss,ts)||!SqlServerNullabilityExport.DboSchema(ss)||
                !ss.Dependencies.IsEmpty||!st.Dependencies.IsEmpty||!tt.Dependencies.IsEmpty||st.UnsupportedReason!=tt.UnsupportedReason||
                Observe(b) is not {} before||Observe(a) is not {} after||before.Column.Ordinal!=1||after.Column.Ordinal!=1||
                before.Column.Nullable!=after.Column.Nullable||before.RowFormat!=after.RowFormat||
                !NativeScalarContract.IsWidening(before.Column.Type,after.Column.Type)||
                !Inventory(source,table,column)||!Inventory(target,table,column)||
                JsonNode.Parse(st.Definition) is not JsonObject sj||JsonNode.Parse(tt.Definition) is not JsonObject tj||
                !SqlServerNullabilityExport.OrdinaryTable(st,sj)||!SqlServerNullabilityExport.OrdinaryTable(tt,tj)||
                sj["columns"] is not JsonArray{Count:1} sc||tj["columns"] is not JsonArray{Count:1} tc||
                JsonNode.Parse(a.Definition) is not JsonObject ac||JsonNode.Parse(b.Definition) is not JsonObject bc||
                !JsonNode.DeepEquals(sc[0],ac)||!JsonNode.DeepEquals(tc[0],bc)||
                !SqlServerNullabilityExport.Independent(source,table)||!SqlServerNullabilityExport.Independent(target,table))return null;
            if(a.UnsupportedReason!=b.UnsupportedReason)return null;
            // Normalize only exact allowed native shape fields; catalogue
            // ordinal, flags, collation, ownership/data properties and all
            // unselected entries remain unchanged.
            string[] allowed=before.RowFormat switch
            {
                RowFormat.ExactBytes=>["max_length"],
                RowFormat.NativeInteger=>["typeName","max_length","precision"],
                _=>["max_length","precision","scale"]
            };
            var changed=allowed.Where(field=>!JsonNode.DeepEquals(ac[field],bc[field])).ToImmutableArray();
            if(changed.IsEmpty)return null;
            foreach(var field in changed){ac[field]=bc[field]?.DeepClone();sc[0]![field]=bc[field]?.DeepClone();}
            if(!JsonNode.DeepEquals(ac,bc)||!JsonNode.DeepEquals(sj,tj))return null;
            var sql="ALTER TABLE "+Q(table.Schema)+"."+Q(table.Name)+" ALTER COLUMN "+Q(column.Name)+" "+
                TypeSql(after.Column.Type)+(after.Column.Nullable?" NULL":" NOT NULL")+";";
            // The existing independently reviewed manual export must agree
            // exactly with the regenerated typed command. Never use its
            // broader shape recognition as automatic proof.
            var exports=SqlServerWideningExport.Build(source,target);
            if(!exports.TryGetValue(column.Id,out var export)||!export.Dependencies.IsEmpty||export.Sql!=sql)return null;
            var expected=CatalogSnapshot.Create(Engine.SqlServer,target.Objects.Select(o=>o.Key==column?a:o.Key==table?st:o),target.CoverageLimits);
            var rewrite=before.RowFormat==RowFormat.ExactBytes?RewriteClass.MetadataOnlyCandidate:RewriteClass.MayRewrite;
            return new(table,before,after,changed,rewrite,before.StorageBytes!=after.StorageBytes,sql,[a,st],expected);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or PlanBlockedException or KeyNotFoundException){return null;}
    }

    internal static Review? Bind(ComparisonReport report,SelectionRequest request,ObjectKey column,SqlServerWideningStatisticsReview.Review? statistics)
    {
        try
        {
            Planning.ValidateFingerprints(report,request);
            if(report.Engine!=Engine.SqlServer||report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
                request.SourceEndpoint!=report.SourceEndpoint||request.TargetEndpoint!=report.TargetEndpoint||
                request.AllowDestructive||!request.ObjectIds.SequenceEqual([column.Id])||statistics is null||
                Analyze(report.Source,report.Target,column) is not {} proposal)return null;
            var d=report.Differences.SingleOrDefault(x=>x.Id==column.Id);
            if(d is not {Action:ChangeAction.Change}||d.Key!=column||!d.Dependencies.IsEmpty||d.Risks.IsDefault||d.Risks.Contains(Risk.PossibleDataLoss))return null;
            var bound=SqlServerWideningStatisticsReview.Make(
                SqlServerWideningStatisticsReview.Bind(statistics.Source.Physical,proposal.Table,statistics.Source.Statistics),
                SqlServerWideningStatisticsReview.Bind(statistics.Target.Physical,proposal.Table,statistics.Target.Statistics));
            if(!SqlServerWideningStatisticsReview.SameReview(statistics,bound)||bound is null||
                bound.Source.Identity.Database!=report.SourceEndpoint.Database||bound.Target.Identity.Database!=report.TargetEndpoint.Database)return null;
            var digest=SqlServerWideningStatisticsReview.Digest(bound);
            return new(proposal,digest,ModelJson.Hash(ModelJson.Serialize(new{Scope="sql_closed_widening_v1",report.SourceEndpoint,report.TargetEndpoint,
                report.SourceFingerprint,report.TargetFingerprint,request.ObjectIds,request.IncludeDependencies,request.AllowDestructive,
                proposal.Before,proposal.After,proposal.ChangedMetadata,proposal.Rewrite,proposal.Sql,Expected=proposal.ExpectedTarget.Fingerprint,Statistics=digest,Difference=d})));
        }
        catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException){return null;}
    }

    // Provider must use the stated native projection (bytes via CONVERT(
    // varbinary(8000),col); exact SQL client typed getter for other families,
    // especially GetSqlDecimal, NOT GetDecimal/float or culture text).
    private static NativeScalarValue NativeCell(Shape shape,object? value)
    {
        if(value is null||value is DBNull)return NativeScalarValue.Null;
        var s=shape.Column.Type;
        switch(shape.RowFormat)
        {
            case RowFormat.ExactBytes when value is byte[] bytes&&bytes.Length<=shape.StorageBytes:
                return NativeScalarValue.NativeBytes(bytes.ToImmutableArray());
            case RowFormat.NativeInteger:
                return (s.Kind,value) switch
                {
                    (NativeScalarKind.TinyInt,byte n)=>NativeScalarValue.Integer(n),
                    (NativeScalarKind.SmallInt,short n)=>NativeScalarValue.Integer(n),
                    (NativeScalarKind.Int,int n)=>NativeScalarValue.Integer(n),
                    (NativeScalarKind.BigInt,long n)=>NativeScalarValue.Integer(n),
                    _=>throw new PlanBlockedException("sql_widening_value","Native integer type does not match the declared column.")
                };
            case RowFormat.SqlDecimal when value is SqlDecimal n&&!n.IsNull&&n.Scale==s.Scale:
                // SqlDecimal's four unsigned little-endian words retain all
                // 38 digits, unlike CLR decimal. The Core witness normalizes
                // scale only for exact logical numeric equality.
                BigInteger magnitude=0;var words=n.Data;
                for(int i=words.Length-1;i>=0;i--)magnitude=(magnitude<<32)+(uint)words[i];
                if(!n.IsPositive&&magnitude!=0)magnitude=-magnitude;
                return NativeScalarValue.ExactNumeric(magnitude.ToString(CultureInfo.InvariantCulture),n.Scale);
            case RowFormat.NativeTime when value is TimeSpan time&&time>=TimeSpan.Zero&&time<TimeSpan.FromDays(1):
                return new(NativeScalarValueKind.Temporal,TimeOnly.FromTimeSpan(time).ToString("HH:mm:ss.fffffff",CultureInfo.InvariantCulture));
            case RowFormat.NativeLocalDateTime when value is DateTime local&&local.Kind==DateTimeKind.Unspecified:
                return new(NativeScalarValueKind.Temporal,local.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff",CultureInfo.InvariantCulture));
            case RowFormat.NativeOffsetDateTime when value is DateTimeOffset offset:
                return new(NativeScalarValueKind.Temporal,offset.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffffzzz",CultureInfo.InvariantCulture));
            default:throw new PlanBlockedException("sql_widening_value","Exact native typed value required; no implicit conversion.");
        }
    }

    // Exact rollback witness in a single observed declaration. It is not a
    // widened CLR conversion and cannot normalize away a datetimeoffset zone
    // or accept an SqlDecimal with an incorrect declared scale.
    internal static bool SameDeclaredRows(Shape shape,IEnumerable<object?> before,IEnumerable<object?> after)
    {
        try
        {
            var limits=new NativeScalarWitnessLimits(10000,8L*1024*1024);
            const string projection="sql_widening_same_declaration_v1";
            NativeScalarRowWitness Read(IEnumerable<object?> values)=>NativeScalarWitness.Capture([shape.Column],
                values.Select(v=>ImmutableArray.Create(NativeCell(shape,v))),limits,NativeScalarWitnessMode.TypedValue,projection);
            return before is not null&&after is not null&&NativeScalarWitness.SameValues(Read(before),Read(after));
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or InvalidOperationException or OverflowException){return false;}
    }

    internal static RowProof? HistoricalRows(Proposal proposal,IEnumerable<object?> before,IEnumerable<object?> after)
    {
        try
        {
            if(before is null||after is null||proposal.Before.RowFormat!=proposal.After.RowFormat||
                proposal.Before.Column.Key!=proposal.After.Column.Key||proposal.Before.Column.Nullable!=proposal.After.Column.Nullable||
                !NativeScalarContract.IsWidening(proposal.Before.Column.Type,proposal.After.Column.Type))return null;
            var format=proposal.Before.RowFormat;
            string projection="sql_widening_"+format.ToString()+"_v1";
            var limits=new NativeScalarWitnessLimits(10000,8L*1024*1024);
            NativeScalarRowWitness Read(Shape shape,IEnumerable<object?> values)=>NativeScalarWitness.Capture([shape.Column],
                values.Select(v=>ImmutableArray.Create(NativeCell(shape,v))),limits,NativeScalarWitnessMode.TypedValue,projection);
            var a=Read(proposal.Before,before);var b=Read(proposal.After,after);
            return NativeScalarWitness.SameValues(a,b)?new(a,b):null;
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or InvalidOperationException or OverflowException){return null;}
    }
}
