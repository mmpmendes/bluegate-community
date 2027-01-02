using System.Collections.Immutable;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

// Bridge between independently validated PostgreSQL native descriptions and
// common scalar shapes/value witnesses. Native collation/physical/dependency/
// permission evidence remains in provider contracts; the common type does
// not replace it. No SQL or execution admission.
internal static class PostgreSqlNativeScalarLink
{
    internal sealed record WideningLink(PostgreSqlNativeWidening.Rule Native,NativeScalarColumn Old,NativeScalarColumn Desired,string Digest)
    {internal bool CanApply=>false;}
    internal sealed record NullabilityLink(PostgreSqlNativeNullability.Rule Native,NativeScalarColumn Old,NativeScalarColumn Desired,string Digest)
    {internal bool CanApply=>false;}
    internal sealed record ValueLink(string RuleDigest,NativeScalarRowWitness Before,NativeScalarRowWitness After,string Digest)
    {internal bool CanApply=>false;}
    private static string H(object x)=>ModelJson.Hash(ModelJson.Serialize(x));

    // The default collation common projection intentionally carries only
    // the common shape fields. Native descriptors still compare the complete
    // database provider/encoding/CType/version and raw row witness.
    private static NativeScalarCollation Collation(string schema,string name,string provider,string locale,string? version,bool deterministic)
        =>new(schema,name,provider,locale,version,deterministic);

    internal static NativeScalarSpec? Type(PostgreSqlNativeWidening.NativeType n)
    {
        try
        {
            if(PostgreSqlNativeWidening.Decode(n) is not {} s||n.Collation is {} native&&native.DatabaseEncoding!="UTF8")return null;
            var col=n.Collation is {} c?Collation(c.Schema,c.Name,c.Provider,c.DatabaseCollate,c.DatabaseCatalogVersion,c.Deterministic):null;
            var kind=s.Kind switch
            {
                PostgreSqlNativeWidening.Kind.VarChar=>NativeScalarKind.VarChar,PostgreSqlNativeWidening.Kind.Numeric=>NativeScalarKind.Numeric,
                PostgreSqlNativeWidening.Kind.Time=>NativeScalarKind.Time,PostgreSqlNativeWidening.Kind.Timestamp=>NativeScalarKind.Timestamp,
                PostgreSqlNativeWidening.Kind.TimestampTz=>NativeScalarKind.TimestampTz,PostgreSqlNativeWidening.Kind.SmallInt=>NativeScalarKind.SmallInt,
                PostgreSqlNativeWidening.Kind.Int=>NativeScalarKind.Int,PostgreSqlNativeWidening.Kind.BigInt=>NativeScalarKind.BigInt,
                _=>throw new ArgumentException("Unsupported native scalar.")
            };
            return NativeScalarContract.Validate(new(Engine.PostgreSql,kind,s.Length,false,s.Precision,s.Scale,col));
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or NullReferenceException){return null;}
    }
    internal static NativeScalarSpec? Type(PostgreSqlNativeNullability.NativeType n)
    {
        try
        {
            if(PostgreSqlNativeNullability.Decode(n) is not {} s||n.Collation is {} native&&native.DatabaseEncoding!="UTF8")return null;
            var col=n.Collation is {} c?Collation(c.Schema,c.Name,c.Provider,c.DatabaseCollate,c.DatabaseVersion,c.Deterministic):null;
            var kind=s.Kind switch
            {
                PostgreSqlNativeNullability.Kind.SmallInt=>NativeScalarKind.SmallInt,PostgreSqlNativeNullability.Kind.Int=>NativeScalarKind.Int,
                PostgreSqlNativeNullability.Kind.BigInt=>NativeScalarKind.BigInt,PostgreSqlNativeNullability.Kind.Boolean=>NativeScalarKind.Boolean,
                PostgreSqlNativeNullability.Kind.Uuid=>NativeScalarKind.Uuid,PostgreSqlNativeNullability.Kind.Text=>NativeScalarKind.Text,
                PostgreSqlNativeNullability.Kind.VarChar=>NativeScalarKind.VarChar,PostgreSqlNativeNullability.Kind.Char=>NativeScalarKind.Char,
                _=>throw new ArgumentException("Unsupported native scalar.")
            };
            return NativeScalarContract.Validate(new(Engine.PostgreSql,kind,s.Length,s.Unbounded,Collation:col));
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or NullReferenceException){return null;}
    }
    internal static WideningLink? Describe(PostgreSqlNativeWidening.Observation source,PostgreSqlNativeWidening.Observation target)
    {
        try
        {
            if(PostgreSqlNativeWidening.Describe(source,target) is not {} rule||Type(source.Native) is not {} desired||
                Type(target.Native) is not {} old||!NativeScalarContract.IsWidening(old,desired))return null;
            var a=NativeScalarContract.ValidateColumn(new(target.Column,target.Position,old,target.Nullable,target.NativeEvidenceSha256));
            var b=NativeScalarContract.ValidateColumn(new(source.Column,source.Position,desired,source.Nullable,source.NativeEvidenceSha256));
            return new(rule,a,b,H(new{Scope="pg_native_common_widening_link_v1",Rule=rule.Digest,Old=a,Desired=b}));
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or NullReferenceException){return null;}
    }
    internal static NullabilityLink? Describe(PostgreSqlNativeNullability.Observation source,PostgreSqlNativeNullability.Observation target,
        PostgreSqlNativeNullability.Privileges permissions,PostgreSqlNativeNullability.Rows rows)
    {
        try
        {
            if(PostgreSqlNativeNullability.Describe(source,target,permissions,rows) is not {} rule||Type(source.Type) is not {} desired||
                Type(target.Type) is not {} old||desired!=old||source.Nullable==target.Nullable)return null;
            var a=NativeScalarContract.ValidateColumn(new(target.Column,target.Position,old,target.Nullable,target.ColumnShapeExceptNullabilitySha256));
            var b=NativeScalarContract.ValidateColumn(new(source.Column,source.Position,desired,source.Nullable,source.ColumnShapeExceptNullabilitySha256));
            return new(rule,a,b,H(new{Scope="pg_native_common_nullability_link_v1",Rule=rule.Digest,Old=a,Desired=b}));
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or NullReferenceException){return null;}
    }

