using System.Collections.Immutable;
using System.Data;
using System.Text.Json;
using DbCompare.Core;
using Npgsql;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Read-only closed review/expected catalog. Not registered by comparison,
    // planning, UI or execution. Never authorizes an application.
    internal sealed record CompoundCreateReview(CompoundIdentityScope Source,IdentityAbsent Target,CompoundIdentityDraft Draft,
        string SourceFingerprint,string TargetFingerprint,EndpointIdentity SourceEndpoint,EndpointIdentity TargetEndpoint,
        CatalogSnapshot ExpectedTarget,string Digest);
    internal static CompoundCreateReview? BindCompoundCreateReview(ComparisonReport report,CompoundIdentityScope? source,IdentityAbsent? target)
        =>BindCompoundCreateReviewCore(report,source,target,false);
    internal static CompoundCreateReview? BindParameterizedCompoundCreateReview(ComparisonReport report,CompoundIdentityScope? source,IdentityAbsent? target)
        =>BindCompoundCreateReviewCore(report,source,target,true);
    private static CompoundCreateReview? BindCompoundCreateReviewCore(ComparisonReport report,CompoundIdentityScope? source,IdentityAbsent? target,bool parameterized)
    {
        if(source is null||target is null||source.Parameterized!=parameterized||report.Engine!=Engine.PostgreSql||report.Source.Engine!=Engine.PostgreSql||report.Target.Engine!=Engine.PostgreSql||
           report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
           source.Environment.Owner!=target.Environment.Owner||source.Environment.NamespaceOid<=0||target.Environment.NamespaceOid<=0||
           !DistinctIdentityDatabases(source.Environment.Database,target.Environment.Database))return null;
        try
        {
            var o=source.Identity;
            var draft=parameterized?PrepareParameterizedCompoundIdentityDraft(source,target):PrepareCompoundIdentityDraft(source,target);
            if(draft is null||source.Environment.Owner!=draft.Owner||draft.Table!=target.Table||draft.Sequence!=target.Sequence||source.ArrayName!=target.ArrayName||
               source.ArrayName!="_"+draft.Table.Name||source.ArrayName==draft.Sequence.Name||source.RowTypeOid<=0||source.ArrayTypeOid<=0||
               source.ArrayTypeOid==source.RowTypeOid||!ValidIdentityName(source.ArrayName))return null;
            var schema=new ObjectKey(ObjectKind.Schema,draft.Table.Schema,draft.Table.Schema);
            var schemaPermission=new ObjectKey(ObjectKind.Permission,schema.Schema,"Schema:"+schema.Name);
            var tablePermission=new ObjectKey(ObjectKind.Permission,schema.Schema,"Table:"+draft.Table.Name);
            var sequencePermission=new ObjectKey(ObjectKind.Permission,schema.Schema,"Sequence:"+draft.Sequence.Name);
            var a=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);var b=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            if(!a.TryGetValue(schema.Id,out var aschema)||!b.TryGetValue(schema.Id,out var bschema)||!aschema.Supported||!bschema.Supported||aschema.Definition!=bschema.Definition||
                !a.TryGetValue(schemaPermission.Id,out var sap)||!b.TryGetValue(schemaPermission.Id,out var tap)||sap.Definition!=tap.Definition||
                Parse<PermissionDef>(sap.Definition)!=new PermissionDef("Schema",draft.Owner,null))return null;
            var sourceOwner=OwnerRole(report.Source,draft.Owner);var targetOwner=OwnerRole(report.Target,draft.Owner);
            var src=SafeTypeEnvironment(report.Source);var dst=SafeTypeEnvironment(report.Target);
            if(sourceOwner is null||targetOwner is null||sourceOwner!=targetOwner||src is null||dst is null||
                src.ServerVersionNum!=170012||dst.ServerVersionNum!=170012||src.HasActiveEventTriggers!=false||dst.HasActiveEventTriggers!=false||
                src.MaxIdentifierLength!=63||dst.MaxIdentifierLength!=63)return null;
            if(!a.TryGetValue(draft.Table.Id,out var table)||!table.Supported||!a.TryGetValue(draft.Identity.Id,out var column)||!a.TryGetValue(draft.Sequence.Id,out var sequence)||
               !a.TryGetValue(tablePermission.Id,out var tperm)||!a.TryGetValue(sequencePermission.Id,out var sperm)||
               !a.TryGetValue(draft.Value.Id,out var value)||!a.TryGetValue(draft.Check.Id,out var check)||!value.Supported||!check.Supported||new[]{table,column,value,check,sequence,tperm,sperm}.Any(x=>b.ContainsKey(x.Id)))return null;
            if(Parse<TableDef>(table.Definition)!=new TableDef("r","p",false,false,false,null,null,null,"heap",null,"d",false)||
               Parse<ColumnDef>(column.Definition)!=new ColumnDef(1,source.IdentityType,"pg_catalog",true,null,o.Mode,"",null,null,false,"p","p","",-1,null,true,0)||
               Parse<ColumnDef>(value.Definition)!=new ColumnDef(2,"integer","pg_catalog",true,source.DefaultLiteral.ToString(System.Globalization.CultureInfo.InvariantCulture),"","",null,null,false,"p","p","",-1,null,true,0)||
               Parse<SequenceDef>(sequence.Definition)!=new SequenceDef(source.IdentityType,o.Start,o.Increment,o.Min,o.Max,o.Cache,o.Cycle,true)||
               Parse<PermissionDef>(tperm.Definition)!=new PermissionDef("Table",draft.Owner,null)||Parse<PermissionDef>(sperm.Definition)!=new PermissionDef("Sequence",draft.Owner,null))return null;
            if(!table.Dependencies.SequenceEqual([schema.Id])||!column.Dependencies.SequenceEqual([table.Id])||!sequence.Dependencies.SequenceEqual([schema.Id])||
               !value.Dependencies.SequenceEqual([table.Id])||!check.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([table.Id,value.Id])||check.Dependencies.Length!=2||
               !tperm.Dependencies.SequenceEqual([table.Id])||!sperm.Dependencies.SequenceEqual([sequence.Id]))return null;
            var selected=new[]{table,column,value,check,sequence,tperm,sperm};var ids=selected.Select(x=>x.Id).ToHashSet(StringComparer.Ordinal);
            if(a.Values.Any(x=>!ids.Contains(x.Id)&&(x.Key.Schema==schema.Schema&&x.Key.Parent==draft.Table.Name||x.Dependencies.Any(ids.Contains)))||
               b.Values.Any(x=>x.Key.Schema==schema.Schema&&(x.Key.Parent==draft.Table.Name||x.Key.Name==draft.Table.Name||x.Key.Name==draft.Sequence.Name||x.Key.Name==source.ArrayName)))return null;
            var sourceNames=NamespaceOf(report.Source);var targetNames=NamespaceOf(report.Target);var sourceRelations=RelationNames(report.Source);var targetRelations=RelationNames(report.Target);
            var rowType=new TypeNamespaceName(schema.Schema,draft.Table.Name);var arrayType=new TypeNamespaceName(schema.Schema,source.ArrayName);
            var tableRel=new RelationNamespaceName(schema.Schema,draft.Table.Name,"r");var sequenceRel=new RelationNamespaceName(schema.Schema,draft.Sequence.Name,"S");
            if(sourceNames is null||targetNames is null||sourceRelations is null||targetRelations is null||
                !sourceNames.Names.Contains(rowType)||!sourceNames.Names.Contains(arrayType)||sourceNames.Names.Contains(new(schema.Schema,draft.Sequence.Name))||
                !sourceRelations.Names.Contains(tableRel)||!sourceRelations.Names.Contains(sequenceRel)||
                targetNames.Names.Any(x=>x.Schema==schema.Schema&&(x.Name==draft.Table.Name||x.Name==draft.Sequence.Name||x.Name==source.ArrayName))||
                targetRelations.Names.Any(x=>x.Schema==schema.Schema&&(x.Name==draft.Table.Name||x.Name==draft.Sequence.Name||x.Name==source.ArrayName)))return null;
            // These are the only catalog coverage markers that a new ordinary
            // identity heap may introduce. No broad source coverage copying.
            var checkDef=Parse<ConstraintDef>(check.Definition);
            var proofs=report.Source.CoverageLimits.Where(e=>e.StartsWith(CheckProofPrefix,StringComparison.Ordinal))
                .Select(e=>Parse<CheckProof>(e[CheckProofPrefix.Length..])).Where(e=>e.Id==check.Id).ToArray();
            if(proofs is not [var checkProof]||checkProof.Column!=draft.Value.Name||checkProof.Literal!=source.CheckMinimum||checkProof.Operator is not null||
                checkProof.LiteralSql is not null||checkProof.UpperInclusive is not null||checkDef.Type!="c"||!checkDef.Valid||checkDef.RiTriggers is not null)return null;
            var checkMarker=CheckEvidence(draft.Check,draft.Value.Name,checkProof.CanonicalColumn,checkProof.CanonicalColumn+" >= "+source.CheckMinimum.ToString(System.Globalization.CultureInfo.InvariantCulture),checkDef.Sql);
            var defaultMarker=DefaultEvidence(draft.Value,source.DefaultLiteral.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if(checkMarker is null||defaultMarker is null)return null;
            var expectedAdded=new[]{CheckTableEvidence(draft.Table),ViewBaseEvidence(draft.Table),UniqueTableEvidence(draft.Table),checkMarker,defaultMarker};
            if(expectedAdded.Any(x=>!report.Source.CoverageLimits.Contains(x,StringComparer.Ordinal)||report.Target.CoverageLimits.Contains(x,StringComparer.Ordinal)))return null;
            if(!new[]{CheckEnvironmentEvidence,ViewEnvironmentEvidence,UniqueEnvironmentEvidence,DefaultEnvironmentEvidence}.All(e=>report.Source.CoverageLimits.Contains(e,StringComparer.Ordinal)&&report.Target.CoverageLimits.Contains(e,StringComparer.Ordinal)))return null;
            var expectedTypes=b[TypeNamespaceKey.Id] with{Definition=ModelJson.Serialize(new TypeNamespaceDef(OrderNamespace(targetNames.Names.Add(rowType).Add(arrayType))))};
            var expectedRelations=b[RelationNamespaceKey.Id] with{Definition=ModelJson.Serialize(new RelationNamespaceDef(true,OrderRelationNamespace(targetRelations.Names.Add(tableRel).Add(sequenceRel))))};
            var expected=CatalogSnapshot.Create(Engine.PostgreSql,b.Values.Where(x=>x.Id!=expectedTypes.Id&&x.Id!=expectedRelations.Id).Concat(selected).Append(expectedTypes).Append(expectedRelations),
                report.Target.CoverageLimits.Where(x=>x!=EmptySchemaEvidence(schema.Id)).Concat(expectedAdded));
            var digest=ModelJson.Hash(ModelJson.Serialize(new{Version=1,Scope=parameterized?"pg_parameterized_compound_identity_closed_review":"pg_compound_identity_closed_review",report.SourceEndpoint,report.TargetEndpoint,report.SourceFingerprint,report.TargetFingerprint,source,target,draft,Expected=expected.Fingerprint}));
            return new(source,target,draft,report.SourceFingerprint,report.TargetFingerprint,report.SourceEndpoint,report.TargetEndpoint,expected,digest);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or FormatException){return null;}
    }

    internal static async Task<CompoundCreateReview?> CaptureClosedCompoundCreateReview(ComparisonReport report,Endpoint source,Endpoint target,ObjectKey table,CancellationToken token)
    {
        if(CompoundIdentityCreateNativeGatePassed)return null; // closed review only
        try
        {
            await using var a=new NpgsqlConnection(SecretConnection(source));await a.OpenAsync(token);await using var at=await a.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            await using var b=new NpgsqlConnection(SecretConnection(target));await b.OpenAsync(token);await using var bt=await b.BeginTransactionAsync(IsolationLevel.RepeatableRead,token);
            foreach(var (db,tx) in new[]{(a,at),(b,bt)})await using(var q=new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path TO pg_catalog; SET LOCAL standard_conforming_strings=on;",db,tx))await q.ExecuteNonQueryAsync(token);
            if((await CatalogInTransaction(a,at,token)).Fingerprint!=report.SourceFingerprint||(await CatalogInTransaction(b,bt,token)).Fingerprint!=report.TargetFingerprint)return null;
            var scope=await ReadCompoundIdentityScope(a,at,table,token);
            if(ParameterizedCompoundIdentityReaderQualified&&(scope is null||!IsVerifiedWebCompoundVariant(scope)))
                scope=await ReadParameterizedCompoundIdentityScope(a,at,table,token);
            if(scope is null)return null;
            var absent=await ReadIdentityAbsent(b,bt,table,scope.Identity.Sequence,token);
            var review=scope.Parameterized?BindParameterizedCompoundCreateReview(report,scope,absent):BindCompoundCreateReview(report,scope,absent);
            await at.CommitAsync(token);await bt.CommitAsync(token);return review;
        }
        catch(PostgresException){return null;}
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
    }
}
