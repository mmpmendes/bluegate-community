using System.Collections.Immutable;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using A=DbCompare.SqlServer.SqlServerAdditionalScalar;
using E=DbCompare.SqlServer.SqlServerAdditionalLiteralDefault;
using T=DbCompare.SqlServer.SqlServerTypedLiteralDefault;
using G=DbCompare.SqlServer.SqlServerAppendNullableColumns;

namespace DbCompare.SqlServer;

// Closed, narrow mixed finite/additional native suffix. Independent typed
// shape/literal/value union; no composition of two already-admitted writers.
// MAX and its compound physical effect stay reference-only.
internal static class SqlServerMixedAdditionalSuffix
{
    internal static bool NativeGatePassed=>false;
    internal sealed record Entry(CatalogObject Raw,NativeScalarColumn? Finite,SqlServerAppendColumnType.Shape? FiniteShape,
        A.Shape? Extra,CatalogObject? Constraint,T.Literal? FiniteLiteral,E.Literal? ExtraLiteral,string Definition)
    {
        internal ObjectKey Key=>Raw.Key;
        internal int Ordinal=>Finite?.Ordinal??Extra!.Ordinal;
        internal bool Nullable=>Finite?.Nullable??Extra!.Nullable;
        internal bool Additional=>Extra is not null;
        internal string? LiteralSha256=>FiniteLiteral?.ValueSha256??ExtraLiteral?.ValueSha256;
        [System.Text.Json.Serialization.JsonIgnore] internal Cell Historical=>Finite is not null?new(Nullable?NativeScalarValue.Null:FiniteLiteral!.Value,null):
            new(null,Nullable?A.Cell.Null:ExtraLiteral!.Value);
    }
    internal sealed record Proposal(ObjectKey Table,ImmutableArray<Entry> Old,ImmutableArray<Entry> Added,
        ImmutableArray<CatalogObject> ExpectedSelected,CatalogSnapshot ExpectedTarget,string Sql,string Digest)
    {
        internal bool CanApply=>false;
        internal ImmutableArray<Entry> All=>Old.AddRange(Added);
        internal bool HistoryRequired=>Added.Any(x=>!x.Nullable);
    }
    internal sealed record ColumnBinding(Entry Entry,A.Bound? Extra);
    internal sealed record Cell(NativeScalarValue? Finite,A.Cell? Extra);
    internal sealed record RowsWitness(string ShapeSha256,string RowsSha256,int Count,long Bytes);
    internal sealed record Historical(Proposal Proposal,RowsWitness Before,RowsWitness Expected,long RequiredCells,string EffectSha256);
    static readonly StringComparer Ordinal=StringComparer.Ordinal;
    static readonly StringComparer Fold=StringComparer.OrdinalIgnoreCase;
    const long Limit=8L*1024*1024;
    internal static readonly string ExtraProjection=ModelJson.Hash("sql_mixed_extra_native_cells_v1");
    static string Q(string n)=>"["+n.Replace("]","]]",StringComparison.Ordinal)+"]";
    static string? S(JsonNode? n,string k)=>n?[k]?.GetValue<string>();
    static bool B(JsonNode n,string k,bool value)=>n[k] is JsonValue v&&v.TryGetValue<bool>(out var x)&&x==value;
    static bool Null(JsonObject n,string k)=>n.ContainsKey(k)&&n[k] is null;
    static bool Same(CatalogObject a,CatalogObject b)=>a.Key==b.Key&&a.Definition==b.Definition&&a.Supported==b.Supported&&a.UnsupportedReason==b.UnsupportedReason&&a.Dependencies.SequenceEqual(b.Dependencies);
    static bool Name(string? n)=>!string.IsNullOrWhiteSpace(n)&&n.Length<=128&&!n.Any(c=>char.IsControl(c)||c is '\u2028' or '\u2029')&&!n.StartsWith("<system-generated:",StringComparison.Ordinal);
    static bool Child(CatalogObject o,ObjectKey t)=>Fold.Equals(o.Key.Schema,t.Schema)&&Fold.Equals(o.Key.Parent,t.Name);
    static object EntryEvidence(Entry e)=>new{e.Raw,e.Finite,e.FiniteShape,e.Extra,e.Constraint,e.Definition,
        FiniteDefault=e.FiniteLiteral is {} f?new{f.Type,f.Sql,f.ObservedDefinitionSha256,f.ValueSha256,f.Value.Kind,f.Value.Text,f.Value.Scale,
            Bytes=f.Value.Bytes.IsDefault?null:Convert.ToHexString(f.Value.Bytes.AsSpan())}:null,
        AdditionalDefault=e.ExtraLiteral is {} x?new{x.Shape,x.Sql,x.ObservedDefinitionSha256,x.ValueSha256,x.Representation,x.Value.IsNull,x.Value.NativeLength,
            Bytes=x.Value.Bytes.IsDefault?null:Convert.ToHexString(x.Value.Bytes.AsSpan()),x.Value.ScaledMoney,x.Value.NativeDays,x.Value.NativeUnits}:null};
    static string ProposalDigest(Proposal p)=>ModelJson.Hash(ModelJson.Serialize(new{Scope=p.Added.Any(x=>x.Extra?.IsMax==true)?"sql_mixed_additional_max_suffix_closed_v1":"sql_mixed_additional_suffix_closed_v1",p.Table,
        Old=p.Old.Select(EntryEvidence),Added=p.Added.Select(EntryEvidence),p.ExpectedSelected,Expected=p.ExpectedTarget.Fingerprint,p.Sql}));
    internal static string BindingDigest(ImmutableArray<ColumnBinding> bindings)=>ModelJson.Hash(ModelJson.Serialize(bindings.Select(b=>new{Entry=EntryEvidence(b.Entry),b.Extra})));


