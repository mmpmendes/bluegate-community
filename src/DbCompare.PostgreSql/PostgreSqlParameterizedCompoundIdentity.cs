using System.Globalization;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Independently bounded new native parameterized creation. Historical
    // integer fixtures and Web admission remain separate and unchanged.
    public static bool ParameterizedCompoundIdentityReaderQualified=>true;
    public static bool ParameterizedCompoundIdentityWriterQualified=>true;

    internal static OrdinaryTableSpec? ParameterizedCompoundIdentitySpec(CompoundIdentityScope scope)
    {
        if(!scope.Parameterized||!ValidIdentityDatabase(scope.Environment.Database)||scope.Environment.NamespaceOid<=0||
            scope.Identity is not {} o||o.CompleteScopeObserved!=true||o.ServerVersionNumber!=170012||o.AttributeNumber!=1||o.AttributeVersion==0||
            o.TableOid<=0||o.SequenceOid<=0||o.TableOid==o.SequenceOid||string.IsNullOrWhiteSpace(o.TableOwner)||o.TableOwner!=scope.Environment.Owner||
            o.SequenceOwner!=scope.Environment.Owner||scope.DefaultOid<=0||scope.CheckOid<=0||scope.RowTypeOid<=0||scope.ArrayTypeOid<=0||
            scope.RowTypeOid==scope.ArrayTypeOid||scope.ValueVersion==0||scope.ArrayName!="_"+o.Table.Name||scope.ArrayName==o.Sequence.Name||
            !ValidIdentityName(scope.ArrayName)||!ValidCompoundGraph(scope.Graph)||
            scope.Graph.Split(';').Distinct(StringComparer.Ordinal).Count()!=scope.Graph.Split(';').Length||
            !(o.Mode=="a"&&scope.DefaultLiteral==7&&scope.CheckMinimum==0||o.Mode=="d"&&scope.DefaultLiteral==5&&scope.CheckMinimum==2))return null;
        var type=scope.IdentityType switch{"smallint"=>OrdinaryIntegerType.SmallInt,"integer"=>OrdinaryIntegerType.Int,"bigint"=>OrdinaryIntegerType.BigInt,_=>(OrdinaryIntegerType?)null};
        if(type is null)return null;
        try
        {
            // Only these independently observed typed columns, default and
            // check participate. The owned sequence stays an atomic native
            // component, not an invented neutral key/index.
            return OrdinaryTableContract.Validate(new(Engine.PostgreSql,o.Table,
                [new(o.Column,1,type.Value,false,new(o.Mode=="a"?OrdinaryIdentityMode.PostgreSqlAlways:OrdinaryIdentityMode.PostgreSqlByDefault,
                    o.Start,o.Increment,o.Min,o.Max,o.Cache,o.Cycle,o.Sequence)),
                 new(scope.Value,2,OrdinaryIntegerType.Int,false,Default:new(null,scope.DefaultLiteral))],
                [],[],[new(scope.Check,scope.Value.Id,OrdinaryIntegerComparison.GreaterOrEqual,scope.CheckMinimum)]));
        }
        catch(PlanBlockedException){return null;}
    }
    internal static bool ValidParameterizedCompoundIdentityScope(CompoundIdentityScope scope)=>ParameterizedCompoundIdentitySpec(scope) is not null;

    internal static CompoundIdentityDraft? PrepareParameterizedCompoundIdentityDraft(CompoundIdentityScope scope,IdentityAbsent target)
    {
        var spec=ParameterizedCompoundIdentitySpec(scope);
        if(spec is null||scope.Environment.Owner!=target.Environment.Owner||target.Environment.NamespaceOid<=0||
            !DistinctIdentityDatabases(scope.Environment.Database,target.Environment.Database)||
            scope.Identity.Table!=target.Table||scope.Identity.Sequence!=target.Sequence||scope.ArrayName!=target.ArrayName)return null;
        var identity=spec.Columns[0];var value=spec.Columns[1];var config=identity.Identity!;var ck=spec.Checks.Single();
        string N(long n)=>n.ToString(CultureInfo.InvariantCulture);
        var type=identity.Type switch{OrdinaryIntegerType.SmallInt=>"smallint",OrdinaryIntegerType.Int=>"integer",OrdinaryIntegerType.BigInt=>"bigint",_=>throw new InvalidOperationException()};
        var sql="CREATE TABLE "+Name(spec.Table)+" ("+Q(identity.Key.Name)+" "+type+" GENERATED "+
            (config.Mode==OrdinaryIdentityMode.PostgreSqlAlways?"ALWAYS":"BY DEFAULT")+" AS IDENTITY (SEQUENCE NAME "+Name(config.Sequence!)+
            " START WITH "+N(config.Start)+" INCREMENT BY "+N(config.Increment)+" MINVALUE "+N(config.Min!.Value)+
            " MAXVALUE "+N(config.Max!.Value)+" CACHE "+N(config.Cache!.Value)+(config.Cycle?" CYCLE":" NO CYCLE")+
            "), "+Q(value.Key.Name)+" integer NOT NULL DEFAULT "+N(value.Default!.Value)+", CONSTRAINT "+Q(ck.Key.Name)+
            " CHECK ("+Q(value.Key.Name)+">="+N(ck.Value)+"));";
        return new(sql,spec.Table,identity.Key,value.Key,config.Sequence!,ck.Key,scope.Environment.Owner,scope.Graph,OrdinaryTableContract.Digest(spec));
    }
}
