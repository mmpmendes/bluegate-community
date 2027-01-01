using System.Collections.Immutable;
using System.Text;

namespace DbCompare.Core;

// Closed structural vocabulary for ordinary integer-table composition.
// The provider must independently prove native type, identity options,
// expressions, namespace completeness, backing objects and all dependencies.
// Neither a validated specification nor its hash authorizes SQL or Apply.
public enum OrdinaryIntegerType { TinyInt, SmallInt, Int, BigInt }
public enum OrdinaryIdentityMode { SqlServer, PostgreSqlAlways, PostgreSqlByDefault }
public enum OrdinaryIntegerComparison { Equal, NotEqual, Less, LessOrEqual, Greater, GreaterOrEqual }

public sealed record OrdinaryTableIdentity(OrdinaryIdentityMode Mode,long Start,long Increment,
    long? Min=null,long? Max=null,long? Cache=null,bool Cycle=false,ObjectKey? Sequence=null);
public sealed record OrdinaryTableDefault(ObjectKey? Key,long Value);
public sealed record OrdinaryTableColumn(ObjectKey Key,int Ordinal,OrdinaryIntegerType Type,bool Nullable,
    OrdinaryTableIdentity? Identity=null,OrdinaryTableDefault? Default=null);
public sealed record OrdinaryTableKey(ObjectKey Key,bool Primary,ImmutableArray<string> ColumnIds,ObjectKey? BackingIndex=null);
public sealed record OrdinaryTableIndex(ObjectKey Key,ImmutableArray<string> ColumnIds,bool Unique=false);
public sealed record OrdinaryTableCheck(ObjectKey Key,string ColumnId,OrdinaryIntegerComparison Operator,long Value);
public sealed record OrdinaryTableSpec(Engine Engine,ObjectKey Table,ImmutableArray<OrdinaryTableColumn> Columns,
    ImmutableArray<OrdinaryTableKey> Keys,ImmutableArray<OrdinaryTableIndex> Indexes,ImmutableArray<OrdinaryTableCheck> Checks)
{
    public bool CanApply=>false;
}

public static class OrdinaryTableContract
{
    private static PlanBlockedException Block(string code,string message)=>new(code,message);
    private static readonly UTF8Encoding StrictUtf8=new(false,true);
    // Separate concrete integer domains. Not an assertion that every native
    // combination or every future provider supports the entire domain.
    public static (long Min,long Max) TypeRange(Engine engine,OrdinaryIntegerType type)
    {
        if(!Enum.IsDefined(engine))throw Block("ordinary_table_engine","Unknown database engine.");
        return type switch
        {
            OrdinaryIntegerType.TinyInt when engine==Engine.SqlServer=>(byte.MinValue,byte.MaxValue),
            OrdinaryIntegerType.SmallInt=>(short.MinValue,short.MaxValue),
            OrdinaryIntegerType.Int=>(int.MinValue,int.MaxValue),
            OrdinaryIntegerType.BigInt=>(long.MinValue,long.MaxValue),
            _=>throw Block("ordinary_table_type","The integer type is not in the selected engine vocabulary.")
        };
    }
    private static bool Within(Engine engine,OrdinaryIntegerType type,long n)
    {var (min,max)=TypeRange(engine,type);return n>=min&&n<=max;}
    private static bool Name(Engine engine,string? name)
    {
        if(string.IsNullOrWhiteSpace(name)||name.Any(c=>char.IsControl(c)||c is '\u2028' or '\u2029')||
            name.StartsWith("<system-generated:",StringComparison.Ordinal))return false;
        // Reject invalid UTF-16 even for SQL Server: distinct malformed UTF-16
        // IDs can collapse when serialized by the shared UTF-8 hash.
        try{var bytes=StrictUtf8.GetByteCount(name);return engine==Engine.SqlServer?name.Length<=128:bytes<=63;}
        catch(EncoderFallbackException){return false;}
    }
    private static bool Child(Engine engine,ObjectKey? key,ObjectKey table,ObjectKind kind)=>
        key is not null&&key.Kind==kind&&key.Schema==table.Schema&&key.Parent==table.Name&&Name(engine,key.Name);
    private static bool Sibling(Engine engine,ObjectKey? key,ObjectKey table,ObjectKind kind)=>
        key is not null&&key.Kind==kind&&key.Schema==table.Schema&&key.Parent is null&&Name(engine,key.Name);

