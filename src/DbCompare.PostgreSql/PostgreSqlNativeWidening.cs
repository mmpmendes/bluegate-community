using System.Globalization;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

// F1-03 native scalar widening descriptor, deliberately not an executor.
// PostgreSQL 17.12 is the independently bounded lab version; this pure rule
// only establishes value-domain containment and typed catalogue representation.
internal static class PostgreSqlNativeWidening
{
    internal enum Kind { VarChar, Numeric, Time, Timestamp, TimestampTz, SmallInt, Int, BigInt }
    internal enum PhysicalExpectation { SameRepresentationTrialRequired, RewriteMayBeRequired, IntegerRewriteRequired }

    // Capture pg_type and format_type from the same catalogue query, not
    // supplied DDL strings. EffectiveCollation is the column's attcollation
    // resolved in the same snapshot, including current database locale.
    internal sealed record EffectiveCollation(uint Oid,string Schema,string Name,string Provider,int Encoding,bool Deterministic,
        string? Locale,string? Collate,string? CType,string? IcuRules,string? CatalogVersion,string? ActualVersion,
        string DatabaseEncoding,string DatabaseProvider,string DatabaseCollate,string DatabaseCType,string? DatabaseLocale,
        string? DatabaseIcuRules,string? DatabaseCatalogVersion,string? DatabaseActualVersion);
    internal sealed record NativeType(uint Oid,string Schema,string Name,int Typmod,string FormatType,short Length,bool ByValue,string Storage,
        uint TypeCollationOid, uint AttributeCollationOid,EffectiveCollation? Collation);
    internal sealed record TypeShape(Kind Kind,uint Oid,int Typmod,string CanonicalType,int? Length=null,int? Precision=null,int? Scale=null);
    internal sealed record Observation(ObjectKey Column,NativeType Native,int Position,bool Nullable,
        string AttributeStorage,string Compression,int StatisticsTarget,string? AttributeOptions,
        bool Local,int InheritanceCount,bool HasDefault,bool HasMissingValue,bool Generated,bool Identity,bool OwnedSequence,
        int ServerVersionNumber,ulong SystemIdentifier,uint DatabaseOid,uint NamespaceOid,uint RelationOid,uint RelationFileNode,
        ulong AttributeVersion,string NativeEvidenceSha256);
    internal sealed record Rule(ObjectKey Column,TypeShape OldType,TypeShape NewType,PhysicalExpectation Physical,
        string SourceNativeSha256,string TargetNativeSha256,string Digest)
    {
        internal bool CanApply=>false;
        internal bool PreservesFiniteValueDomain=>true;
        // Requires actual native cast, semantic values, complete raw catalogue,
        // dependencies, permissions, locks, rollback & fresh observation.
        internal bool RequiresNativeTrial=>true;
    }
    private static bool Hash(string? h)=>h is {Length:64}&&h.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
    private static bool Text(string? s)=>s is {Length:>0 and <=4096}&&!s.Any(char.IsControl);
    private static bool OptionalText(string? s)=>s is null||Text(s);
    private static string N(int n)=>n.ToString(CultureInfo.InvariantCulture);
    private static string Digest(object x)=>ModelJson.Hash(ModelJson.Serialize(x));

    private static bool ValidCollation(EffectiveCollation? c,uint attOid)
    {
        if(c is null||c.Oid!=attOid||c.Oid==0||!Text(c.Schema)||!Text(c.Name)||!c.Deterministic||
            c.Provider is not ("d" or "c" or "i" or "b")||c.Encoding is <-1 or >100||!Text(c.DatabaseEncoding)||
            c.DatabaseProvider is not ("c" or "i" or "b")||!Text(c.DatabaseCollate)||!Text(c.DatabaseCType)||
            !OptionalText(c.Locale)||!OptionalText(c.Collate)||!OptionalText(c.CType)||!OptionalText(c.IcuRules)||
            !OptionalText(c.CatalogVersion)||!OptionalText(c.ActualVersion)||!OptionalText(c.DatabaseLocale)||
            !OptionalText(c.DatabaseIcuRules)||!OptionalText(c.DatabaseCatalogVersion)||!OptionalText(c.DatabaseActualVersion)||
            c.CatalogVersion!=c.ActualVersion||c.DatabaseCatalogVersion!=c.DatabaseActualVersion)return false;
        // The first descriptor admits exact built-in default collation only.
        // A user-defined collation requires separate provider-dependent proof,
        // including its actual version and encoding; never infer from its name.
        return c.Oid==100&&c.Schema=="pg_catalog"&&c.Name=="default"&&c.Provider=="d"&&c.Encoding==-1&&
            c.Locale is null&&c.Collate is null&&c.CType is null&&c.IcuRules is null&&c.CatalogVersion is null&&
            c.DatabaseProvider=="c"&&c.DatabaseLocale is null&&c.DatabaseIcuRules is null;
    }

