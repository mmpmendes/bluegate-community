using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Component projections only: no common table spec, SQL, selection, writer,
    // native qualification or authority. Future integration must establish that
    // each observation and raw tree was captured from the same native row/snapshot.
    internal static class OrdinaryTableComponents
    {
        internal sealed record DefaultPart(ObjectKey Column,int Position,int Literal,long RelationOid,long DefaultOid,string RawTree,string Digest)
        {internal bool CanApply=>false;}
        // The canonical IDs must originate from regoperator/regprocedure in
        // the same native query as the constraint, not from the expression text.
        internal sealed record NativeOperator(long Oid,long FunctionOid,long CanonicalOid,long CanonicalFunctionOid,
            string Operator,string Function,string Namespace,int LeftType,int RightType,int ResultType);
        internal sealed record CheckCapture(PostgreSqlCheckComparisonObservation.Observation Observation,long RelationOid,long ConstraintOid,
            NativeOperator Native,string RawTree);
        internal sealed record CheckPart(ObjectKey Constraint,ObjectKey Column,int Position,string Operator,int Literal,long RelationOid,long ConstraintOid,string RawTree,string Digest)
        {internal bool CanApply=>false;}
        internal sealed record KeyPart(ObjectKey Constraint,ObjectKey Column,int Position,string Kind,long TableOid,long ConstraintOid,long IndexOid,string NativeIndex,string NativeConstraint,string Digest)
        {internal bool CanApply=>false;}
        internal sealed record IndexPart(ObjectKey Index,ObjectKey Column,int Position,long TableOid,long IndexOid,string NativeIndex,string Digest)
        {internal bool CanApply=>false;}
        private static bool ValidName(string s)=>PlainViewName(s)&&ValidIdentityName(s);
        private static bool Tree(string? s,string prefix)=>s is {Length:>0 and <=65536}&&s.StartsWith(prefix,StringComparison.Ordinal);
        // PostgreSQL 17 little-endian integer CONST raw datum. Refuse unknown
        // encodings. The provider must independently qualify this native shape.
        private static readonly Regex Int4Tree=new(@"\A\{CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false :location -?\d+ :constvalue 4 \[ ((?:-?\d+ ){4}|(?:-?\d+ ){8})\]\}\z",
            RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
        private static int? RawInt4(string raw)
        {
            var m=Int4Tree.Match(raw);if(!m.Success)return null;
            var parts=m.Groups[1].Value.Split(' ',StringSplitOptions.RemoveEmptyEntries);
            Span<byte> datum=stackalloc byte[8];
            for(var i=0;i<parts.Length;i++)
            {
                if(!int.TryParse(parts[i],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var n)||n is <-128 or >255)return null;
                datum[i]=unchecked((byte)n);
            }
            var value=BinaryPrimitives.ReadInt32LittleEndian(datum[..4]);
            if(parts.Length==8&&!(datum[4..].SequenceEqual(new byte[4])||value<0&&datum[4..].SequenceEqual(new byte[]{255,255,255,255})))return null;
            return value;
        }
        internal static int? DecodeNativeInt4Constant(string raw)=>RawInt4(raw);
        private static bool Operator(NativeOperator? n,string op)
        {
            var name=op switch{">="=>"int4ge","<="=>"int4le","="=>"int4eq","<"=>"int4lt",">"=>"int4gt","<>"=>"int4ne",_=>null};
            return name is not null&&n is not null&&n.Oid is >0 and <16384&&n.FunctionOid is >0 and <16384&&
                n.CanonicalOid==n.Oid&&n.CanonicalFunctionOid==n.FunctionOid&&n.Operator==op&&n.Function==name&&
                n.Namespace=="pg_catalog"&&n.LeftType==23&&n.RightType==23&&n.ResultType==16;
        }
        private static int? CheckTree(CheckCapture c,int position)
        {
            var prefix="{OPEXPR :opno "+c.Native.Oid+" :opfuncid "+c.Native.FunctionOid+
                " :opresulttype 16 :opretset false :opcollid 0 :inputcollid 0 :args (";
            var raw=c.RawTree;if(!Tree(raw,prefix)||raw.Count(ch=>ch=='{')!=3||raw.Count(ch=>ch=='}')!=3)return null;
            var rest=raw[prefix.Length..];
            var variable="{VAR :varno 1 :varattno "+position+" :vartype 23 :vartypmod -1 :varcollid 0 ";
            if(!rest.StartsWith(variable,StringComparison.Ordinal))return null;
            var close=rest.IndexOf('}');if(close<0)return null;
            // The VAR descriptor is one exact local column, not an operand from another scope.
            var v=rest[variable.Length..close];
            if(!Regex.IsMatch(v,@"\A:varnullingrels \(b\s*\) :varlevelsup 0 :varnosyn 1 :varattnosyn "+position+@" :location -?\d+\z",
                RegexOptions.CultureInvariant|RegexOptions.NonBacktracking))return null;
            rest=rest[(close+1)..];if(!rest.StartsWith(" {CONST ",StringComparison.Ordinal))return null;
            close=rest.IndexOf('}');if(close<0)return null;
            if(!Regex.IsMatch(rest[(close+1)..],@"\A\) :location -?\d+\}\z",RegexOptions.CultureInvariant|RegexOptions.NonBacktracking))return null;
            return RawInt4(rest[1..(close+1)]);
        }
        private static bool IdentityColumnShape(ColumnDef c)=>
            c.Identity is ("a" or "d")&&c.NotNull&&c.Default is null&&
            // ColumnDef.OwnedSequence describes an attrdef referencing an
            // owned sequence (serial-like), not the identity's internal edge.
            !c.OwnedSequence&&OrdinaryIntegerIndexColumn(c with{Identity=""});
        private static bool Int4KeyColumn(ColumnDef c)=>c.Type=="integer"&&
            (OrdinaryDefaultColumn(c)||IdentityColumnShape(c));
        private static bool Column(CatalogSnapshot snapshot,ObjectKey table,ObjectKey key,out CatalogObject obj,out ColumnDef def,bool allowIdentity=false)
        {
            obj=null!;def=null!;
            if(snapshot.Engine!=Engine.PostgreSql||table.Kind!=ObjectKind.Table||table.Parent is not null||
               key.Kind!=ObjectKind.Column||key.Schema!=table.Schema||key.Parent!=table.Name||
               !ValidName(table.Schema)||!ValidName(table.Name)||!ValidName(key.Name))return false;
            var rows=snapshot.Objects.Where(o=>o.Key==key).ToArray();
            if(rows.Length!=1||!rows[0].Dependencies.SequenceEqual([table.Id]))return false;
            obj=rows[0];def=Parse<ColumnDef>(obj.Definition);
            return def.Position is >=1 and <=1024&&(obj.Supported&&OrdinaryIntegerIndexColumn(def)||allowIdentity&&IdentityColumnShape(def));
        }
        private static bool Deps(CatalogObject obj,params string[] deps)=>!obj.Dependencies.IsDefault&&
            obj.Dependencies.Length==deps.Length&&obj.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals(deps);
        private static CatalogObject? Item(CatalogSnapshot snapshot,ObjectKey key)=>
            snapshot.Objects.Where(o=>o.Key==key).Take(2).ToArray() is [var item]&&item.Supported?item:null;
        private static string Digest(object value)=>ModelJson.Hash(ModelJson.Serialize(value));

        internal static DefaultPart? Default(CatalogSnapshot snapshot,ObjectKey table,ObjectKey column,GlobalDefaultProjectionContract.Observation? observation)
        {
            try
            {
                if(observation is null||observation.Fingerprint!=snapshot.Fingerprint||!Column(snapshot,table,column,out _,out var def)||
                    !OrdinaryDefaultColumn(def)||ProvenIntegerLiteral(snapshot,column,def.Default) is not {} literal||
                    GlobalDefaultProjectionContract.MatchObserved(observation.Physical,observation.Endpoint,snapshot,observation.Columns,observation.LiteralProofRows) is not {} fresh||fresh.Digest!=observation.Digest)return null;
                var item=observation.Columns.SingleOrDefault(x=>x.Key==column);
                if(item is null)return null;
                var pair=item.Projection;var n=pair.Normal;var r=pair.Raw;
                if(n[6].Value!=literal||!long.TryParse(n[0].Value,NumberStyles.None,CultureInfo.InvariantCulture,out var relation)||relation<=0||
                   !long.TryParse(n[12].Value,NumberStyles.None,CultureInfo.InvariantCulture,out var oid)||oid<=0||!Tree(r[6].Value,"{CONST :consttype 23 :consttypmod -1 :constcollid 0 :constlen 4 :constbyval true :constisnull false ")||r[6].Value!.Count(ch=>ch=='{')!=1||
                   !observation.LiteralProofRows.Any(p=>p.Normal[0]==n[0]&&p.Normal[1]==n[1]&&p.Normal[2]==n[6]&&p.Raw[2]==r[6]))return null;
                var value=int.Parse(literal,CultureInfo.InvariantCulture);var raw=r[6].Value!;
                if(RawInt4(raw)!=value)return null;
                return new(column,def.Position,value,relation,oid,raw,Digest(new{Kind="pg_table_default_component_v1",snapshot.Fingerprint,column,def.Position,value,relation,oid,raw,observation.Digest}));
            }
            catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or OverflowException or KeyNotFoundException){return null;}
        }
        internal static CheckPart? Check(CatalogSnapshot snapshot,ObjectKey table,ObjectKey column,ObjectKey check,CheckCapture? capture)
        {
            try
            {
                if(capture is null||capture.RelationOid<=0||capture.ConstraintOid<=0||!Column(snapshot,table,column,out _,out var def)||!OrdinaryDefaultColumn(def)||
                    check.Kind!=ObjectKind.Constraint||check.Schema!=table.Schema||check.Parent!=table.Name||!ValidName(check.Name)||
                    Item(snapshot,check) is not {} obj||!Deps(obj,table.Id,column.Id))return null;
                var o=capture.Observation;
                if(o is null||!o.Environment||!o.ConstraintShape||!o.ColumnShape||!o.NativeOperatorAndFunction||!o.PrimitiveTree||!o.Dependencies||
                    o.Schema!=table.Schema||o.Table!=table.Name||o.Constraint!=check.Name||o.Column!=column.Name||
                    o.CanonicalColumn!=column.Name||!Operator(capture.Native,o.Operator)||
                    Parse<ConstraintDef>(obj.Definition) is not {Type:"c",Valid:true} c||c.Sql!=o.Definition)return null;
                var proof=CheckEvidence(check,column.Name,o.CanonicalColumn,o.Expression,o.Definition,o.Operator)??SignedCheckEvidence(check,o);
                if(proof is null||snapshot.CoverageLimits.Count(x=>x==proof)!=1)return null;
                var parsed=Parse<CheckProof>(proof[CheckProofPrefix.Length..]);
                if(parsed.Operator!=null&&parsed.Operator!=o.Operator||parsed.UpperInclusive is not null||CheckTree(capture,def.Position)!=parsed.Literal)return null;
                return new(check,column,def.Position,o.Operator,parsed.Literal,capture.RelationOid,capture.ConstraintOid,capture.RawTree,
                    Digest(new{Kind="pg_table_check_component_v2",snapshot.Fingerprint,check,column,def.Position,capture,proof}));
            }
            catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
        }
        internal static KeyPart? Key(CatalogSnapshot snapshot,ObjectKey table,ObjectKey column,ObjectKey constraint,RelatedConstraint? key,RelatedIndex? index)
        {
            try
            {
                if(key is null||index is null||!Column(snapshot,table,column,out _,out var def,allowIdentity:true)||!Int4KeyColumn(def)||!def.NotNull||
                    constraint.Kind!=ObjectKind.Constraint||constraint.Schema!=table.Schema||constraint.Parent!=table.Name||!ValidName(constraint.Name)||
                    Item(snapshot,constraint) is not {} obj||!Deps(obj,table.Id,column.Id)||key.Kind is not ("p" or "u")||
                    key.Name!=constraint.Name||key.Column!=column.Name||key.TableOid<=0||key.Oid<=0||key.ReferenceTableOid!=0||key.ReferenceColumn is not null||
                    key.BackingIndexOid!=index.Oid||index.Oid<=0||index.File<=0||index.TableOid!=key.TableOid||index.OwnerConstraintOid!=key.Oid||
                    index.Name!=key.Name||index.Column!=key.Column||!index.Unique||index.Primary!=(key.Kind=="p"))return null;
                var sql=(key.Kind=="p"?"PRIMARY KEY":"UNIQUE")+" ("+column.Name+")";
                var indexSql="CREATE UNIQUE INDEX "+index.Name+" ON "+table.Schema+"."+table.Name+" USING btree ("+column.Name+")";
                if(key.NativeSql!=sql||index.NativeSql!=indexSql||Parse<ConstraintDef>(obj.Definition)!=new ConstraintDef(key.Kind,sql,true))return null;
                return new(constraint,column,def.Position,key.Kind,key.TableOid,key.Oid,index.Oid,index.NativeSql,key.NativeSql,
                    Digest(new{Kind="pg_table_key_component_v1",snapshot.Fingerprint,constraint,column,def.Position,key,index}));
            }
            catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
        }
        internal static IndexPart? Index(CatalogSnapshot snapshot,ObjectKey table,ObjectKey column,ObjectKey indexKey,RelatedIndex? index)
        {
            try
            {
                if(index is null||!Column(snapshot,table,column,out _,out var def,allowIdentity:true)||!Int4KeyColumn(def)||indexKey.Kind!=ObjectKind.Index||indexKey.Schema!=table.Schema||
                    indexKey.Parent!=table.Name||!ValidName(indexKey.Name)||Item(snapshot,indexKey) is not {} obj||!Deps(obj,table.Id,column.Id)||
                    index.Name!=indexKey.Name||index.Column!=column.Name||index.TableOid<=0||index.Oid<=0||index.File<=0||index.OwnerConstraintOid!=0||index.Unique||index.Primary)return null;
                var sql="CREATE INDEX "+index.Name+" ON "+table.Schema+"."+table.Name+" USING btree ("+column.Name+")";
                if(index.NativeSql!=sql||Parse<IndexDef>(obj.Definition)!=new IndexDef(sql,true,"btree",false,false))return null;
                return new(indexKey,column,def.Position,index.TableOid,index.Oid,index.NativeSql,Digest(new{Kind="pg_table_index_component_v1",snapshot.Fingerprint,indexKey,column,def.Position,index}));
            }
            catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException){return null;}
        }
        internal sealed record CheckInput(ObjectKey Constraint,ObjectKey Column,CheckCapture Capture);
        internal sealed record KeyInput(ObjectKey Constraint,ObjectKey Column,RelatedConstraint ConstraintCapture,RelatedIndex IndexCapture);
        internal sealed record IndexInput(ObjectKey Index,ObjectKey Column,RelatedIndex Capture);
        internal sealed record Binding(string SpecSha256,string SourceFingerprint,long RelationOid,
            ImmutableArray<DefaultPart> Defaults,ImmutableArray<CheckPart> Checks,ImmutableArray<KeyPart> Keys,
            ImmutableArray<IndexPart> Indexes,string Digest)
        {
            // This covers only ordinary components. The provider must still
            // bind the identity/owned sequence + native table/ACL/namespace,
            // all dependency rows and physical source/target proof.
            internal bool CanApply=>false;
        }
        private static OrdinaryIntegerComparison Comparison(string op)=>op switch
        {
            "="=>OrdinaryIntegerComparison.Equal,"<>"=>OrdinaryIntegerComparison.NotEqual,
            "<"=>OrdinaryIntegerComparison.Less,"<="=>OrdinaryIntegerComparison.LessOrEqual,
            ">"=>OrdinaryIntegerComparison.Greater,">="=>OrdinaryIntegerComparison.GreaterOrEqual,
            _=>throw new ArgumentException("Unknown comparison.")
        };
        internal static Binding? Bind(OrdinaryTableSpec input,CatalogSnapshot snapshot,long tableOid,
            GlobalDefaultProjectionContract.Observation? defaultObservation,ImmutableArray<CheckInput> checks,
            ImmutableArray<KeyInput> keys,ImmutableArray<IndexInput> indexes)
        {
            try
            {
                var spec=OrdinaryTableContract.Validate(input);var table=spec.Table;
                if(spec.Engine!=Engine.PostgreSql||snapshot.Engine!=Engine.PostgreSql||tableOid<=0||
                    checks.IsDefault||keys.IsDefault||indexes.IsDefault||checks.Length!=spec.Checks.Length||keys.Length!=spec.Keys.Length||
                    indexes.Length!=spec.Indexes.Length||snapshot.Objects.Count(x=>x.Key==table)!=1)return null;
                var expected=spec.Columns.Select(x=>x.Key).Concat(spec.Checks.Select(x=>x.Key))
                    .Concat(spec.Keys.Select(x=>x.Key)).Concat(spec.Indexes.Select(x=>x.Key)).ToHashSet();
                var observed=snapshot.Objects.Where(x=>x.Key.Schema==table.Schema&&x.Key.Parent==table.Name&&x.Key.Kind!=ObjectKind.Permission).ToArray();
                if(observed.Length!=expected.Count||!observed.Select(x=>x.Key).ToHashSet().SetEquals(expected))return null;
                var defaults=ImmutableArray.CreateBuilder<DefaultPart>();
                foreach(var c in spec.Columns)
                {
                    var obj=observed.Single(x=>x.Key==c.Key);var actual=Parse<ColumnDef>(obj.Definition);
                    var type=actual.Type switch{"smallint"=>OrdinaryIntegerType.SmallInt,"integer"=>OrdinaryIntegerType.Int,
                        "bigint"=>OrdinaryIntegerType.BigInt,_=>OrdinaryIntegerType.TinyInt};
                    if(actual.TypeSchema!="pg_catalog"||type!=c.Type||actual.Position!=c.Ordinal||actual.NotNull==c.Nullable||
                        actual.Generated!=""||actual.Collation is not null||actual.CollationSchema is not null||!actual.IsLocal||actual.InheritanceCount!=0)return null;
                    if(c.Identity is {} identity)
                    {
                        // Identity configuration is deliberately NOT qualified here.
                        if(actual.Identity!=(identity.Mode==OrdinaryIdentityMode.PostgreSqlAlways?"a":"d")||
                            !IdentityColumnShape(actual)||!Deps(obj,table.Id))return null;
                    }
                    else
                    {
                        if(!obj.Supported||!OrdinaryIntegerIndexColumn(actual)||!Deps(obj,table.Id))return null;
                        if(c.Default is {} wanted)
                        {
                            if(wanted.Key is not null||Default(snapshot,table,c.Key,defaultObservation) is not {} d||
                                d.RelationOid!=tableOid||d.Literal!=wanted.Value)return null;
                            defaults.Add(d);
                        }
                        else if(actual.Default is not null)return null;
                    }
                }
                var ck=ImmutableArray.CreateBuilder<CheckPart>();
                foreach(var c in spec.Checks)
                {
                    var cap=checks.SingleOrDefault(x=>x.Constraint==c.Key);
                    if(cap is null||cap.Column.Id!=c.ColumnId||Check(snapshot,table,cap.Column,cap.Constraint,cap.Capture) is not {} d||
                        d.RelationOid!=tableOid||Comparison(d.Operator)!=c.Operator||d.Literal!=c.Value)return null;
                    ck.Add(d);
                }
                var kp=ImmutableArray.CreateBuilder<KeyPart>();
                foreach(var k in spec.Keys)
                {
                    var cap=keys.SingleOrDefault(x=>x.Constraint==k.Key);
                    if(cap is null||k.ColumnIds.Length!=1||cap.Column.Id!=k.ColumnIds[0]||
                        k.BackingIndex is {} backing&&(backing.Name!=cap.IndexCapture.Name||backing.Parent!=table.Name)||
                        Key(snapshot,table,cap.Column,cap.Constraint,cap.ConstraintCapture,cap.IndexCapture) is not {} d||
                        d.TableOid!=tableOid||k.Primary!=(d.Kind=="p"))return null;
                    kp.Add(d);
                }
                var ix=ImmutableArray.CreateBuilder<IndexPart>();
                foreach(var k in spec.Indexes)
                {
                    var cap=indexes.SingleOrDefault(x=>x.Index==k.Key);
                    if(cap is null||k.Unique||k.ColumnIds.Length!=1||cap.Column.Id!=k.ColumnIds[0]||
                        Index(snapshot,table,cap.Column,cap.Index,cap.Capture) is not {} d||d.TableOid!=tableOid)return null;
                    ix.Add(d);
                }
                // pg_attrdef, pg_constraint and pg_class have separate OID
                // namespaces, so compare uniqueness within each object class.
                if(defaults.Select(x=>x.DefaultOid).Distinct().Count()!=defaults.Count||
                    ck.Select(x=>x.ConstraintOid).Concat(kp.Select(x=>x.ConstraintOid)).Distinct().Count()!=ck.Count+kp.Count||
                    kp.Select(x=>x.IndexOid).Concat(ix.Select(x=>x.IndexOid)).Append(tableOid).Distinct().Count()!=kp.Count+ix.Count+1)return null;
                var specDigest=OrdinaryTableContract.Digest(spec);
                var d0=defaults.ToImmutable();var c0=ck.ToImmutable();var k0=kp.ToImmutable();var i0=ix.ToImmutable();
                return new(specDigest,snapshot.Fingerprint,tableOid,d0,c0,k0,i0,
                    Digest(new{Kind="pg_table_components_closed_v1",Spec=specDigest,snapshot.Fingerprint,tableOid,
                        Defaults=d0.Select(x=>x.Digest),Checks=c0.Select(x=>x.Digest),Keys=k0.Select(x=>x.Digest),Indexes=i0.Select(x=>x.Digest)}));
            }
            catch(Exception e) when(e is PlanBlockedException or JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or FormatException or OverflowException){return null;}
        }
    }
}