    // Normalizes only inventory order; declared column ordinals and ordered key
    // columns are semantic, never alphabetized/mended. No expression strings,
    // caller SQL, live sequence counters, unresolved external FK/column refs,
    // sort direction, INCLUDE, filters, non-default index options or clustering.
    public static OrdinaryTableSpec Validate(OrdinaryTableSpec spec)
    {
        if(spec is null||!Enum.IsDefined(spec.Engine))throw Block("ordinary_table_engine","A selected ordinary table engine is required.");
        var engine=spec.Engine;var table=spec.Table;
        if(table is null||table.Kind!=ObjectKind.Table||table.Parent is not null||!Name(engine,table.Schema)||!Name(engine,table.Name))
            throw Block("ordinary_table_identity","Invalid table namespace or identifier.");
        if(spec.Columns.IsDefaultOrEmpty||spec.Columns.Length>1024||spec.Keys.IsDefault||spec.Indexes.IsDefault||spec.Checks.IsDefault||
            spec.Keys.Length>128||spec.Indexes.Length>128||spec.Checks.Length>128||
            spec.Columns.Any(c=>c is null)||spec.Keys.Any(k=>k is null)||spec.Indexes.Any(i=>i is null)||spec.Checks.Any(c=>c is null))
            throw Block("ordinary_table_inventory","The complete bounded typed inventory is required.");
        var comparer=engine==Engine.SqlServer?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal;
        var ids=new HashSet<string>(StringComparer.Ordinal){table.Id,new ObjectKey(ObjectKind.Schema,table.Schema,table.Schema).Id};
        var columnNames=new HashSet<string>(comparer);
        var constraints=new HashSet<string>(comparer);
        if(engine==Engine.SqlServer)constraints.Add(table.Name);
        var relations=new HashSet<string>(comparer);
        if(engine==Engine.PostgreSql)relations.Add(table.Name);
        bool Constraint(ObjectKey? key)=>Child(engine,key,table,ObjectKind.Constraint)&&constraints.Add(key!.Name)&&ids.Add(key.Id);
        bool Index(ObjectKey? key)=>Child(engine,key,table,ObjectKind.Index)&&relations.Add(key!.Name)&&ids.Add(key.Id);
        bool Sequence(ObjectKey? key)=>Sibling(engine,key,table,ObjectKind.Sequence)&&relations.Add(key!.Name)&&ids.Add(key.Id);
        var columns=new Dictionary<string,OrdinaryTableColumn>(StringComparer.Ordinal);
        var ordered=spec.Columns.OrderBy(c=>c.Ordinal).ToImmutableArray();
        int identities=0;
        for(int i=0;i<ordered.Length;i++)
        {
            var c=ordered[i];
            if(c.Ordinal!=i+1||!Child(engine,c.Key,table,ObjectKind.Column)||!columnNames.Add(c.Key.Name)||!ids.Add(c.Key.Id))
                throw Block("ordinary_table_column","Columns must have consecutive declared ordinals and distinct in-table identities.");
            _=TypeRange(engine,c.Type);
            columns.Add(c.Key.Id,c);
            if(c.Identity is {} identity)
            {
                identities++;
                if(c.Nullable||c.Default is not null||identity.Increment==0||!Within(engine,c.Type,identity.Start))
                    throw Block("ordinary_table_allocator","An identity column must be non-null, without another default, with representable start and nonzero increment.");
                if(engine==Engine.SqlServer)
                {
                    if(identities!=1||identity.Mode!=OrdinaryIdentityMode.SqlServer||identity.Min is not null||identity.Max is not null||
                        identity.Cache is not null||identity.Cycle||identity.Sequence is not null||!Within(engine,c.Type,identity.Increment))
                        throw Block("ordinary_table_allocator","SQL Server identity requires one column with representable seed/increment and no sequence options.");
                }
                else
                {
                    if(identity.Mode is not (OrdinaryIdentityMode.PostgreSqlAlways or OrdinaryIdentityMode.PostgreSqlByDefault)||
                        identity.Min is not long min||identity.Max is not long max||identity.Cache is not long cache||cache<=0||
                        !Within(engine,c.Type,min)||!Within(engine,c.Type,max)||min>=max||identity.Start<min||identity.Start>max||
                        !Sequence(identity.Sequence))
                        throw Block("ordinary_table_allocator","PostgreSQL identity requires explicit owned sequence, mode, valid bounds and positive cache.");
                }
            }
            if(c.Default is {} literal)
            {
                if(!Within(engine,c.Type,literal.Value)|| (engine==Engine.SqlServer?!Constraint(literal.Key):literal.Key is not null))
                    throw Block("ordinary_table_default","Literal default does not fit the column or named/inline engine form.");
            }
        }
        bool KeyColumns(ImmutableArray<string> keys)=>!keys.IsDefaultOrEmpty&&keys.Length<=32&&
            keys.All(k=>k is not null&&columns.ContainsKey(k))&&keys.Distinct(StringComparer.Ordinal).Count()==keys.Length;
        if(spec.Keys.Count(k=>k.Primary)>1)throw Block("ordinary_table_key","At most one primary key is allowed.");
        foreach(var k in spec.Keys)
        {
            if(!Constraint(k.Key)||!KeyColumns(k.ColumnIds)||k.Primary&&k.ColumnIds.Any(id=>columns[id].Nullable)||
                engine==Engine.SqlServer&&k.BackingIndex is null||
                k.BackingIndex is {} backing&&(!Index(backing)||backing.Name!=k.Key.Name))
                throw Block("ordinary_table_key","A key requires distinct local columns, legal nullability and consistent backing-index ownership.");
            // On PostgreSQL the backing index is not a separate logical
            // CatalogObject; reserve its physical name even if only key name
            // is provided. Native name/OID evidence is still provider-owned.
            if(engine==Engine.PostgreSql&&k.BackingIndex is null&&!relations.Add(k.Key.Name))
                throw Block("ordinary_table_key","Key-owned index collides in the PostgreSQL relation namespace.");
        }
        foreach(var ix in spec.Indexes)
            if(!Index(ix.Key)||!KeyColumns(ix.ColumnIds))throw Block("ordinary_table_index","Standalone index identities and local ordered columns must be distinct.");
        foreach(var ck in spec.Checks)
            if(!Constraint(ck.Key)||ck.ColumnId is null||!columns.TryGetValue(ck.ColumnId,out var c)||!Enum.IsDefined(ck.Operator)||
                !Within(engine,c.Type,ck.Value))
                throw Block("ordinary_table_check","Check requires a single local integer column and a representable typed comparison operand.");
        // A legal default may violate a legal CHECK when applied in INSERT.
        // Do not silently change that declared SQL behavior; the provider must
        // test omitted/default/constraint semantics and may further limit scope.
        return spec with{Columns=ordered,Keys=spec.Keys.OrderBy(k=>k.Key.Id,StringComparer.Ordinal).ToImmutableArray(),
            Indexes=spec.Indexes.OrderBy(i=>i.Key.Id,StringComparer.Ordinal).ToImmutableArray(),
            Checks=spec.Checks.OrderBy(c=>c.Key.Id,StringComparer.Ordinal).ToImmutableArray()};
    }

