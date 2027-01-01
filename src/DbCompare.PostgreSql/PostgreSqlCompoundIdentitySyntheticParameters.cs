using System.Globalization;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Pure synthetic model. It is not a native observation, a product review,
    // a plan, or an execution capability. In particular the real catalog query
    // historical route remains restricted to its previously proven constants. The independently parameterized native path uses its own typed observer and gates.
    internal sealed record SyntheticCompoundParameters(string IdentityMode,long Start,long Increment,long Min,long Max,long Cache,bool Cycle,
        int DefaultValue,int CheckMinimum);
    internal sealed record SyntheticCompoundParameterReview(SyntheticCompoundParameters Parameters,string CommentedSql,string Digest,
        string SourceFingerprint,string TargetFingerprint);

    internal static SyntheticCompoundParameterReview? ReviewSyntheticCompoundParameters(
        CompoundIdentityScope scope,IdentityAbsent target,SyntheticCompoundParameters requested,SyntheticCompoundParameters observed,
        CatalogSnapshot sourceCatalog,CatalogSnapshot targetCatalog,EndpointIdentity sourceEndpoint,EndpointIdentity targetEndpoint)
    {
        static bool Safe(string name)=>ValidIdentityName(name)&&!name.Any(c=>char.IsControl(c)||c is '\u2028' or '\u2029');
        static string N(long x)=>x.ToString(CultureInfo.InvariantCulture);
        try
        {
        var o=scope.Identity;
        if(CompoundIdentityCreateNativeGatePassed||sourceCatalog.Engine!=Engine.PostgreSql||targetCatalog.Engine!=Engine.PostgreSql||
            sourceEndpoint==targetEndpoint||sourceEndpoint.Database!=scope.Environment.Database.Name||targetEndpoint.Database!=target.Environment.Database.Name||!DistinctIdentityDatabases(scope.Environment.Database,target.Environment.Database)||
            scope.Environment.Owner!=target.Environment.Owner||scope.Identity.TableOwner!=scope.Environment.Owner||
            scope.Identity.SequenceOwner!=scope.Environment.Owner||scope.Identity.Table!=target.Table||scope.Identity.Sequence!=target.Sequence||
            scope.ArrayName!=target.ArrayName||scope.ArrayName!="_"+o.Table.Name||scope.ValueVersion==0||
            scope.DefaultOid<=0||scope.CheckOid<=0||scope.RowTypeOid<=0||scope.ArrayTypeOid<=0||scope.RowTypeOid==scope.ArrayTypeOid||
            !ValidCompoundGraph(scope.Graph)||requested!=observed||o.CompleteScopeObserved!=true||o.ServerVersionNumber!=170012||o.AttributeVersion==0||
            o.Table.Kind!=ObjectKind.Table||o.Table.Parent is not null||o.Column.Kind!=ObjectKind.Column||o.Column.Parent!=o.Table.Name||o.Column.Schema!=o.Table.Schema||
            o.Sequence.Kind!=ObjectKind.Sequence||o.Sequence.Parent is not null||o.Sequence.Schema!=o.Table.Schema||o.Table.Name==o.Sequence.Name||
            scope.Value.Kind!=ObjectKind.Column||scope.Value.Parent!=o.Table.Name||scope.Value.Schema!=o.Table.Schema||scope.Value.Name==o.Column.Name||
            scope.Check.Kind!=ObjectKind.Constraint||scope.Check.Parent!=o.Table.Name||scope.Check.Schema!=o.Table.Schema||
            !new[]{o.Table.Schema,o.Table.Name,o.Column.Name,o.Sequence.Name,scope.Value.Name,scope.Check.Name,scope.ArrayName}.All(Safe)||
            o.TableOid<=0||o.SequenceOid<=0||o.TableOid==o.SequenceOid||o.AttributeNumber!=1||
            requested.IdentityMode is not ("a" or "d")||requested.IdentityMode!=o.Mode||requested.Start!=o.Start||requested.Increment!=o.Increment||
            requested.Min!=o.Min||requested.Max!=o.Max||requested.Cache!=o.Cache||requested.Cycle!=o.Cycle||
            requested.Min<int.MinValue||requested.Max>int.MaxValue||requested.Min>=requested.Max||
            requested.Start<requested.Min||requested.Start>requested.Max||requested.Increment is < int.MinValue or > int.MaxValue or 0||
            requested.Cache is <1 or >int.MaxValue||requested.DefaultValue<0||requested.CheckMinimum<0)return null;
        // Compare both independently supplied typed parameter records with the
        // actual synthetic catalog objects and their specific proof markers.
        var schemaKey=new ObjectKey(ObjectKind.Schema,o.Table.Schema,o.Table.Schema);
        var sourceSchema=sourceCatalog.Objects.SingleOrDefault(x=>x.Id==schemaKey.Id);
        var targetSchema=targetCatalog.Objects.SingleOrDefault(x=>x.Id==schemaKey.Id);
        var table=sourceCatalog.Objects.SingleOrDefault(x=>x.Id==o.Table.Id);
        var id=sourceCatalog.Objects.SingleOrDefault(x=>x.Id==o.Column.Id);
        var value=sourceCatalog.Objects.SingleOrDefault(x=>x.Id==scope.Value.Id);
        var sequence=sourceCatalog.Objects.SingleOrDefault(x=>x.Id==o.Sequence.Id);
        var check=sourceCatalog.Objects.SingleOrDefault(x=>x.Id==scope.Check.Id);
        if(sourceSchema is null||targetSchema is null||!sourceSchema.Supported||!targetSchema.Supported||sourceSchema.Definition!=targetSchema.Definition||
            table is null||!table.Supported||!table.Dependencies.SequenceEqual([schemaKey.Id])||
            Parse<TableDef>(table.Definition)!=new TableDef("r","p",false,false,false,null,null,null,"heap",null,"d",false)||
            id is null||value is null||sequence is null||check is null||!value.Supported||!check.Supported||
            !sequence.Dependencies.SequenceEqual([schemaKey.Id])||
            targetCatalog.Objects.Any(x=>x.Id==o.Table.Id||x.Id==o.Column.Id||x.Id==scope.Value.Id||x.Id==o.Sequence.Id||x.Id==scope.Check.Id)||
            Parse<ColumnDef>(id.Definition)!=new ColumnDef(1,"integer","pg_catalog",true,null,o.Mode,"",null,null,false,"p","p","",-1,null,true,0)||
            Parse<ColumnDef>(value.Definition)!=new ColumnDef(2,"integer","pg_catalog",true,N(requested.DefaultValue),"","",null,null,false,"p","p","",-1,null,true,0)||
            Parse<SequenceDef>(sequence.Definition)!=new SequenceDef("integer",requested.Start,requested.Increment,requested.Min,requested.Max,requested.Cache,requested.Cycle,true)||
            !id.Dependencies.SequenceEqual([o.Table.Id])||!value.Dependencies.SequenceEqual([o.Table.Id])||
            !check.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals([o.Table.Id,scope.Value.Id])||check.Dependencies.Length!=2)return null;
        var checkDef=Parse<ConstraintDef>(check.Definition);
        var proofs=sourceCatalog.CoverageLimits.Where(x=>x.StartsWith(CheckProofPrefix,StringComparison.Ordinal))
            .Select(x=>Parse<CheckProof>(x[CheckProofPrefix.Length..])).Where(x=>x.Id==scope.Check.Id).ToArray();
        if(proofs is not [var proof]||proof.Column!=scope.Value.Name||proof.Literal!=requested.CheckMinimum||proof.Operator is not null||
            proof.LiteralSql is not null||proof.UpperInclusive is not null||checkDef.Type!="c"||!checkDef.Valid||checkDef.RiTriggers is not null||
            CheckEvidence(scope.Check,proof.Column,proof.CanonicalColumn,proof.CanonicalColumn+" >= "+N(requested.CheckMinimum),checkDef.Sql) is not { } marker||
            !sourceCatalog.CoverageLimits.Contains(marker,StringComparer.Ordinal)||DefaultEvidence(scope.Value,N(requested.DefaultValue)) is not { } defaultMarker||
            !sourceCatalog.CoverageLimits.Contains(defaultMarker,StringComparer.Ordinal))return null;
        var mode=requested.IdentityMode=="a"?"ALWAYS":"BY DEFAULT";
        var sql="CREATE TABLE "+Name(o.Table)+" ("+Q(o.Column.Name)+" integer GENERATED "+mode+
            " AS IDENTITY (SEQUENCE NAME "+Name(o.Sequence)+" START WITH "+N(requested.Start)+" INCREMENT BY "+N(requested.Increment)+
            " MINVALUE "+N(requested.Min)+" MAXVALUE "+N(requested.Max)+" CACHE "+N(requested.Cache)+(requested.Cycle?" CYCLE":" NO CYCLE")+
            "), "+Q(scope.Value.Name)+" integer NOT NULL DEFAULT "+N(requested.DefaultValue)+", CONSTRAINT "+Q(scope.Check.Name)+
            " CHECK ("+Q(scope.Value.Name)+">="+N(requested.CheckMinimum)+"));";
        // Treat identity mode as part of semantics: ALWAYS rejects explicit
        // values unless overridden; BY DEFAULT permits them. No allocator live
        // state, engine behavior, or CHECK success is inferred by this model.
        var text="-- Synthetic offline review; never execute.\n-- "+sql+"\n";
        var digest=ModelJson.Hash(ModelJson.Serialize(new{Version=1,Kind="pg_compound_parameters_synthetic",sourceEndpoint,targetEndpoint,
            SourceFingerprint=sourceCatalog.Fingerprint,TargetFingerprint=targetCatalog.Fingerprint,scope,TargetEvidence=target,requested,observed,TextHash=ModelJson.Hash(text)}));
        return new(requested,text,digest,sourceCatalog.Fingerprint,targetCatalog.Fingerprint);
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException or FormatException or KeyNotFoundException){return null;}
    }
}