    internal static A.Representation Representation(A.Shape s)=>s.Kind switch
    {
        A.Kind.Real or A.Kind.Float53=>A.Representation.Ieee754Bits,
        A.Kind.Money or A.Kind.SmallMoney=>A.Representation.MoneyScaledInteger,
        A.Kind.DateTime or A.Kind.SmallDateTime=>A.Representation.LegacyNativeChronons,
        _=>A.Representation.MaxCompleteBytes
    };
    static bool AllowedFinite(NativeScalarSpec s)=>!s.Unbounded&&s.Engine==Engine.SqlServer&&
        (s.Kind is NativeScalarKind.Int or NativeScalarKind.SmallInt or NativeScalarKind.Bit||
         s.Kind==NativeScalarKind.VarChar&&s.Length==8&&s.Collation?.Name=="Latin1_General_100_CI_AS_SC_UTF8");

    static Entry? DescribeEntry(CatalogObject col,int ordinal,CatalogObject? constraint,bool old,bool maxProfile=false)
    {
        if(!col.Supported||col.UnsupportedReason is not null||!Name(col.Key.Name)||JsonNode.Parse(col.Definition) is not JsonObject raw||
            !B(raw,"is_identity",false)||!raw.ContainsKey("defaultDefinition"))return null;
        string? expr=S(raw,"defaultDefinition");
        if(raw["defaultDefinition"] is not null&&expr is null||old&&(expr is not null||constraint is not null)||
            (expr is null)!=(constraint is null))return null;
        if(constraint is not null&&(!Name(constraint.Key.Name)||S(JsonNode.Parse(constraint.Definition),"definition")!=expr||
            S(JsonNode.Parse(constraint.Definition),"constraintColumn")!=col.Key.Name))return null;
        var finite=G.Column(col,raw,ordinal,false);
        var plain=(JsonObject)raw.DeepClone();plain["defaultDefinition"]=null;
        if(finite is not null)
        {
            if(!AllowedFinite(finite.Type)||SqlServerAppendColumnType.FromCatalog(raw) is not {} native||
                SqlServerAdapter.SafeColumnDefinition(col with{Definition=plain.ToJsonString()},false) is not {} definition)return null;
            T.Literal? lit=expr is null?null:T.Parse(finite.Type,finite.Nullable,expr);
            if(expr is not null&&lit is null||!old&&!finite.Nullable&&(lit is null||lit.Value.Kind==NativeScalarValueKind.Null||
                T.RequiredVarCharTrailingSpace(T.Operation.AppendRequired,lit)))return null;
            if(lit is not null)definition+=" CONSTRAINT "+Q(constraint!.Key.Name)+" DEFAULT "+lit.Sql;
            return new(col,finite,native,null,constraint,lit,null,definition);
        }
        if(old)return null;
        var additional=A.Describe(col with{Definition=plain.ToJsonString()});
        if(additional is null||(additional.IsMax&&!maxProfile)||additional.Ordinal!=ordinal||A.Declaration(additional) is not {} decl)return null;
        additional=additional with{NativeDefinitionSha256=ModelJson.Hash(col.Definition)};
        var extraLiteral=expr is null?null:E.Parse(col,expr);
        if(expr is not null&&(extraLiteral is null||extraLiteral.Shape!=additional)||!additional.Nullable&&(extraLiteral is null||extraLiteral.Value.IsNull))return null;
        var def=Q(col.Key.Name)+" "+decl+(additional.Nullable?" NULL":" NOT NULL");
        if(extraLiteral is not null)def+=" CONSTRAINT "+Q(constraint!.Key.Name)+" DEFAULT "+extraLiteral.Sql;
        return new(col,null,null,additional,constraint,null,extraLiteral,def);
    }