    internal static TypeShape? Decode(NativeType n)
    {
        if(n is null||n.Schema!="pg_catalog")return null;
        var shape=n.Oid switch
        {
            1043 when n.Name=="varchar"&&n.Length==-1&&!n.ByValue&&n.Storage=="x"&&n.TypeCollationOid==100&&
                n.Typmod is >=5 and <=10485764&&ValidCollation(n.Collation,n.AttributeCollationOid)
                =>new TypeShape(Kind.VarChar,n.Oid,n.Typmod,"character varying("+N(n.Typmod-4)+")",Length:n.Typmod-4),
            1700 when n.Name=="numeric"&&n.Length==-1&&!n.ByValue&&n.Storage=="m"=>Numeric(n),
            1083 when n.Name=="time"&&n.Length==8&&n.ByValue&&n.Storage=="p"=>Temporal(n,Kind.Time,"time","without time zone"),
            1114 when n.Name=="timestamp"&&n.Length==8&&n.ByValue&&n.Storage=="p"=>Temporal(n,Kind.Timestamp,"timestamp","without time zone"),
            1184 when n.Name=="timestamptz"&&n.Length==8&&n.ByValue&&n.Storage=="p"=>Temporal(n,Kind.TimestampTz,"timestamp","with time zone"),
            21 when n.Name=="int2"&&n.Length==2&&n.ByValue&&n.Storage=="p"&&n.Typmod==-1=>new TypeShape(Kind.SmallInt,n.Oid,-1,"smallint"),
            23 when n.Name=="int4"&&n.Length==4&&n.ByValue&&n.Storage=="p"&&n.Typmod==-1=>new TypeShape(Kind.Int,n.Oid,-1,"integer"),
            20 when n.Name=="int8"&&n.Length==8&&n.ByValue&&n.Storage=="p"&&n.Typmod==-1=>new TypeShape(Kind.BigInt,n.Oid,-1,"bigint"),
            _=>null
        };
        if(shape is null||shape.CanonicalType!=n.FormatType||shape.Kind!=Kind.VarChar&&
            (n.TypeCollationOid!=0||n.AttributeCollationOid!=0||n.Collation is not null))return null;
        return shape;
    }
    private static TypeShape? Numeric(NativeType n)
    {
        if(n.Typmod<4)return null;
        var packed=n.Typmod-4;
        // PostgreSQL 17 numeric.c encodes precision in high 16 bits and signed
        // scale in low 11 bits. Refuse noncanonical/reserved middle bits.
        var precision=(packed>>16)&65535;
        var scale=(packed&2047);if((scale&1024)!=0)scale-=2048;
        if(precision is <1 or >1000||scale is <-1000 or >1000||
            packed!=((precision<<16)|(scale&2047)))return null;
        return new(Kind.Numeric,n.Oid,n.Typmod,"numeric("+N(precision)+","+N(scale)+")",Precision:precision,Scale:scale);
    }
    private static TypeShape? Temporal(NativeType n,Kind kind,string name,string suffix)=>
        n.Typmod is >=0 and <=6?new(kind,n.Oid,n.Typmod,name+"("+N(n.Typmod)+") "+suffix,Scale:n.Typmod):null;

    private static bool ValidObservation(Observation o)
        =>o is not null&&o.Native is not null&&o.Column is {Kind:ObjectKind.Column,Parent:not null}&&
            Text(o.Column.Schema)&&Text(o.Column.Parent)&&Text(o.Column.Name)&&o.Position>0&&o.Position<=1600&&
            o.AttributeStorage==o.Native.Storage&&o.Compression==""&&o.StatisticsTarget==-1&&o.AttributeOptions is null&&
            o.Local&&o.InheritanceCount==0&&!o.HasDefault&&!o.HasMissingValue&&!o.Generated&&!o.Identity&&!o.OwnedSequence&&
            o.ServerVersionNumber==170012&&o.SystemIdentifier>0&&o.DatabaseOid>0&&o.NamespaceOid>0&&o.RelationOid>0&&
            o.RelationFileNode>0&&o.AttributeVersion>0&&Hash(o.NativeEvidenceSha256);

    // source is desired larger type, target is existing narrower type. This
    // rejects any simultaneous nullability, ordinal, storage-policy, or
    // collation alteration. No raw SQL/cast text is accepted or emitted.
    internal static Rule? Describe(Observation source,Observation target)
    {
        if(!ValidObservation(source)||!ValidObservation(target)||source.Column!=target.Column||source.Position!=target.Position||
            source.Nullable!=target.Nullable||(source.SystemIdentifier,source.DatabaseOid)==(target.SystemIdentifier,target.DatabaseOid)||
            Decode(source.Native) is not {} newer||Decode(target.Native) is not {} older)return null;
        PhysicalExpectation physical;
        if(older.Kind==Kind.VarChar&&newer.Kind==Kind.VarChar&&newer.Length>older.Length&&
            source.Native.Collation==target.Native.Collation)
            physical=PhysicalExpectation.SameRepresentationTrialRequired;
        else if(older.Kind==Kind.Numeric&&newer.Kind==Kind.Numeric&&older!=newer&&
            newer.Scale>=older.Scale&&newer.Precision-newer.Scale>=older.Precision-older.Scale)
            // Numerical containment, but scale growth may change representation.
            physical=newer.Scale==older.Scale?PhysicalExpectation.SameRepresentationTrialRequired:PhysicalExpectation.RewriteMayBeRequired;
        else if(older.Kind==newer.Kind&&older.Kind is (Kind.Time or Kind.Timestamp or Kind.TimestampTz)&&newer.Scale>older.Scale)
            physical=PhysicalExpectation.SameRepresentationTrialRequired;
        else if((older.Kind,newer.Kind) is (Kind.SmallInt,Kind.Int) or (Kind.SmallInt,Kind.BigInt) or (Kind.Int,Kind.BigInt))
            physical=PhysicalExpectation.IntegerRewriteRequired;
        else return null;
        return new(source.Column,older,newer,physical,source.NativeEvidenceSha256,target.NativeEvidenceSha256,
            Digest(new{Scope="pg_native_scalar_widening_descriptor_v1",Source=source,Target=target,Old=older,New=newer,Physical=physical}));
    }
}
