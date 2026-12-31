using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // A separate, deliberately non-executable ordinary VARCHAR(8)->VARCHAR(16)
    // draft. The integer widening research and all execution paths remain untouched.
    internal static bool VarcharWideningValidated=>true;
    // Separate ordinary NOT NULL extension; native semantics proven on PostgreSQL 17.12.
    internal static bool VarcharRequiredWideningLocalTrial=>true;
    internal static bool VarcharBoundedLengthLocalTrial=>true;

    // A read-only observation is never writer authority.
    internal sealed record VarcharWideningNative(EndpointIdentity Endpoint,ObjectKey Column,string Owner,
        ulong SystemIdentifier,uint DatabaseOid,uint RelationOid,uint FileNode,int Position,uint TypeOid,int Typmod,uint CollationOid,
        string DatabaseCollation,string DatabaseCType,string LocaleProvider,string? CollationVersion,
        bool OrdinaryIndependentHeap,bool CompleteMetadata,bool HasMissingValue,bool HasDefault,int ServerVersionNumber,ulong AttributeVersion,
        uint NamespaceOid,uint OwnerOid,uint RowTypeOid,uint ArrayTypeOid);

    internal sealed record VarcharWideningDraft(string Sql,ObjectKey Table,ObjectKey Column,string Owner,
        CatalogSnapshot InitialSource,CatalogSnapshot InitialTarget,CatalogSnapshot ExpectedTarget,
        VarcharWideningNative SourceNative,VarcharWideningNative TargetNative,EndpointIdentity SourceEndpoint,EndpointIdentity TargetEndpoint,
        int DestinationCount,string DestinationDigest)
    {
        internal bool MatchesBefore(CatalogSnapshot source,CatalogSnapshot target,VarcharWideningNative observedSource,VarcharWideningNative observedTarget,
            ImmutableArray<string?> destination)
            => TryVarcharRows(destination,TargetNative.Typmod-4,out var digest)&&destination.Length==DestinationCount&&digest==DestinationDigest&&
            source.Fingerprint==InitialSource.Fingerprint&&target.Fingerprint==InitialTarget.Fingerprint&&observedSource==SourceNative&&observedTarget==TargetNative;

        // Hypothesis, not yet a native guarantee: this typmod widening must not
        // rewrite the heap. Reject a changed physical file, rather than infer it.
        internal bool MatchesAfter(CatalogSnapshot source,CatalogSnapshot target,VarcharWideningNative observedSource,VarcharWideningNative observedTarget,
            ImmutableArray<string?> oldDestination,ImmutableArray<string?> currentDestination)
            => source.Fingerprint==InitialSource.Fingerprint&&target.Fingerprint==ExpectedTarget.Fingerprint&&
            observedSource==SourceNative&&observedTarget.AttributeVersion>TargetNative.AttributeVersion&&
            observedTarget==(TargetNative with {Typmod=SourceNative.Typmod,AttributeVersion=observedTarget.AttributeVersion})&&
            TryVarcharRows(oldDestination,TargetNative.Typmod-4,out var oldHash)&&TryVarcharRows(currentDestination,TargetNative.Typmod-4,out var currentHash)&&
            oldHash==DestinationDigest&&oldDestination.Length==DestinationCount&&oldDestination.Length==currentDestination.Length&&oldHash==currentHash&&
            (!Parse<ColumnDef>(InitialTarget.Objects.Single(o=>o.Id==Column.Id).Definition).NotNull||!oldDestination.Any(v=>v is null));

        internal string EvidenceSha256=>ModelJson.Hash(ModelJson.Serialize(new{Version=3,DestinationCount,DestinationDigest,Sql,Table,Column,Owner,
            Source=InitialSource.Fingerprint,Target=InitialTarget.Fingerprint,Expected=ExpectedTarget.Fingerprint,
            SourceNative,TargetNative,SourceEndpoint,TargetEndpoint}));
    }

    // Never truncate, sample or collapse duplicate/NULL values. A future writer
    // must acquire the complete bounded destination witness in its transaction.
    internal static bool TryVarcharRows(ImmutableArray<string?> values,out string digest)
        =>TryVarcharRows(values,8,out digest);

    private static bool TryVarcharRows(ImmutableArray<string?> values,int oldLength,out string digest)
    {
        digest="";
        try
        {
            var utf8=new UTF8Encoding(false,true);
            if(values.IsDefault||values.Length>10000||oldLength is <1 or >256)return false;
            long bytes=0;
            foreach(var v in values)
            {
                if(v is null)continue;
                var n=utf8.GetByteCount(v);
                if(v.Contains('\0')||v.EnumerateRunes().Count()>oldLength||n>4*oldLength)return false;
                bytes+=n;
                if(bytes>320000)return false;
            }
            digest=ModelJson.Hash(ModelJson.Serialize(values.Order(StringComparer.Ordinal).ToArray()));
            return true;
        }
        catch(EncoderFallbackException){return false;}
    }

    private static bool VarcharLength(string type,out int length)
    {
        const string prefix="character varying(";
        length=0;
        return type.StartsWith(prefix,StringComparison.Ordinal)&&type.EndsWith(')')&&
            int.TryParse(type.AsSpan(prefix.Length,type.Length-prefix.Length-1),NumberStyles.None,CultureInfo.InvariantCulture,out length)&&
            length is >=1 and <=400&&type==prefix+length.ToString(CultureInfo.InvariantCulture)+")";
    }
    private static bool VarcharLengths(ColumnDef source,ColumnDef target,out int oldLength,out int newLength)
    {
        newLength=0;
        return VarcharLength(target.Type,out oldLength)&&VarcharLength(source.Type,out newLength)&&
            oldLength<=256&&newLength>oldLength&&
            (VarcharBoundedLengthLocalTrial||oldLength==8&&newLength==16)&&
            WideningColumn(source,source.Type)&&WideningColumn(target,target.Type)&&(source with{Type=target.Type})==target;
    }
    private static bool WideningColumn(ColumnDef c,string type)=>
        c.Position==1&&c.Type==type&&c.TypeSchema=="pg_catalog"&&(!c.NotNull||VarcharRequiredWideningLocalTrial)&&c.Default is null&&
        c.Identity==""&&c.Generated==""&&!c.OwnedSequence&&c.Collation is null&&c.CollationSchema is null&&
        c.Storage=="x"&&c.TypeStorage=="x"&&c.Compression==""&&c.StatisticsTarget==-1&&
        c.Options is null&&c.IsLocal&&c.InheritanceCount==0;

    internal static VarcharWideningDraft? DescribeVarcharWideningDraft(ComparisonReport report,SelectionRequest selection,
        ImmutableArray<string?> destination,
        VarcharWideningNative sourceNative,VarcharWideningNative targetNative)
    {
        try
        {
            if(report.Engine!=Engine.PostgreSql||report.Source.Engine!=Engine.PostgreSql||report.Target.Engine!=Engine.PostgreSql||
                report.SourceEndpoint is not { } se||report.TargetEndpoint is not { } te||se==te||
                !VarcharSelection(report,selection,out var column))return null;
            var table=new ObjectKey(ObjectKind.Table,column.Schema,column.Parent!);
            var schema=new ObjectKey(ObjectKind.Schema,column.Schema,column.Schema);
            var left=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            var right=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            if(!left.TryGetValue(column.Id,out var sc)||!right.TryGetValue(column.Id,out var tc)||
                !sc.Supported||!tc.Supported||!sc.Dependencies.SequenceEqual(tc.Dependencies)||!sc.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([table.Id]))return null;
            var s=Parse<ColumnDef>(sc.Definition);var t=Parse<ColumnDef>(tc.Definition);
            if(t.NotNull&&destination.Contains(null))return null;
            if(!VarcharLengths(s,t,out var oldLength,out var newLength)||!TryVarcharRows(destination,oldLength,out var digest))return null;
            if(!left.TryGetValue(table.Id,out var st)||!right.TryGetValue(table.Id,out var tt)||
                !st.Supported||!tt.Supported||ModelJson.Serialize(st)!=ModelJson.Serialize(tt)||
                !left.TryGetValue(schema.Id,out var ss)||!right.TryGetValue(schema.Id,out var ts)||
                !ss.Supported||!ts.Supported||ModelJson.Serialize(ss)!=ModelJson.Serialize(ts))return null;
            var td=Parse<TableDef>(st.Definition);
            if(td.Kind!="r"||td.Persistence!="p"||td.Partition||td.Rls||td.ForceRls||td.Inheritance||
                td.Options is not null||td.PartitionKey is not null||td.PartitionBound is not null||td.Tablespace is not null||td.AccessMethod!="heap"||td.ReplicaIdentity!="d")return null;
            var tp=new ObjectKey(ObjectKind.Permission,column.Schema,"Table:"+table.Name);
            var sp=new ObjectKey(ObjectKind.Permission,column.Schema,"Schema:"+schema.Name);
            if(!left.TryGetValue(tp.Id,out var p)||!right.TryGetValue(tp.Id,out var q)||p.Definition!=q.Definition||
                !left.TryGetValue(sp.Id,out var r)||!right.TryGetValue(sp.Id,out var u)||r.Definition!=u.Definition)return null;
            var owner=Parse<PermissionDef>(p.Definition).Owner;
            if(string.IsNullOrEmpty(owner)||OwnerRole(report.Source,owner) is not { } role||OwnerRole(report.Target,owner)!=role)return null;
            bool Shape(CatalogSnapshot snap)
            {
                if(SafeTypeEnvironment(snap) is not {ServerVersionNum:170012,HasActiveEventTriggers:false}||
                    !new[]{CheckEnvironmentEvidence,CheckTableEvidence(table),ViewEnvironmentEvidence,ViewBaseEvidence(table),
                        UniqueEnvironmentEvidence,UniqueTableEvidence(table)}.All(x=>snap.CoverageLimits.Contains(x,StringComparer.Ordinal)))return false;
                bool Child(CatalogObject o)=>o.Key.Schema==table.Schema&&o.Key.Parent==table.Name;
                return snap.Objects.Count(Child)==1&&snap.Objects.Single(Child).Id==column.Id&&
                    !snap.Objects.Any(o=>o.Id!=column.Id&&o.Dependencies.Any(d=>d==column.Id||d==table.Id)&&o.Id!=tp.Id);
            }
            bool Native(VarcharWideningNative o,EndpointIdentity endpoint,int typmod)=>
                o.NamespaceOid>0&&o.OwnerOid>0&&o.RowTypeOid>0&&o.ArrayTypeOid>0&&
                o.Endpoint==endpoint&&o.Column==column&&o.Owner==owner&&o.SystemIdentifier>0&&o.DatabaseOid>0&&o.RelationOid>0&&o.FileNode>0&&o.Position==1&&
                o.TypeOid==1043&&o.Typmod==typmod&&o.CollationOid==100&&o.ServerVersionNumber==170012&&o.AttributeVersion>0&&
                !string.IsNullOrEmpty(o.DatabaseCollation)&&!string.IsNullOrEmpty(o.DatabaseCType)&&o.LocaleProvider=="c"&&
                (o.CollationVersion is null||o.CollationVersion.Length>0)&&o.CompleteMetadata&&o.OrdinaryIndependentHeap&&!o.HasMissingValue&&!o.HasDefault;
            if(!Shape(report.Source)||!Shape(report.Target)||!Native(sourceNative,se,newLength+4)||!Native(targetNative,te,oldLength+4)||
                (sourceNative.SystemIdentifier,sourceNative.DatabaseOid)==(targetNative.SystemIdentifier,targetNative.DatabaseOid)||
                (sourceNative.DatabaseCollation,sourceNative.DatabaseCType,sourceNative.LocaleProvider,sourceNative.CollationVersion)!=
                (targetNative.DatabaseCollation,targetNative.DatabaseCType,targetNative.LocaleProvider,targetNative.CollationVersion))return null;
            var expected=CatalogSnapshot.Create(Engine.PostgreSql,report.Target.Objects.Select(x=>x.Id==column.Id?sc:x),report.Target.CoverageLimits);
            var sql="ALTER TABLE "+Name(table)+" ALTER COLUMN "+Q(column.Name)+" TYPE pg_catalog.varchar("+newLength.ToString(CultureInfo.InvariantCulture)+");";
            return new(sql,table,column,owner,report.Source,report.Target,expected,sourceNative,targetNative,se,te,destination.Length,digest);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }

    // No normal route, writer dispatch, or external selection path is supplied.
    // A future implementation must independently acquire native and complete
    // fresh catalog/row evidence under the legitimate writer's transaction.
}