    // Complete independently captured provider values only. Capture is
    // bounded and preserves duplicate/NULL tuples. It supports common finite
    // numeric/temporal value tokens, not every possible native representation
    // (e.g. PG infinity/NaN/BC/24:00). Unsupported values fail closed. This
    // cannot be used to certify the native proof that acquired the rows.
    private static ValueLink? Match(string ruleDigest,NativeScalarColumn old,NativeScalarColumn desired,
        IEnumerable<NativeScalarValue> before,IEnumerable<NativeScalarValue> after)
    {
        try
        {
            if(before is null||after is null||!NativeScalarContract.IsDigest(ruleDigest))return null;
            var a=NativeScalarWitness.Capture([old],before.Select(x=>ImmutableArray.Create(x)));
            var b=NativeScalarWitness.Capture([desired],after.Select(x=>ImmutableArray.Create(x)));
            return NativeScalarWitness.SameValues(a,b)?new(ruleDigest,a,b,H(new{Scope="pg_native_common_value_link_v1",ruleDigest,Before=a,After=b})):null;
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or InvalidOperationException or NullReferenceException){return null;}
    }
    internal static ValueLink? MatchValues(WideningLink link,IEnumerable<NativeScalarValue> before,IEnumerable<NativeScalarValue> after)
        =>link is not null&&link.Digest==H(new{Scope="pg_native_common_widening_link_v1",Rule=link.Native.Digest,link.Old,link.Desired})?
            Match(link.Digest,link.Old,link.Desired,before,after):null;
    internal static ValueLink? MatchDirectValues(NullabilityLink link,IEnumerable<NativeScalarValue> before,IEnumerable<NativeScalarValue> after)
    {
        if(link is null||link.Native.Operation==PostgreSqlNativeNullability.Operation.RequiresSeparateFill||
            link.Digest!=H(new{Scope="pg_native_common_nullability_link_v1",Rule=link.Native.Digest,link.Old,link.Desired}))return null;
        var evidence=Match(link.Digest,link.Old,link.Desired,before,after);
        // The native direct descriptor has an independent exact count. Do
        // not accept two equal *partial* enumerations in its place.
        return evidence is not null&&evidence.Before.RowCount==link.Native.BeforeRows.Count?evidence:null;
    }
}
