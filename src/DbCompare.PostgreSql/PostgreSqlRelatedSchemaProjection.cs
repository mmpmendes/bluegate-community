using System.Collections.Immutable;
using System.Text.Json;
using DbCompare.Core;

namespace DbCompare.PostgreSql;

public sealed partial class PostgreSqlAdapter
{
    // Pure projection from a separately captured native related-schema scope.
    // Not an execution route or native admission; no caller-supplied SQL used
    // for dispatch. Constraint-owned indexes remain implicit catalog evidence,
    // never fabricated ObjectKind.Index rows in the neutral graph.
    internal sealed record RelatedSchemaClosedDraft(ImmutableArray<string> Commands,string Owner,ObjectKey Schema,ImmutableArray<ObjectKey> Tables,
        string SourceFingerprint,string TargetFingerprint,CatalogSnapshot ExpectedTarget,OrdinarySchemaGraphPlan Graph,string Digest)
    {
        internal bool CanApply=>false;
    }

    internal static RelatedSchemaClosedDraft? BindRelatedSchemaClosedDraft(ComparisonReport report,ObjectKey schema,
        RelatedSchemaScope? scope,SingleTableSchemaAbsence? absent,EndpointIdentity observedSource)
        =>BindRelatedSchemaProjection(report,schema,scope,absent,null,observedSource,null);

    internal static RelatedSchemaClosedDraft? BindExistingRelatedSchemaClosedDraft(ComparisonReport report,ObjectKey schema,
        RelatedSchemaScope? scope,RelatedSchemaScope? existing,EndpointIdentity observedSource,EndpointIdentity observedTarget)
        =>BindRelatedSchemaProjection(report,schema,scope,null,existing,observedSource,observedTarget);

