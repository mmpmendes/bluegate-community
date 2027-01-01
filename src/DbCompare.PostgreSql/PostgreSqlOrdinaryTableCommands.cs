using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Pure, closed command draft. Native readers/writers must establish the
    // complete table/ACL/dependency/namespace and sequence ownership proof.
    // Never use this as an Apply gate or accept caller-provided SQL.
    internal static class OrdinaryTableCommands
    {
        internal sealed record IdentityWitness(long TableOid,long SequenceOid,ObjectKey Column,ObjectKey Sequence,
            OrdinaryTableIdentity Config,string Owner,bool InternalOwnershipProved,string NativeEvidenceSha256);
        internal sealed record Draft(ImmutableArray<string> Statements,string ProjectionSha256,string Digest)
        {internal bool CanApply=>false;}
        private static string Hash(object value)=>ModelJson.Hash(ModelJson.Serialize(value));
        private static bool IsHash(string? value)=>value is {Length:64}&&value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
        private static string Number(long value)=>value.ToString(CultureInfo.InvariantCulture);
        private static string Op(OrdinaryIntegerComparison value)=>value switch
        {
            OrdinaryIntegerComparison.Equal=>"=",OrdinaryIntegerComparison.NotEqual=>"<>",
            OrdinaryIntegerComparison.Less=>"<",OrdinaryIntegerComparison.LessOrEqual=>"<=",
            OrdinaryIntegerComparison.Greater=>">",OrdinaryIntegerComparison.GreaterOrEqual=>">=",
            _=>throw new ArgumentException("Unsupported comparison.")
        };
        private static string Tree(string value)=>Regex.Replace(value,@"(?<= :location )-?\d+","-1",RegexOptions.CultureInvariant);

        private static bool Witness(OrdinaryTableSpec s,OrdinaryTableComponents.Binding b,IdentityWitness w)
        {
            if(s.Engine!=Engine.PostgreSql||s.Columns.Length is <3 or >5||s.Columns.Any(c=>c.Type!=OrdinaryIntegerType.Int)||
                s.Columns.Count(c=>c.Identity is not null)!=1||s.Columns.Count(c=>c.Default is not null)==0||
                s.Checks.IsEmpty||s.Checks.Any(x=>x.Operator!=OrdinaryIntegerComparison.GreaterOrEqual||x.Value<0)||
                s.Keys.Count(x=>x.Primary)!=1||s.Keys.Count(x=>!x.Primary)<1||s.Indexes.IsEmpty||
                b.SpecSha256!=OrdinaryTableContract.Digest(s)||!IsHash(b.Digest)||!IsHash(b.SourceFingerprint)||
                b.RelationOid<=0||b.RelationOid!=w.TableOid||w.SequenceOid<=0||w.SequenceOid==w.TableOid||
                !w.InternalOwnershipProved||!IsHash(w.NativeEvidenceSha256)||!ValidIdentityName(w.Owner))return false;
            var c=s.Columns.Single(x=>x.Identity is not null);
            if(c.Key!=w.Column||c.Identity!=w.Config||c.Identity!.Sequence!=w.Sequence||
                b.Defaults.IsDefault||b.Checks.IsDefault||b.Keys.IsDefault||b.Indexes.IsDefault||
                b.Defaults.Length!=s.Columns.Count(x=>x.Default is not null)||b.Checks.Length!=s.Checks.Length||
                b.Keys.Length!=s.Keys.Length||b.Indexes.Length!=s.Indexes.Length)return false;
            foreach(var col in s.Columns.Where(x=>x.Default is not null))
            {
                var d=b.Defaults.SingleOrDefault(x=>x.Column==col.Key);
                if(d is null||d.Position!=col.Ordinal||d.Literal!=col.Default!.Value||d.RelationOid!=w.TableOid||d.DefaultOid<=0||!IsHash(d.Digest))return false;
            }
            foreach(var x in s.Checks)
            {
                var d=b.Checks.SingleOrDefault(y=>y.Constraint==x.Key);var col=s.Columns.Single(y=>y.Key.Id==x.ColumnId);
                if(d is null||d.Column!=col.Key||d.Position!=col.Ordinal||d.Operator!=Op(x.Operator)||d.Literal!=x.Value||
                    d.RelationOid!=w.TableOid||d.ConstraintOid<=0||!IsHash(d.Digest))return false;
            }
            foreach(var x in s.Keys)
            {
                if(x.ColumnIds.Length!=1)return false;
                var d=b.Keys.SingleOrDefault(y=>y.Constraint==x.Key);var col=s.Columns.Single(y=>y.Key.Id==x.ColumnIds[0]);
                if(d is null||d.Column!=col.Key||d.Position!=col.Ordinal||d.Kind!=(x.Primary?"p":"u")||
                    d.TableOid!=w.TableOid||d.ConstraintOid<=0||d.IndexOid<=0||!IsHash(d.Digest))return false;
            }
            foreach(var x in s.Indexes)
            {
                if(x.ColumnIds.Length!=1||x.Unique)return false;
                var d=b.Indexes.SingleOrDefault(y=>y.Index==x.Key);var col=s.Columns.Single(y=>y.Key.Id==x.ColumnIds[0]);
                if(d is null||d.Column!=col.Key||d.Position!=col.Ordinal||d.TableOid!=w.TableOid||d.IndexOid<=0||!IsHash(d.Digest))return false;
            }
            return b.Defaults.Select(x=>x.DefaultOid).Distinct().Count()==b.Defaults.Length&&
                b.Checks.Select(x=>x.ConstraintOid).Concat(b.Keys.Select(x=>x.ConstraintOid)).Distinct().Count()==b.Checks.Length+b.Keys.Length&&
                b.Keys.Select(x=>x.IndexOid).Concat(b.Indexes.Select(x=>x.IndexOid)).Append(w.TableOid).Append(w.SequenceOid).Distinct().Count()==b.Keys.Length+b.Indexes.Length+2;
        }

        // A reader must call this on an independently rebound native observation
        // on each side. Ignore physical OIDs/location only; keep exact native
        // definition strings and raw expression semantics. Identity/ownership
        // is included, not any live allocator counter.
        internal static string? Projection(OrdinaryTableSpec input,OrdinaryTableComponents.Binding b,IdentityWitness w)
        {
            try
            {
                var s=OrdinaryTableContract.Validate(input);
                if(!Witness(s,b,w))return null;
                return Hash(new{Kind="pg_ordinary_table_projection_v1",Spec=b.SpecSha256,w.Owner,w.Column,w.Sequence,w.Config,
                    Defaults=b.Defaults.OrderBy(x=>x.Column.Id,StringComparer.Ordinal).Select(x=>new{x.Column,x.Position,x.Literal,Tree=Tree(x.RawTree)}),
                    Checks=b.Checks.OrderBy(x=>x.Constraint.Id,StringComparer.Ordinal).Select(x=>new{x.Constraint,x.Column,x.Position,x.Operator,x.Literal,Tree=Tree(x.RawTree)}),
                    Keys=b.Keys.OrderBy(x=>x.Constraint.Id,StringComparer.Ordinal).Select(x=>new{x.Constraint,x.Column,x.Position,x.Kind,x.NativeIndex,x.NativeConstraint}),
                    Indexes=b.Indexes.OrderBy(x=>x.Index.Id,StringComparer.Ordinal).Select(x=>new{x.Index,x.Column,x.Position,x.NativeIndex})});
            }
            catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException or NullReferenceException){return null;}
        }
        // The complete expected generic target catalogue is derived solely from
        // the exact scoped source rows and independently observed namespace/
        // index inventories; no coverage from other source tables is copied.
        internal static CatalogSnapshot? ExpectedTarget(ComparisonReport report,OrdinaryTableSpec input,
            OrdinaryTableScopedReview review,OrdinaryTableComponents.Binding binding,IdentityWitness witness,string arrayName)
        {
            try
            {
                var s=OrdinaryTableContract.Validate(input);
                if(Prepare(s,review,binding,witness) is null||report.Engine!=Engine.PostgreSql||
                    report.Source.Engine!=s.Engine||report.Target.Engine!=s.Engine||
                    report.SourceEndpoint!=review.Source||report.TargetEndpoint!=review.Target||
                    report.SourceFingerprint!=review.SourceFingerprint||report.TargetFingerprint!=review.TargetFingerprint||
                    arrayName!="_"+s.Table.Name||!ValidIdentityName(arrayName))return null;
                var left=report.Source.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
                var right=report.Target.Objects.ToDictionary(x=>x.Id,StringComparer.Ordinal);
                var chosen=new List<CatalogObject>();
                foreach(var item in review.Components)
                {
                    if(!left.TryGetValue(item.Key.Id,out var obj)||obj.Key!=item.Key||obj.Supported!=item.CatalogSupported||
                        ModelJson.Hash(obj.Definition)!=item.DefinitionSha256||!obj.Dependencies.SequenceEqual(item.Dependencies))return null;
                    if(item.State==OrdinarySchemaState.Absent)
                    {if(right.ContainsKey(obj.Id))return null;chosen.Add(obj);}
                    else if(!right.TryGetValue(obj.Id,out var other)||obj.Definition!=other.Definition||obj.Supported!=other.Supported||
                        !obj.Dependencies.SequenceEqual(other.Dependencies))return null;
                }
                var schema=new ObjectKey(ObjectKind.Schema,s.Table.Schema,s.Table.Schema);
                var id=witness.Config;
                ObjectKey Perm(ObjectKey p)=>new(ObjectKind.Permission,p.Schema,p.Kind+":"+p.Name,p.Parent);
                if(Parse<TableDef>(left[s.Table.Id].Definition)!=new TableDef("r","p",false,false,false,null,null,null,"heap",null,"d",false)||
                    Parse<SequenceDef>(left[witness.Sequence.Id].Definition)!=new SequenceDef("integer",id.Start,id.Increment,id.Min!.Value,id.Max!.Value,id.Cache!.Value,id.Cycle,true)||
                    Parse<PermissionDef>(left[Perm(schema).Id].Definition)!=new PermissionDef("Schema",witness.Owner,null)||
                    Parse<PermissionDef>(left[Perm(s.Table).Id].Definition)!=new PermissionDef("Table",witness.Owner,null)||
                    Parse<PermissionDef>(left[Perm(witness.Sequence).Id].Definition)!=new PermissionDef("Sequence",witness.Owner,null))return null;
                var st=NamespaceOf(report.Source);var tt=NamespaceOf(report.Target);var sr=RelationNames(report.Source);var tr=RelationNames(report.Target);
                var si=IndexEvidence(report.Source);var ti=IndexEvidence(report.Target);
                if(st is null||tt is null||sr is null||tr is null||si is null||ti is null)return null;
                var types=new[]{new TypeNamespaceName(s.Table.Schema,s.Table.Name),new TypeNamespaceName(s.Table.Schema,arrayName)};
                var relations=s.Keys.Select(k=>new RelationNamespaceName(s.Table.Schema,k.Key.Name,"i"))
                    .Concat(s.Indexes.Select(k=>new RelationNamespaceName(s.Table.Schema,k.Key.Name,"i")))
                    .Append(new(s.Table.Schema,s.Table.Name,"r")).Append(new(s.Table.Schema,witness.Sequence.Name,"S")).ToArray();
                var reserved=relations.Select(x=>x.Name).Append(arrayName).ToHashSet(StringComparer.Ordinal);
                if(reserved.Count!=relations.Length+1||!types.All(st.Names.Contains)||!relations.All(sr.Names.Contains)||
                    st.Names.Where(x=>x.Schema==s.Table.Schema&&reserved.Contains(x.Name)).Any(x=>!types.Contains(x))||
                    sr.Names.Any(x=>x.Schema==s.Table.Schema&&reserved.Contains(x.Name)&&!relations.Contains(x))||
                    tt.Names.Any(x=>x.Schema==s.Table.Schema&&reserved.Contains(x.Name))||
                    tr.Names.Any(x=>x.Schema==s.Table.Schema&&reserved.Contains(x.Name)))return null;
                var observed=si.Indexes.Where(x=>x.Schema==s.Table.Schema&&x.Table==s.Table.Name).ToArray();
                var indexes=s.Keys.Select(k=>new OrdinaryIndexProof(s.Table.Schema,s.Table.Name,k.Key.Name,witness.Owner,
                    [s.Columns.Single(c=>c.Key.Id==k.ColumnIds[0]).Key.Name],false))
                    .Concat(s.Indexes.Select(k=>new OrdinaryIndexProof(s.Table.Schema,s.Table.Name,k.Key.Name,witness.Owner,
                    [s.Columns.Single(c=>c.Key.Id==k.ColumnIds[0]).Key.Name],true))).ToArray();
                if(observed.Length!=indexes.Length||!indexes.All(x=>observed.Any(y=>EqualIndexProof(x,y)))||
                    ti.Indexes.Any(x=>x.Schema==s.Table.Schema&&(x.Table==s.Table.Name||reserved.Contains(x.Name))))return null;
                var markers=new List<string>{ViewBaseEvidence(s.Table),UniqueTableEvidence(s.Table)};
                foreach(var col in s.Columns.Where(c=>c.Default is not null))
                {
                    var marker=DefaultEvidence(col.Key,Number(col.Default!.Value));if(marker is null)return null;markers.Add(marker);
                }
                foreach(var ck in s.Checks)
                {
                    var col=s.Columns.Single(c=>c.Key.Id==ck.ColumnId);var d=Parse<ConstraintDef>(left[ck.Key.Id].Definition);
                    var marker=CheckEvidence(ck.Key,col.Key.Name,col.Key.Name,col.Key.Name+" >= "+Number(ck.Value),d.Sql);
                    if(marker is null||d.Type!="c"||!d.Valid||d.RiTriggers is not null)return null;
                    markers.Add(marker);
                }
                if(markers.Any(x=>report.Source.CoverageLimits.Count(y=>y==x)!=1||report.Target.CoverageLimits.Contains(x,StringComparer.Ordinal))||
                    report.Source.CoverageLimits.Contains(CheckTableEvidence(s.Table),StringComparer.Ordinal)||
                    s.Columns.Any(c=>report.Source.CoverageLimits.Contains(IndependentDefaultColumnEvidence(c.Key),StringComparer.Ordinal))||
                    !new[]{CheckEnvironmentEvidence,ViewEnvironmentEvidence,UniqueEnvironmentEvidence,DefaultEnvironmentEvidence}
                        .All(x=>report.Source.CoverageLimits.Contains(x,StringComparer.Ordinal)&&report.Target.CoverageLimits.Contains(x,StringComparer.Ordinal)))return null;
                var newTypes=right[TypeNamespaceKey.Id] with{Definition=ModelJson.Serialize(tt with{Names=OrderNamespace(tt.Names.AddRange(types))})};
                var newRelations=right[RelationNamespaceKey.Id] with{Definition=ModelJson.Serialize(tr with{Names=OrderRelationNamespace(tr.Names.AddRange(relations))})};
                var newIndexes=right[IndexProofKey.Id] with{Definition=ModelJson.Serialize(ti with{Indexes=OrderIndexProof(ti.Indexes.AddRange(observed))})};
                return CatalogSnapshot.Create(s.Engine,right.Values.Where(x=>x.Id!=newTypes.Id&&x.Id!=newRelations.Id&&x.Id!=newIndexes.Id)
                    .Concat(chosen).Append(newTypes).Append(newRelations).Append(newIndexes),
                    report.Target.CoverageLimits.Where(x=>x!=EmptySchemaEvidence(schema.Id)).Concat(markers));
            }
            catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException or NullReferenceException or JsonException or KeyNotFoundException){return null;}
        }

        internal static Draft? Prepare(OrdinaryTableSpec input,OrdinaryTableScopedReview review,OrdinaryTableComponents.Binding binding,IdentityWitness witness)
        {
            try
            {
                var s=OrdinaryTableContract.Validate(input);
                if(Projection(s,binding,witness) is not {} projection||review.Engine!=s.Engine||review.Table!=s.Table||
                    review.SpecSha256!=binding.SpecSha256||review.SourceFingerprint!=binding.SourceFingerprint||
                    !IsHash(review.ReviewSha256)||!IsHash(review.TargetFingerprint)||review.Requested.IsDefault||
                    !review.Requested.SequenceEqual([s.Table.Id])||review.Components.IsDefault||review.AtomicComponents.IsDefault)return null;
                var schema=new ObjectKey(ObjectKind.Schema,s.Table.Schema,s.Table.Schema);
                ObjectKey Permission(ObjectKey p)=>new(ObjectKind.Permission,p.Schema,p.Kind+":"+p.Name,p.Parent);
                var expected=OrdinaryTableContract.Members(s).Select(m=>m.Key).Concat([witness.Sequence,Permission(schema),Permission(s.Table),Permission(witness.Sequence)]).ToHashSet();
                if(review.Components.Length!=expected.Count||!review.Components.Select(x=>x.Key).ToHashSet().SetEquals(expected)||
                    review.Components.Any(x=>!IsHash(x.DefinitionSha256)||x.State!=(x.Key==schema||x.Key==Permission(schema)?OrdinarySchemaState.Equivalent:OrdinarySchemaState.Absent)))return null;
                var atomics=new List<(OrdinaryTableAtomicKind,ObjectKey,ObjectKey?)>{(OrdinaryTableAtomicKind.PostgreSqlOwnedSequence,witness.Column,witness.Sequence)};
                atomics.AddRange(s.Columns.Where(c=>c.Default is not null).Select(c=>(OrdinaryTableAtomicKind.PostgreSqlInlineDefault,c.Key,(ObjectKey?)null)));
                atomics.AddRange(s.Keys.Select(k=>(OrdinaryTableAtomicKind.PostgreSqlKeyBackingIndex,k.Key,(ObjectKey?)(k.BackingIndex??new ObjectKey(ObjectKind.Index,s.Table.Schema,k.Key.Name,s.Table.Name)))));
                if(review.AtomicComponents.Length!=atomics.Count||!review.AtomicComponents.Select(a=>(a.Kind,a.Owner,a.Component)).ToHashSet().SetEquals(atomics)||
                    review.AtomicComponents.Any(a=>a.Kind==OrdinaryTableAtomicKind.PostgreSqlKeyBackingIndex?a.ObservedDefinitionSha256 is not null:
                        a.ObservedDefinitionSha256!=review.Components.Single(c=>c.Key==(a.Component??a.Owner)).DefinitionSha256))return null;
                var pieces=new List<string>();
                string Column(string id)=>Q(s.Columns.Single(c=>c.Key.Id==id).Key.Name);
                foreach(var c in s.Columns)
                {
                    var text=Q(c.Key.Name)+" integer";
                    if(c.Identity is {} i)
                        text+=" GENERATED "+(i.Mode==OrdinaryIdentityMode.PostgreSqlAlways?"ALWAYS":"BY DEFAULT")+
                            " AS IDENTITY (SEQUENCE NAME "+Name(i.Sequence!)+" START WITH "+Number(i.Start)+" INCREMENT BY "+Number(i.Increment)+
                            " MINVALUE "+Number(i.Min!.Value)+" MAXVALUE "+Number(i.Max!.Value)+" CACHE "+Number(i.Cache!.Value)+(i.Cycle?" CYCLE":" NO CYCLE")+")";
                    else
                    {
                        if(!c.Nullable)text+=" NOT NULL";
                        if(c.Default is {} d)text+=" DEFAULT "+Number(d.Value);
                    }
                    pieces.Add(text);
                }
                pieces.AddRange(s.Checks.Select(c=>"CONSTRAINT "+Q(c.Key.Name)+" CHECK ("+Column(c.ColumnId)+ " "+Op(c.Operator)+" "+Number(c.Value)+")"));
                pieces.AddRange(s.Keys.Select(k=>"CONSTRAINT "+Q(k.Key.Name)+(k.Primary?" PRIMARY KEY (":" UNIQUE (")+Column(k.ColumnIds[0])+")"));
                var statements=ImmutableArray.CreateBuilder<string>();
                statements.Add("CREATE TABLE "+Name(s.Table)+" ("+string.Join(", ",pieces)+");");
                // PG index name is unqualified; its namespace follows the table.
                statements.AddRange(s.Indexes.Select(i=>"CREATE INDEX "+Q(i.Key.Name)+" ON "+Name(s.Table)+" USING btree ("+Column(i.ColumnIds[0])+");"));
                var sql=statements.ToImmutable();
                return new(sql,projection,Hash(new{Kind="pg_ordinary_table_commands_v1",review.ReviewSha256,Binding=binding,Identity=witness,Projection=projection,Statements=sql}));
            }
            catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException or NullReferenceException){return null;}
        }
    }
}