    public static string Digest(OrdinaryTableSpec spec)=>ModelJson.Hash(ModelJson.Serialize(new{Scope="ordinary_integer_table_v1",Spec=Validate(spec)}));

    // F1-01 ordinary graph subset. PostgreSQL owned sequences are real catalog
    // objects but are unsupported in that neutral graph; bind their identities
    // separately as atomic table components, never disguise them as indexes.
    // Likewise PG inline defaults/backing indexes are not standalone graph nodes.
    // Providers must not reinterpret this projection as a complete CatalogSnapshot
    // or bypass existing graph Supported/coverage checks for identity columns.
    public static ImmutableArray<OrdinarySchemaMember> Members(OrdinaryTableSpec input)
    {
        var spec=Validate(input);var table=spec.Table;var schema=new ObjectKey(ObjectKind.Schema,table.Schema,table.Schema);
        var graph=ImmutableArray.CreateBuilder<OrdinarySchemaMember>();
        void Add(OrdinarySchemaKind kind,ObjectKey key,params string[] deps)=>graph.Add(new(kind,key,deps.Order(StringComparer.Ordinal).ToImmutableArray()));
        Add(OrdinarySchemaKind.Schema,schema);Add(OrdinarySchemaKind.Table,table,schema.Id);
        foreach(var c in spec.Columns)
        {
            Add(OrdinarySchemaKind.Column,c.Key,table.Id);
            if(c.Default?.Key is {} named)Add(OrdinarySchemaKind.Default,named,table.Id,c.Key.Id);
        }
        foreach(var ck in spec.Checks)Add(OrdinarySchemaKind.Check,ck.Key,table.Id,ck.ColumnId);
        foreach(var k in spec.Keys)
        {
            Add(k.Primary?OrdinarySchemaKind.PrimaryKey:OrdinarySchemaKind.UniqueConstraint,k.Key,[table.Id,..k.ColumnIds]);
            if(spec.Engine==Engine.SqlServer&&k.BackingIndex is {} backing)Add(OrdinarySchemaKind.BackingIndex,backing,k.Key.Id);
        }
        foreach(var ix in spec.Indexes)Add(OrdinarySchemaKind.Index,ix.Key,[table.Id,..ix.ColumnIds]);
        return graph.ToImmutable();
    }

    // These are explicit native component identities beyond the F1-01 graph.
    // Graph dependencies use structural IDs; no identifier replacement in SQL.
    // The sequence is owned by that particular column, not the schema alone.
    public static ImmutableArray<ObjectKey> OwnedSequences(OrdinaryTableSpec spec)=>Validate(spec).Columns
        .Where(c=>c.Identity?.Sequence is not null).Select(c=>c.Identity!.Sequence!).ToImmutableArray();
}