    private static RelatedSchemaClosedDraft? BindRelatedSchemaProjection(ComparisonReport report,ObjectKey schema,
        RelatedSchemaScope? scope,SingleTableSchemaAbsence? absent,RelatedSchemaScope? existing,EndpointIdentity observedSource,EndpointIdentity? observedTarget)
    {
        if(scope is null||(absent is null)==(existing is null)||report.Engine!=Engine.PostgreSql||report.Source.Engine!=Engine.PostgreSql||report.Target.Engine!=Engine.PostgreSql)return null;
        try
        {
            var env=scope.Environment;var owner=env.Owner;var name=schema.Name;
            if(schema.Kind!=ObjectKind.Schema||schema.Parent is not null||schema.Schema!=name||!PlainViewName(name)||!ValidIdentityName(name)||
                name.StartsWith("pg_",StringComparison.Ordinal)||name is "public" or "information_schema"||env.NamespaceOid<=0||!ValidIdentityName(owner)||
                !ValidIdentityDatabase(env.Database)||env.Database.Name!=observedSource.Database||report.SourceEndpoint!=observedSource||
                report.SourceEndpoint==report.TargetEndpoint||scope.Tables.Length is <2 or >32||
                (absent is not null&&(name!=absent.Schema||report.TargetEndpoint!=new EndpointIdentity(absent.Host+":"+absent.Port,absent.Database)||
                    !ValidSchemaDatabase(absent.Host,absent.Port,absent.Database,absent.SystemId,absent.DatabaseOid,absent.ServerVersion)||
                    env.Database.Cluster==absent.SystemId&&env.Database.Oid==absent.DatabaseOid))||
                (existing is not null&&(observedTarget is null||observedTarget!=report.TargetEndpoint||
                    existing.Environment.Database.Name!=observedTarget.Database||existing.Environment.NamespaceOid<=0||existing.Environment.Owner!=owner||
                    !DistinctIdentityDatabases(env.Database,existing.Environment.Database)))||
                scope.Columns.IsDefaultOrEmpty||scope.Columns.Length is <2 or >1024||scope.Indexes.IsDefaultOrEmpty||scope.Indexes.Length>128||scope.Constraints.IsDefaultOrEmpty||scope.Constraints.Length>128||scope.TriggerOids.IsDefault||
                scope.Tables.Any(t=>t.Oid<=0||t.File<=0||t.RowType<=0||t.ArrayType<=0||!PlainViewName(t.Name)||!ValidIdentityName(t.Name)||!ValidIdentityName("_"+t.Name))||
                scope.Tables.Select(t=>t.Name).Distinct(StringComparer.Ordinal).Count()!=scope.Tables.Length||scope.Tables.Select(t=>t.Oid).Distinct().Count()!=scope.Tables.Length||
                scope.Tables.SelectMany(t=>new[]{t.RowType,t.ArrayType}).Distinct().Count()!=scope.Tables.Length*2||
                scope.Indexes.Any(i=>i.Oid<=0||i.File<=0||!PlainViewName(i.Name)||!ValidIdentityName(i.Name))||
                scope.Tables.Select(t=>t.Oid).Concat(scope.Indexes.Select(i=>i.Oid)).Distinct().Count()!=scope.Tables.Length+scope.Indexes.Length||
                scope.Tables.Select(t=>t.Name).Concat(scope.Indexes.Select(i=>i.Name)).Distinct(StringComparer.Ordinal).Count()!=scope.Tables.Length+scope.Indexes.Length||
                scope.Constraints.Any(c=>c.Oid<=0||!PlainViewName(c.Name)||!ValidIdentityName(c.Name)||c.Kind is not ("p" or "u" or "f"))||
                scope.Constraints.Select(c=>c.Oid).Distinct().Count()!=scope.Constraints.Length||
                scope.Constraints.Select(c=>(c.TableOid,c.Name)).Distinct().Count()!=scope.Constraints.Length||
                scope.TriggerOids.Any(oid=>oid<=0)||scope.TriggerOids.Distinct().Count()!=scope.TriggerOids.Length||
                scope.TriggerOids.Length!=scope.Constraints.Count(c=>c.Kind=="f")*4||!scope.Constraints.Any(c=>c.Kind=="f"))return null;
            var src=SafeTypeEnvironment(report.Source);var dst=SafeTypeEnvironment(report.Target);
            if(src is null||dst is null||src.ServerVersionNum!=170012||dst.ServerVersionNum!=170012||src.HasActiveEventTriggers!=false||dst.HasActiveEventTriggers!=false||
                src.ServerEncoding!="UTF8"||dst.ServerEncoding!="UTF8"||src.MaxIdentifierLength!=63||dst.MaxIdentifierLength!=63)return null;
            var environments=new[]{SchemaEnvironmentEvidence,CheckEnvironmentEvidence,DefaultEnvironmentEvidence,ViewEnvironmentEvidence,
                UniqueEnvironmentEvidence,PrimaryCreationEnvironmentEvidence,ForeignKeyEnvironmentEvidence,SingleTableSchemaEnvironmentEvidence};
            if(new[]{report.Source,report.Target}.Any(x=>environments.Any(e=>x.CoverageLimits.Count(z=>z==e)!=1)))return null;
            var left=report.Source.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);var right=report.Target.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
            if(absent is not null&&right.Values.Any(o=>o.Key.Schema==name)||!left.TryGetValue(schema.Id,out var schemaObj)||!schemaObj.Supported||Parse<SchemaDef>(schemaObj.Definition).Kind!="schema"||!schemaObj.Dependencies.IsEmpty||
                !NoReservedRoleName(report.Source,name)||!NoReservedRoleName(report.Target,name))return null;
            var sourceRole=OwnerRole(report.Source,owner);var targetRole=OwnerRole(report.Target,owner);
            if(sourceRole is null||targetRole is null||sourceRole!=targetRole)return null;
            var created=new Dictionary<string,CatalogObject>(StringComparer.Ordinal);var members=new List<OrdinarySchemaMember>();
            var commands=new Dictionary<string,string>(StringComparer.Ordinal);var explicitCoverage=new List<string>();
            var relationNames=new List<RelationNamespaceName>();var typeNames=new List<TypeNamespaceName>();var indexProofs=new List<OrdinaryIndexProof>();
            var tables=scope.Tables.ToDictionary(t=>t.Oid);var indexes=scope.Indexes.ToDictionary(i=>i.Oid);var constraints=scope.Constraints.ToDictionary(c=>c.Oid);
            var columns=scope.Columns.ToDictionary(c=>(c.TableOid,c.Name));
            if(scope.Columns.Any(c=>!tables.ContainsKey(c.TableOid)||!PlainViewName(c.Name)||!ValidIdentityName(c.Name)||c.Position<1||c.Version==0)||
                scope.Indexes.Any(i=>!columns.ContainsKey((i.TableOid,i.Column)))||
                scope.Constraints.Any(c=>!columns.ContainsKey((c.TableOid,c.Column))))return null;
            ObjectKey Table(long oid)=>new(ObjectKind.Table,name,tables[oid].Name);
            ObjectKey Column(long oid,string col)=>new(ObjectKind.Column,name,col,tables[oid].Name);
            ObjectKey Key(RelatedConstraint con)=>new(ObjectKind.Constraint,name,con.Name,tables[con.TableOid].Name);
            bool SameDeps(CatalogObject o,IEnumerable<string> expected)=>o.Dependencies.ToHashSet(StringComparer.Ordinal).SetEquals(expected);
            bool AddNode(ObjectKey key,OrdinarySchemaKind kind,params string[] deps)
            {
                if(!left.TryGetValue(key.Id,out var observed)||observed.Key!=key||!observed.Supported||!SameDeps(observed,deps)||!created.TryAdd(key.Id,observed))return false;
                members.Add(new(kind,key,deps.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToImmutableArray()));return true;
            }
            bool AddPermission(ObjectKey key,string kind,string dep)
            {
                return left.TryGetValue(key.Id,out var p)&&p.Key==key&&SameDeps(p,[dep])&&Parse<PermissionDef>(p.Definition)==new PermissionDef(kind,owner,null)&&created.TryAdd(p.Id,p);
            }
            if(!AddNode(schema,OrdinarySchemaKind.Schema)||!AddPermission(new(ObjectKind.Permission,name,"Schema:"+name),"Schema",schema.Id))return null;
            commands.Add(schema.Id,"CREATE SCHEMA "+Q(name)+" AUTHORIZATION "+Q(owner)+";");
            foreach(var t in scope.Tables)
            {
                var tk=Table(t.Oid);var cs=scope.Columns.Where(c=>c.TableOid==t.Oid).OrderBy(c=>c.Position).ToArray();
                if(cs.Length is <1 or >32||!cs.Select(c=>c.Position).SequenceEqual(Enumerable.Range(1,cs.Length))||
                    scope.Constraints.Count(c=>c.TableOid==t.Oid&&c.Kind=="p")>1||!AddNode(tk,OrdinarySchemaKind.Table,schema.Id)||
                    Parse<TableDef>(created[tk.Id].Definition)!=new TableDef("r","p",false,false,false,null,null,null,"heap",null,"d",false)||
                    !AddPermission(new(ObjectKind.Permission,name,"Table:"+tk.Name),"Table",tk.Id))return null;
                typeNames.Add(new(name,t.Name));typeNames.Add(new(name,"_"+t.Name));relationNames.Add(new(name,t.Name,"r"));
                explicitCoverage.AddRange([ViewBaseEvidence(tk),UniqueTableEvidence(tk)]);
                bool entirelyIndependent=!scope.Indexes.Any(i=>i.TableOid==t.Oid)&&!scope.Constraints.Any(c=>c.TableOid==t.Oid||c.ReferenceTableOid==t.Oid);
                if(entirelyIndependent)explicitCoverage.Add(CheckTableEvidence(tk));
                foreach(var col in cs)
                {
                    var ck=Column(t.Oid,col.Name);
                    if(!AddNode(ck,OrdinarySchemaKind.Column,tk.Id))return null;
                    var c=Parse<ColumnDef>(created[ck.Id].Definition);
                    if(c.Position!=col.Position||c.NotNull!=col.NotNull||!OrdinaryDefaultColumn(c)||c.Default is not null)return null;
                    if(entirelyIndependent)explicitCoverage.Add(IndependentDefaultColumnEvidence(ck));
                }
                commands.Add(tk.Id,"CREATE TABLE "+Name(tk)+" ("+string.Join(", ",cs.Select(c=>Q(c.Name)+" integer"+(c.NotNull?" NOT NULL":"")))+") USING heap TABLESPACE pg_default;");
            }
            // Key-owned unique index evidence never creates an autonomous graph
            // node on PostgreSQL, because the logical catalog excludes p/u backing
            // indexes. The native ID and projected inventory still bind the proof.
            foreach(var i in scope.Indexes)
            {
                var tk=Table(i.TableOid);var ck=Column(i.TableOid,i.Column);
                var canonical="CREATE "+(i.Unique?"UNIQUE ":"")+"INDEX "+i.Name+" ON "+name+"."+tk.Name+" USING btree ("+i.Column+")";
                if(i.NativeSql!=canonical)return null;
                relationNames.Add(new(name,i.Name,"i"));
                if(i.OwnerConstraintOid==0)
                {
                    if(i.Unique||i.Primary)return null;
                    var ik=new ObjectKey(ObjectKind.Index,name,i.Name,tk.Name);
                    if(!AddNode(ik,OrdinarySchemaKind.Index,tk.Id,ck.Id)||Parse<IndexDef>(created[ik.Id].Definition)!=new IndexDef(canonical,true,"btree",false,false))return null;
                    commands.Add(ik.Id,"CREATE INDEX "+Q(ik.Name)+" ON "+Name(tk)+" USING btree ("+Q(i.Column)+");");
                }
                else if(!constraints.TryGetValue(i.OwnerConstraintOid,out var owned)||owned.Kind is not("p" or "u")||
                    owned.BackingIndexOid!=i.Oid||owned.TableOid!=i.TableOid||owned.Column!=i.Column||owned.Name!=i.Name||!i.Unique||i.Primary!=(owned.Kind=="p"))return null;
                indexProofs.Add(new(name,tk.Name,i.Name,owner,[i.Column],i.OwnerConstraintOid==0));
            }
            foreach(var c in scope.Constraints.Where(c=>c.Kind is "p" or "u"))
            {
                var tk=Table(c.TableOid);var ck=Column(c.TableOid,c.Column);var k=Key(c);var type=c.Kind=="p"?"PRIMARY KEY":"UNIQUE";
                if(c.ReferenceTableOid!=0||c.ReferenceColumn is not null||!columns[(c.TableOid,c.Column)].NotNull||
                    !indexes.TryGetValue(c.BackingIndexOid,out var ix)||ix.OwnerConstraintOid!=c.Oid||ix.TableOid!=c.TableOid||ix.Column!=c.Column||
                    c.NativeSql!=type+" ("+c.Column+")"||!AddNode(k,c.Kind=="p"?OrdinarySchemaKind.PrimaryKey:OrdinarySchemaKind.UniqueConstraint,tk.Id,ck.Id)||
                    Parse<ConstraintDef>(created[k.Id].Definition)!=new ConstraintDef(c.Kind,c.NativeSql,true))return null;
                commands.Add(k.Id,"ALTER TABLE "+Name(tk)+" ADD CONSTRAINT "+Q(k.Name)+" "+type+" ("+Q(c.Column)+");");
                // Only the fully independent key observation produces the legacy
                // creation/reference marker. Related keys use the new native scope;
                // do not manufacture or loosen a legacy independent proof.
                bool independent=scope.Constraints.Count(other=>other.TableOid==c.TableOid||other.ReferenceTableOid==c.TableOid)==1&&scope.Indexes.Count(i=>i.TableOid==c.TableOid)==1;
                if(independent)
                {
                    var marker=ReferenceKeyEvidence(k,c.Column,ix.Name,c.NativeSql,ix.NativeSql,c.Kind);if(marker is null)return null;explicitCoverage.Add(marker);
                }
            }
            foreach(var f in scope.Constraints.Where(c=>c.Kind=="f"))
            {
                if(f.ReferenceTableOid==f.TableOid||f.ReferenceColumn is not { } refColumn||!columns.ContainsKey((f.ReferenceTableOid,refColumn))||
                    !indexes.TryGetValue(f.BackingIndexOid,out var ix)||ix.TableOid!=f.ReferenceTableOid||ix.Column!=refColumn||ix.OwnerConstraintOid==0||
                    !constraints.TryGetValue(ix.OwnerConstraintOid,out var reference)||reference.Kind is not("p" or "u")||reference.TableOid!=f.ReferenceTableOid||
                    reference.BackingIndexOid!=ix.Oid||reference.Column!=refColumn)return null;
                // PostgreSQL references one selected unique constraint; when more
                // than one index matches that exact ordered column, a REFERENCES
                // clause cannot select the supporting named constraint. Block ambiguity.
                if(scope.Indexes.Count(i=>i.TableOid==f.ReferenceTableOid&&i.Unique&&i.Column==refColumn)!=1)return null;
                var child=Table(f.TableOid);var parent=Table(f.ReferenceTableOid);var ck=Column(f.TableOid,f.Column);var pk=Column(f.ReferenceTableOid,refColumn);var k=Key(f);var rk=Key(reference);
                var canonical="FOREIGN KEY ("+f.Column+") REFERENCES "+name+"."+parent.Name+"("+refColumn+")";
                if(f.NativeSql!=canonical||!AddNode(k,OrdinarySchemaKind.ForeignKey,child.Id,parent.Id,ck.Id,pk.Id,rk.Id)||
                    Parse<ConstraintDef>(created[k.Id].Definition)!=new ConstraintDef("f",canonical,true,"OOOO"))return null;
                commands.Add(k.Id,"ALTER TABLE "+Name(child)+" ADD CONSTRAINT "+Q(k.Name)+" FOREIGN KEY ("+Q(f.Column)+") REFERENCES "+Name(parent)+" ("+Q(refColumn)+") ON UPDATE NO ACTION ON DELETE NO ACTION;");
                // Legacy FK proof covers only an isolated pair with NOT NULL
                // child/reference, no other constraint or index on either table.
                // The wider related graph remains a separate native witness.
                var related=new[]{f.TableOid,f.ReferenceTableOid};
                bool isolated=columns[(f.TableOid,f.Column)].NotNull&&scope.Constraints.Count(c=>related.Contains(c.TableOid)||related.Contains(c.ReferenceTableOid))==2&&
                    scope.Indexes.Count(i=>related.Contains(i.TableOid))==1;
                if(isolated)
                {
                    var marker=ForeignKeyEvidence(k,f.Column,parent.Name,refColumn,rk.Name,canonical,reference.NativeSql,ix.NativeSql,reference.Kind);
                    if(marker is null)return null;explicitCoverage.Add(marker);
                }
            }
            if(!created.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(left.Values.Where(o=>o.Key.Schema==name).Select(o=>o.Id))||
                left.Values.Any(o=>!created.ContainsKey(o.Id)&&o.Dependencies.Any(created.ContainsKey)))return null;
            var sn=NamespaceOf(report.Source);var tn=NamespaceOf(report.Target);var sr=RelationNames(report.Source);var tr=RelationNames(report.Target);
            var si=IndexEvidence(report.Source);var ti=IndexEvidence(report.Target);
            if(sn is null||tn is null||sr is null||tr is null||si is null||ti is null||
                typeNames.Count!=typeNames.Distinct().Count()||relationNames.Count!=relationNames.Distinct().Count()||
                !sn.Names.Where(n=>n.Schema==name).ToHashSet().SetEquals(typeNames)||!sr.Names.Where(n=>n.Schema==name).ToHashSet().SetEquals(relationNames)||
                si.Indexes.Count(i=>i.Schema==name)!=indexProofs.Count||indexProofs.Any(p=>si.Indexes.Count(i=>EqualIndexProof(i,p))!=1))return null;
            // Verify expected scoped marker set from independently observed shapes.
            // Existing namespace and parent are never represented as an absence.
            bool Scoped(string marker)=>created.Keys.Any(id=>marker.Contains(id,StringComparison.Ordinal))||
                marker.StartsWith(SingleTableSchemaPrefix,StringComparison.Ordinal)&&Parse<SingleTableSchemaProof>(marker[SingleTableSchemaPrefix.Length..]).Schema==name;
            if(explicitCoverage.Count!=explicitCoverage.Distinct(StringComparer.Ordinal).Count()||
                !report.Source.CoverageLimits.Where(Scoped).Order(StringComparer.Ordinal).SequenceEqual(explicitCoverage.Order(StringComparer.Ordinal)))return null;
            var preserved=new HashSet<string>(StringComparer.Ordinal);
            if(existing is null)
            {
                if(tn.Names.Any(n=>n.Schema==name)||tr.Names.Any(n=>n.Schema==name)||ti.Indexes.Any(i=>i.Schema==name)||report.Target.CoverageLimits.Any(Scoped))return null;
            }
            else
            {
                // Bounded existing case: one already-equivalent parent heap,
                // one or two simple non-null PK/UQ keys, no other relation,
                // constraint or trigger. Its physical identity belongs to target.
                if(existing.Tables.Length!=1||existing.Columns.IsDefaultOrEmpty||existing.Columns.Length>32||
                    existing.Constraints.Length is <1 or >2||existing.Indexes.Length!=existing.Constraints.Length||
                    existing.TriggerOids.IsDefault||!existing.TriggerOids.IsEmpty)return null;
                var ep=existing.Tables[0];
                var sp=scope.Tables.SingleOrDefault(t=>t.Name==ep.Name);
                if(sp is null||ep.Oid<=0||ep.File<=0||ep.RowType<=0||ep.ArrayType<=0||ep.RowType==ep.ArrayType||
                    existing.Constraints.Select(c=>c.Oid).Distinct().Count()!=existing.Constraints.Length||
                    existing.Constraints.Select(c=>c.Name).Distinct(StringComparer.Ordinal).Count()!=existing.Constraints.Length||
                    existing.Constraints.Count(c=>c.Kind=="p")>1||
                    existing.Indexes.Select(i=>i.Oid).Append(ep.Oid).Distinct().Count()!=existing.Indexes.Length+1||
                    existing.Indexes.Select(i=>i.Name).Append(ep.Name).Distinct(StringComparer.Ordinal).Count()!=existing.Indexes.Length+1)return null;
                var spColumns=scope.Columns.Where(c=>c.TableOid==sp.Oid).OrderBy(c=>c.Position).ToArray();
                var epColumns=existing.Columns.OrderBy(c=>c.Position).ToArray();
                if(epColumns.Any(c=>c.TableOid!=ep.Oid||c.Version==0)||
                    !epColumns.Select(c=>(c.Position,c.Name,c.NotNull)).SequenceEqual(spColumns.Select(c=>(c.Position,c.Name,c.NotNull))))return null;
                var sc=scope.Constraints.Where(c=>c.TableOid==sp.Oid).ToArray();
                var sx=scope.Indexes.Where(i=>i.TableOid==sp.Oid).ToArray();
                if(sc.Length!=existing.Constraints.Length||sx.Length!=existing.Indexes.Length||
                    !scope.Constraints.Any(c=>c.Kind=="f"&&c.ReferenceTableOid==sp.Oid))return null;
                var pk=Table(sp.Oid);
                preserved.UnionWith([schema.Id,new ObjectKey(ObjectKind.Permission,name,"Schema:"+name).Id,
                    pk.Id,new ObjectKey(ObjectKind.Permission,name,"Table:"+pk.Name).Id]);
                preserved.UnionWith(spColumns.Select(c=>Column(sp.Oid,c.Name).Id));
                var parentProofs=new List<OrdinaryIndexProof>();
                var priorMarkers=new List<string>{ViewBaseEvidence(pk),UniqueTableEvidence(pk)};
                foreach(var ec in existing.Constraints)
                {
                    var ei=existing.Indexes.SingleOrDefault(i=>i.Oid==ec.BackingIndexOid);
                    var sourceKey=sc.SingleOrDefault(c=>c.Name==ec.Name);
                    if(ei is null||sourceKey is null||ec.Oid<=0||ei.Oid<=0||ei.File<=0||ec.Kind is not("p" or "u")||ec.TableOid!=ep.Oid||
                        ec.ReferenceTableOid!=0||ec.ReferenceColumn is not null||
                        ei.TableOid!=ep.Oid||ei.OwnerConstraintOid!=ec.Oid||ei.Name!=ec.Name||ei.Column!=ec.Column||
                        !ei.Unique||ei.Primary!=(ec.Kind=="p")||sourceKey.Kind!=ec.Kind||sourceKey.Column!=ec.Column||
                        sourceKey.NativeSql!=ec.NativeSql)return null;
                    var sourceIndex=sx.SingleOrDefault(i=>i.Oid==sourceKey.BackingIndexOid);
                    if(sourceIndex is null||sourceIndex.NativeSql!=ei.NativeSql||
                        sourceIndex.Name!=ei.Name||sourceIndex.Column!=ei.Column||sourceIndex.Unique!=ei.Unique||sourceIndex.Primary!=ei.Primary)return null;
                    var key=Key(sourceKey);preserved.Add(key.Id);
                    parentProofs.Add(new(name,pk.Name,ei.Name,owner,[ei.Column],false));
                    if(existing.Constraints.Length==1)
                    {
                        var referenceMarker=ReferenceKeyEvidence(key,ec.Column,ei.Name,ec.NativeSql,ei.NativeSql,ec.Kind);
                        if(referenceMarker is null)return null;
                        priorMarkers.Add(referenceMarker);
                    }
                }
                if(!preserved.SetEquals(right.Values.Where(o=>o.Key.Schema==name).Select(o=>o.Id))||
                    preserved.Any(id=>!created.TryGetValue(id,out var l)||!right.TryGetValue(id,out var r)||r.Key!=l.Key||
                        r.Definition!=l.Definition||r.Supported!=l.Supported||!SameDeps(r,l.Dependencies))||
                    right.Values.Any(o=>!preserved.Contains(o.Id)&&o.Dependencies.Any(preserved.Contains)))return null;
                if(!tn.Names.Where(n=>n.Schema==name).ToHashSet().SetEquals(new[]{new TypeNamespaceName(name,pk.Name),new TypeNamespaceName(name,"_"+pk.Name)})||
                    !tr.Names.Where(n=>n.Schema==name).ToHashSet().SetEquals(existing.Indexes.Select(i=>new RelationNamespaceName(name,i.Name,"i")).Append(new(name,pk.Name,"r")))||
                    ti.Indexes.Count(i=>i.Schema==name)!=parentProofs.Count||parentProofs.Any(p=>ti.Indexes.Count(i=>EqualIndexProof(i,p))!=1)||
                    !report.Target.CoverageLimits.Where(Scoped).Order(StringComparer.Ordinal).SequenceEqual(priorMarkers.Order(StringComparer.Ordinal)))return null;
                // Only the newly missing nodes may dispatch SQL; preserve every
                // pre-existing object instance in the predicted target catalog.
                foreach(var id in preserved)commands.Remove(id);
            }
            var actualTypes=right[TypeNamespaceKey.Id] with{Definition=ModelJson.Serialize(tn with{Names=OrderNamespace(tn.Names.Where(n=>n.Schema!=name).Concat(typeNames).ToImmutableArray())})};
            var actualRelations=right[RelationNamespaceKey.Id] with{Definition=ModelJson.Serialize(tr with{Names=OrderRelationNamespace(tr.Names.Where(n=>n.Schema!=name).Concat(relationNames).ToImmutableArray())})};
            var actualIndexes=right[IndexProofKey.Id] with{Definition=ModelJson.Serialize(ti with{Indexes=OrderIndexProof(ti.Indexes.Where(i=>i.Schema!=name).Concat(indexProofs).ToImmutableArray())})};
            var expected=CatalogSnapshot.Create(Engine.PostgreSql,right.Values.Where(o=>o.Id!=actualTypes.Id&&o.Id!=actualRelations.Id&&o.Id!=actualIndexes.Id)
                .Concat(created.Values.Where(o=>!preserved.Contains(o.Id))).Append(actualTypes).Append(actualRelations).Append(actualIndexes),
                report.Target.CoverageLimits.Where(m=>!Scoped(m)).Concat(explicitCoverage));
            var request=new SelectionRequest(report.SourceFingerprint,report.TargetFingerprint,[schema.Id],true,false,report.SourceEndpoint,report.TargetEndpoint);
            var graph=OrdinarySchemaGraph.Build(report,request,schema,members,wholeSchema:true);
            if(graph.Ordered.Any(n=>n.State!=(preserved.Contains(n.Id)?OrdinarySchemaState.Equivalent:OrdinarySchemaState.Absent))||
                graph.Ordered.Length!=members.Count)return null;
            var batches=graph.Ordered.Where(n=>commands.ContainsKey(n.Id)).Select(n=>commands[n.Id]).ToImmutableArray();
            if(batches.Length!=commands.Count)return null;
            var observed=scope with{Tables=scope.Tables.OrderBy(t=>t.Name,StringComparer.Ordinal).ToImmutableArray(),Columns=scope.Columns.OrderBy(c=>c.TableOid).ThenBy(c=>c.Position).ToImmutableArray(),
                Indexes=scope.Indexes.OrderBy(i=>i.TableOid).ThenBy(i=>i.Name,StringComparer.Ordinal).ToImmutableArray(),Constraints=scope.Constraints.OrderBy(c=>c.TableOid).ThenBy(c=>c.Name,StringComparer.Ordinal).ToImmutableArray(),TriggerOids=scope.TriggerOids.Order().ToImmutableArray()};
            var observedExisting=existing is null?null:existing with{Columns=existing.Columns.OrderBy(c=>c.Position).ToImmutableArray(),Indexes=existing.Indexes.OrderBy(i=>i.Name,StringComparer.Ordinal).ToImmutableArray(),Constraints=existing.Constraints.OrderBy(c=>c.Name,StringComparer.Ordinal).ToImmutableArray()};
            var digest=ModelJson.Hash(ModelJson.Serialize(new{Scope=existing is null?"pg_related_schema_projection_v1":"pg_existing_related_schema_projection_v1",schema,owner,Observed=observed,absent,observedExisting,observedSource,observedTarget,report.SourceEndpoint,report.TargetEndpoint,
                report.SourceFingerprint,report.TargetFingerprint,Expected=expected.Fingerprint,Graph=graph.ReviewSha256,Commands=batches}));
            return new(batches,owner,schema,scope.Tables.Select(t=>Table(t.Oid)).OrderBy(k=>k.Name,StringComparer.Ordinal).ToImmutableArray(),report.SourceFingerprint,report.TargetFingerprint,expected,graph,digest);
        }
        catch(Exception e) when(e is PlanBlockedException or JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or FormatException){return null;}
    }
}