    // Existing native/Web route cannot use the reference-only MAX profile.
    internal static Proposal? Project(CatalogSnapshot source,CatalogSnapshot target,ObjectKey table,ImmutableArray<string> selection)=>
        ProjectCore(source,target,table,selection,false);
    internal static Proposal? ProjectMax(CatalogSnapshot source,CatalogSnapshot target,ObjectKey table,ImmutableArray<string> selection)=>
        ProjectCore(source,target,table,selection,true);
    internal static bool MaxProfile(Proposal p)=>p.Old is [var first,var second]&&first.Finite?.Type.Kind==NativeScalarKind.Int&&!first.Nullable&&
        second.Finite?.Type.Kind==NativeScalarKind.Int&&second.Nullable&&p.Added is [var small,var varchar,var nvarchar,var binary,var bit]&&
        small.Finite?.Type.Kind==NativeScalarKind.SmallInt&&!small.Nullable&&small.FiniteLiteral?.Sql=="(-7)"&&
        varchar.Extra is {Kind:A.Kind.VarCharMax,Nullable:true,Collation:"Latin1_General_100_CI_AS_SC_UTF8"}&&varchar.ExtraLiteral?.Sql=="('A SCI')"&&
        nvarchar.Extra is {Kind:A.Kind.NVarCharMax,Nullable:true,Collation:"Latin1_General_100_CI_AS_SC"}&&nvarchar.Constraint is null&&nvarchar.ExtraLiteral is null&&
        binary.Extra is {Kind:A.Kind.VarBinaryMax,Nullable:false,Collation:null}&&binary.ExtraLiteral?.Sql=="(0x00AF00FF)"&&
        bit.Finite?.Type.Kind==NativeScalarKind.Bit&&bit.Nullable&&bit.Constraint is null&&bit.FiniteLiteral is null;
    static Proposal? ProjectCore(CatalogSnapshot source,CatalogSnapshot target,ObjectKey table,ImmutableArray<string> selection,bool maxProfile)
    {
        try
        {
            if(source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||table is not {Kind:ObjectKind.Table,Schema:"dbo",Parent:null}||
                !Name(table.Name)||selection.IsDefaultOrEmpty||selection.Length is <2 or >8||selection.Distinct(Ordinal).Count()!=selection.Length||
                source.Objects.Select(x=>x.Id).Distinct(Ordinal).Count()!=source.Objects.Length||target.Objects.Select(x=>x.Id).Distinct(Ordinal).Count()!=target.Objects.Length)return null;
            var marker=SqlServerSimpleIndexApply.UniqueTableEvidence(table);
            if(!new[]{source,target}.All(s=>s.CoverageLimits.Contains("SQL Server catalog major version: 16")&&s.CoverageLimits.Contains(SqlServerEmptySchemaApply.DboPrincipalEvidence)&&s.CoverageLimits.Contains(marker)))return null;
            var contextA=source.CoverageLimits.Single(x=>x.StartsWith(SqlServerExtendedTableExport.ContextPrefix,StringComparison.Ordinal));
            var contextB=target.CoverageLimits.Single(x=>x.StartsWith(SqlServerExtendedTableExport.ContextPrefix,StringComparison.Ordinal));
            if(contextA!=contextB||JsonNode.Parse(contextA[SqlServerExtendedTableExport.ContextPrefix.Length..]) is not JsonObject ctx||
                ctx["compatibilityLevel"]?.GetValue<int>()!=160||ctx["serverDefaultFillFactor"]?.GetValue<int>()!=0||
                S(ctx,"defaultTableFilegroup")!="PRIMARY"||S(ctx,"databaseCollation") is not {Length:>0} coll)return null;
            var schema=new ObjectKey(ObjectKind.Schema,"dbo","dbo");var sa=source.Objects.SingleOrDefault(x=>x.Key==schema);var sb=target.Objects.SingleOrDefault(x=>x.Key==schema);
            if(sa is null||sb is null||!Same(sa,sb)||!SqlServerNullabilityExport.DboSchema(sa))return null;
            var a=source.Objects.SingleOrDefault(x=>x.Key==table);var b=target.Objects.SingleOrDefault(x=>x.Key==table);
            if(a is null||b is null||!a.Supported||!b.Supported||a.UnsupportedReason is not null||b.UnsupportedReason is not null||
                !a.Dependencies.IsEmpty||!b.Dependencies.IsEmpty||source.Objects.Concat(target.Objects).Any(o=>o.Key!=table&&o.Key.Kind==ObjectKind.Table&&Fold.Equals(o.Key.Schema,table.Schema)&&Fold.Equals(o.Key.Name,table.Name))||
                JsonNode.Parse(a.Definition) is not JsonObject ar||JsonNode.Parse(b.Definition) is not JsonObject br||
                S(ar,"databaseCollation")!=coll||S(br,"databaseCollation")!=coll||S(ar,"defaultTableFilegroup")!="PRIMARY"||S(br,"defaultTableFilegroup")!="PRIMARY"||
                ar["serverDefaultFillFactor"]?.GetValue<int>()!=0||br["serverDefaultFillFactor"]?.GetValue<int>()!=0||
                !G.OrdinaryRoot(a,ar)||!G.OrdinaryRoot(b,br)||
                !G.Inventory(source,a,ar,out var src,out var defaults)||!G.Inventory(target,b,br,out var dst,out var oldComponents)||
                dst.Length!=2||src.Length!=dst.Length+selection.Length||!oldComponents.IsEmpty||
                defaults.Any(x=>x.Key.Kind!=ObjectKind.Constraint||S(JsonNode.Parse(x.Definition),"type_desc")!="DEFAULT_CONSTRAINT"||
                    !Name(x.Key.Name))||defaults.Select(x=>x.Key.Name).Distinct(Fold).Count()!=defaults.Length||
                !G.OldLocalComponents(oldComponents,dst)||!G.IndependentlyOrdinary(source,a,defaults)||!G.IndependentlyOrdinary(target,b,oldComponents))return null;
            var old=ImmutableArray.CreateBuilder<Entry>();var added=ImmutableArray.CreateBuilder<Entry>();var names=new HashSet<string>(Fold);
            var defaultIds=new HashSet<string>(Ordinal);
            for(int i=0;i<src.Length;i++)
            {
                var c=src[i];if(c.Key.Kind!=ObjectKind.Column||!names.Add(c.Key.Name))return null;
                if(i<dst.Length)
                {
                    if(!Same(c,dst[i])||DescribeEntry(c,i+1,null,true) is not {} prior||
                        prior.Finite?.Type.Kind!=NativeScalarKind.Int||prior.Nullable!=(i==1))return null;
                    old.Add(prior);continue;
                }
                if(target.Objects.Any(x=>x.Id==c.Id))return null;
                var d=defaults.SingleOrDefault(x=>S(JsonNode.Parse(x.Definition),"constraintColumn")==c.Key.Name);
                if(d is not null&&(!defaultIds.Add(d.Id)||target.Objects.Concat(source.Objects.Where(x=>x.Key!=d.Key)).Any(x=>
                    Fold.Equals(x.Key.Schema,table.Schema)&&Fold.Equals(x.Key.Name,d.Key.Name)&&x.Key.Kind is not(ObjectKind.Column or ObjectKind.Index or ObjectKind.Schema or ObjectKind.Principal or ObjectKind.Permission))))return null;
                if(DescribeEntry(c,i+1,d,false,maxProfile) is not {} entry)return null;
                added.Add(entry);
            }
            if(defaultIds.Count!=defaults.Length||!added.Select(x=>x.Key.Id).ToHashSet(Ordinal).SetEquals(selection)||
                !added.Any(x=>x.Additional)||!added.Any(x=>!x.Additional))return null;
            var rawA=(JsonObject)ar.DeepClone();var rawB=(JsonObject)br.DeepClone();
            rawA.Remove("columns");rawA.Remove("children");rawB.Remove("columns");rawB.Remove("children");
            if(!JsonNode.DeepEquals(rawA,rawB))return null;
            if(source.Objects.Any(x=>!Child(x,table)&&x.Key!=table&&x.Dependencies.Any(d=>selection.Contains(d)||defaultIds.Contains(d)))||
                target.Objects.Any(x=>x.Dependencies.Any(d=>selection.Contains(d)||defaultIds.Contains(d))))return null;
            var selected=ImmutableArray.Create(a).AddRange(added.Select(x=>x.Raw)).AddRange(defaults);
            var expected=CatalogSnapshot.Create(Engine.SqlServer,target.Objects.Select(x=>x.Key==table?a:x).Concat(selected.Skip(1)),target.CoverageLimits);
            var sql="ALTER TABLE "+Q(table.Schema)+"."+Q(table.Name)+" ADD "+string.Join(", ",added.Select(x=>x.Definition))+";";
            var ast=new TSql160Parser(true).Parse(new StringReader(sql),out var errors);
            if(errors.Count!=0||ast is not TSqlScript{Batches:[var batch]}||batch.Statements is not [AlterTableAddTableElementStatement stmt]||
                stmt.Definition.ColumnDefinitions.Count!=added.Count||stmt.Definition.TableConstraints.Count!=0)return null;
            var p=new Proposal(table,old.ToImmutable(),added.ToImmutable(),selected,expected,sql,"");
            if(maxProfile&&!MaxProfile(p))return null;
            return p with{Digest=ProposalDigest(p)};
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException or FormatException or PlanBlockedException or KeyNotFoundException){return null;}
    }
    internal static bool ExactProposal(Proposal p)=>p is not null&&!p.Old.IsDefaultOrEmpty&&!p.Added.IsDefaultOrEmpty&&
        p.Digest==ProposalDigest(p)&&p.All.All(x=>(x.Finite is null)!=(x.Extra is null))&&p.All.Select(x=>x.Ordinal).SequenceEqual(Enumerable.Range(1,p.All.Length));
    static string? CellDigest(ColumnBinding binding,Cell value,ref long bytes)
    {
        if(value is null||(value.Finite is null)==(value.Extra is null))return null;
        var e=binding.Entry;
        if(e.Finite is {} c&&e.Extra is null&&binding.Extra is null&&value.Finite is {} finite)
        {
            var witness=NativeScalarWitness.Capture([c],[[finite]],new(1,Limit),projection:"sql_mixed_finite_native_cell_v1");
            bytes=checked(bytes+witness.ByteCount);return ModelJson.Hash(ModelJson.Serialize(new{Kind="finite",witness.ShapeSha256,witness.ValueSha256}));
        }
        if(e.Extra is {} shape&&e.Finite is null&&binding.Extra is {} b&&b.Shape==shape&&value.Extra is {} extra&&
            b.Representation==Representation(shape)&&b.ProjectionSha256==ExtraProjection&&A.Bind(shape,b.Native,b.Representation,b.ProjectionSha256) is not null&&
            A.Capture([b],[[extra]],new(1,Limit)) is {} aw)
        {
            bytes=checked(bytes+aw.Bytes);return ModelJson.Hash(ModelJson.Serialize(new{Kind="additional",aw.ShapeSha256,aw.RowsSha256}));
        }
        return null;
    }
    internal static RowsWitness? CaptureRows(ImmutableArray<ColumnBinding> bindings,IEnumerable<ImmutableArray<Cell>> rows)
    {
        try
        {
            if(bindings.IsDefaultOrEmpty||bindings.Select(c=>c.Entry.Ordinal).Distinct().Count()!=bindings.Length||
                !bindings.Select(c=>c.Entry.Ordinal).SequenceEqual(bindings.Select(c=>c.Entry.Ordinal).Order())||
                bindings.Any(b=>b.Entry.Finite is {} c?
                    b.Entry.Extra is not null||b.Extra is not null||NativeScalarContract.ValidateColumn(c)!=c:
                    b.Entry.Extra is not {} x||b.Extra is not {} bound||bound.Shape!=x||bound.Representation!=Representation(x)||
                    bound.ProjectionSha256!=ExtraProjection||A.Bind(x,bound.Native,bound.Representation,bound.ProjectionSha256) is null))return null;
            var digests=new List<string>();long bytes=0;
            foreach(var row in rows)
            {
                if(row.IsDefault||row.Length!=bindings.Length||digests.Count>=10000)return null;
                var members=new List<string>();
                for(int i=0;i<row.Length;i++)
                {
                    if(CellDigest(bindings[i],row[i],ref bytes) is not {} digest||bytes>Limit)return null;
                    members.Add(digest);
                }
                // Whole tuples, not independent per-column bags. Preserve
                // duplicate rows and ordinal association across native lanes.
                digests.Add(ModelJson.Hash(ModelJson.Serialize(members)));
            }
            return new(BindingDigest(bindings),ModelJson.Hash(ModelJson.Serialize(digests.Order(Ordinal))),digests.Count,bytes);
        }
        catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException or OverflowException){return null;}
    }
    internal static Historical? Review(Proposal p,ImmutableArray<ColumnBinding> old,ImmutableArray<ColumnBinding> after,ImmutableArray<ImmutableArray<Cell>> rows)
    {
        if(!ExactProposal(p)||!old.Select(x=>x.Entry).SequenceEqual(p.Old)||!after.Select(x=>x.Entry).SequenceEqual(p.All)||
            !after.Take(old.Length).SequenceEqual(old)||CaptureRows(old,rows) is not {} before||
            CaptureRows(after,rows.Select(x=>x.AddRange(p.Added.Select(c=>c.Historical)))) is not {} expected)return null;
        var required=checked((long)before.Count*p.Added.Count(c=>!c.Nullable));
        return new(p,before,expected,required,ModelJson.Hash(ModelJson.Serialize(new{Scope="sql_mixed_suffix_effect_v1",p.Digest,before,expected,required})));
    }
    internal static bool Verify(Historical r,ImmutableArray<ColumnBinding> after,ImmutableArray<ImmutableArray<Cell>> actual)=>
        after.Select(x=>x.Entry).SequenceEqual(r.Proposal.All)&&CaptureRows(after,actual)==r.Expected;
}
