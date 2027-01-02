using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.PostgreSql;

if(args is ["--scalar-widen-native-lab"]){Environment.ExitCode=await PgScalarWidenNativeLab.Run();return;}
if(args is ["--scalar-widen-offline"]){PgScalarWidenOfflineTests.Run();return;}
if(args is ["--broad-append-native-lab"]){Environment.ExitCode=await PgBroadAppendNativeLab.Run();return;}
if(args is ["--preserve-history-default-web-offline"]){PgPreserveHistoryDefaultWebOffline.Run();return;}
if(args is ["--additional-default-web-offline"]){PgAdditionalDefaultWebOffline.Run();return;}
if(args is ["--additional-default-offline"]){PgAdditionalDefaultOffline.Run();return;}
if(args is ["--preserve-history-default-native-lab"]){Environment.ExitCode=await PgAdditionalDefaultNativeLab.RunPreserve();return;}
if(args is ["--mixed-additional-default-native-lab"]){Environment.ExitCode=await PgAdditionalDefaultNativeLab.RunMixed();return;}
if(args is ["--additional-default-native-lab"]){Environment.ExitCode=await PgAdditionalDefaultNativeLab.Run();return;}
if(args is ["--broad-default-native-lab"]){Environment.ExitCode=await PgBroadDefaultNativeLab.Run();return;}
if(args is ["--broad-default-web-offline"]){PgBroadDefaultWebOffline.Run();return;}
if(args is ["--broad-default-offline"]){PgBroadDefaultOfflineTests.Run();return;}
if(args is ["--empty-required-append-native-lab"]){Environment.ExitCode=await PgEmptyRequiredAppendNativeLab.Run();return;}
if(args is ["--empty-required-append-offline"]){PgEmptyRequiredAppendOfflineTests.Run();return;}
if(args is ["--broad-append-offline"]){PgBroadAppendOfflineTests.Run();return;}
if(args is ["--additional-append-web-offline"]){PgAdditionalAppendWebOffline.Run();return;}
if(args is ["--additional-append-offline"]){PgAdditionalAppendOfflineTests.Run();return;}
if(args is ["--additional-append-native-lab"]){Environment.ExitCode=await PgAdditionalAppendNativeLab.Run();return;}
if(args is ["--additional-scalar-offline"]){Environment.ExitCode=PgAdditionalScalarOffline.Run();return;}
if(args is ["--additional-scalar-native-lab"]){Environment.ExitCode=await PgAdditionalScalarNativeLab.Run();return;}
if(args is ["--nullable-append-native-lab"]){Environment.ExitCode=await PgNullableAppendNativeLab.Run();return;}
if(args is ["--nullable-append-offline"]){PgNullableAppendOfflineTests.Run();return;}
if(args is ["--parameterized-compound-identity-native-lab"]){Environment.ExitCode=await PgParameterizedCompoundIdentityNativeLab.Run();return;}
if(args is ["--variable-compound-table-native-lab"]){Environment.ExitCode=await PgVariableCompoundTableNativeLab.Run();return;}
if(args is ["--variable-compound-table-native-offline"]){Environment.ExitCode=PgVariableCompoundTableNativeLab.Offline();return;}
if(args is ["--variable-compound-table-admission-offline"]){Environment.ExitCode=await PgVariableCompoundTableNativeLab.AdmissionOffline(true);return;}
if(args is ["--variable-compound-table-closed-offline"]){Environment.ExitCode=await PgVariableCompoundTableNativeLab.AdmissionOffline(false);return;}
if(args is ["--parameterized-compound-identity-offline"]){Environment.ExitCode=PgParameterizedCompoundIdentityNativeLab.Offline();return;}

if(args is ["--populated-related-schema-native-lab"]){Environment.ExitCode=await PgPopulatedRelatedSchemaNativeLab.Run();return;}
if(args is ["--existing-composed-schema-native-lab"]){Environment.ExitCode=await PgExistingComposedSchemaNativeLab.Run();return;}
if(args is ["--existing-composed-schema-offline"]){
    const string sc="bg_schema_many";var sk=Schema(sc);var owner="dbcmp_writer";
    var common=new[]{Defaults(version:170012),Roles(),PgIndexEvidence(true,true)};
    string[] env=[PostgreSqlAdapter.SchemaEnvironmentEvidence,PostgreSqlAdapter.CheckEnvironmentEvidence,PostgreSqlAdapter.DefaultEnvironmentEvidence,
        PostgreSqlAdapter.ViewEnvironmentEvidence,PostgreSqlAdapter.UniqueEnvironmentEvidence,PostgreSqlAdapter.SingleTableSchemaEnvironmentEvidence];
    foreach(int count in new[]{2,3,7,32})
    {
        var tables=Enumerable.Range(0,count).Select(i=>new ObjectKey(ObjectKind.Table,sc,$"table_{i:D2}")).ToArray();
        var cols=tables.Select(t=>PgIndexColumn(t,"n")).ToArray();
        var more=tables.Zip(cols).SelectMany(x=>new[]{"PostgreSQL independent CHECK table: "+x.First.Id,
            "PostgreSQL independent DEFAULT column: "+x.Second.Key.Id,"PostgreSQL direct view base type context: "+x.First.Id,"PostgreSQL UNIQUE table outbound context: "+x.First.Id}).ToArray();
        var objects=new List<CatalogObject>(common){Obj(sk,new{Kind="schema"}),SchemaPermission(sc,owner)};
        foreach(var (manyTable,manyColumn) in tables.Zip(cols))objects.AddRange([PgIndexTable(manyTable),manyColumn,PgIndexPermission(manyTable)]);
        objects.Add(Namespace(tables.SelectMany(t=>new[]{(sc,"_"+t.Name),(sc,t.Name)}).ToArray()));objects.Add(PgRelationNames(true,tables.Select(t=>(sc,t.Name,"r")).ToArray()));
        var source=CatalogSnapshot.Create(Engine.PostgreSql,objects,[..env,..more]);var target=CatalogSnapshot.Create(Engine.PostgreSql,[..common,Namespace(),PgRelationNames(true),Obj(sk,new{Kind="schema"}),SchemaPermission(sc,owner)],[..env,PostgreSqlAdapter.EmptySchemaEvidence(sk.Id)]);
        var manyReport=PostgreSqlAdapter.Compare(source,target) with{SourceEndpoint=new("127.0.0.1:5432","dbcmp"),TargetEndpoint=new("127.0.0.1:5433","dbcmp")};
        var native=new PostgreSqlAdapter.IdentityEnvironment(new("dbcmp",1,"1234","127.0.0.1",5432),9,owner);
        var heaps=tables.Select((t,i)=>{long oid=100+i*10;return new PostgreSqlAdapter.ComposedSchemaHeap(new("127.0.0.1",5432,"dbcmp","1234",1,sc,t.Name,"n","_"+t.Name,9,oid,1,oid+1,oid+2,oid+3,170012,1),false);}).ToImmutableArray();
        var scope=new PostgreSqlAdapter.ComposedSchemaScope(native,heaps);
        var existing=new PostgreSqlAdapter.IdentityEnvironment(new("dbcmp",1,"5678","127.0.0.1",5433),10,owner);
        var endpoint=manyReport.TargetEndpoint!;
        var draft=PostgreSqlAdapter.BindExistingEmptyComposedSchemaDraft(manyReport,scope,existing,endpoint);
        Check(draft is not null&&!draft.Graph.CanApply&&draft.ExpectedTarget.Fingerprint==source.Fingerprint&&draft.Tables.SequenceEqual(tables),"PG existing exact projected namespace "+count);
        Check(draft!.Commands.Length==count&&draft.Commands.All(c=>c.StartsWith("CREATE TABLE ",StringComparison.Ordinal))&&draft.Graph.Ordered.Length==1+2*count&&draft.Graph.Ordered.Single(n=>n.Id==sk.Id).State==OrdinarySchemaState.Equivalent&&draft.Graph.Ordered.Where(n=>n.Id!=sk.Id).All(n=>n.State==OrdinarySchemaState.Absent),"PG existing graph equivalent root and exact new table batches "+count);
        Check(PostgreSqlAdapter.BindExistingEmptyComposedSchemaDraft(manyReport,scope with{Heaps=heaps.RemoveAt(0)},existing,endpoint) is null,"PG existing partial scope rejected "+count);
        Check(PostgreSqlAdapter.BindExistingEmptyComposedSchemaDraft(manyReport,scope,existing with{Database=native.Database},endpoint) is null,"PG existing same physical endpoint rejected "+count);
        Check(PostgreSqlAdapter.BindExistingEmptyComposedSchemaDraft(manyReport,scope,existing with{Owner="wrong_owner"},endpoint) is null,"PG existing owner mismatch rejected "+count);
        Check(PostgreSqlAdapter.BindExistingEmptyComposedSchemaDraft(manyReport,scope,existing with{NamespaceOid=0},endpoint) is null,"PG existing invalid namespace physical descriptor rejected "+count);
        Check(PostgreSqlAdapter.BindExistingEmptyComposedSchemaDraft(manyReport with{Target=CatalogSnapshot.Create(Engine.PostgreSql,target.Objects,env)},scope,existing,endpoint) is null,"PG existing missing empty marker rejected "+count);
        Check(PostgreSqlAdapter.BindExistingEmptyComposedSchemaDraft(manyReport with{Target=CatalogSnapshot.Create(Engine.PostgreSql,target.Objects.Append(PgIndexTable(tables[0])),target.CoverageLimits)},scope,existing,endpoint) is null,"PG populated target cannot enter empty namespace path "+count);
    }
    return;
}
if(args is ["--related-schema-projection-offline"]){
    const string sc="bg_related",owner="dbcmp_writer";var sk=Schema(sc);ObjectKey parent=new ObjectKey(ObjectKind.Table,sc,"parent"),child=new ObjectKey(ObjectKind.Table,sc,"child"),third=new ObjectKey(ObjectKind.Table,sc,"third");
    string[] env=[PostgreSqlAdapter.SchemaEnvironmentEvidence,PostgreSqlAdapter.CheckEnvironmentEvidence,PostgreSqlAdapter.DefaultEnvironmentEvidence,PostgreSqlAdapter.ViewEnvironmentEvidence,PostgreSqlAdapter.UniqueEnvironmentEvidence,PostgreSqlAdapter.PrimaryCreationEnvironmentEvidence,PostgreSqlAdapter.ForeignKeyEnvironmentEvidence,PostgreSqlAdapter.SingleTableSchemaEnvironmentEvidence];
    var sourceEndpoint=new EndpointIdentity("127.0.0.1:5432","dbcmp");var targetEndpoint=new EndpointIdentity("127.0.0.1:5433","dbcmp");
    var sourceEnv=new PostgreSqlAdapter.IdentityEnvironment(new("dbcmp",1,"1234","10.0.0.2",5432),9,owner);var absent=new PostgreSqlAdapter.SingleTableSchemaAbsence("127.0.0.1",5433,"dbcmp","5678",1,sc,170012);
    foreach(var (kind,nullable,withIndex,independentKey,twoParentKeys) in new[]{("p",true,true,false,false),("u",false,false,true,false),("p",false,false,false,false),("u",true,false,false,false),("p",true,true,false,true)})
    {
        var pc=WithDefault(PgIndexColumn(parent,"id"),null,false);var payload=twoParentKeys?WithDefault(PgIndexColumn(parent,"payload",2),null,false):PgIndexColumn(parent,"payload",2);var cc=WithDefault(PgIndexColumn(child,"parent_id"),null,nullable);var tc=WithDefault(PgIndexColumn(third,"n"),null,false);
        var pk=new ObjectKey(ObjectKind.Constraint,sc,"key_parent","parent");var fk=new ObjectKey(ObjectKind.Constraint,sc,"fk_child","child");var uk=new ObjectKey(ObjectKind.Constraint,sc,"key_third","third");
        string keySql=(kind=="p"?"PRIMARY KEY":"UNIQUE")+" (id)";string indexSql=$"CREATE UNIQUE INDEX key_parent ON {sc}.parent USING btree (id)";string fkSql=$"FOREIGN KEY (parent_id) REFERENCES {sc}.parent(id)";
        var pkObj=Obj(pk,new{Type=kind,Sql=keySql,Valid=true},true,parent.Id,pc.Id);var fkObj=Obj(fk,new{Type="f",Sql=fkSql,Valid=true,RiTriggers="OOOO"},true,child.Id,cc.Id,parent.Id,pc.Id,pk.Id);
        var srcObjs=new List<CatalogObject>{Defaults(version:170012),Roles(),Obj(sk,new{Kind="schema"}),SchemaPermission(sc,owner),PgIndexTable(parent),PgIndexPermission(parent),pc,payload,PgIndexTable(child),PgIndexPermission(child),cc,PgIndexTable(third),PgIndexPermission(third),tc,pkObj,fkObj};
        var relations=new List<(string Schema,string Name,string Kind)>{(sc,"parent","r"),(sc,"child","r"),(sc,"third","r"),(sc,"key_parent","i")};
        var proofs=new List<(string Schema,string Table,string Name,string Owner,string[] Keys,bool Ordinary)>{(sc,"parent","key_parent",owner,["id"],false)};
        var ids=new List<PostgreSqlAdapter.RelatedIndex>{new(400,100,401,"key_parent","id",true,kind=="p",500,indexSql)};
        var constraints=new List<PostgreSqlAdapter.RelatedConstraint>{new(500,100,"key_parent",kind,"id",400,0,null,keySql),new(501,110,"fk_child","f","parent_id",400,100,"id",fkSql)};
        if(twoParentKeys)
        {
            var k2=new ObjectKey(ObjectKind.Constraint,sc,"key_payload","parent");
            string x2=$"CREATE UNIQUE INDEX key_payload ON {sc}.parent USING btree (payload)";
            srcObjs.Add(Obj(k2,new{Type="u",Sql="UNIQUE (payload)",Valid=true},true,parent.Id,payload.Id));
            relations.Add((sc,"key_payload","i"));proofs.Add((sc,"parent","key_payload",owner,["payload"],false));
            ids.Add(new(430,100,431,"key_payload","payload",true,false,503,x2));
            constraints.Add(new(503,100,"key_payload","u","payload",430,0,null,"UNIQUE (payload)"));
        }
        var coverage=new List<string>(env);
        foreach(var t in new[]{parent,child,third})coverage.AddRange(["PostgreSQL direct view base type context: "+t.Id,"PostgreSQL UNIQUE table outbound context: "+t.Id]);
        if(withIndex){var ix=PgIndex(child,"ix_child","parent_id");srcObjs.Add(ix);relations.Add((sc,"ix_child","i"));proofs.Add((sc,"child","ix_child",owner,["parent_id"],true));ids.Add(new(410,110,411,"ix_child","parent_id",false,false,0,$"CREATE INDEX ix_child ON {sc}.child USING btree (parent_id)"));}
        if(independentKey){var thirdSql=$"CREATE UNIQUE INDEX key_third ON {sc}.third USING btree (n)";srcObjs.Add(Obj(uk,new{Type="u",Sql="UNIQUE (n)",Valid=true},true,third.Id,tc.Id));relations.Add((sc,"key_third","i"));proofs.Add((sc,"third","key_third",owner,["n"],false));ids.Add(new(420,120,421,"key_third","n",true,false,502,thirdSql));constraints.Add(new(502,120,"key_third","u","n",420,0,null,"UNIQUE (n)"));coverage.Add(PostgreSqlAdapter.ReferenceKeyEvidence(uk,"n","key_third","UNIQUE (n)",thirdSql,"u")!);}
        else coverage.AddRange(["PostgreSQL independent CHECK table: "+third.Id,"PostgreSQL independent DEFAULT column: "+tc.Id]);
        if(!nullable&&!withIndex)coverage.Add(PostgreSqlAdapter.ForeignKeyEvidence(fk,"parent_id","parent","id","key_parent",fkSql,keySql,indexSql,kind)!);
        srcObjs.AddRange([Namespace(new[]{parent,child,third}.SelectMany(t=>new[]{(sc,t.Name),(sc,"_"+t.Name)}).ToArray()),PgRelationNames(true,relations.ToArray()),PgIndexEvidence(true,true,proofs.ToArray())]);
        var src=CatalogSnapshot.Create(Engine.PostgreSql,srcObjs,coverage);var dst=CatalogSnapshot.Create(Engine.PostgreSql,[Defaults(version:170012),Roles(),Namespace(),PgRelationNames(true),PgIndexEvidence(true,true)],env);
        ComparisonReport Make(CatalogSnapshot a,CatalogSnapshot b)=>PostgreSqlAdapter.Compare(a,b) with{SourceEndpoint=sourceEndpoint,TargetEndpoint=targetEndpoint};
        var relatedReport=Make(src,dst);
        var scope=new PostgreSqlAdapter.RelatedSchemaScope(sourceEnv,[new(100,101,102,103,"parent"),new(110,111,112,113,"child"),new(120,121,122,123,"third")],
            [new(100,1,"id",true,1),new(100,2,"payload",twoParentKeys,1),new(110,1,"parent_id",!nullable,1),new(120,1,"n",true,1)],ids.ToImmutableArray(),constraints.ToImmutableArray(),[900,901,902,903]);
        var draft=PostgreSqlAdapter.BindRelatedSchemaClosedDraft(relatedReport,sk,scope,absent,sourceEndpoint);
        Check(draft is not null&&!draft.CanApply&&!draft.Graph.CanApply&&draft.ExpectedTarget.Fingerprint==src.Fingerprint,"PG related whole-schema exact predicted catalog/coverage "+kind+"/nullable:"+nullable+"/IX:"+withIndex+"/third key:"+independentKey);
        var parentPrimitives=srcObjs.Where(o=>o.Key.Schema==sc&&(o.Key.Kind==ObjectKind.Schema||
            o.Key.Kind==ObjectKind.Permission&&(o.Key.Name=="Schema:"+sc||o.Key.Name=="Table:parent")||o.Key==parent||o.Key.Parent=="parent")).ToList();
        var parentCoverage=new List<string>(env){ "PostgreSQL direct view base type context: "+parent.Id, "PostgreSQL UNIQUE table outbound context: "+parent.Id };
        if(!twoParentKeys)parentCoverage.Add(PostgreSqlAdapter.ReferenceKeyEvidence(pk,"id","key_parent",keySql,indexSql,kind)!);
        var existingObjects=new List<CatalogObject>{Defaults(version:170012),Roles(),Namespace((sc,"parent"),(sc,"_parent")),
            PgRelationNames(true,relations.Where(r=>r.Name=="parent"||r.Name=="key_parent"||r.Name=="key_payload").ToArray()),
            PgIndexEvidence(true,true,proofs.Where(p=>p.Table=="parent").ToArray())};
        existingObjects.AddRange(parentPrimitives);
        var existingCatalog=CatalogSnapshot.Create(Engine.PostgreSql,existingObjects,parentCoverage);
        var existingReport=Make(src,existingCatalog);
        var existingEnv=new PostgreSqlAdapter.IdentityEnvironment(new("dbcmp",1,"5678","10.0.0.3",5432),19,owner);
        var targetIndexes=scope.Indexes.Where(i=>i.TableOid==100).Select(i=>i with{Oid=i.Oid+1000,File=i.File+1000,TableOid=200,OwnerConstraintOid=i.OwnerConstraintOid+1000}).ToImmutableArray();
        var targetKeys=scope.Constraints.Where(c=>c.TableOid==100).Select(c=>c with{Oid=c.Oid+1000,TableOid=200,BackingIndexOid=c.BackingIndexOid+1000}).ToImmutableArray();
        var existingScope=new PostgreSqlAdapter.RelatedSchemaScope(existingEnv,[new(200,201,202,203,"parent")],
            scope.Columns.Where(c=>c.TableOid==100).Select(c=>c with{TableOid=200,Version=9}).ToImmutableArray(),targetIndexes,targetKeys,[]);
        var existingDraft=PostgreSqlAdapter.BindExistingRelatedSchemaClosedDraft(existingReport,sk,scope,existingScope,sourceEndpoint,targetEndpoint);
        Check(existingDraft is not null&&existingDraft.ExpectedTarget.Fingerprint==src.Fingerprint&&existingDraft.Commands.Length==draft!.Commands.Length-(2+targetKeys.Length),
            "PG existing equivalent parent predicts full target "+kind+"/two keys:"+twoParentKeys);
        Check(existingDraft!.Commands.All(c=>!c.Contains("CREATE SCHEMA")&&!c.StartsWith("CREATE TABLE \"bg_related\".\"parent\"")&&!c.StartsWith("ALTER TABLE \"bg_related\".\"parent\""))&&
            existingDraft.Graph.Ordered.Where(n=>n.State==OrdinarySchemaState.Equivalent).Select(n=>n.Id).ToHashSet().SetEquals(parentPrimitives.Where(o=>o.Key.Kind!=ObjectKind.Permission).Select(o=>o.Id)),
            "PG existing exact equivalent nodes, no parent/schema SQL");
        Check(PostgreSqlAdapter.BindExistingRelatedSchemaClosedDraft(existingReport,sk,scope,existingScope with{Columns=existingScope.Columns.RemoveAt(1)},sourceEndpoint,targetEndpoint) is null,
            "PG existing missing parent column rejected");
        Check(PostgreSqlAdapter.BindExistingRelatedSchemaClosedDraft(existingReport,sk,scope,existingScope with{TriggerOids=[777]},sourceEndpoint,targetEndpoint) is null,
            "PG existing unexpected trigger rejected");
        Check(PostgreSqlAdapter.BindExistingRelatedSchemaClosedDraft(existingReport,sk,scope,existingScope with{Indexes=existingScope.Indexes.SetItem(0,existingScope.Indexes[0] with{OwnerConstraintOid=123})},sourceEndpoint,targetEndpoint) is null,
            "PG existing stale backing ownership rejected");
        Check(PostgreSqlAdapter.BindExistingRelatedSchemaClosedDraft(existingReport,sk,scope,existingScope with{Environment=sourceEnv},sourceEndpoint,targetEndpoint) is null,
            "PG existing same physical database rejected");
        Check(PostgreSqlAdapter.BindExistingRelatedSchemaClosedDraft(existingReport,sk,scope,existingScope,sourceEndpoint,new("wrong","dbcmp")) is null,
            "PG existing stale target endpoint rejected");
        var targetCollision=CatalogSnapshot.Create(Engine.PostgreSql,existingCatalog.Objects.Append(PgIndexTable(new ObjectKey(ObjectKind.Table,sc,"extra"))),existingCatalog.CoverageLimits);
        Check(PostgreSqlAdapter.BindExistingRelatedSchemaClosedDraft(Make(src,targetCollision),sk,scope,existingScope,sourceEndpoint,targetEndpoint) is null,
            "PG existing target-only object rejected");
        var targetMixed=CatalogSnapshot.Create(Engine.PostgreSql,existingCatalog.Objects.Select(o=>o.Id==payload.Id?WithDefault(payload,null,twoParentKeys):o),existingCatalog.CoverageLimits);
        Check(PostgreSqlAdapter.BindExistingRelatedSchemaClosedDraft(Make(src,targetMixed),sk,scope,existingScope,sourceEndpoint,targetEndpoint) is null,
            "PG existing changed parent nullability rejected");
        var targetMarkerMissing=CatalogSnapshot.Create(Engine.PostgreSql,existingCatalog.Objects,existingCatalog.CoverageLimits.Where(m=>m!="PostgreSQL direct view base type context: "+parent.Id));
        Check(PostgreSqlAdapter.BindExistingRelatedSchemaClosedDraft(Make(src,targetMarkerMissing),sk,scope,existingScope,sourceEndpoint,targetEndpoint) is null,
            "PG existing incomplete prior marker rejected");
        var targetChangedId=existingScope with{Tables=[existingScope.Tables[0] with{File=204}]};
        Check(PostgreSqlAdapter.BindExistingRelatedSchemaClosedDraft(existingReport,sk,scope,targetChangedId,sourceEndpoint,targetEndpoint)?.Digest!=existingDraft.Digest,
            "PG existing target physical identity binds reviewed digest");
        var d=draft!;var fkNode=d.Graph.Ordered.Single(n=>n.Id==fk.Id);Check(fkNode.Dependencies.ToHashSet().SetEquals([child.Id,parent.Id,cc.Id,pc.Id,pk.Id])&&d.Graph.Ordered.Count(n=>n.Kind==OrdinarySchemaKind.BackingIndex)==0,"PG related graph implicit key proof, no fabricated backing node");
        Check(d.Commands.Length==1+3+constraints.Count+(withIndex?1:0)&&d.Commands.Any(c=>c=="ALTER TABLE \"bg_related\".\"child\" ADD CONSTRAINT \"fk_child\" FOREIGN KEY (\"parent_id\") REFERENCES \"bg_related\".\"parent\" (\"id\") ON UPDATE NO ACTION ON DELETE NO ACTION;")&&d.Commands.Any(c=>c.Contains("\"payload\" integer"))&&d.Commands[^1].Contains("FOREIGN KEY"),"PG related exact reviewed typed graph commands incl multi-column table and FK last");
        var shuffled=scope with{Tables=scope.Tables.Reverse().ToImmutableArray(),Columns=scope.Columns.Reverse().ToImmutableArray(),Indexes=scope.Indexes.Reverse().ToImmutableArray(),Constraints=scope.Constraints.Reverse().ToImmutableArray(),TriggerOids=scope.TriggerOids.Reverse().ToImmutableArray()};
        Check(PostgreSqlAdapter.BindRelatedSchemaClosedDraft(relatedReport,sk,shuffled,absent,sourceEndpoint)?.Digest==d.Digest,"PG related canonical digest despite observation ordering");
        Check(PostgreSqlAdapter.BindRelatedSchemaClosedDraft(relatedReport,sk,scope with{TriggerOids=scope.TriggerOids.RemoveAt(0)},absent,sourceEndpoint) is null,"PG related missing RI trigger evidence rejected");
        Check(PostgreSqlAdapter.BindRelatedSchemaClosedDraft(relatedReport,sk,scope with{Constraints=scope.Constraints.Select(x=>x.Kind=="f"?x with{NativeSql=x.NativeSql+" ON DELETE CASCADE"}:x).ToImmutableArray()},absent,sourceEndpoint) is null,"PG related unsafe native FK definition rejected");
        Check(PostgreSqlAdapter.BindRelatedSchemaClosedDraft(relatedReport,sk,scope with{Indexes=scope.Indexes.Select(x=>x.OwnerConstraintOid==500?x with{OwnerConstraintOid=0}:x).ToImmutableArray()},absent,sourceEndpoint) is null,"PG related implicit index cannot become autonomous");
        Check(PostgreSqlAdapter.BindRelatedSchemaClosedDraft(relatedReport,sk,scope with{Columns=scope.Columns.RemoveAt(1)},absent,sourceEndpoint) is null,"PG related omitted observed physical column rejected");
        Check(PostgreSqlAdapter.BindRelatedSchemaClosedDraft(relatedReport,sk,scope,absent with{SystemId="1234"},sourceEndpoint) is null,"PG related same physical endpoint rejected");
        Check(PostgreSqlAdapter.BindRelatedSchemaClosedDraft(relatedReport,sk,scope,absent,new("wrong","dbcmp")) is null,"PG related stale source endpoint rejected");
        var forged=CatalogSnapshot.Create(Engine.PostgreSql,src.Objects,src.CoverageLimits.Append(PostgreSqlAdapter.ReferenceKeyEvidence(pk,"id","key_parent",keySql,indexSql,kind)!));
        Check(PostgreSqlAdapter.BindRelatedSchemaClosedDraft(Make(forged,dst),sk,scope,absent,sourceEndpoint) is null,"PG related does not fabricate independent key coverage for referenced key");
        var badIndex=CatalogSnapshot.Create(Engine.PostgreSql,src.Objects.Select(o=>o.Id==PgIndexEvidence(true,true).Id?PgIndexEvidence(true,true,proofs.Select(p=>p.Name=="key_parent"?(p.Schema,p.Table,p.Name,p.Owner,p.Keys,true):p).ToArray()):o),src.CoverageLimits);
        Check(PostgreSqlAdapter.BindRelatedSchemaClosedDraft(Make(badIndex,dst),sk,scope,absent,sourceEndpoint) is null,"PG related contradictory owned index evidence rejected");
    }
    return;
}
if(args is ["--populated-parent-witness-offline"]){
    var a=new PostgreSqlAdapter.ExistingParentWitness(2,new string('A',64));
    Check(PostgreSqlAdapter.SameParentWitness(a,a with{}),"identical bounded canonical parent witnesses accepted");
    Check(!PostgreSqlAdapter.SameParentWitness(a,a with{Count=3}),"different row count rejected");
    Check(!PostgreSqlAdapter.SameParentWitness(a,a with{Digest=new string('B',64)}),"different row content rejected");
    Check(!PostgreSqlAdapter.SameParentWitness(a,null),"missing restored witness rejected");
    Check(!PostgreSqlAdapter.SameParentWitness(a,a with{Digest="secret"}),"malformed witness rejected");
    Check(!PostgreSqlAdapter.SameParentWitness(a,a with{Count=1000001}),"excessive row count rejected");
    Check(!PostgreSqlAdapter.SameParentWitness(a with{Digest=new string('z',64)},a with{Digest=new string('z',64)}),"noncanonical digest rejected");
    bool Boundary(string? owner="owner",string? source="source-reader",string? target="target-reader",string? writer="owner",string? restore="owner",string? sc="source-cluster",string? tc="target-cluster",string? rc="restore-cluster")=>
        PostgreSqlAdapter.PopulatedOwnerBoundary(owner,source,target,writer,restore,sc,tc,rc);
    Check(Boundary(),"same owner name accepted only with independent restore cluster");
    Check(!Boundary(rc:"target-cluster"),"restore on target cluster rejected");
    Check(!Boundary(rc:"source-cluster"),"restore on source cluster rejected");
    Check(!Boundary(source:"owner"),"owner cannot be source metadata reader");
    Check(!Boundary(target:"owner"),"owner cannot be destination metadata reader");
    Check(!Boundary(restore:"other"),"restore must authenticate as owner");
    Check(!Boundary(writer:"other"),"target witness must authenticate as owner");
    Check(!Boundary(rc:null),"missing physical identity rejected");
    return;
}
if(args is ["--related-schema-native-lab"]){Environment.ExitCode=await PgRelatedSchemaNativeLab.Run();return;}
if(args is ["--composed-schema-native-lab"]){Environment.ExitCode=await PgComposedSchemaNativeLab.Run();return;}
if(args is ["--composed-schema-offline"]){
    const string sc="bg_schema_many";var sk=Schema(sc);var owner="dbcmp_writer";
    var common=new[]{Defaults(version:170012),Roles(),PgIndexEvidence(true,true)};
    string[] env=[PostgreSqlAdapter.SchemaEnvironmentEvidence,PostgreSqlAdapter.CheckEnvironmentEvidence,PostgreSqlAdapter.DefaultEnvironmentEvidence,
        PostgreSqlAdapter.ViewEnvironmentEvidence,PostgreSqlAdapter.UniqueEnvironmentEvidence,PostgreSqlAdapter.SingleTableSchemaEnvironmentEvidence];
    foreach(int count in new[]{2,3,7,32})
    {
        var tables=Enumerable.Range(0,count).Select(i=>new ObjectKey(ObjectKind.Table,sc,$"table_{i:D2}")).ToArray();
        var cols=tables.Select(t=>PgIndexColumn(t,"n")).ToArray();
        var more=tables.Zip(cols).SelectMany(x=>new[]{"PostgreSQL independent CHECK table: "+x.First.Id,
            "PostgreSQL independent DEFAULT column: "+x.Second.Key.Id,"PostgreSQL direct view base type context: "+x.First.Id,"PostgreSQL UNIQUE table outbound context: "+x.First.Id}).ToArray();
        var objects=new List<CatalogObject>(common){Obj(sk,new{Kind="schema"}),SchemaPermission(sc,owner)};
        foreach(var (manyTable,manyColumn) in tables.Zip(cols))objects.AddRange([PgIndexTable(manyTable),manyColumn,PgIndexPermission(manyTable)]);
        objects.Add(Namespace(tables.SelectMany(t=>new[]{(sc,"_"+t.Name),(sc,t.Name)}).ToArray()));objects.Add(PgRelationNames(true,tables.Select(t=>(sc,t.Name,"r")).ToArray()));
        var source=CatalogSnapshot.Create(Engine.PostgreSql,objects,[..env,..more]);var target=CatalogSnapshot.Create(Engine.PostgreSql,[..common,Namespace(),PgRelationNames(true)],env);
        var manyReport=PostgreSqlAdapter.Compare(source,target) with{SourceEndpoint=new("127.0.0.1:5432","dbcmp"),TargetEndpoint=new("127.0.0.1:5433","dbcmp")};
        var native=new PostgreSqlAdapter.IdentityEnvironment(new("dbcmp",1,"1234","127.0.0.1",5432),9,owner);
        var heaps=tables.Select((t,i)=>{long oid=100+i*10;return new PostgreSqlAdapter.ComposedSchemaHeap(new("127.0.0.1",5432,"dbcmp","1234",1,sc,t.Name,"n","_"+t.Name,9,oid,1,oid+1,oid+2,oid+3,170012,1),false);}).ToImmutableArray();
        var scope=new PostgreSqlAdapter.ComposedSchemaScope(native,heaps);var absent=new PostgreSqlAdapter.SingleTableSchemaAbsence("127.0.0.1",5433,"dbcmp","5678",1,sc,170012);
        var draft=PostgreSqlAdapter.BindComposedSchemaClosedDraft(manyReport,scope,absent);
        Check(!PostgreSqlAdapter.ComposedSchemaNativeGatePassed&&draft is not null&&draft.ExpectedTarget.Fingerprint==source.Fingerprint&&draft.Tables.SequenceEqual(tables),"PG composed exact expected namespace "+count);
        Check(draft!.Commands.Length==count+1&&draft.Commands[0]=="CREATE SCHEMA \"bg_schema_many\" AUTHORIZATION \"dbcmp_writer\";"&&draft.Graph.Ordered.Length==1+2*count&&draft.Graph.Ordered.All(n=>n.State==OrdinarySchemaState.Absent),"PG graph and typed batches "+count);
        Check(PostgreSqlAdapter.BindComposedSchemaClosedDraft(manyReport,scope with{Heaps=heaps.RemoveAt(0)},absent) is null,"PG partial scope rejected "+count);
        Check(PostgreSqlAdapter.BindComposedSchemaClosedDraft(manyReport with{Source=CatalogSnapshot.Create(Engine.PostgreSql,source.Objects,source.CoverageLimits.Where(x=>x!=more[^1]))},scope,absent) is null,"PG missing independent metadata rejected "+count);
        Check(PostgreSqlAdapter.BindComposedSchemaClosedDraft(manyReport,scope,absent with{SystemId="1234"}) is null,"PG same physical endpoint rejected "+count);
    }
    return;
}
if (args is ["--cluster-native-execution-lab"]){Environment.ExitCode=await PgClusterNativeExecutionLab.Run();return;}
if (args is ["--cluster-product-readonly-lab"]){Environment.ExitCode=await PgClusterProductReadOnlyLab.Run();return;}
if (args is ["--cluster-primary-missing-offline"]){Environment.ExitCode=PgClusterPrimaryMissingOffline.Run();return;}
if (args is ["--cluster-missing-key-native-execution-lab"]){Environment.ExitCode=await PgClusterMissingKeyNativeExecutionLab.Run();return;}
if (args is ["--cluster-missing-key-rollback-lab"]){Environment.ExitCode=await PgClusterMissingKeyRollbackLab.Run();return;}
if (args is ["--manual-default-positive-review-lab"]){Environment.ExitCode=await PgManualDefaultPositiveReviewLab.Run();return;}
if (args is ["--add-default-writer-protection-offline"]){Environment.ExitCode=PgAddDefaultWriterProtectionOffline.Run();return;}
if (args is ["--add-default-writer-rollback-lab"]){Environment.ExitCode=await PgAddDefaultWriterRollbackLab.Run();return;}
if (args is ["--schema-scope-capability-offline"]){Environment.ExitCode=PgSchemaScopeCapabilityOffline.Run();return;}
if (args is ["--ordinary-table-components-offline"]){Environment.ExitCode=PgOrdinaryTableComponentsOffline.Run();return;}
if (args is ["--ordinary-table-commands-offline"]){Environment.ExitCode=PgOrdinaryTableCommandsOffline.Run();return;}
if (args is ["--native-widening-offline"]){Environment.ExitCode=PgNativeWideningOffline.Run();return;}
if (args is ["--native-nullability-offline"]){Environment.ExitCode=PgNativeNullabilityOffline.Run();return;}
if (args is ["--fill-product-web-offline"]){PgFillProductWebOffline.Run();return;}
if(args is ["--empty-required-append-web-offline"]){PgEmptyRequiredAppendWebOffline.Run();return;}
if (args is ["--broad-append-web-offline"]){PgBroadAppendWebOffline.Run();return;}
if (args is ["--direct-null-product-web-offline"]){PgDirectNullProductWebOffline.Run();return;}
if (args is ["--additional-null-product-web-offline"]){PgAdditionalNullProductWebOffline.Run();return;}
if (args is ["--broad-direct-null-offline"]){Environment.ExitCode=PgBroadDirectNullOffline.Run();return;}
if (args is ["--broad-direct-null-native-lab"]){Environment.ExitCode=await PgBroadDirectNullNativeLab.Run();return;}
if (args is ["--additional-direct-null-native-lab"]){Environment.ExitCode=await PgAdditionalDirectNullNativeLab.Run();return;}
if (args is ["--additional-direct-null-offline"]){Environment.ExitCode=PgAdditionalDirectNullOffline.Run();return;}
if (args is ["--native-null-fill-effect-offline"]){Environment.ExitCode=PgNativeNullFillEffectOffline.Run();return;}
if (args is ["--broad-null-fill-effect-offline"]){Environment.ExitCode=PgBroadNullFillEffectOffline.Run();return;}
if (args is ["--broad-null-fill-native-lab"]){Environment.ExitCode=await PgBroadNullFillLab.Run();return;}
if (args is ["--additional-null-fill-native-lab"]){Environment.ExitCode=await PgAdditionalNullFillLab.Run();return;}
if (args is ["--additional-null-fill-effect-offline"]){Environment.ExitCode=PgAdditionalNullFillOffline.Run();return;}
if (args is ["--native-null-fill-lab"]){Environment.ExitCode=await PgNativeNullFillLab.Run();return;}
if (args is ["--direct-null-native-lab"]){Environment.ExitCode=await PgDirectNullNativeLab.Run();return;}
if (args is ["--required-default-effect-offline"]){Environment.ExitCode=PgRequiredDefaultEffectOffline.Run();return;}
if (args is ["--required-default-native-lab"]){Environment.ExitCode=await PgRequiredDefaultNativeLab.Run();return;}
if (args is ["--native-scalar-link-offline"]){Environment.ExitCode=PgNativeScalarLinkOffline.Run();return;}
if (args is ["--existing-default-protection-offline"]){Environment.ExitCode=await PgExistingDefaultProtectionOffline.Run();return;}
if (args is ["--drop-protection-offline"]){Environment.ExitCode=PgDropProtectionOffline.Run();return;}
if (args is ["--date-protection-identity-offline"]){Environment.ExitCode=PgDateProtectionIdentityOffline.Run();return;}
if (args is ["--global-default-projection-native-lab"]){Environment.ExitCode=await PgGlobalDefaultProjectionNativeLab.Run();return;}
if (args is ["--global-default-projection-offline"]){Environment.ExitCode=PgGlobalDefaultProjectionOffline.Run();return;}


if (args is ["--compound-identity-offline"]){Environment.ExitCode=PgCompoundIdentityNativeLab.Offline();return;}
if (args is ["--compound-identity-variant-writer-rollback-lab"]){Environment.ExitCode=await PgCompoundIdentityNativeLab.WriterRollbackVariants();return;}
if (args is ["--compound-identity-variant-review-lab"]){Environment.ExitCode=await PgCompoundIdentityNativeLab.ReviewVariantsOnly();return;}
if (args is ["--compound-identity-review-lab"]){Environment.ExitCode=await PgCompoundIdentityNativeLab.ReviewOnly();return;}
if (args is ["--compound-identity-native-lab"]){Environment.ExitCode=await PgCompoundIdentityNativeLab.Run();return;}
if (args is ["--null-fill-pipeline"] or ["--null-fill-observe"] or ["--null-fill-draft"] or ["--null-fill-read"] or ["--null-fill-review"] or ["--null-fill-boundary"])
{
    var heap = new ObjectKey(ObjectKind.Table, "lab", "scores");
    var field = PgIndexColumn(heap, "score");
    CatalogSnapshot Side(bool required, string? literal = "7", bool proof = true)
    {
        var evidence = new List<string> { PostgreSqlAdapter.ViewEnvironmentEvidence,
            PostgreSqlAdapter.UniqueEnvironmentEvidence, "PostgreSQL direct view base type context: " + heap.Id,
            "PostgreSQL UNIQUE table outbound context: " + heap.Id };
        if (proof) evidence.Add(PdEvidence(field));
        return PdSnap([Obj(Schema("lab"), new { Kind = "schema" }), SchemaPermission("lab"), Defaults(), Roles(),
            PgIndexTable(heap), PgIndexPermission(heap), WithDefault(field, literal, !required)],
            heap, field.Key, true, true, evidence.ToArray());
    }
    ComparisonReport Pair(CatalogSnapshot source, CatalogSnapshot target) =>
        PostgreSqlAdapter.Compare(source, target) with { SourceEndpoint = new("left","lab"), TargetEndpoint = new("right","lab") };
    SelectionRequest Request(ComparisonReport r) => Select(r, false, field.Id) with
        { SourceEndpoint = r.SourceEndpoint, TargetEndpoint = r.TargetEndpoint };
    var pair = Pair(Side(true), Side(false));
    var selection = Request(pair);
    ImmutableArray<int?> rows = [null, -2, 7, null, 0];
    ImmutableArray<int?> filled = [7, 0, 7, -2, 7];
    if (args[0] is "--null-fill-observe" or "--null-fill-pipeline")
    {
        PostgreSqlAdapter.RemoveDefaultObservation SideProof(string cluster) =>
            new(field.Id, cluster, 21, "lab", "reader", "dbcmp_writer", 32, "123:(0,1)", "124:(1,1)", 7,
                new(field.Id, 31, 1, PostgreSqlAdapter.MissingValueKind.Absent, null), new(null, null), new(30, 31, 33, 34));
        var left = SideProof("101");
        var right = SideProof("102");
        var proof = PostgreSqlAdapter.MatchFillDefaults(pair, selection, left, right);
        if (args[0] == "--null-fill-pipeline")
        {
            var classified = PostgreSqlAdapter.NullFillReview.Classify(pair, selection, "physical", proof!);
            Check(classified.Rows.Single(r=>r.Id==field.Id).Selectable, "Qualified difference selected");
            Check(!pair.Rows.Single(r=>r.Id==field.Id).Selectable, "Raw comparison unchanged");
            Check(PostgreSqlAdapter.NullFillReview.CandidateRequests(pair).SelectMany(r=>r.ObjectIds).SequenceEqual([field.Id]),"Legacy fill singleton selected by its own proof");
            var unrelatedTable=new ObjectKey(ObjectKind.Table,"lab","unrelated");
            var unrelatedSource=PgIndexColumn(unrelatedTable,"value",1,"integer");
            var unrelatedTarget=PgIndexColumn(unrelatedTable,"value",1,"bigint");
            CatalogSnapshot Unrelated(CatalogSnapshot snap,CatalogObject column)=>CatalogSnapshot.Create(Engine.PostgreSql,
                snap.Objects.Concat([PgIndexTable(unrelatedTable),PgIndexPermission(unrelatedTable),column]),snap.CoverageLimits);
            var legacyMixed=Pair(Unrelated(Side(true),unrelatedSource),Unrelated(Side(false),unrelatedTarget));
            Check(legacyMixed.Differences.Count(d=>!d.ExportSupported&&d.Key.Kind==ObjectKind.Column&&d.Action==ChangeAction.Change)>=2,
                "Legacy fixture has unrelated unsupported changed column");
            Check(PostgreSqlAdapter.NullFillReview.CandidateRequests(legacyMixed).SelectMany(r=>r.ObjectIds).SequenceEqual([field.Id]),
                "Unrelated unsupported change cannot hide exact legacy fill candidate");
            var mixedSelection=Request(legacyMixed);var mixedProof=PostgreSqlAdapter.MatchFillDefaults(legacyMixed,mixedSelection,left,right);
            var mixedClassified=PostgreSqlAdapter.NullFillReview.Classify(legacyMixed,mixedSelection,"physical",mixedProof!);
            Check(mixedClassified.Rows.Single(r=>r.Id==field.Id).Selectable&&!mixedClassified.Rows.Single(r=>r.Id==unrelatedSource.Id).Selectable,
                "Legacy native evidence promotes only the selected column in mixed comparison");
            Check(Planning.CloseSelection(mixedClassified,mixedSelection).SequenceEqual([field.Id])&&
                PostgreSqlAdapter.NullFillReview.CandidateRequests(mixedClassified).IsEmpty,
                "Legacy mixed review remains one exact operation and does not reclassify promoted deltas");
            var secondTable=new ObjectKey(ObjectKind.Table,"lab","scores_second");
            var secondField=PgIndexColumn(secondTable,"score");
            CatalogSnapshot Second(CatalogSnapshot snap,bool required)
            {
                var column=WithDefault(secondField,"7",!required);
                return CatalogSnapshot.Create(Engine.PostgreSql,snap.Objects.Concat([PgIndexTable(secondTable),PgIndexPermission(secondTable),column]),
                    snap.CoverageLimits.Concat(["PostgreSQL independent CHECK table: "+secondTable.Id,"PostgreSQL independent DEFAULT column: "+secondField.Id,
                        "PostgreSQL direct view base type context: "+secondTable.Id,"PostgreSQL UNIQUE table outbound context: "+secondTable.Id,PdEvidence(secondField)]));
            }
            var two=Pair(Second(Side(true),true),Second(Side(false),false));
            var requests=PostgreSqlAdapter.NullFillReview.CandidateRequests(two);
            Check(requests.Length==2&&requests.All(r=>r.ObjectIds.Length==1)&&requests.SelectMany(r=>r.ObjectIds).ToHashSet(StringComparer.Ordinal).SetEquals([field.Id,secondField.Id]),
                "Two valid independent legacy fills each receive their own single-column request");
            var firstRequest=Request(two);var firstProof=PostgreSqlAdapter.MatchFillDefaults(two,firstRequest,left,right);
            var firstPromoted=PostgreSqlAdapter.NullFillReview.Classify(two,firstRequest,"physical",firstProof!);
            Check(firstPromoted.Rows.Single(r=>r.Id==field.Id).Selectable&&!firstPromoted.Rows.Single(r=>r.Id==secondField.Id).Selectable&&
                PostgreSqlAdapter.NullFillReview.CandidateRequests(firstPromoted).SelectMany(r=>r.ObjectIds).SequenceEqual([secondField.Id]),
                "Qualifying first fill cannot consume or fabricate independent proof for second");
            Check(Planning.CloseSelection(classified, selection).SequenceEqual([field.Id]), "Normal exact selection");
            var refusedGeneric = false;
            try { PostgreSqlAdapter.Plan(classified, selection); }
            catch (PlanBlockedException e) { refusedGeneric = e.Code == "pg_fill_review"; }
            Check(refusedGeneric, "Generic export refused");
            var reviewed = PostgreSqlAdapter.NullFillReview.Bind(classified,selection,"physical",rows,proof)!;
            var fillPlan = reviewed.Plan();
            Check(fillPlan.Script == "-- Bluegate PostgreSQL NULL fill review only\n-- " + reviewed.Update + "\n-- " + reviewed.Tighten + "\n", "Ordered review only");
            Check(fillPlan.Warnings.Contains(reviewed.Effect) && reviewed.Affected==2,"Explicit reviewed effect");
            Check(fillPlan.PlanSha256==PostgreSqlAdapter.NullFillReview.Bind(classified,selection,"physical",rows.Reverse().ToImmutableArray(),proof)!.Plan().PlanSha256,"Stable review");
            Check(fillPlan.PlanSha256!=PostgreSqlAdapter.NullFillReview.Bind(classified,selection,"physical",[null,null,1,7,0],proof)!.Plan().PlanSha256,"Same counts with different values invalidate approval");
            Check(reviewed.Accepts(fillPlan, reviewed.Effect, true), "Exact effect and approval");
            Check(!reviewed.Accepts(fillPlan, reviewed.Effect, false),"Explicit consent required");
            Check(!reviewed.Accepts(fillPlan, null, true),"Missing effect refused");
            Check(!PostgreSqlAdapter.NullFillReview.Bind(pair,selection,"physical",rows)!.Accepts(fillPlan,reviewed.Effect,true),
                "Draft without evidence cannot dispatch");
            Check(reviewed.Preserved("physical",pair.Source,Side(true),2,filled),"Exact after state");
            Check(!reviewed.Preserved("physical",pair.Source,Side(true),2,[7,7,7,7,0]),"Unrelated values preserved");
            return;
        }
        Check(proof is not null, "Typed pair with matching literal");
        Check(proof == PostgreSqlAdapter.MatchFillDefaults(pair, selection, left, right with { }), "Stable evidence");
        Check(proof != PostgreSqlAdapter.MatchFillDefaults(pair, selection, left, right with { DefaultOid = 40 }), "Identity retained");
        Check(PostgreSqlAdapter.MatchFillDefaults(pair, selection, left, right with { Literal = 8 }) is null, "Same literal required");
        Check(PostgreSqlAdapter.MatchFillDefaults(pair, selection, left, null) is null, "Both observations required");
        Check(PostgreSqlAdapter.MatchFillDefaults(pair, selection, left, right with { Historical = right.Historical with { AttributeNumber = 2 } }) is null, "Column association required");
        Check(PostgreSqlAdapter.MatchFillDefaults(pair, selection, left, right with { Owner = "other" }) is null, "Owner bound");
        Check(!pair.Rows.Single(r=>r.Id==field.Id).Selectable && !PostgreSqlAdapter.AddDefaultCatalogWitnessNativeGatePassed, "Observation alone cannot select");
        return;
    }
    if (args[0] == "--null-fill-boundary")
    {
        Check(PostgreSqlAdapter.NullFillReview.Candidate(pair, selection) == field.Key,
            "Strict fill accepts the synthetic pair with both literal proofs");
        var absent = Pair(Side(true), Side(false, null, false));
        Check(PostgreSqlAdapter.NullFillReview.Candidate(absent, Request(absent)) is null,
            "Fill requires an existing destination DEFAULT");
        using var definition = System.Text.Json.JsonDocument.Parse(pair.Target.Objects.Single(o => o.Id == field.Id).Definition);
        var expression = definition.RootElement.GetProperty("default").GetString();
        Check(expression == "7", "Destination expression comes from the selected column");
        // Exercise the two expression slots checked by Capture.Complete. Identical
        // projections isolate the absence requirement from any representation change.
        foreach (var index in new[] { 6, 2 })
        {
            var projection = Enumerable.Repeat(new PostgreSqlAddDefaultCatalogWitness.Cell("text", null), index + 1).ToArray();
            Check(PostgreSqlAddDefaultCatalogWitness.SameProjection([projection], [projection], index),
                $"No-default control at expression slot {index}");
            projection[index] = new("text", expression);
            Check(!PostgreSqlAddDefaultCatalogWitness.SameProjection([projection], [projection], index) &&
                !PostgreSqlAddDefaultCatalogWitness.NoDefaults([projection], index),
                $"ADD DEFAULT capture and replay exclude the fill literal at slot {index}");
        }
        Check(!PostgreSqlAdapter.AddDefaultCatalogWitnessNativeGatePassed && !pair.Rows.Single(r=>r.Id==field.Id).Selectable,
            "Unqualified fill and ADD DEFAULT remain closed");
        return;
    }
    if (args[0] == "--null-fill-review")
    {
        async Task<ImmutableArray<int?>> Collect(IEnumerable<int?> values)
        {
            using var table = new System.Data.DataTable();
            table.Columns.Add("score", typeof(int));
            foreach (var value in values) table.Rows.Add((object?)value ?? DBNull.Value);
            using var reader = table.CreateDataReader();
            return await PostgreSqlAdapter.NullFillReview.Collect(reader, "score", default);
        }
        var acquired = await Collect(rows);
        Check(acquired.SequenceEqual(rows), "Complete typed acquisition");
        Check((await Collect(Enumerable.Repeat<int?>(null, 10001))).IsDefault, "No partial acquisition");
        var review = PostgreSqlAdapter.NullFillReview.Bind(pair, selection, "physical", acquired)!;
        Check(review.Commands == "UPDATE ONLY \"lab\".\"scores\" SET \"score\" = DEFAULT WHERE \"score\" IS NULL;\n" +
            "ALTER TABLE ONLY \"lab\".\"scores\" ALTER COLUMN \"score\" SET NOT NULL;" && review.Affected == 2, "Exact ordered commands");
        Check(review.MatchesConfirmation(review.Digest, true) && !review.MatchesConfirmation(review.Digest, false),
            "Explicit data consent");
        foreach (var other in new[] { PostgreSqlAdapter.NullFillReview.Bind(pair, selection, "other", acquired)!,
            PostgreSqlAdapter.NullFillReview.Bind(pair, selection, "physical", [null, 0, 7, null, 1])! })
            Check(!review.MatchesConfirmation(other.Digest, true), "Identity and destination values bound");
        Check(review.Preserved("physical", pair.Source, Side(true), 2, filled), "Expected catalog and multiset");
        Check(!review.Preserved("physical", pair.Source, Side(true), 2, [7, 7, 0, -2, 0]), "Exact duplicate counts");
        Check(!review.Preserved("physical", pair.Source, pair.Target, 2, filled), "NOT NULL required");
        Check(!review.Preserved("physical", pair.Source, Side(true), 1, filled), "Affected rows required");
        bool blocked = false;
        try { Planning.CloseSelection(pair, selection); } catch (PlanBlockedException) { blocked = true; }
        Check(blocked && !pair.Rows.Single(r=>r.Id==field.Id).Selectable, "Unqualified selection stays closed");
        return;
    }
    if (args[0] == "--null-fill-read")
    {
        var observed = Pair(CatalogSnapshot.Create(Engine.PostgreSql, pair.Source.Objects,
            pair.Source.CoverageLimits.Where(x => x != PostgreSqlAdapter.UniqueEnvironmentEvidence)), pair.Target);
        var read = Request(observed);
        Check(PostgreSqlAdapter.NullFillColumn(observed, read) == field.Key, "Read without UNIQUE write evidence");
        Check(!pair.Rows.Single(r=>r.Id==field.Id).Selectable && !observed.Rows.Single(r => r.Id == field.Id).Selectable &&
            PostgreSqlAdapter.PreviewNullFill(observed, read, rows) is null, "Write remains blocked");
        Check(PostgreSqlAdapter.NullFillColumn(observed, read with { TargetFingerprint = "changed" }) is null, "Fresh target required");
        foreach (var other in new[] { Pair(Side(true), Side(false, proof:false)), Pair(Side(true, proof:false), Side(false)),
            Pair(Side(true), Side(false, "8")), Pair(Side(false), Side(true)) })
            Check(PostgreSqlAdapter.NullFillColumn(other, Request(other)) is null, "Requires both literals and direction");
        var summary = PostgreSqlAdapter.SummarizeNullFill(rows.Length, rows.Count(v => v is null));
        Check(summary.Contains("destino: 5. Com NULL: 2.") && summary.Contains("Cobertura limitada") &&
            summary.Contains("não executável") && !summary.Contains("7"), "Only observable aggregates");
        Check(PostgreSqlAdapter.SummarizeNullFill(0, 0).Contains("destino: 0. Com NULL: 0."), "Empty");
        Check(PostgreSqlAdapter.SummarizeNullFill(10000, 0).Contains("destino: 10000."), "Exact limit");
        Check(PostgreSqlAdapter.SummarizeNullFill(10001, 2).Contains("ultrapassa"), "No sampling");
        Check(PostgreSqlAdapter.SummarizeNullFill(1, 2).Contains("indisponível"), "Invalid counts");
        return;
    }
    var draft = PostgreSqlAdapter.PreviewNullFill(pair, selection, rows) ?? throw new Exception("Missing draft");
    Check(!pair.Rows.Single(r=>r.Id==field.Id).Selectable && draft.Preview.Contains("não executável"), "Closed preview");
    bool refused = false;
    try { _ = PostgreSqlAdapter.Plan(pair, selection); }
    catch (PlanBlockedException) { refused = true; }
    Check(refused, "Normal export remains blocked");
    Check(draft.EstimatedRows == 2 && draft.Literal == 7, "Count NULL only");
    Check(!draft.MatchesConsent(draft.ReviewHash, false) && !draft.MatchesConsent("old", true), "Explicit bound consent");
    Check(PostgreSqlAdapter.PreviewNullFill(pair, selection, [0, null, 7, -2, null]) == draft, "Heap order independent");
    Check(PostgreSqlAdapter.PreviewNullFill(pair, selection, [null, -1, 7, null, 0])?.ReviewHash != draft.ReviewHash, "Values bound");
    bool Outcome(ImmutableArray<int?> values, CatalogSnapshot target, bool rollback = false, int count = 2) =>
        PostgreSqlAdapter.MatchesNullFillOutcome(pair, selection, rows, draft.ReviewHash, true,
            pair.Source, target, values, count, rollback);
    Check(Outcome(filled, Side(true)), "Only NULL transformed, duplicates preserved");
    Check(!Outcome([7, 0, 7, -1, 7], Side(true)), "Changed non-null rejected");
    Check(!Outcome(filled, Side(true), count: 1), "Affected count mismatch");
    Check(!Outcome(filled, Side(false)), "Missing NOT NULL rejected");
    var unrelated = CatalogSnapshot.Create(Engine.PostgreSql, Side(true).Objects.Append(Table(new(ObjectKind.Table,"lab","other"))), Side(true).CoverageLimits);
    Check(!Outcome(filled, unrelated), "Unexpected catalog change rejected");
    Check(!PostgreSqlAdapter.MatchesNullFillOutcome(pair, selection, rows, draft.ReviewHash, true,
        unrelated, Side(true), filled, 2, false), "Source catalog preserved");
    Check(Outcome(rows, Side(false), true) && !Outcome(filled, Side(false), true), "Rollback restores catalog and rows");
    Check(PostgreSqlAdapter.PreviewNullFill(pair, selection, filled) is null, "No data change");
    Check(PostgreSqlAdapter.PreviewNullFill(pair, selection with { ObjectIds = [field.Id, heap.Id] }, rows) is null, "Single selection");
    foreach (var other in new[] { Pair(Side(true), Side(false, "8")), Pair(Side(true), Side(false, proof:false)),
        Pair(Side(false), Side(true)), Pair(Side(true, null), Side(false, null)), Pair(Side(true,"now()"), Side(false,"now()")) })
        Check(PostgreSqlAdapter.PreviewNullFill(other, Request(other), rows) is null, "Outside draft scope");
    return;
}
if(args is ["--check-comparison-observer-lab"])
{ Environment.ExitCode=await PgCheckComparisonObserverLab.Run();return; }

static void Check(bool success,string label)
{ if(!success)throw new Exception(label);Console.WriteLine("PASS "+label); }
static CatalogObject Obj(ObjectKey key,object definition,bool supported=true,params string[] deps)=>
    new(key,ModelJson.Serialize(definition),supported,supported?null:"fixture unsupported",deps.ToImmutableArray());
static ObjectKey Schema(string s)=>new(ObjectKind.Schema,s,s);
static CatalogObject SchemaPermission(string s,string owner="postgres",string? acl=null)=>
    Obj(new(ObjectKind.Permission,s,"Schema:"+s),new{Kind="Schema",Owner=owner,Acl=acl},false,Schema(s).Id);
static CatalogObject Defaults(bool custom=false,string encoding="UTF8",int max=63,int version=170000,bool eventTriggers=false)=>Obj(new(ObjectKind.Permission,"(engine)","PostgreSQL default type privileges"),new{HasCustomTypeDefaults=custom,ServerEncoding=encoding,MaxIdentifierLength=max,ServerVersionNum=version,HasActiveEventTriggers=eventTriggers},false);
static CatalogObject Enum(ObjectKey key,string[] labels,bool ext=false,string? acl=null,string owner="postgres",bool support=true,bool otherDeps=false)=>
    Obj(key,new{Kind="e",Base=(string?)null,Enum=ModelJson.Serialize(labels),NotNull=false,Default=(string?)null,Owner=owner,Acl=acl,ExtensionOwned=ext,HasOtherDependencies=otherDeps},support,Schema(key.Schema).Id);
static CatalogObject Table(ObjectKey table)=>Obj(table,new{Kind="r"},true,Schema(table.Schema).Id);
static CatalogObject Column(ObjectKey table,ObjectKey type,string name="state",string? defaultSql=null,bool notNull=false)=>
    Obj(new(ObjectKind.Column,table.Schema,name,table.Name),new
    {
        Position=1,Type="\""+type.Schema.Replace("\"","\"\"")+"\".\""+type.Name.Replace("\"","\"\"")+"\"",TypeSchema=type.Schema,NotNull=notNull,
        Default=defaultSql,Identity="",Generated="",CollationSchema=(string?)null,Collation=(string?)null,OwnedSequence=false,
        Storage="p",TypeStorage="p",Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0
    },true,table.Id,type.Id);
static CatalogSnapshot Snap(params CatalogObject[] objects)=>CatalogSnapshot.Create(Engine.PostgreSql,objects,[]);
static ComparisonReport Report(CatalogObject[] from,CatalogObject[] to)=>PostgreSqlAdapter.Compare(Snap(from),Snap(to));
static SelectionRequest Select(ComparisonReport report,bool deps,params string[] ids)=>
    new(report.SourceFingerprint,report.TargetFingerprint,ids.ToImmutableArray(),IncludeDependencies:deps);
static Difference Delta(ComparisonReport r,string id)=>r.Differences.Single(x=>x.Id==id);
static void Block(Action a,string code,string label)
{ try{a();throw new Exception("Unexpected export: "+label);}catch(PlanBlockedException e){Check(e.Code==code,label+" ("+e.Code+")");} }

var schema=Schema("odd\"schema");
var enumKey=new ObjectKey(ObjectKind.Type,schema.Schema,"state\"kind");
var labels=new[]{"queued","O'Reilly","line\\break","x'); DROP TABLE victim;--",""};
var type=Enum(enumKey,labels);
var baseline=new[]{Obj(schema,new{Kind="schema"}),SchemaPermission(schema.Schema),Defaults()};
var report=Report([..baseline,type],baseline);
Check(Delta(report,type.Id).ExportSupported,"PG enum standalone creation is selectable");
var plan=PostgreSqlAdapter.Plan(report,Select(report,false,type.Id));
Check(plan.Script.Contains("CREATE TYPE \"odd\"\"schema\".\"state\"\"kind\" AS ENUM (E'queued', E'O''Reilly', E'line\\\\break', E'x''); DROP TABLE victim;--', E'');",StringComparison.Ordinal),"PG enum exact escaping and ordered labels");
Check(!plan.Script.Contains("ALTER OWNER",StringComparison.Ordinal)&&!plan.Script.Contains("GRANT ",StringComparison.Ordinal),"PG enum does not copy owners or ACL");
Check(plan.ScriptSha256==ModelJson.Hash(plan.Script),"PG enum exact reviewed script hash");
var table=new ObjectKey(ObjectKind.Table,schema.Schema,"tasks");
var column=Column(table,enumKey);
var grouped=Report([..baseline,type,Table(table),column],baseline);
Block(()=>PostgreSqlAdapter.Plan(grouped,Select(grouped,false,table.Id)),"dependencies_required","PG enum table selection requires type and column dependencies");
var tablePlan=PostgreSqlAdapter.Plan(grouped,Select(grouped,true,table.Id));
Check(tablePlan.AddedDependencies.ToHashSet().SetEquals([type.Id,column.Id]),"PG enum closure adds only required enum and column");
Check(tablePlan.Script.IndexOf("CREATE TYPE",StringComparison.Ordinal)<tablePlan.Script.IndexOf("CREATE TABLE",StringComparison.Ordinal)&&tablePlan.Script.Contains("\"state\" \"odd\"\"schema\".\"state\"\"kind\""),"PG enum emitted before table with fully quoted direct type");
var columnReport=Report([..baseline,type,Table(table),column],[..baseline,type,Table(table)]);
var columnPlan=PostgreSqlAdapter.Plan(columnReport,Select(columnReport,false,column.Id));
Check(columnPlan.Script.Contains("ADD COLUMN \"state\" \"odd\"\"schema\".\"state\"\"kind\"")&&!columnPlan.Script.Contains("CREATE TYPE"),"PG nullable direct enum column uses already matching target type");
var typeMismatch=Report([..baseline,type,Table(table),column],[..baseline,Enum(enumKey,["other"]),Table(table)]);
Check(!Delta(typeMismatch,column.Id).ExportSupported&&!Delta(typeMismatch,type.Id).ExportSupported,"PG enum label mismatch blocks dependent column and enum replacement");
var removed=Report(baseline,[..baseline,type]);
Check(!Delta(removed,type.Id).ExportSupported,"PG enum removal blocked");
foreach(var unsuitable in new[]{Enum(enumKey,labels,ext:true),Enum(enumKey,labels,acl:"{postgres=U/postgres}"),Enum(enumKey,[],support:true),Enum(enumKey,labels,owner:""),Enum(enumKey,labels,otherDeps:true)})
{
    var unsupported=Report([..baseline,unsuitable],baseline);
    Check(!Delta(unsupported,type.Id).ExportSupported,"PG invalid/extension/ACL enum metadata rejected even if catalog flag unproven");
}
var customTarget=new[]{baseline[0],baseline[1],Defaults(true)};
Check(!Delta(Report([..baseline,type],customTarget),type.Id).ExportSupported,"PG destination custom default type ACL blocks creation");
Check(!Delta(Report([..baseline,type],[baseline[0],baseline[1]]),type.Id).ExportSupported,"PG missing destination default ACL metadata blocks creation");
Check(!Delta(Report([..baseline,type],[baseline[0],baseline[1],Defaults(encoding:"LATIN1")]),type.Id).ExportSupported,"PG unverified destination encoding blocks enum creation");
Check(!Delta(Report([..baseline,type],[baseline[0],baseline[1],Defaults(max:10)]),type.Id).ExportSupported,"PG destination label/identifier byte length limit blocks unsafe truncation");
var schemaDifferent=new[]{baseline[0],SchemaPermission(schema.Schema,owner:"another"),Defaults()};
Check(!Delta(Report([..baseline,type],schemaDifferent),type.Id).ExportSupported,"PG enum schema owner/ACL mismatch blocks creation");
Check(!Delta(Report([..baseline,type],[..baseline,Table(new(ObjectKind.Table,schema.Schema,enumKey.Name))]),type.Id).ExportSupported,"PG enum target relation namespace collision blocked");
var newSchema=Report([..baseline,type],[Defaults()]);
var schemaPlan=PostgreSqlAdapter.Plan(newSchema,Select(newSchema,true,type.Id));
Check(schemaPlan.Script.IndexOf("CREATE SCHEMA",StringComparison.Ordinal)<schemaPlan.Script.IndexOf("CREATE TYPE",StringComparison.Ordinal),"PG schema before enum type in dependency closure");
var withDefault=Column(table,enumKey,defaultSql:"'queued'");
Check(!Delta(Report([..baseline,type,Table(table),withDefault],[..baseline,type,Table(table)]),withDefault.Id).ExportSupported,"PG enum column default still blocked");
var withRequired=Column(table,enumKey,notNull:true);
Check(!Delta(Report([..baseline,type,Table(table),withRequired],[..baseline,type,Table(table)]),withRequired.Id).ExportSupported,"PG required enum column on existing table blocked");
var wrongType=Obj(column.Key,new{Position=1,Type="unproven",TypeSchema=schema.Schema,NotNull=false,Default=(string?)null,Identity="",Generated="",CollationSchema=(string?)null,Collation=(string?)null,OwnedSequence=false,Storage="p",TypeStorage="p",Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0},true,table.Id,type.Id);
Check(!Delta(Report([..baseline,type,Table(table),wrongType],[..baseline,type,Table(table)]),column.Id).ExportSupported,"PG mismatched textual custom type blocked");

var removeColumn=Report([..baseline,type,Table(table)],[..baseline,type,Table(table),column]);
Check(!Delta(removeColumn,column.Id).ExportSupported,"PG direct enum column removal remains blocked");
var changeColumn=Report([..baseline,type,Table(table),column],[..baseline,type,Table(table),withRequired]);
Check(!Delta(changeColumn,column.Id).ExportSupported,"PG direct enum column modification remains blocked");

var previous=Enum(enumKey,["queued","line\\break"]);
var additive=Report([..baseline,type],[..baseline,previous]);
Check(Delta(additive,type.Id).ExportSupported,"PG strictly additive enum labels are selectable");
var enumAlter=PostgreSqlAdapter.Plan(additive,Select(additive,false,type.Id));
Check(enumAlter.Script.Contains("ADD VALUE E'O''Reilly' BEFORE E'line\\\\break';")&&enumAlter.Script.IndexOf("ADD VALUE E'' AFTER",StringComparison.Ordinal)<enumAlter.Script.IndexOf("ADD VALUE E'x''); DROP TABLE victim;--' AFTER",StringComparison.Ordinal),"PG middle and trailing labels exact; only old anchors");
Check(enumAlter.Script.Contains("DO LANGUAGE plpgsql")&&enumAlter.Script.Contains("Reviewed enum pre/postcondition not met")&&!enumAlter.Script.Contains("IF NOT EXISTS"),"PG exact stale guard and no silent collision skip");
Check(enumAlter.Warnings.Any(x=>x.Contains("until the ALTER TYPE transaction commits")),"PG enum alteration commit warning");
var prepend=Report([..baseline,Enum(enumKey,["a","b","c","z"])],[..baseline,Enum(enumKey,["c","z"])]);
var prependSql=PostgreSqlAdapter.Plan(prepend,Select(prepend,false,type.Id)).Script;
Check(prependSql.IndexOf("ADD VALUE E'a' BEFORE E'c'",StringComparison.Ordinal)<prependSql.IndexOf("ADD VALUE E'b' BEFORE E'c'",StringComparison.Ordinal),"PG prepend ordered to old anchor");
foreach(var before in new[]{Enum(enumKey,["line\\break","queued"]),Enum(enumKey,["queued","removed"]),Enum(enumKey,["queued"],owner:"other"),Enum(enumKey,["queued"],acl:"{postgres=U/postgres}"),Enum(enumKey,["queued"],ext:true),Enum(enumKey,["queued"],otherDeps:true)})
    Check(!Delta(Report([..baseline,type],[..baseline,before]),type.Id).ExportSupported,"PG reorder/removal/renaming/metadata mutation rejected");
foreach(var badEnv in new[]{Defaults(true),Defaults(version:160000),Defaults(eventTriggers:true),Defaults(max:10)})
    Check(!Delta(Report([..baseline,type],[baseline[0],baseline[1],badEnv,previous]),type.Id).ExportSupported,"PG additive enum metadata/encoding capacity/version/event trigger blocks");
var otherTable=new ObjectKey(ObjectKind.Table,schema.Schema,"other_table");
var mixed=Report([..baseline,type,Table(otherTable)],[..baseline,previous]);
Block(()=>PostgreSqlAdapter.Plan(mixed,Select(mixed,true,type.Id,otherTable.Id)),"enum_alter_separate_plan","PG additive enum cannot mix any other DDL in one transaction");
var additiveColumn=Report([..baseline,type,Table(table),column],[..baseline,previous,Table(table)]);
Check(!Delta(additiveColumn,column.Id).ExportSupported,"PG enum column must wait until enum alteration commits and recompare");

// A source-only independent enum becomes eligible only with proven canonical
// array/namespace, complete inbound catalogue evidence and equivalent ordinary
// owner roles; manual export remains separate otherwise.
static CatalogObject Namespace(params (string Schema,string Name)[] names)=>Obj(new(ObjectKind.Permission,"(engine)","PostgreSQL type namespaces"),
    new{Names=names.OrderBy(x=>x.Schema,StringComparer.Ordinal).ThenBy(x=>x.Name,StringComparer.Ordinal).Select(x=>new{Schema=x.Schema,Name=x.Name}).ToArray()},false);
static CatalogObject AutoEnum(ObjectKey key,string[] labels,string? arrayName=null,string? arrayOwner="dbcmp_writer",bool ordinary=true,string? arrayAcl=null)=>
    Obj(key,new{Kind="e",Base=(string?)null,Enum=ModelJson.Serialize(labels),NotNull=false,Default=(string?)null,Owner="dbcmp_writer",Acl=(string?)null,ExtensionOwned=false,HasOtherDependencies=false,
        ArrayName=arrayName??"_"+key.Name,ArrayOwner=arrayOwner,ArrayAcl=arrayAcl,ArrayOrdinary=ordinary},true,Schema(key.Schema).Id);
static CatalogObject Roles(bool observed=true,string name="dbcmp_writer",bool login=true,bool inherit=true,bool superuser=false,bool createRole=false,bool createDb=false,bool replication=false,bool bypassRls=false,int connLimit=-1,bool noExpiry=true,bool membership=false,bool config=false,bool dbOwner=false)=>
    Obj(new(ObjectKind.Permission,"(engine)","PostgreSQL enum owner role evidence"),new{Observed=observed,Roles=new[]{new{Name=name,CanLogin=login,Inherit=inherit,Superuser=superuser,CreateRole=createRole,CreateDb=createDb,Replication=replication,BypassRls=bypassRls,ConnectionLimit=connLimit,NoPasswordExpiry=noExpiry,HasMembership=membership,HasRoleConfig=config,IsDatabaseOwner=dbOwner}}},false);
static CatalogObject Inbound(bool observed,params (string Schema,string Name,string ArrayName,bool Independent)[] names)=>
    Obj(new(ObjectKind.Permission,"(engine)","PostgreSQL enum inbound dependency evidence"),new{Observed=observed,Enums=names.OrderBy(x=>x.Schema,StringComparer.Ordinal).ThenBy(x=>x.Name,StringComparer.Ordinal).Select(x=>new{Schema=x.Schema,Name=x.Name,ArrayName=x.ArrayName,Independent=x.Independent}).ToArray()},false);
var autoKey=new ObjectKey(ObjectKind.Type,schema.Schema,"auto_kind");var autoType=AutoEnum(autoKey,labels);
var sourceNamespace=Namespace((schema.Schema,"auto_kind"),(schema.Schema,"_auto_kind"),(schema.Schema,"unrelated"));
var targetNamespace=Namespace((schema.Schema,"unrelated"));
var roleEvidence=Roles();var sourceInbound=Inbound(true,(schema.Schema,"auto_kind","_auto_kind",true));var targetInbound=Inbound(true);
var autoReport=Report([..baseline,sourceNamespace,roleEvidence,sourceInbound,autoType],[..baseline,targetNamespace,roleEvidence,targetInbound]);
var autoPlan=PostgreSqlAdapter.Plan(autoReport,Select(autoReport,false,autoType.Id));
var autoSpec=PostgreSqlAdapter.PrepareEnumApply(autoPlan,autoReport);
Check(autoPlan.Script.StartsWith(PostgreSqlAdapter.DdlExportHeader,StringComparison.Ordinal)&&autoPlan.Script.Contains("separate approval required for Apply",StringComparison.Ordinal)&&!autoPlan.Script.Contains("no execution by DbCompare",StringComparison.Ordinal),"PG reviewed export header accurately describes separate application approval");
Check(autoSpec is not null&&autoSpec.RequiredOwner=="dbcmp_writer"&&autoSpec.Sql.StartsWith("CREATE TYPE ",StringComparison.Ordinal),"PG auto enum exact typed creation and required ordinary writer owner");
Check(autoSpec!.Expected.Single(x=>x.Id==autoType.Id).Definition==autoType.Definition&&autoSpec.Expected.Single(x=>x.Id==targetNamespace.Id).Definition==sourceNamespace.Definition&&autoSpec.Expected.Single(x=>x.Id==targetInbound.Id).Definition==sourceInbound.Definition,"PG auto enum checks exact owner/ACL/array plus complete namespace and inbound postconditions");
Check(PostgreSqlAdapter.PrepareEnumApply(autoPlan with {Script=autoPlan.Script.Replace("COMMIT;","DROP TABLE victim; COMMIT;")},autoReport) is null,"PG auto enum tampered SQL fails exact reconstruction");
Check(PostgreSqlAdapter.PrepareEnumApply(autoPlan with {TargetFingerprint="wrong"},autoReport) is null,"PG auto enum forged target fingerprint blocked");
foreach(var bad in new[]{AutoEnum(autoKey,labels,arrayName:"__auto_kind"),AutoEnum(autoKey,labels,arrayOwner:"other"),AutoEnum(autoKey,labels,ordinary:false),AutoEnum(autoKey,labels,arrayAcl:"{dbcmp_writer=U/dbcmp_writer}"),Enum(autoKey,labels)})
{
    var r=Report([..baseline,sourceNamespace,roleEvidence,sourceInbound,bad],[..baseline,targetNamespace,roleEvidence,targetInbound]);
    var p=PostgreSqlAdapter.Plan(r,Select(r,false,bad.Id));
    Check(PostgreSqlAdapter.PrepareEnumApply(p,r) is null,"PG unproven implicit array or owner leaves enum manual");
}
var noNamespace=Report([..baseline,roleEvidence,sourceInbound,autoType],[..baseline,roleEvidence,targetInbound]);
Check(PostgreSqlAdapter.PrepareEnumApply(PostgreSqlAdapter.Plan(noNamespace,Select(noNamespace,false,autoType.Id)),noNamespace) is null,"PG missing namespace evidence blocks auto enum");
foreach(var hiddenCollision in new[]{Namespace((schema.Schema,"auto_kind")),Namespace((schema.Schema,"_auto_kind"))})
    Check(!Delta(Report([..baseline,sourceNamespace,roleEvidence,sourceInbound,autoType],[..baseline,hiddenCollision,roleEvidence,targetInbound]),autoType.Id).ExportSupported,"PG hidden namespace collision blocks creation before Apply");
var used=Report([..baseline,sourceNamespace,roleEvidence,sourceInbound,autoType,Table(table),Column(table,autoKey)],[..baseline,targetNamespace,roleEvidence,targetInbound]);
Check(PostgreSqlAdapter.PrepareEnumApply(PostgreSqlAdapter.Plan(used,Select(used,false,autoType.Id)),used) is null,"PG enum used by another visible source object is not independent auto apply");
var autoNewSchema=Report([..baseline,sourceNamespace,roleEvidence,sourceInbound,autoType],[Defaults(),targetNamespace,roleEvidence,targetInbound]);
Check(PostgreSqlAdapter.PrepareEnumApply(PostgreSqlAdapter.Plan(autoNewSchema,Select(autoNewSchema,true,autoType.Id)),autoNewSchema) is null,"PG mixed schema/enum remains manual");
var autoAlter=Report([..baseline,sourceNamespace,roleEvidence,sourceInbound,autoType],[..baseline,sourceNamespace,roleEvidence,sourceInbound,AutoEnum(autoKey,["queued"])]);
Check(PostgreSqlAdapter.PrepareEnumApply(PostgreSqlAdapter.Plan(autoAlter,Select(autoAlter,false,autoType.Id)),autoAlter) is null,"PG additive enum remains manual");
var autoOtherKey=new ObjectKey(ObjectKind.Type,schema.Schema,"other_kind");var autoOther=AutoEnum(autoOtherKey,["a"]);
var bothSource=Namespace((schema.Schema,"auto_kind"),(schema.Schema,"_auto_kind"),(schema.Schema,"other_kind"),(schema.Schema,"_other_kind"),(schema.Schema,"unrelated"));
var twoTypes=Report([..baseline,bothSource,roleEvidence,Inbound(true,(schema.Schema,"auto_kind","_auto_kind",true),(schema.Schema,"other_kind","_other_kind",true)),autoType,autoOther],[..baseline,targetNamespace,roleEvidence,targetInbound]);
Check(PostgreSqlAdapter.PrepareEnumApply(PostgreSqlAdapter.Plan(twoTypes,Select(twoTypes,false,autoType.Id,autoOther.Id)),twoTypes) is null,"PG multi-type selection remains manual until grouped execution is proven");
foreach(var role in new[]{Roles(observed:false),Roles(name:"different"),Roles(login:false),Roles(inherit:false),Roles(superuser:true),Roles(createRole:true),Roles(createDb:true),Roles(replication:true),Roles(bypassRls:true),Roles(connLimit:5),Roles(noExpiry:false),Roles(membership:true),Roles(config:true),Roles(dbOwner:true)})
{
    var r=Report([..baseline,sourceNamespace,roleEvidence,sourceInbound,autoType],[..baseline,targetNamespace,role,targetInbound]);
    Check(PostgreSqlAdapter.PrepareEnumApply(PostgreSqlAdapter.Plan(r,Select(r,false,autoType.Id)),r) is null,"PG same-name missing, elevated, differently configured or mismatched owner role remains manual");
}
var sameElevated=Report([..baseline,sourceNamespace,Roles(superuser:true),sourceInbound,autoType],[..baseline,targetNamespace,Roles(superuser:true),targetInbound]);
Check(PostgreSqlAdapter.PrepareEnumApply(PostgreSqlAdapter.Plan(sameElevated,Select(sameElevated,false,autoType.Id)),sameElevated) is null,"PG equal elevated roles do not establish ordinary owner");
var noRole=Report([..baseline,sourceNamespace,sourceInbound,autoType],[..baseline,targetNamespace,targetInbound]);
Check(PostgreSqlAdapter.PrepareEnumApply(PostgreSqlAdapter.Plan(noRole,Select(noRole,false,autoType.Id)),noRole) is null,"PG absent role evidence remains manual");
foreach(var inbound in new[]{Inbound(false),Inbound(true),Inbound(true,(schema.Schema,"auto_kind","_auto_kind",false)),Inbound(true,(schema.Schema,"auto_kind","wrong_array",true))})
{
    var r=Report([..baseline,sourceNamespace,roleEvidence,inbound,autoType],[..baseline,targetNamespace,roleEvidence,targetInbound]);
    Check(PostgreSqlAdapter.PrepareEnumApply(PostgreSqlAdapter.Plan(r,Select(r,false,autoType.Id)),r) is null,"PG missing/incomplete/indirect enum or array inbound evidence remains manual");
}
var noInbound=Report([..baseline,sourceNamespace,roleEvidence,autoType],[..baseline,targetNamespace,roleEvidence,targetInbound]);
Check(PostgreSqlAdapter.PrepareEnumApply(PostgreSqlAdapter.Plan(noInbound,Select(noInbound,false,autoType.Id)),noInbound) is null,"PG absent inbound evidence remains manual");

Check(PostgreSqlAdapter.ExplainEnumApply(autoPlan,autoReport) is null,"PG eligible enum has no export-only reason");
var explainRole=Report([..baseline,sourceNamespace,roleEvidence,sourceInbound,autoType],[..baseline,targetNamespace,Roles(createDb:true),targetInbound]);
var roleReason=PostgreSqlAdapter.ExplainEnumApply(PostgreSqlAdapter.Plan(explainRole,Select(explainRole,false,autoType.Id)),explainRole);
Check(roleReason?.StartsWith("pg_enum_role:",StringComparison.Ordinal)==true&&!roleReason.Contains("dbcmp_writer",StringComparison.Ordinal),"PG role proof reason is specific without role identifiers");
var explainInbound=Report([..baseline,sourceNamespace,roleEvidence,Inbound(true,(schema.Schema,"auto_kind","_auto_kind",false)),autoType],[..baseline,targetNamespace,roleEvidence,targetInbound]);
Check(PostgreSqlAdapter.ExplainEnumApply(PostgreSqlAdapter.Plan(explainInbound,Select(explainInbound,false,autoType.Id)),explainInbound)?.StartsWith("pg_enum_inbound:",StringComparison.Ordinal)==true,"PG inbound dependency proof reason specific");
Check(PostgreSqlAdapter.ExplainEnumApply(PostgreSqlAdapter.Plan(autoAlter,Select(autoAlter,false,autoType.Id)),autoAlter)?.StartsWith("pg_enum_scope:",StringComparison.Ordinal)==true,"PG additive enum explanation remains manual scope");

static CatalogObject PgIndexTable(ObjectKey table)=>Obj(table,new{Kind="r",Persistence="p",Partition=false,Rls=false,ForceRls=false,Options=(string?)null,PartitionKey=(string?)null,PartitionBound=(string?)null,AccessMethod="heap",Tablespace=(string?)null,ReplicaIdentity="d",Inheritance=false},true,Schema(table.Schema).Id);
static CatalogObject PgIndexColumn(ObjectKey table,string name="id",int pos=1,string type="integer")=>Obj(new(ObjectKind.Column,table.Schema,name,table.Name),new
{Position=pos,Type=type,TypeSchema="pg_catalog",NotNull=false,Default=(string?)null,Identity="",Generated="",CollationSchema=(string?)null,Collation=(string?)null,OwnedSequence=false,Storage="p",TypeStorage="p",Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0},true,table.Id);
static CatalogObject PgIndexPermission(ObjectKey table,string owner="dbcmp_writer")=>Obj(new(ObjectKind.Permission,table.Schema,"Table:"+table.Name),new{Kind="Table",Owner=owner,Acl=(string?)null},false,table.Id);
static CatalogObject PgIndex(ObjectKey table,string name,string key="id")
{var k=new ObjectKey(ObjectKind.Index,table.Schema,name,table.Name);var column=new ObjectKey(ObjectKind.Column,table.Schema,key,table.Name);return Obj(k,new{Sql="CREATE INDEX "+name+" ON "+table.Schema+"."+table.Name+" USING btree ("+key+")",Valid=true,Method="btree",Clustered=false,ReplicaIdentity=false},true,table.Id,column.Id);}
static CatalogObject PgIndexEvidence(bool observed,bool tablespace,params (string Schema,string Table,string Name,string Owner,string[] Keys,bool Ordinary)[] rows)=>Obj(new(ObjectKind.Permission,"(engine)","PostgreSQL ordinary index evidence"),new{Observed=observed,DefaultTablespace=tablespace,Indexes=rows.OrderBy(x=>x.Schema,StringComparer.Ordinal).ThenBy(x=>x.Table,StringComparer.Ordinal).ThenBy(x=>x.Name,StringComparer.Ordinal).Select(x=>new{Schema=x.Schema,Table=x.Table,Name=x.Name,Owner=x.Owner,Keys=x.Keys,Ordinary=x.Ordinary}).ToArray()},false);
static CatalogObject PgRelationNames(bool observed,params (string Schema,string Name,string Kind)[] rows)=>Obj(new(ObjectKind.Permission,"(engine)","PostgreSQL relation namespaces"),new{Observed=observed,Names=rows.OrderBy(x=>x.Schema,StringComparer.Ordinal).ThenBy(x=>x.Name,StringComparer.Ordinal).ThenBy(x=>x.Kind,StringComparer.Ordinal).Select(x=>new{Schema=x.Schema,Name=x.Name,Kind=x.Kind}).ToArray()},false);
var piTable=new ObjectKey(ObjectKind.Table,schema.Schema,"index_table");
var piType=PgIndexTable(piTable);var piCol=PgIndexColumn(piTable);var piPermission=PgIndexPermission(piTable);
var piOne=PgIndex(piTable,"ix_auto_pg");var piKeep=PgIndex(piTable,"ix_other_pg");
var piBase=new[]{baseline[0],baseline[1],Defaults(),Roles(),piType,piCol,piPermission};
var piSourceProof=PgIndexEvidence(true,true,(piTable.Schema,piTable.Name,piOne.Key.Name,"dbcmp_writer",new[]{"id"},true),(piTable.Schema,piTable.Name,piKeep.Key.Name,"dbcmp_writer",new[]{"id"},true));
var piTargetProof=PgIndexEvidence(true,true);
var piSourceNames=PgRelationNames(true,(piTable.Schema,piTable.Name,"r"),(piTable.Schema,piOne.Key.Name,"i"),(piTable.Schema,piKeep.Key.Name,"i"));var piTargetNames=PgRelationNames(true,(piTable.Schema,piTable.Name,"r"));
var piReport=Report([..piBase,piSourceProof,piSourceNames,piOne,piKeep],[..piBase,piTargetProof,piTargetNames]);
var piPlan=PostgreSqlAdapter.Plan(piReport,Select(piReport,false,piOne.Id));
var piSpec=PostgreSqlAdapter.PrepareIndexApply(piPlan,piReport);
Check(piSpec is not null&&piSpec.RequiredOwner=="dbcmp_writer"&&piSpec.Table==piTable&&piSpec.Sql.Contains("CREATE INDEX \"ix_auto_pg\"")&&!piSpec.Sql.Contains("ix_other_pg")&&piSpec.Expected.Length==3,
    "PG index auto exact selected index, owner, locked table and complete namespace/evidence");
Check(piSpec is not null&&piSpec.Expected.Single(o=>o.Id==piTargetProof.Id).Definition==PgIndexEvidence(true,true,(piTable.Schema,piTable.Name,piOne.Key.Name,"dbcmp_writer",new[]{"id"},true)).Definition,
    "PG index auto expected evidence excludes unselected index");
Check(PostgreSqlAdapter.PrepareIndexApply(piPlan with{Script=piPlan.Script.Replace("COMMIT;","DROP TABLE victim; COMMIT;")},piReport) is null,
    "PG index modified SQL rejected");
Check(PostgreSqlAdapter.PrepareIndexApply(piPlan with{TargetFingerprint="other"},piReport) is null,
    "PG index stale fingerprint rejected");
var piTwo=PostgreSqlAdapter.Plan(piReport,Select(piReport,false,piOne.Id,piKeep.Id));
Check(PostgreSqlAdapter.PrepareIndexApply(piTwo,piReport) is null,"PG multiple index selection remains manual for first proven class");
foreach(var proof in new[]{PgIndexEvidence(false,true),PgIndexEvidence(true,false),PgIndexEvidence(true,true,(piTable.Schema,piTable.Name,piOne.Key.Name,"dbcmp_writer",new[]{"id"},false))})
{
    var r=Report([..piBase,proof,piSourceNames,piOne],[..piBase,piTargetProof,piTargetNames]);
    Check(PostgreSqlAdapter.PrepareIndexApply(PostgreSqlAdapter.Plan(r,Select(r,false,piOne.Id)),r) is null,"PG unknown/index-special/tablespace proof stays manual");
}
var piCollision=Report([..piBase,piSourceProof,piSourceNames,piOne,piKeep],[..piBase,piTargetProof,PgRelationNames(true,(piTable.Schema,piTable.Name,"r"),(piTable.Schema,piOne.Key.Name,"S"))]);
Check(PostgreSqlAdapter.PrepareIndexApply(PostgreSqlAdapter.Plan(piCollision,Select(piCollision,false,piOne.Id)),piCollision) is null,"PG hidden relation name collision stays manual");
var piRoleMismatch=Report([..piBase,piSourceProof,piSourceNames,piOne,piKeep],[baseline[0],baseline[1],Defaults(),Roles(createDb:true),piType,piCol,piPermission,piTargetProof,piTargetNames]);
Check(PostgreSqlAdapter.PrepareIndexApply(PostgreSqlAdapter.Plan(piRoleMismatch,Select(piRoleMismatch,false,piOne.Id)),piRoleMismatch) is null,"PG index same-name elevated role stays manual");

Check(PostgreSqlAdapter.ExplainIndexApply(piPlan,piReport) is null,"PG eligible index has no export-only reason");
Check(PostgreSqlAdapter.ExplainIndexApply(piTwo,piReport)?.StartsWith("pg_index_scope:",StringComparison.Ordinal)==true,"PG grouped index explains manual scope");
Check(PostgreSqlAdapter.ExplainIndexApply(PostgreSqlAdapter.Plan(piRoleMismatch,Select(piRoleMismatch,false,piOne.Id)),piRoleMismatch)?.StartsWith("pg_index_proof:",StringComparison.Ordinal)==true,"PG index owner proof reason remains safe and non-secret");

static CatalogSnapshot PgSchemaSnap(CatalogObject[] objects,bool environment,params ObjectKey[] empty)=>CatalogSnapshot.Create(Engine.PostgreSql,objects,
    (environment?new[]{PostgreSqlAdapter.SchemaEnvironmentEvidence}:Array.Empty<string>()).Concat(empty.Select(k=>PostgreSqlAdapter.EmptySchemaEvidence(k.Id))));
static ComparisonReport PgSchemaReport(CatalogObject[] source,CatalogObject[] target,bool sourceEnv,bool targetEnv,params ObjectKey[] empty)=>PostgreSqlAdapter.Compare(PgSchemaSnap(source,sourceEnv,empty),PgSchemaSnap(target,targetEnv));
var psKey=Schema("empty\"writer");var psSchema=Obj(psKey,new{Kind="schema"});var psPermission=SchemaPermission(psKey.Name,"dbcmp_writer");
var psReport=PgSchemaReport([Defaults(),Roles(),psSchema,psPermission],[Defaults(),Roles()],true,true,psKey);
var psPlan=PostgreSqlAdapter.Plan(psReport,Select(psReport,false,psSchema.Id));
var psSpec=PostgreSqlAdapter.PrepareSchemaApply(psPlan,psReport);
Check(psSpec is not null&&psSpec.RequiredOwner=="dbcmp_writer"&&psSpec.Expected.Length==2&&psSpec.Sql=="CREATE SCHEMA \"empty\"\"writer\" AUTHORIZATION \"dbcmp_writer\";"&&psPlan.Script.Contains(psSpec.Sql),
    "PG empty schema exact typed owner namespace/proof postconditions");
Check(psSpec is not null&&psSpec.Expected.Single(o=>o.Id==psPermission.Id).Definition==psPermission.Definition&&psSpec.ExpectedCoverage.SequenceEqual([PostgreSqlAdapter.EmptySchemaEvidence(psKey.Id)]),"PG schema expected owner ACL and exact added empty evidence");
Check(PostgreSqlAdapter.PrepareSchemaApply(psPlan with{Script=psPlan.Script+"DROP SCHEMA victim;"},psReport) is null,"PG schema altered SQL rejected");
Check(PostgreSqlAdapter.PrepareSchemaApply(psPlan with{TargetFingerprint="other"},psReport) is null,"PG schema stale fingerprint rejected");
foreach(var r in new[]{PgSchemaReport([Defaults(),Roles(),psSchema,psPermission],[Defaults(),Roles()],false,true,psKey),
 PgSchemaReport([Defaults(),Roles(),psSchema,psPermission],[Defaults(),Roles()],true,false,psKey),
 PgSchemaReport([Defaults(),Roles(),psSchema,psPermission],[Defaults(),Roles()],true,true)})
 Check(PostgreSqlAdapter.PrepareSchemaApply(PostgreSqlAdapter.Plan(r,Select(r,false,psSchema.Id)),r) is null,"PG missing schema/default/search_path proof stays manual");
var psReserved=Schema("dbcmp_writer");var psReservedObj=Obj(psReserved,new{Kind="schema"});
var psReservedReport=PgSchemaReport([Defaults(),Roles(),psReservedObj,SchemaPermission(psReserved.Name,"dbcmp_writer")],[Defaults(),Roles()],true,true,psReserved);
Check(PostgreSqlAdapter.PrepareSchemaApply(PostgreSqlAdapter.Plan(psReservedReport,Select(psReservedReport,false,psReservedObj.Id)),psReservedReport) is null,"PG schema equals role name reserved by $user search path");
var psRole=PgSchemaReport([Defaults(),Roles(),psSchema,psPermission],[Defaults(),Roles(createDb:true)],true,true,psKey);
Check(PostgreSqlAdapter.PrepareSchemaApply(PostgreSqlAdapter.Plan(psRole,Select(psRole,false,psSchema.Id)),psRole) is null,"PG schema same-name privileged role mismatch stays manual");
var psContained=PgSchemaReport([Defaults(),Roles(),psSchema,psPermission,Table(new(ObjectKind.Table,psKey.Name,"inside"))],[Defaults(),Roles()],true,true,psKey);
Check(PostgreSqlAdapter.PrepareSchemaApply(PostgreSqlAdapter.Plan(psContained,Select(psContained,false,psSchema.Id)),psContained) is null,"PG visible contained object blocks independent schema");
Check(PostgreSqlAdapter.ExplainSchemaApply(psPlan,psReport) is null&&PostgreSqlAdapter.ExplainSchemaApply(PostgreSqlAdapter.Plan(psRole,Select(psRole,false,psSchema.Id)),psRole)?.StartsWith("pg_schema_proof:",StringComparison.Ordinal)==true,"PG specific schema explanation without owner details");
var schemaEvidenceOnly=PostgreSqlAdapter.Compare(PgSchemaSnap([Defaults(),Roles(),psSchema,psPermission],true,psKey),PgSchemaSnap([Defaults(),Roles(),psSchema,psPermission],true));
Check(schemaEvidenceOnly.SourceFingerprint!=schemaEvidenceOnly.TargetFingerprint&&!schemaEvidenceOnly.Differences.Any(x=>x.Id==psSchema.Id),"PG empty-proof is fingerprinted without inventing an object DDL delta");

// Parsed SQL-standard routine candidates remain manual, with exact signatures
// and dependencies rather than dynamic interpretation of quoted source text.
static CatalogObject RoutineEnv(bool defaults=false,bool events=false,int version=170000,bool strings=true,int maxIdentifier=63)=>
    Obj(new(ObjectKind.Permission,"(engine)","PostgreSQL default routine privileges"),new{ServerVersionNum=version,ServerEncoding="UTF8",MaxIdentifierLength=maxIdentifier,HasCustomRoutineDefaults=defaults,HasActiveEventTriggers=events,StandardConformingStrings=strings},false);
static CatalogObject Routine(ObjectKey key,string body="(a + 1)",bool eligible=true,string? acl=null,string owner="postgres",string types="integer",params string[] deps)=>
    Obj(key,new{Kind="f",Sql="CREATE OR REPLACE FUNCTION "+key.Schema+"."+key.Name+"("+key.Parent+")\n RETURNS integer\n LANGUAGE sql IMMUTABLE\nRETURN "+body+"\n",Owner=owner,Acl=acl,IdentityTypes=types,EligibleMetadata=eligible},eligible,Schema(key.Schema).Id); // dependency helper below
static CatalogObject WithDeps(CatalogObject x,params CatalogObject[] dependencies)=>x with {Dependencies=x.Dependencies.AddRange(dependencies.Select(o=>o.Id))};
var rs=Schema("routine_work");var renv=RoutineEnv();
var rbase=new[]{Obj(rs,new{Kind="schema"}),SchemaPermission(rs.Schema),renv};
var rcallee=Routine(new(ObjectKind.Function,rs.Schema,"base","a integer"));
var rcaller=WithDeps(Routine(new(ObjectKind.Function,rs.Schema,"caller","a integer"),"routine_work.base(a)"),rcallee);
var rr=Report([..rbase,rcallee,rcaller],rbase);
Check(Delta(rr,rcallee.Id).ExportSupported&&Delta(rr,rcaller.Id).ExportSupported,"PG parsed scalar functions with resolved dependency selectable");
Block(()=>PostgreSqlAdapter.Plan(rr,Select(rr,false,rcaller.Id)),"dependencies_required","PG new callee explicitly required");
var rp=PostgreSqlAdapter.Plan(rr,Select(rr,true,rcaller.Id));
Check(rp.AddedDependencies.SequenceEqual([rcallee.Id]),"PG routine closure includes only required callee");
Check(rp.Script.Contains("\nCREATE FUNCTION routine_work.base(a integer)\n")&&rp.Script.IndexOf("\nCREATE FUNCTION routine_work.base",StringComparison.Ordinal)<rp.Script.IndexOf("\nCREATE FUNCTION routine_work.caller",StringComparison.Ordinal),"PG strict CREATE and topological routine order");
Check(rp.Script.Split('\n').All(x=>!x.StartsWith("CREATE OR REPLACE",StringComparison.Ordinal))&&rp.Script.Contains("Reviewed SQL function pre/postcondition not met"),"PG guarded strict new CREATE never replaces");
var requal=Report([..rbase,rcallee,rcaller],[..rbase,rcallee]);
var eqPlan=PostgreSqlAdapter.Plan(requal,Select(requal,false,rcaller.Id));
Check(eqPlan.Script.Contains("pg_get_functiondef(p.oid)")&&!eqPlan.Script.Contains("\nCREATE FUNCTION routine_work.base"),"PG equal transitive callee guarded but not recreated");
var changedCallee=Routine(rcallee.Key,"(a + 2)");
Check(!Delta(Report([..rbase,rcallee,rcaller],[..rbase,changedCallee]),rcaller.Id).ExportSupported,"PG changed target callee blocks caller");
var sameSignature=Routine(rcaller.Key with {Parent="other integer"});
Check(!Delta(Report([..rbase,rcaller,rcallee],[..rbase,sameSignature,rcallee]),rcaller.Id).ExportSupported,"PG parameter name cannot hide identical target signature");
var missingSignature=Obj(rcaller.Key with {Parent="other integer"},new{Kind="f",Sql="",Owner="postgres",Acl=(string?)null},false);
Check(!Delta(Report([..rbase,rcaller,rcallee],[..rbase,missingSignature,rcallee]),rcaller.Id).ExportSupported,"PG unknown same-name target signature blocks candidate");
var differentSignature=Routine(rcaller.Key with {Parent="a bigint"},types:"bigint");
Check(Delta(Report([..rbase,rcaller,rcallee],[..rbase,differentSignature,rcallee]),rcaller.Id).ExportSupported,"PG distinct overload remains separate");
var cycle1=WithDeps(rcallee,rcaller);var cycle2=WithDeps(rcaller,rcallee);
Check(!Delta(Report([..rbase,cycle1,cycle2],rbase),cycle1.Id).ExportSupported,"PG routine cycle blocked");
var unknown=WithDeps(rcaller,Obj(new(ObjectKind.Table,rs.Schema,"hidden"),new{Kind="r"}));
Check(!Delta(Report([..rbase,unknown],rbase),rcaller.Id).ExportSupported,"PG unknown dependency blocks routine");
foreach(var env in new[]{RoutineEnv(defaults:true),RoutineEnv(events:true),RoutineEnv(version:160000),RoutineEnv(strings:false),RoutineEnv(maxIdentifier:31)})
    Check(!Delta(Report([..rbase,rcallee],[rbase[0],rbase[1],env]),rcallee.Id).ExportSupported,"PG routine destination unsafe environment blocks creation");
foreach(var routine in new[]{Routine(rcallee.Key,eligible:false),Routine(rcallee.Key,acl:"{postgres=X/postgres}"),Routine(rcallee.Key,body:"1\nBEGIN ATOMIC SELECT 2; END"),Routine(rcallee.Key,owner:"")})
    Check(!Delta(Report([..rbase,routine],rbase),routine.Id).ExportSupported,"PG unsupported routine metadata/form blocked");
Check(!Delta(Report(rbase,[..rbase,rcallee]),rcallee.Id).ExportSupported,"PG routine removal remains blocked");
Check(!Delta(Report([..rbase,rcallee],[..rbase,changedCallee]),rcallee.Id).ExportSupported,"PG existing routine replacement remains blocked");
var rmixed=Report([..rbase,rcallee,Table(new(ObjectKind.Table,rs.Schema,"other"))],rbase);
Block(()=>PostgreSqlAdapter.Plan(rmixed,Select(rmixed,true,rcallee.Id,new ObjectKey(ObjectKind.Table,rs.Schema,"other").Id)),"routine_separate_plan","PG routine and unrelated DDL reviewed separately");

static CatalogObject PgCheck(ObjectKey table,string name,int val=0,string column="id",bool valid=true,bool deps=true,string op=">=")
{
    var ck=new ObjectKey(ObjectKind.Constraint,table.Schema,name,table.Name);
    var col=new ObjectKey(ObjectKind.Column,table.Schema,column,table.Name);
    return Obj(ck,new{Type="c",Sql="CHECK ("+column+" "+op+" "+val+")",Valid=valid},true,deps?[table.Id,col.Id]:[table.Id]);
}
static string PcEvidence(CatalogObject c,int literal=0,string column="id")=>"PostgreSQL independent CHECK proof: "+ModelJson.Serialize(new{Id=c.Id,Column=column,CanonicalColumn=column,Literal=literal});
static CatalogSnapshot PcSnap(CatalogObject[] objects,ObjectKey table,bool environment=true,bool tableProof=true,params string[] proofs)=>
    CatalogSnapshot.Create(Engine.PostgreSql,objects,(environment?new[]{PostgreSqlAdapter.CheckEnvironmentEvidence}:Array.Empty<string>())
        .Concat(tableProof?new[]{"PostgreSQL independent CHECK table: "+table.Id}:Array.Empty<string>()).Concat(proofs));
var ck1=PgCheck(piTable,"ck_one");var ck2=PgCheck(piTable,"ck_other",1);
var ckReport=PostgreSqlAdapter.Compare(PcSnap([..piBase,ck1,ck2],piTable,true,true,PcEvidence(ck1),PcEvidence(ck2,1)),PcSnap(piBase,piTable));
var ckPlan=PostgreSqlAdapter.Plan(ckReport,Select(ckReport,false,ck1.Id));var ckSpec=PostgreSqlAdapter.PrepareCheckApply(ckPlan,ckReport);
Check(ckSpec is not null&&ckSpec.RequiredOwner=="dbcmp_writer"&&ckSpec.Tables.SequenceEqual([piTable])&&ckSpec.Expected.Length==1&&ckSpec.ExpectedCoverage.SequenceEqual([PcEvidence(ck1)])&&ckSpec.Sql.Contains("CHECK (\"id\" >= 0)")&&!ckSpec.Sql.Contains("ck_other"),"PG CHECK typed selected SQL, writer, lock, expected definition/evidence");
var ckBatch=PostgreSqlAdapter.PrepareCheckApply(PostgreSqlAdapter.Plan(ckReport,Select(ckReport,false,ck1.Id,ck2.Id)),ckReport);
Check(ckBatch is not null&&ckBatch.Expected.Length==2&&ckBatch.ExpectedCoverage.Length==2&&ckBatch.Tables.Length==1,"PG CHECK selected atomic batch with distinct table locks");
Check(PostgreSqlAdapter.PrepareCheckApply(ckPlan with{Script=ckPlan.Script.Replace(" >= 0", " >= 1")},ckReport) is null,"PG CHECK modified SQL rejected");
Check(PostgreSqlAdapter.PrepareCheckApply(ckPlan with{TargetFingerprint="other"},ckReport) is null,"PG CHECK stale fingerprint rejected");
foreach(var checkCase in new[]{
    PostgreSqlAdapter.Compare(PcSnap([..piBase,ck1],piTable,false,true,PcEvidence(ck1)),PcSnap(piBase,piTable)),
    PostgreSqlAdapter.Compare(PcSnap([..piBase,ck1],piTable,true,false,PcEvidence(ck1)),PcSnap(piBase,piTable)),
    PostgreSqlAdapter.Compare(PcSnap([..piBase,ck1],piTable),PcSnap(piBase,piTable)),
    PostgreSqlAdapter.Compare(PcSnap([..piBase,ck1],piTable,true,true,PcEvidence(ck1,1)),PcSnap(piBase,piTable)),
    PostgreSqlAdapter.Compare(PcSnap([..piBase,ck1],piTable,true,true,PcEvidence(ck1),PcEvidence(ck1)),PcSnap(piBase,piTable)),
    PostgreSqlAdapter.Compare(PcSnap([..piBase,ck1],piTable,true,true,PcEvidence(ck1)),PcSnap(piBase,piTable,false)),
    PostgreSqlAdapter.Compare(PcSnap([..piBase,ck1],piTable,true,true,PcEvidence(ck1)),PcSnap(piBase,piTable,true,false)),
    PostgreSqlAdapter.Compare(PcSnap([..piBase,ck1],piTable,true,true,PcEvidence(ck1)),PcSnap([baseline[0],baseline[1],Defaults(),Roles(createDb:true),piType,piCol,piPermission],piTable)),
    PostgreSqlAdapter.Compare(PcSnap([..piBase,PgCheck(piTable,"ck_one",deps:false)],piTable,true,true,PcEvidence(ck1)),PcSnap(piBase,piTable))
})
    Check(PostgreSqlAdapter.PrepareCheckApply(PostgreSqlAdapter.Plan(checkCase,Select(checkCase,false,ck1.Id)),checkCase) is null,"PG CHECK missing/ambiguous proof, role or dependency fails closed");
Check(PostgreSqlAdapter.ExplainCheckApply(ckPlan,ckReport) is null,"PG CHECK eligible no manual-only reason");

// The additional comparisons stay manual even if a forged legacy proof is
// supplied. They do not introduce observation or coverage into old scopes.
foreach(var op in new[]{"<=","=","<>"})
{
    var c=PgCheck(piTable,"ck_comparison",5,op:op);
    var comparisonReport=PostgreSqlAdapter.Compare(PcSnap([..piBase,c],piTable,true,true,PcEvidence(c,5)),PcSnap(piBase,piTable));
    var comparisonPlan=PostgreSqlAdapter.Plan(comparisonReport,Select(comparisonReport,false,c.Id));
    Check(PostgreSqlAdapter.PrepareCheckApply(comparisonPlan,comparisonReport) is null,"PG unvalidated CHECK comparison rejected despite legacy evidence");
    var noProof=PostgreSqlAdapter.Compare(PcSnap([..piBase,c],piTable),PcSnap(piBase,piTable));
    Check(PostgreSqlAdapter.PrepareCheckApply(PostgreSqlAdapter.Plan(noProof,Select(noProof,false,c.Id)),noProof) is null,"PG unvalidated CHECK comparison rejected without evidence");
}


// Candidate observations are pure and never enter the legacy snapshot or apply path.
var rawComparison=new PostgreSqlCheckComparisonObservation.Observation("s","heap","ck_cmp","id","id","<=","id <= 5","CHECK (id <= 5)",true,true,true,true,true,true);
var observationFingerprint=ckReport.SourceFingerprint;
var observationProof=PostgreSqlCheckComparisonObservation.Prove(rawComparison);
Check(observationProof==new PostgreSqlCheckComparisonObservation.Candidate("s","heap","ck_cmp","id","<=",5),"PG comparison candidate typed observation");
Check(PostgreSqlCheckComparisonObservation.Prove(rawComparison with{Operator="=",Expression="id = 5",Definition="CHECK (id = 5)"})==
    new PostgreSqlCheckComparisonObservation.Candidate("s","heap","ck_cmp","id","=",5),"PG equality candidate typed observation");
var legacyAfterObservation=PostgreSqlAdapter.PrepareCheckApply(ckPlan,ckReport);
Check(ckReport.SourceFingerprint==observationFingerprint&&legacyAfterObservation is not null&&ckSpec is not null&&
    legacyAfterObservation.Sql==ckSpec.Sql&&legacyAfterObservation.ExpectedCoverage.SequenceEqual(ckSpec.ExpectedCoverage),
    "PG isolated observation leaves legacy fingerprint and apply unchanged");
foreach(var invalid in new[]{rawComparison with{Environment=false},rawComparison with{ConstraintShape=false},rawComparison with{ColumnShape=false},
    rawComparison with{NativeOperatorAndFunction=false},rawComparison with{PrimitiveTree=false},rawComparison with{Dependencies=false},
    rawComparison with{Operator=">="},rawComparison with{Operator="<>"},rawComparison with{Expression=null},
    rawComparison with{Expression="5 <= id",Definition="CHECK (5 <= id)"},rawComparison with{Expression="id <= -1",Definition="CHECK (id <= -1)"},
    rawComparison with{Expression="id <= 01",Definition="CHECK (id <= 01)"},rawComparison with{Expression="id <= 2147483648",Definition="CHECK (id <= 2147483648)"},
    rawComparison with{Definition="CHECK (id <= 6)"},rawComparison with{CanonicalColumn="other"},rawComparison with{Column=""}})
    Check(PostgreSqlCheckComparisonObservation.Prove(invalid) is null,"PG comparison candidate incomplete or unsafe observation rejected");
var quotedComparison=rawComparison with{Column="odd\"id",CanonicalColumn="\"odd\"\"id\"",Expression="\"odd\"\"id\" <= 5",Definition="CHECK (\"odd\"\"id\" <= 5)"};
Check(PostgreSqlCheckComparisonObservation.Prove(quotedComparison)?.Column=="odd\"id","PG comparison quoted column identity");


static CatalogObject WithDefault(CatalogObject col,string? value,bool? nullable=null)
{
    var definition=System.Text.Json.Nodes.JsonNode.Parse(col.Definition)!.AsObject();
    definition["default"]=value;
    if(nullable is not null)definition["notNull"]=!nullable.Value;
    return col with{Definition=ModelJson.Serialize(definition)};
}
static string PdEvidence(CatalogObject col,int literal=7)=>"PostgreSQL independent integer DEFAULT proof: "+ModelJson.Serialize(new{Id=col.Id,Literal=literal});
static CatalogSnapshot PdSnap(CatalogObject[] objects,ObjectKey table,ObjectKey col,bool metadata=true,bool independent=true,params string[] proofs)=>
    CatalogSnapshot.Create(Engine.PostgreSql,objects,new[]{PostgreSqlAdapter.CheckEnvironmentEvidence,"PostgreSQL independent CHECK table: "+table.Id}
        .Concat(metadata?new[]{PostgreSqlAdapter.DefaultEnvironmentEvidence}:Array.Empty<string>()).Concat(independent?new[]{"PostgreSQL independent DEFAULT column: "+col.Id}:Array.Empty<string>()).Concat(proofs));
var pdCol=WithDefault(piCol,"7");var pdBase=piBase.Where(o=>o.Id!=piCol.Id).ToArray();
var pdReport=PostgreSqlAdapter.Compare(PdSnap([..pdBase,pdCol],piTable,piCol.Key,true,true,PdEvidence(pdCol)),PdSnap(piBase,piTable,piCol.Key));
var pdPlan=PostgreSqlAdapter.Plan(pdReport,Select(pdReport,false,pdCol.Id));var pdSpec=PostgreSqlAdapter.PrepareDefaultApply(pdPlan,pdReport);
Check(pdSpec is not null&&pdSpec.RequiredOwner=="dbcmp_writer"&&pdSpec.Table==piTable&&pdSpec.Expected.Length==1&&pdSpec.Expected[0].Id==pdCol.Id&&pdSpec.Expected[0].Definition==pdCol.Definition&&pdSpec.ExpectedCoverage.SequenceEqual([PdEvidence(pdCol)])&&pdSpec.Sql.Contains("ALTER COLUMN \"id\" SET DEFAULT 7;"),"PG DEFAULT typed exact SQL, writer, lock, expected definition/evidence");
Check(PostgreSqlAdapter.PrepareDefaultApply(pdPlan with{Script=pdPlan.Script.Replace("DEFAULT 7","DEFAULT 8")},pdReport) is null,"PG DEFAULT modified SQL rejected");
Check(PostgreSqlAdapter.PrepareDefaultApply(pdPlan with{TargetFingerprint="other"},pdReport) is null,"PG DEFAULT stale fingerprint rejected");
foreach(var defCase in new[]{
    PostgreSqlAdapter.Compare(PdSnap([..pdBase,pdCol],piTable,piCol.Key,false,true,PdEvidence(pdCol)),PdSnap(piBase,piTable,piCol.Key)),
    PostgreSqlAdapter.Compare(PdSnap([..pdBase,pdCol],piTable,piCol.Key,true,false,PdEvidence(pdCol)),PdSnap(piBase,piTable,piCol.Key)),
    PostgreSqlAdapter.Compare(PdSnap([..pdBase,pdCol],piTable,piCol.Key),PdSnap(piBase,piTable,piCol.Key)),
    PostgreSqlAdapter.Compare(PdSnap([..pdBase,pdCol],piTable,piCol.Key,true,true,PdEvidence(pdCol,8)),PdSnap(piBase,piTable,piCol.Key)),
    PostgreSqlAdapter.Compare(PdSnap([..pdBase,pdCol],piTable,piCol.Key,true,true,PdEvidence(pdCol),PdEvidence(pdCol)),PdSnap(piBase,piTable,piCol.Key)),
    PostgreSqlAdapter.Compare(PdSnap([..pdBase,pdCol],piTable,piCol.Key,true,true,PdEvidence(pdCol)),PdSnap(piBase,piTable,piCol.Key,false)),
    PostgreSqlAdapter.Compare(PdSnap([..pdBase,pdCol],piTable,piCol.Key,true,true,PdEvidence(pdCol)),PdSnap(piBase,piTable,piCol.Key,true,false)),
    PostgreSqlAdapter.Compare(PdSnap([..pdBase,pdCol],piTable,piCol.Key,true,true,PdEvidence(pdCol)),PdSnap([baseline[0],baseline[1],Defaults(),Roles(createDb:true),piType,piCol,piPermission],piTable,piCol.Key)),
    PostgreSqlAdapter.Compare(PdSnap([..pdBase,pdCol],piTable,piCol.Key,true,true,PdEvidence(pdCol)),PdSnap([..pdBase,WithDefault(piCol,"5")],piTable,piCol.Key,true,true,PdEvidence(piCol,5))),
    PostgreSqlAdapter.Compare(PdSnap([..pdBase,pdCol],piTable,piCol.Key,true,true,PdEvidence(pdCol)),PdSnap([..pdBase,WithDefault(piCol,null,false)],piTable,piCol.Key)),
    PostgreSqlAdapter.Compare(PdSnap([..pdBase,pdCol,ck1],piTable,piCol.Key,true,true,PdEvidence(pdCol)),PdSnap([..piBase,ck1],piTable,piCol.Key))
})
    Check(PostgreSqlAdapter.PrepareDefaultApply(PostgreSqlAdapter.Plan(defCase,Select(defCase,false,pdCol.Id)),defCase) is null,"PG DEFAULT missing/ambiguous proof, role, previous default or changed nullability/dependency fails closed");
Check(PostgreSqlAdapter.ExplainDefaultApply(pdPlan,pdReport) is null,"PG DEFAULT eligible no manual-only reason");

// Exercise the actual manual SET DEFAULT plan/review entry offline. Journal
// capture is unavailable here; its optional failure must not change the plan.
var setOld=WithDefault(piCol,"5");
var setReport=PostgreSqlAdapter.Compare(PdSnap([..pdBase,pdCol],piTable,piCol.Key,true,true,PdEvidence(pdCol)),
    PdSnap([..pdBase,setOld],piTable,piCol.Key,true,true,PdEvidence(piCol,5))) with
    {SourceEndpoint=new("src:5432","source_db"),TargetEndpoint=new("dst:5432","target_db")};
var setRequest=Select(setReport,false,pdCol.Id) with{SourceEndpoint=setReport.SourceEndpoint,TargetEndpoint=setReport.TargetEndpoint};
var setUnbound=PostgreSqlAdapter.Plan(setReport,setRequest);
var setSource=new PostgreSqlAdapter.ExistingDefaultObservation(pdCol.Id,"123",10,"source_db","source_reader","dbcmp_writer",11,"5:(0,1)","6:(0,1)",7,
    new(pdCol.Id,101,1,PostgreSqlAdapter.MissingValueKind.Int4Literal,2),new(-1,null));
var setTarget=new PostgreSqlAdapter.ExistingDefaultObservation(pdCol.Id,"124",20,"target_db","target_reader","dbcmp_writer",22,"7:(0,1)","8:(0,1)",5,
    new(pdCol.Id,201,1,PostgreSqlAdapter.MissingValueKind.Int4Literal,3),new(-1,null));
Check(PostgreSqlAdapter.BindExistingDefaultDraft(setReport,setUnbound,setSource,setTarget),"PG existing DEFAULT manual review binds independent histories");
var setBound=PostgreSqlAdapter.Plan(setReport,setRequest);var setHash=setBound.PlanSha256;
Check(PostgreSqlAdapter.IsBoundExistingDefaultReplacementPlan(setBound)&&PostgreSqlAdapter.PrepareExistingDefaultReplacementDraftExecution(setBound,setReport) is not null&&
    PostgreSqlAdapter.PrepareExistingDefaultReplacementApply(setBound,setReport) is null,"PG existing DEFAULT bound review remains closed to Apply");
await PostgreSqlAdapter.CaptureOptionalExistingDefaultManualProtection(setBound,_=>Task.FromResult<PostgreSqlExistingDefaultReplacementExecution.ReadOnlyProtection?>(null),CancellationToken.None);
Check(setBound.PlanSha256==setHash&&PostgreSqlExistingDefaultReplacementExecution.ForClosedManualReview(setBound) is null&&
    PostgreSqlAdapter.PrepareExistingDefaultReplacementApply(setBound,setReport) is null,"PG missing optional journal retains exact manual review and closed Apply");

// Independent actual PG17 output from a disposable two-column projection.
var pvAst="({QUERY :commandType 1 :querySource 0 :canSetTag true :utilityStmt <> :resultRelation 0 :hasAggs false :hasWindowFuncs false :hasTargetSRFs false :hasSubLinks false :hasDistinctOn false :hasRecursive false :hasModifyingCTE false :hasForUpdate false :hasRowSecurity false :isReturn false :cteList <> :rtable ({RANGETBLENTRY :alias <> :eref {ALIAS :aliasname heap :colnames (\"id\" \"code\")} :rtekind 0 :relid 16386 :inh true :relkind r :rellockmode 1 :perminfoindex 1 :tablesample <> :lateral false :inFromCl true :securityQuals <>}) :rteperminfos ({RTEPERMISSIONINFO :relid 16386 :inh true :requiredPerms 2 :checkAsUser 0 :selectedCols (b 8 9) :insertedCols (b) :updatedCols (b)}) :jointree {FROMEXPR :fromlist ({RANGETBLREF :rtindex 1}) :quals <>} :mergeActionList <> :mergeTargetRelation 0 :mergeJoinCondition <> :targetList ({TARGETENTRY :expr {VAR :varno 1 :varattno 1 :vartype 23 :vartypmod -1 :varcollid 0 :varnullingrels (b) :varlevelsup 0 :varnosyn 1 :varattnosyn 1 :location -1} :resno 1 :resname id :ressortgroupref 0 :resorigtbl 16386 :resorigcol 1 :resjunk false} {TARGETENTRY :expr {VAR :varno 1 :varattno 2 :vartype 23 :vartypmod -1 :varcollid 0 :varnullingrels (b) :varlevelsup 0 :varnosyn 1 :varattnosyn 2 :location -1} :resno 2 :resname code :ressortgroupref 0 :resorigtbl 16386 :resorigcol 2 :resjunk false}) :override 0 :onConflict <> :returningList <> :groupClause <> :groupDistinct false :groupingSets <> :havingQual <> :windowClause <> :distinctClause <> :sortClause <> :limitOffset <> :limitCount <> :limitOption 0 :rowMarks <> :setOperations <> :constraintDeps <> :withCheckOptions <> :stmt_location -1 :stmt_len -1})";
var pvSch=Schema("vtest");var pvTable=new ObjectKey(ObjectKind.Table,"vtest","heap");var pvView=new ObjectKey(ObjectKind.View,"vtest","direct");
var pvCols=ImmutableArray.Create(new PostgreSqlAdapter.ViewColumnProof("id",1),new PostgreSqlAdapter.ViewColumnProof("code",2));
var pvSql=" SELECT id,\n    code\n   FROM vtest.heap;";
var pvEvidence=PostgreSqlAdapter.ViewEvidence(pvView,pvTable,16386,"_direct",pvAst,pvSql,pvCols,pvCols);
Check(pvEvidence is not null,"PG view exact original rewrite tree and canonical projection proven");
foreach(var badAst in new[]{pvAst.Replace(":hasAggs false",":hasAggs true"),pvAst.Replace(":varattno 2",":varattno 3"),pvAst.Replace(":selectedCols (b 8 9)",":selectedCols (b 8)"),pvAst.Replace(":checkAsUser 0",":checkAsUser 10"),pvAst.Replace(":quals <>",":quals {CONST}"),pvAst.Replace(":resname code",":resname alias"),pvAst.Replace(":vartype 23",":vartype 20"),pvAst.Replace(":alias <>",":alias {ALIAS :aliasname x}")})
    Check(PostgreSqlAdapter.ViewEvidence(pvView,pvTable,16386,"_direct",badAst,pvSql,pvCols,pvCols) is null,"PG view changed AST field/node fails closed");
Check(PostgreSqlAdapter.ViewEvidence(pvView,pvTable,16386,"_direct",pvAst,pvSql.Replace("code","code AS alias"),pvCols,pvCols) is null,"PG view changed canonical SQL rejected independently of AST");
Check(PostgreSqlAdapter.ViewEvidence(pvView,pvTable,16386,"__direct",pvAst,pvSql,pvCols,pvCols) is null,"PG view unexpected implicit array name rejected");
var pvId=PgIndexColumn(pvTable,"id",1);var pvCode=PgIndexColumn(pvTable,"code",2);
var pvObj=Obj(pvView,new{Sql=pvSql,Options=(string?)null,Kind="v"},true,pvSch.Id,pvId.Id,pvCode.Id);
var pvPerm=Obj(new(ObjectKind.Permission,"vtest","View:direct"),new{Kind="View",Owner="dbcmp_writer",Acl=(string?)null},false,pvView.Id);
var pvOut1=PgIndexColumn(pvView,"id",1) with{Supported=false,UnsupportedReason="fixture view output"};
var pvOut2=PgIndexColumn(pvView,"code",2) with{Supported=false,UnsupportedReason="fixture view output"};
var pvBase=new[]{Obj(pvSch,new{Kind="schema"}),SchemaPermission("vtest"),Defaults(),Roles(),PgIndexTable(pvTable),PgIndexPermission(pvTable),pvId,pvCode};
var pvTypes=Namespace(("vtest","heap"),("vtest","_heap"),("vtest","direct"),("vtest","_direct"));
var pvTargetTypes=Namespace(("vtest","heap"),("vtest","_heap"));
var pvRelations=PgRelationNames(true,("vtest","heap","r"),("vtest","direct","v"));var pvTargetRelations=PgRelationNames(true,("vtest","heap","r"));
CatalogObject[] pvS=[..pvBase,pvObj,pvPerm,pvOut1,pvOut2,pvTypes,pvRelations];
CatalogObject[] pvT=[..pvBase,pvTargetTypes,pvTargetRelations];
var pvContext=new[]{PostgreSqlAdapter.ViewEnvironmentEvidence,PostgreSqlAdapter.CheckEnvironmentEvidence,PostgreSqlAdapter.DefaultEnvironmentEvidence,
    "PostgreSQL independent CHECK table: "+pvTable.Id,"PostgreSQL direct view base type context: "+pvTable.Id};
var pvRemoved=new[]{"PostgreSQL independent DEFAULT column: "+pvId.Id,"PostgreSQL independent DEFAULT column: "+pvCode.Id};
ComparisonReport PvReport(CatalogObject[] source,CatalogObject[] target,string[] sourceCoverage,string[] targetCoverage)=>PostgreSqlAdapter.Compare(CatalogSnapshot.Create(Engine.PostgreSql,source,sourceCoverage),CatalogSnapshot.Create(Engine.PostgreSql,target,targetCoverage));
var pvReport=PvReport(pvS,pvT,[..pvContext,pvEvidence!],[..pvContext,..pvRemoved]);
Block(()=>PostgreSqlAdapter.Plan(pvReport,Select(pvReport,false,pvView.Id)),"dependencies_required","PG view output closure explicitly required");
var pvPlan=PostgreSqlAdapter.Plan(pvReport,Select(pvReport,true,pvView.Id));var pvSpec=PostgreSqlAdapter.PrepareViewApply(pvPlan,pvReport);
Check(pvSpec is not null&&pvSpec.Table==pvTable&&pvSpec.RequiredOwner=="dbcmp_writer"&&pvSpec.Expected.Length==6&&
    pvSpec.ExpectedCoverage.SequenceEqual([pvEvidence!])&&pvSpec.RemovedCoverage.ToHashSet().SetEquals(pvRemoved)&&pvSpec.Sql=="CREATE VIEW \"vtest\".\"direct\" AS SELECT \"id\", \"code\" FROM \"vtest\".\"heap\";",
    "PG view exact typed SQL, lock, owner, namespace/permission/output postconditions and precise coverage removal");
Check(PostgreSqlAdapter.PrepareViewApply(pvPlan with{Script=pvPlan.Script.Replace("SELECT \"id\"","SELECT 1")},pvReport) is null,"PG view modified SQL rejected");
Check(PostgreSqlAdapter.PrepareViewApply(pvPlan with{TargetFingerprint="other"},pvReport) is null,"PG view stale fingerprint rejected");
Check(PostgreSqlAdapter.PrepareViewApply(PostgreSqlAdapter.Plan(pvReport,Select(pvReport,true,pvOut1.Id)),pvReport) is null,"PG view output-only selection remains manual");
foreach(var viewCase in new[]{
    PvReport(pvS,pvT,pvContext,[..pvContext,..pvRemoved]),
    PvReport(pvS,pvT,[..pvContext,pvEvidence!,pvEvidence!],[..pvContext,..pvRemoved]),
    PvReport(pvS,pvT,[..pvContext,pvEvidence!],[..pvContext,pvRemoved[0]]),
    PvReport(pvS,pvT,[..pvContext,pvEvidence!],[..pvContext,..pvRemoved,pvEvidence!]),
    PvReport(pvS,pvT,[..pvContext,pvEvidence!,pvRemoved[0]],[..pvContext,..pvRemoved]),
    PvReport(pvS,[..pvBase,Namespace(("vtest","heap"),("vtest","_heap"),("vtest","_direct")),pvTargetRelations],[..pvContext,pvEvidence!],[..pvContext,..pvRemoved]),
    PvReport(pvS,[..pvBase,pvTargetTypes,PgRelationNames(true,("vtest","heap","r"),("vtest","direct","S"))],[..pvContext,pvEvidence!],[..pvContext,..pvRemoved]),
    PvReport(pvS,pvT.Select(o=>o.Id==Roles().Id?Roles(createDb:true):o).ToArray(),[..pvContext,pvEvidence!],[..pvContext,..pvRemoved]),
    PvReport(pvS.Select(o=>o.Id==pvPerm.Id?Obj(pvPerm.Key,new{Kind="View",Owner="dbcmp_writer",Acl="{reader=r/dbcmp_writer}"},false,pvView.Id):o).ToArray(),pvT,[..pvContext,pvEvidence!],[..pvContext,..pvRemoved])
})
    Check(PostgreSqlAdapter.PrepareViewApply(PostgreSqlAdapter.Plan(viewCase,Select(viewCase,true,pvView.Id)),viewCase) is null,"PG view missing/ambiguous proof, collision, role or ACL stays manual");
Check(PostgreSqlAdapter.ExplainViewApply(pvPlan,pvReport) is null,"PG view eligible no manual-only reason");

var puKey=new ObjectKey(ObjectKind.Constraint,"vtest","uq_id","heap");
var puCol=WithDefault(pvId,null,false);
var puConstraint=Obj(puKey,new{Type="u",Sql="UNIQUE (id)",Valid=true},true,pvTable.Id,puCol.Id);
var puEvidence=PostgreSqlAdapter.UniqueEvidence(puKey,"id","uq_id","UNIQUE (id)","CREATE UNIQUE INDEX uq_id ON vtest.heap USING btree (id)");
Check(puEvidence is not null,"PG UNIQUE actual canonical constraint/index definition proven");
foreach(var badIndex in new[]{"CREATE INDEX uq_id ON vtest.heap USING btree (id)","CREATE UNIQUE INDEX uq_id ON vtest.heap USING btree (id DESC)","CREATE UNIQUE INDEX uq_id ON vtest.heap USING btree (id) INCLUDE (code)","CREATE UNIQUE INDEX uq_id ON vtest.heap USING btree (id) WHERE id>0","CREATE UNIQUE INDEX uq_id ON vtest.heap USING btree (id) WITH (fillfactor=90)"})
    Check(PostgreSqlAdapter.UniqueEvidence(puKey,"id","uq_id","UNIQUE (id)",badIndex) is null,"PG UNIQUE noncanonical backing index rejected");
Check(PostgreSqlAdapter.UniqueEvidence(puKey,"id","uq_id","UNIQUE NULLS NOT DISTINCT (id)","CREATE UNIQUE INDEX uq_id ON vtest.heap USING btree (id)") is null,"PG UNIQUE nonordinary constraint semantics rejected");
Check(PostgreSqlAdapter.UniqueEvidence(puKey,"id","different","UNIQUE (id)","CREATE UNIQUE INDEX different ON vtest.heap USING btree (id)") is null,"PG UNIQUE backing name must equal constraint");
var puBase=pvBase.Where(o=>o.Id!=pvId.Id).Append(puCol).ToArray();
var puIndex=PgIndexEvidence(true,true,("vtest","heap","uq_id","dbcmp_writer",new[]{"id"},false));
var puTargetIndex=PgIndexEvidence(true,true);
var puRel=PgRelationNames(true,("vtest","heap","r"),("vtest","uq_id","i"));
var puTargetRel=PgRelationNames(true,("vtest","heap","r"));
CatalogObject[] puS=[..puBase,puConstraint,puIndex,puRel];
CatalogObject[] puT=[..puBase,puTargetIndex,puTargetRel];
var puContext=new[]{PostgreSqlAdapter.UniqueEnvironmentEvidence,PostgreSqlAdapter.ViewEnvironmentEvidence,PostgreSqlAdapter.CheckEnvironmentEvidence,PostgreSqlAdapter.DefaultEnvironmentEvidence,
    "PostgreSQL direct view base type context: "+pvTable.Id,"PostgreSQL UNIQUE table outbound context: "+pvTable.Id};
var puRemoved=new[]{"PostgreSQL independent CHECK table: "+pvTable.Id,"PostgreSQL independent DEFAULT column: "+puCol.Id,"PostgreSQL independent DEFAULT column: "+pvCode.Id};
var pnTarget=pvBase.Select(o=>o.Id==pvId.Id?WithDefault(pvId,null,false):o).ToArray();
string[] pnCoverage=[..puContext,..puRemoved];
var pnReport=PvReport(pvBase,pnTarget,pnCoverage,pnCoverage);
var pnPlan=PostgreSqlAdapter.Plan(pnReport,Select(pnReport,false,pvId.Id));
var pnSpec=PostgreSqlAdapter.PrepareRelaxNullabilityApply(pnPlan,pnReport);
Check(pnSpec is not null&&pnSpec.Sql=="ALTER TABLE \"vtest\".\"heap\" ALTER COLUMN \"id\" DROP NOT NULL;"
    &&pnSpec.Table==pvTable&&pnSpec.RequiredOwner=="dbcmp_writer"&&pnSpec.Expected.Id==pvId.Id&&pnSpec.Expected.Definition==pvId.Definition,
    "PG DROP NOT NULL exact typed plan, owner, lock and column postcondition");
Check(PostgreSqlAdapter.PrepareDefaultApply(pnPlan,pnReport) is null&&PostgreSqlAdapter.PrepareRelaxNullabilityApply(pdPlan,pdReport) is null,
    "PG DROP NOT NULL and literal DEFAULT require their own proofs");
Check(PostgreSqlAdapter.PrepareRelaxNullabilityApply(pnPlan with{Script=pnPlan.Script.Replace("DROP NOT NULL","SET NOT NULL")},pnReport) is null,
    "PG DROP NOT NULL rejects changed reviewed SQL");
Check(PostgreSqlAdapter.PrepareRelaxNullabilityApply(pnPlan with{TargetFingerprint="other"},pnReport) is null,
    "PG DROP NOT NULL rejects stale fingerprints");
foreach(var pnCase in new[]{
    PvReport(pvBase,pnTarget,pnCoverage.Where(s=>s!=PostgreSqlAdapter.UniqueEnvironmentEvidence).ToArray(),pnCoverage),
    PvReport(pvBase,pnTarget,pnCoverage,pnCoverage.Where(s=>s!=puRemoved[1]).ToArray()),
    PvReport(pvBase,pnTarget.Select(o=>o.Id==Roles().Id?Roles(createDb:true):o).ToArray(),pnCoverage,pnCoverage),
    PvReport([..pvBase,PgIndex(pvTable,"additional")],[..pnTarget,PgIndex(pvTable,"additional")],pnCoverage,pnCoverage),
    PvReport(pvBase.Select(o=>o.Id==pvId.Id?WithDefault(o,"7"):o).ToArray(),
        pnTarget.Select(o=>o.Id==pvId.Id?WithDefault(o,"7"):o).ToArray(),pnCoverage,pnCoverage)
})
{
    var pnCasePlan=PostgreSqlAdapter.Plan(pnCase,Select(pnCase,false,pvId.Id));
    Check(PostgreSqlAdapter.PrepareRelaxNullabilityApply(pnCasePlan,pnCase) is null&&
        PostgreSqlAdapter.ExplainColumnApply(pnCasePlan,pnCase)?.StartsWith("pg_nullability_proof:",StringComparison.Ordinal)==true,
        "PG DROP NOT NULL refuses missing dependency proof, owner mismatch or extra dependencies and explains why");
}

var pnTightenReport=PvReport(pnTarget,pvBase,pnCoverage,pnCoverage);
var pnTightenPlan=PostgreSqlAdapter.Plan(pnTightenReport,Select(pnTightenReport,false,pvId.Id));
var pnTightenSpec=PostgreSqlAdapter.PrepareNullabilityApply(pnTightenPlan,pnTightenReport);
Check(pnTightenSpec is {SetsNotNull:true}&&pnTightenSpec.Sql=="ALTER TABLE \"vtest\".\"heap\" ALTER COLUMN \"id\" SET NOT NULL;"
    &&pnTightenSpec.Expected.Id==pvId.Id&&pnTightenSpec.Table==pvTable&&pnTightenSpec.RequiredOwner=="dbcmp_writer",
    "PG SET NOT NULL exact typed plan after native metadata proof");
Check(PostgreSqlAdapter.PrepareRelaxNullabilityApply(pnTightenPlan,pnTightenReport) is null,
    "PG SET NOT NULL never takes the relaxation-only entry point");
Check(PostgreSqlAdapter.PrepareNullabilityApply(pnTightenPlan with{Script=pnTightenPlan.Script.Replace("SET NOT NULL","DROP NOT NULL")},pnTightenReport) is null,
    "PG SET NOT NULL rejects changed reviewed direction");
var pnTightenUnproven=PvReport(pnTarget,pvBase,pnCoverage,pnCoverage.Where(s=>s!=PostgreSqlAdapter.UniqueEnvironmentEvidence).ToArray());
Block(()=>PostgreSqlAdapter.Plan(pnTightenUnproven,Select(pnTightenUnproven,false,pvId.Id)),"unsupported_difference",
    "PG SET NOT NULL is unavailable without native outgoing context");

var puReport=PvReport(puS,puT,[..puContext,puEvidence!],[..puContext,..puRemoved]);
var puPlan=PostgreSqlAdapter.Plan(puReport,Select(puReport,false,puKey.Id));var puSpec=PostgreSqlAdapter.PrepareUniqueApply(puPlan,puReport);
Check(puSpec is not null&&puSpec.RequiredOwner=="dbcmp_writer"&&puSpec.Table==pvTable&&puSpec.Expected.Length==3&&
    puSpec.ExpectedCoverage.SequenceEqual([puEvidence!])&&puSpec.RemovedCoverage.ToHashSet().SetEquals(puRemoved)&&
    puSpec.Expected.Single(o=>o.Id==puIndex.Id).Definition==puIndex.Definition&&puSpec.Expected.Single(o=>o.Id==puRel.Id).Definition==puRel.Definition&&
    puSpec.Sql=="SET LOCAL default_tablespace = '';\nALTER TABLE \"vtest\".\"heap\" ADD CONSTRAINT \"uq_id\" UNIQUE (\"id\");",
    "PG UNIQUE exact SQL, lock, owner, constraint/backing index/namespace and coverage delta");
Check(PostgreSqlAdapter.PrepareUniqueApply(puPlan with{Script=puPlan.Script.Replace("UNIQUE (\"id\")","UNIQUE (\"code\")")},puReport) is null,"PG UNIQUE altered SQL rejected");
Check(PostgreSqlAdapter.PrepareUniqueApply(puPlan with{TargetFingerprint="other"},puReport) is null,"PG UNIQUE stale fingerprint rejected");
foreach(var uqCase in new[]{
    PvReport(puS,puT,puContext,[..puContext,..puRemoved]),
    PvReport(puS,puT,[..puContext,puEvidence!,puEvidence!],[..puContext,..puRemoved]),
    PvReport(puS,puT,[..puContext,puEvidence!],[..puContext,puRemoved[0]]),
    PvReport(puS,puT,[..puContext,puEvidence!,puRemoved[1]],[..puContext,..puRemoved]),
    PvReport(puS,puT,[..puContext,puEvidence!],[..puContext.Where(x=>!x.StartsWith("PostgreSQL UNIQUE table outbound",StringComparison.Ordinal)),..puRemoved]),
    PvReport(puS.Select(o=>o.Id==puIndex.Id?PgIndexEvidence(true,true,("vtest","heap","uq_id","other",new[]{"id"},false)):o).ToArray(),puT,[..puContext,puEvidence!],[..puContext,..puRemoved]),
    PvReport(puS.Select(o=>o.Id==puIndex.Id?PgIndexEvidence(true,true,("vtest","heap","uq_id","dbcmp_writer",new[]{"code"},false)):o).ToArray(),puT,[..puContext,puEvidence!],[..puContext,..puRemoved]),
    PvReport(puS.Select(o=>o.Id==puIndex.Id?PgIndexEvidence(true,true,("vtest","heap","uq_id","dbcmp_writer",new[]{"id"},true)):o).ToArray(),puT,[..puContext,puEvidence!],[..puContext,..puRemoved]),
    PvReport(puS,puT.Select(o=>o.Id==puTargetRel.Id?PgRelationNames(true,("vtest","heap","r"),("vtest","uq_id","S")):o).ToArray(),[..puContext,puEvidence!],[..puContext,..puRemoved]),
    PvReport(puS,puT.Select(o=>o.Id==puTargetIndex.Id?PgIndexEvidence(true,false):o).ToArray(),[..puContext,puEvidence!],[..puContext,..puRemoved]),
    PvReport(puS,puT.Select(o=>o.Id==Roles().Id?Roles(createDb:true):o).ToArray(),[..puContext,puEvidence!],[..puContext,..puRemoved]),
    PvReport(puS.Select(o=>o.Id==puCol.Id?pvId:o).ToArray(),puT.Select(o=>o.Id==puCol.Id?pvId:o).ToArray(),[..puContext,puEvidence!],[..puContext,..puRemoved]),
    PvReport([..puS,PgCheck(pvTable,"additional")],puT,[..puContext,puEvidence!],[..puContext,..puRemoved])
})
    Check(PostgreSqlAdapter.PrepareUniqueApply(PostgreSqlAdapter.Plan(uqCase,Select(uqCase,false,puKey.Id)),uqCase) is null,"PG UNIQUE missing/ambiguous proof, namespace/index/role/nullability or extra constraint stays manual");
Check(PostgreSqlAdapter.ExplainConstraintApply(puPlan,puReport) is null,"PG UNIQUE eligible no manual-only reason");

// UNIQUE CLUSTER prerequisite deliberately does not depend on a fabricated
// ordinary reference marker. Physical preference/rewrite is a separate review.
{
    var src = puS.Where(o=>o.Id!=pvCode.Id).ToArray();
    var dst = puT.Where(o=>o.Id!=pvCode.Id).ToArray();
    var absentCoverage = puRemoved.Where(x=>!x.EndsWith(pvCode.Id,StringComparison.Ordinal)).ToArray();
    string[] unmarked=[..puContext,puEvidence!];
    var ordinary = PvReport(src,dst,unmarked,[..puContext,..absentCoverage]);
    var existing = PvReport(src,src,puContext,unmarked); // source marker not independently observed here
    var selected = PostgreSqlAdapter.SelectClusterUniqueKey(ordinary,puKey);
    Check(selected is {TargetState:PostgreSqlAdapter.ClusterUniqueTargetState.MissingConstraint}&&
        selected.Column==puCol.Key&&selected.Table==pvTable,"PG UNIQUE CLUSTER identifies separate logical prerequisite");
    Check(PostgreSqlAdapter.SelectClusterUniqueKey(existing,puKey) is
        {TargetState:PostgreSqlAdapter.ClusterUniqueTargetState.ExistingEquivalentConstraint},"PG UNIQUE CLUSTER recognizes equivalent existing key despite absent ordinary marker");
    var logical=PostgreSqlAdapter.Plan(ordinary,Select(ordinary,false,puKey.Id));
    Check(PostgreSqlAdapter.PrepareClusterUniqueOrdinaryPrerequisite(logical,ordinary,puKey) is {Sql:var logicalSql}&&
        logicalSql.Contains(" UNIQUE (",StringComparison.Ordinal)&&!logicalSql.Contains("CLUSTER",StringComparison.Ordinal)&&
        !logicalSql.Contains("PRIMARY KEY",StringComparison.Ordinal),"PG UNIQUE logical prerequisite uses existing exact normal apply without physical or PK change");
    Check(PostgreSqlAdapter.PrepareClusterUniqueOrdinaryPrerequisite(logical,existing,puKey) is null,
        "PG UNIQUE existing constraint is never recreated");
    var markerUnknown=PvReport(src,dst,puContext,[..puContext,..absentCoverage]);
    Check(PostgreSqlAdapter.SelectClusterUniqueKey(markerUnknown,puKey) is
        {TargetState:PostgreSqlAdapter.ClusterUniqueTargetState.MissingConstraint}&&
        PostgreSqlAdapter.PrepareClusterUniqueOrdinaryPrerequisite(logical,markerUnknown,puKey) is null,
        "PG UNIQUE missing source ordinary proof is not forged or interpreted as clustered");
    Check(PostgreSqlAdapter.PrepareClusterUniqueOrdinaryPrerequisite(logical with {Script=logical.Script.Replace("UNIQUE","PRIMARY KEY")},ordinary,puKey) is null,
        "PG UNIQUE cannot dispatch a changed reviewed PK statement");
    Check(PostgreSqlAdapter.PrepareClusterUniqueOrdinaryPrerequisite(logical with {DestructiveAllowed=true},ordinary,puKey) is null,
        "PG UNIQUE separate logical prerequisite cannot broaden destructive policy");
    CatalogObject AlterKey(string type,string sql)=>Obj(puKey,new{Type=type,Sql=sql,Valid=true},true,pvTable.Id,puCol.Id);
    foreach(var wrong in new[]{AlterKey("p","PRIMARY KEY (id)"),AlterKey("u","UNIQUE NULLS NOT DISTINCT (id)"),AlterKey("u","UNIQUE (id) DEFERRABLE")})
        Check(PostgreSqlAdapter.SelectClusterUniqueKey(PvReport(src.Select(o=>o.Id==puKey.Id?wrong:o).ToArray(),dst,puContext,[..puContext,..absentCoverage]),puKey) is null,
            "PG UNIQUE CLUSTER refuses PK, NND or deferred semantics");
    var nullable=WithDefault(puCol,null,true);
    Check(PostgreSqlAdapter.SelectClusterUniqueKey(PvReport(src.Select(o=>o.Id==puCol.Id?nullable:o).ToArray(),
        dst.Select(o=>o.Id==puCol.Id?nullable:o).ToArray(),puContext,[..puContext,..absentCoverage]),puKey) is null,
        "PG UNIQUE CLUSTER refuses nullable-column policy change");
    var collision=dst.Select(o=>o.Id==puTargetRel.Id?PgRelationNames(true,("vtest","heap","r"),("vtest","uq_id","S")):o).ToArray();
    Check(PostgreSqlAdapter.SelectClusterUniqueKey(PvReport(src,collision,puContext,[..puContext,..absentCoverage]),puKey) is null,
        "PG UNIQUE CLUSTER refuses occupied destination namespace");
    Check(PostgreSqlAdapter.SelectClusterUniqueKey(PvReport(src,[..dst,PgIndex(pvTable,"other_index")],puContext,[..puContext,..absentCoverage]),puKey) is null,
        "PG UNIQUE CLUSTER refuses additional destination index");
    Check(PostgreSqlAdapter.SelectClusterUniqueKey(PvReport(src,dst,puContext,[..puContext,absentCoverage[0]]),puKey) is null,
        "PG UNIQUE CLUSTER requires independently observed destination heap");
    var wrongIndex=src.Select(o=>o.Id==puIndex.Id?PgIndexEvidence(true,true,("vtest","heap","uq_id","dbcmp_writer",new[]{"id"},true)):o).ToArray();
    Check(PostgreSqlAdapter.SelectClusterUniqueKey(PvReport(wrongIndex,dst,puContext,[..puContext,..absentCoverage]),puKey) is null,
        "PG UNIQUE CLUSTER refuses standalone backing-index evidence");
    Check(PostgreSqlAdapter.SelectClusterUniqueKey(PvReport(src,src.Select(o=>o.Id==puKey.Id?AlterKey("p","PRIMARY KEY (id)"):o).ToArray(),puContext,puContext),puKey) is null,
        "PG UNIQUE CLUSTER cannot select target PRIMARY KEY even with same name");
    Check(PostgreSqlAdapter.SelectClusterUniqueKey(PvReport(src,src.Select(o=>o.Id==puIndex.Id?PgIndexEvidence(true,true,("vtest","heap","uq_id","other",new[]{"id"},false)):o).ToArray(),puContext,puContext),puKey) is null,
        "PG UNIQUE CLUSTER requires exact destination index ownership");

    // Complete synthetic native shape; source is truly marked as observed
    // in this model, never assigned ordinary-key evidence to enable Apply.
    string[] nativeContext=[..puContext,PostgreSqlAdapter.PrimaryCreationEnvironmentEvidence];
    var missingNative=PvReport(src,dst,nativeContext,[..nativeContext,..absentCoverage]) with
        {SourceEndpoint=new("source","lab"),TargetEndpoint=new("target","lab")};
    var left=new PostgreSqlAdapter.ClusterPreferenceObservation(pvTable,puKey,puCol.Key.Name,"dbcmp_writer",
        "UNIQUE (id)","CREATE UNIQUE INDEX uq_id ON vtest.heap USING btree (id)",true,
        new("100",10,11,12,13,14,15),missingNative.Source,[-8,2,4],PostgreSqlAdapter.ClusterKeyKind.UniqueConstraint);
    var right=new PostgreSqlAdapter.ClusterMissingHeapObservation(pvTable,puCol.Key.Name,"dbcmp_writer",
        "200",20,21,22,missingNative.Target,[-7,6,9]);
    var draft=PostgreSqlAdapter.PrepareClusterUniqueMissingDraft(missingNative,left,right);
    Check(draft is not null&&draft.KeyKind==PostgreSqlAdapter.ClusterKeyKind.UniqueConstraint&&
        draft.Command=="SET LOCAL default_tablespace = '';\nALTER TABLE ONLY \"vtest\".\"heap\" ADD CONSTRAINT \"uq_id\" UNIQUE (\"id\");"&&
        !draft.CanApply,"PG marked-source missing UNIQUE distinct closed logical draft");
    Check(draft!.Expected.Objects.Single(o=>o.Id==pvTable.Id).Definition==missingNative.Target.Objects.Single(o=>o.Id==pvTable.Id).Definition&&
        draft.Expected.Objects.Single(o=>o.Id==puCol.Id).Definition==missingNative.Target.Objects.Single(o=>o.Id==puCol.Id).Definition,
        "PG marked-source missing UNIQUE preserves table effective default replica identity and NOT NULL");
    Check(draft.Expected.CoverageLimits.Contains(puEvidence!)&&!missingNative.Source.CoverageLimits.Contains(puEvidence!)&&
        !missingNative.Target.CoverageLimits.Contains(puEvidence!), "PG marked-source missing UNIQUE only expects new unmarked target ordinary proof");
    Check(PostgreSqlAdapter.PrepareClusterUniqueMissingDraft(missingNative,left with{KeyKind=PostgreSqlAdapter.ClusterKeyKind.PrimaryKey},right) is null,
        "PG marked-source missing UNIQUE rejects PK substitution");
    Check(PostgreSqlAdapter.PrepareClusterUniqueMissingDraft(missingNative,left,right with{Rows=[1,1]}) is null,
        "PG marked-source missing UNIQUE duplicate rows rejected");
    var created=left with {Clustered=false,Catalog=draft.Expected,Physical=new("200",20,21,31,32,22,33),Rows=right.Rows};
    Check(PostgreSqlAdapter.CheckClusterKeyCreated(draft,right,created),"PG marked-source UNIQUE exact separate logical result");
    Check(!PostgreSqlAdapter.CheckClusterKeyCreated(draft,right,created with{KeyKind=PostgreSqlAdapter.ClusterKeyKind.PrimaryKey}),
        "PG marked-source UNIQUE result cannot introduce PK");
    Check(!PostgreSqlAdapter.CheckClusterKeyCreated(draft,right,created with{Rows=left.Rows}),
        "PG marked-source UNIQUE preserves destination data, not source data");
    Check(PostgreSqlAdapter.PrepareClusterUniqueExistingDraft(missingNative,left,created,PostgreSqlAdapter.ClusterPreferenceAction.MarkPreference) is null,
        "PG physical review impossible before fresh comparison of logical key");
    var equivalent=PostgreSqlAdapter.Compare(left.Catalog,created.Catalog) with
        {SourceEndpoint=missingNative.SourceEndpoint,TargetEndpoint=missingNative.TargetEndpoint};
    var mark=PostgreSqlAdapter.PrepareClusterUniqueExistingDraft(equivalent,left,created,PostgreSqlAdapter.ClusterPreferenceAction.MarkPreference);
    var rewrite=PostgreSqlAdapter.PrepareClusterUniqueExistingDraft(equivalent,left,created,PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce);
    Check(mark?.Command=="ALTER TABLE \"vtest\".\"heap\" CLUSTER ON \"uq_id\";"&&
        rewrite?.Command=="CLUSTER \"vtest\".\"heap\" USING \"uq_id\";"&&mark.ReviewSha256!=rewrite.ReviewSha256,
        "PG fresh equivalent UNIQUE separate native marker and physical rewrite reviews");
    Check(PostgreSqlAdapter.PrepareClusterUniqueExistingDraft(equivalent,left,created with{KeyKind=PostgreSqlAdapter.ClusterKeyKind.PrimaryKey},
        PostgreSqlAdapter.ClusterPreferenceAction.MarkPreference) is null,"PG physical UNIQUE review rejects target PK substitution");
}


var pfParent=new ObjectKey(ObjectKind.Table,"vtest","parent");
var pfParentId=WithDefault(PgIndexColumn(pfParent,"id",1),null,false);
var pfUnique=new ObjectKey(ObjectKind.Constraint,"vtest","uq_parent","parent");
var pfUniqueObj=Obj(pfUnique,new{Type="u",Sql="UNIQUE (id)",Valid=true},true,pfParent.Id,pfParentId.Id);
var pfUniqueSql="CREATE UNIQUE INDEX uq_parent ON vtest.parent USING btree (id)";
var pfUniqueProof=PostgreSqlAdapter.UniqueEvidence(pfUnique,"id","uq_parent","UNIQUE (id)",pfUniqueSql)!;
var pfKey=new ObjectKey(ObjectKind.Constraint,"vtest","fk_heap","heap");
var pfSql="FOREIGN KEY (id) REFERENCES vtest.parent(id)";
var pfEvidence=PostgreSqlAdapter.ForeignKeyEvidence(pfKey,"id","parent","id","uq_parent",pfSql,"UNIQUE (id)",pfUniqueSql);
Check(pfEvidence is not null,"PG FK canonical native constraint and referenced UNIQUE index proof");
string? CompositeEvidence(string child,string parent,string index,string kind="u")=>
    PostgreSqlAdapter.ForeignKeyEvidence(pfKey,child,"parent",parent,"uq_parent",
        $"FOREIGN KEY ({child}) REFERENCES vtest.parent({parent})",
        kind=="i"?null:(kind=="p"?"PRIMARY KEY":"UNIQUE")+$" ({parent})",
        $"CREATE UNIQUE INDEX uq_parent ON vtest.parent USING btree ({index})",kind);
foreach(var kind in new[]{"u","p"})
    Check(CompositeEvidence("region, account, item","zone, id, sku","zone, id, sku",kind) is not null,"PG three-column FK retains positional mapping");
Check(CompositeEvidence("a, b","x, y","y, x") is null,"PG composite FK reversed index");
Check(CompositeEvidence("a, b","x, y","x, y","i") is not null,"PG two-column composite FK standalone index observation prepared");
Check(CompositeEvidence("a, b, c","x, y, z","x, y, z","i") is null,"PG standalone composite FK remains limited to two columns");
Check(CompositeEvidence("a","x, y","x, y") is null,"PG composite FK arity mismatch");
Check(CompositeEvidence("a, a","x, y","x, y") is null,"PG composite FK repeated child");
Check(CompositeEvidence("a, b","x, x","x, x") is null,"PG composite FK repeated parent");
Check(CompositeEvidence("a, b) --","x, y","x, y") is null,"PG composite FK invalid identifier");
foreach(var bad in new[]{pfSql+" ON DELETE CASCADE",pfSql+" DEFERRABLE",pfSql+" NOT VALID","FOREIGN KEY (code) REFERENCES vtest.parent(id)","FOREIGN KEY (id) REFERENCES vtest.other(id)"})
    Check(PostgreSqlAdapter.ForeignKeyEvidence(pfKey,"id","parent","id","uq_parent",bad,"UNIQUE (id)",pfUniqueSql) is null,"PG FK altered semantics rejected");
Check(PostgreSqlAdapter.ForeignKeyEvidence(pfKey,"id","heap","id","uq_parent","FOREIGN KEY (id) REFERENCES vtest.heap(id)","UNIQUE (id)",pfUniqueSql) is null,"PG FK self-reference rejected");
Check(PostgreSqlAdapter.ForeignKeyEvidence(pfKey,"id","parent","id","uq_parent",pfSql,"PRIMARY KEY (id)",pfUniqueSql) is null,"PG FK reference type cannot silently change from UNIQUE to PK");
Check(PostgreSqlAdapter.ForeignKeyEvidence(pfKey,"id","parent","id","uq_parent",pfSql,"UNIQUE (id)",pfUniqueSql+" WHERE id>0") is null,"PG FK noncanonical backing index rejected");
var pfObj=Obj(pfKey,new{Type="f",Sql=pfSql,Valid=true,RiTriggers="OOOO"},true,pvTable.Id,puCol.Id,pfParent.Id,pfParentId.Id,pfUnique.Id);
var pfIndex=PgIndexEvidence(true,true,("vtest","parent","uq_parent","dbcmp_writer",new[]{"id"},false));
var pfRel=PgRelationNames(true,("vtest","heap","r"),("vtest","parent","r"),("vtest","uq_parent","i"));
CatalogObject[] pfBase=[..puBase,PgIndexTable(pfParent),PgIndexPermission(pfParent),pfParentId,pfUniqueObj,pfIndex,pfRel];
CatalogObject[] pfS=[..pfBase,pfObj];
string[] pfContext=[..puContext,PostgreSqlAdapter.ForeignKeyEnvironmentEvidence,"PostgreSQL direct view base type context: "+pfParent.Id,"PostgreSQL UNIQUE table outbound context: "+pfParent.Id];
string[] pfRemoved=[..puRemoved,pfUniqueProof];
var pfReport=PvReport(pfS,pfBase,[..pfContext,pfEvidence!],[..pfContext,..pfRemoved]);
var pfPlan=PostgreSqlAdapter.Plan(pfReport,Select(pfReport,false,pfKey.Id));
var pfSpec=PostgreSqlAdapter.PrepareForeignKeyApply(pfPlan,pfReport);
Check(pfSpec is not null&&pfSpec.RequiredOwner=="dbcmp_writer"&&pfSpec.Tables.SequenceEqual([pvTable,pfParent])&&pfSpec.Expected.Length==1&&pfSpec.Expected[0].Id==pfKey.Id&&
    pfSpec.ExpectedCoverage.SequenceEqual([pfEvidence!])&&pfSpec.RemovedCoverage.ToHashSet().SetEquals(pfRemoved)&&
    pfSpec.Sql=="ALTER TABLE \"vtest\".\"heap\" ADD CONSTRAINT \"fk_heap\" FOREIGN KEY (\"id\") REFERENCES \"vtest\".\"parent\" (\"id\") ON UPDATE NO ACTION ON DELETE NO ACTION;",
    "PG FK exact SQL, deterministic two relation locks, owner and exact RI coverage changes");
Check(PostgreSqlAdapter.PrepareForeignKeyApply(pfPlan with{Script=pfPlan.Script.Replace("ON DELETE NO ACTION","ON DELETE CASCADE")},pfReport) is null,"PG FK altered SQL fails closed");
Check(PostgreSqlAdapter.PrepareForeignKeyApply(pfPlan with{TargetFingerprint="other"},pfReport) is null,"PG FK stale fingerprint fails closed");
foreach(var fkCase in new[]{
    PvReport(pfS,pfBase,pfContext,[..pfContext,..pfRemoved]),
    PvReport(pfS,pfBase,[..pfContext,pfEvidence!,pfEvidence!],[..pfContext,..pfRemoved]),
    PvReport(pfS,pfBase,[..pfContext,pfEvidence!],[..pfContext,..puRemoved]),
    PvReport(pfS,pfBase,[..pfContext,pfEvidence!,pfUniqueProof],[..pfContext,..pfRemoved]),
    PvReport(pfS,pfBase,[..pfContext,pfEvidence!],[..pfContext.Where(x=>x!=PostgreSqlAdapter.ForeignKeyEnvironmentEvidence),..pfRemoved]),
    PvReport(pfS,pfBase,[..pfContext,pfEvidence!],[..pfContext,pfUniqueProof,puRemoved[0]]),
    PvReport(pfS,pfBase.Select(o=>o.Id==Roles().Id?Roles(createDb:true):o).ToArray(),[..pfContext,pfEvidence!],[..pfContext,..pfRemoved]),
    PvReport(pfS.Select(o=>o.Id==pfIndex.Id?PgIndexEvidence(true,true,("vtest","parent","uq_parent","dbcmp_writer",new[]{"id"},true)):o).ToArray(),pfBase,[..pfContext,pfEvidence!],[..pfContext,..pfRemoved]),
    PvReport(pfS.Select(o=>o.Id==pfIndex.Id?PgIndexEvidence(true,true,("vtest","parent","uq_parent","other",new[]{"id"},false)):o).ToArray(),pfBase,[..pfContext,pfEvidence!],[..pfContext,..pfRemoved]),
    PvReport(pfS.Select(o=>o.Id==puCol.Id?pvId:o).ToArray(),pfBase.Select(o=>o.Id==puCol.Id?pvId:o).ToArray(),[..pfContext,pfEvidence!],[..pfContext,..pfRemoved]),
    PvReport(pfS.Select(o=>o.Id==pfParentId.Id?PgIndexColumn(pfParent,"id",1):o).ToArray(),pfBase.Select(o=>o.Id==pfParentId.Id?PgIndexColumn(pfParent,"id",1):o).ToArray(),[..pfContext,pfEvidence!],[..pfContext,..pfRemoved]),
    PvReport([..pfS,PgCheck(pfParent,"other_check")],pfBase,[..pfContext,pfEvidence!],[..pfContext,..pfRemoved]),
    PvReport(pfS.Select(o=>o.Id==pfObj.Id?o with{Dependencies=o.Dependencies.Remove(pfParentId.Id)}:o).ToArray(),pfBase,[..pfContext,pfEvidence!],[..pfContext,..pfRemoved]),
    PvReport(pfS.Select(o=>o.Id==pfObj.Id?Obj(pfKey,new{Type="f",Sql=pfSql,Valid=true,RiTriggers="DDOO"},true,pvTable.Id,puCol.Id,pfParent.Id,pfParentId.Id,pfUnique.Id):o).ToArray(),pfBase,[..pfContext,pfEvidence!],[..pfContext,..pfRemoved])
})
    Check(PostgreSqlAdapter.PrepareForeignKeyApply(PostgreSqlAdapter.Plan(fkCase,Select(fkCase,false,pfKey.Id)),fkCase) is null,"PG FK missing/ambiguous proof, reference key, owner, namespace, nullability or closure stays manual");
Check(PostgreSqlAdapter.ExplainConstraintApply(pfPlan,pfReport) is null,"PG FK eligible no manual-only reason");

var ppProof=PostgreSqlAdapter.ReferenceKeyEvidence(pfUnique,"id","uq_parent","PRIMARY KEY (id)",pfUniqueSql,"p");
var ppFk=PostgreSqlAdapter.ForeignKeyEvidence(pfKey,"id","parent","id","uq_parent",pfSql,"PRIMARY KEY (id)",pfUniqueSql,"p");
Check(ppProof is not null&&ppProof!=pfUniqueProof&&ppFk is not null&&ppFk!=pfEvidence,"PG existing PK reference is a separate typed proof");
Check(PostgreSqlAdapter.ReferenceKeyEvidence(pfUnique,"id","uq_parent","UNIQUE (id)",pfUniqueSql,"p") is null,"PG reference PK proof requires exact PK definition");
Check(PostgreSqlAdapter.ReferenceKeyEvidence(pfUnique,"id","uq_parent","PRIMARY KEY (id)",pfUniqueSql+" INCLUDE (code)","p") is null,"PG reference PK proof refuses extra index keys");
Check(PostgreSqlAdapter.ReferenceKeyEvidence(pfUnique,"id","uq_parent","PRIMARY KEY (id) DEFERRABLE",pfUniqueSql,"p") is null,"PG reference PK proof refuses deferred PK");
var ppKeyObj=Obj(pfUnique,new{Type="p",Sql="PRIMARY KEY (id)",Valid=true},true,pfParent.Id,pfParentId.Id);
var ppBase=pfBase.Select(o=>o.Id==pfUnique.Id?ppKeyObj:o).ToArray();
CatalogObject[] ppSource=[..ppBase,pfObj];
string[] ppRemoved=[..puRemoved,ppProof!];
var ppReport=PvReport(ppSource,ppBase,[..pfContext,ppFk!],[..pfContext,..ppRemoved]);
var ppPlan=PostgreSqlAdapter.Plan(ppReport,Select(ppReport,false,pfKey.Id));
var ppSpec=PostgreSqlAdapter.PrepareForeignKeyApply(ppPlan,ppReport);
Check(ppSpec is not null&&ppSpec.Sql==pfSpec!.Sql&&ppSpec.Tables.SequenceEqual(pfSpec.Tables)&&ppSpec.RequiredOwner==pfSpec.RequiredOwner&&
    ppSpec.ExpectedCoverage.SequenceEqual([ppFk!])&&ppSpec.RemovedCoverage.ToHashSet().SetEquals(ppRemoved)&&ppSpec.Expected.Length==1&&ppSpec.Expected[0].Id==pfKey.Id,
    "PG FK existing PK reference only, exact lock and FK SQL; no selected PK or index mutation");
static CatalogObject WithReplicaIdentity(CatalogObject table,string value)
{
    var definition=System.Text.Json.Nodes.JsonNode.Parse(table.Definition)!.AsObject();
    definition["replicaIdentity"]=value;
    return table with{Definition=ModelJson.Serialize(definition)};
}
foreach(var ppCase in new[]{
    PvReport(ppSource,ppBase,[..pfContext,ppFk!],[..pfContext,..puRemoved,pfUniqueProof]),
    PvReport(ppSource,ppBase,[..pfContext,pfEvidence!],[..pfContext,..ppRemoved]),
    PvReport(ppSource,ppBase,[..pfContext,ppFk!,ppProof!],[..pfContext,..ppRemoved]),
    PvReport(ppSource,ppBase,[..pfContext,ppFk!],[..pfContext,..puRemoved]),
    PvReport(ppSource.Select(o=>o.Id==pfParent.Id?WithReplicaIdentity(o,"f"):o).ToArray(),
        ppBase.Select(o=>o.Id==pfParent.Id?WithReplicaIdentity(o,"f"):o).ToArray(),[..pfContext,ppFk!],[..pfContext,..ppRemoved])
})
    Check(PostgreSqlAdapter.PrepareForeignKeyApply(PostgreSqlAdapter.Plan(ppCase,Select(ppCase,false,pfKey.Id)),ppCase) is null,"PG FK existing PK incorrect proof or replica identity stays manual");
var ppMissingBase=ppBase.Where(o=>o.Id!=pfUnique.Id&&o.Id!=pfIndex.Id&&o.Id!=pfRel.Id).Append(PgIndexEvidence(true,true)).Append(PgRelationNames(true,("vtest","heap","r"),("vtest","parent","r"))).ToArray();
var ppMissing=PvReport(ppSource,ppMissingBase,[..pfContext,ppFk!],[..pfContext,..puRemoved]);
Block(()=>PostgreSqlAdapter.Plan(ppMissing,Select(ppMissing,false,pfKey.Id)),"dependencies_required","PG FK cannot implicitly select missing primary key");
var ppClosure=PostgreSqlAdapter.Plan(ppMissing,Select(ppMissing,true,pfKey.Id));
Check(PostgreSqlAdapter.PrepareForeignKeyApply(ppClosure,ppMissing) is null&&PostgreSqlAdapter.PrepareUniqueApply(ppClosure,ppMissing) is null,"PG FK closure with missing PK never eligible");
var ppOnly=PostgreSqlAdapter.Plan(ppMissing,Select(ppMissing,false,pfUnique.Id));
Check(PostgreSqlAdapter.PrepareUniqueApply(ppOnly,ppMissing) is null&&PostgreSqlAdapter.PrepareForeignKeyApply(ppOnly,ppMissing) is null&&PostgreSqlAdapter.PreparePrimaryKeyApply(ppOnly,ppMissing) is null,"PG existing PK proof alone never enables creating PK");


var siKey=new ObjectKey(ObjectKind.Index,"vtest","ux_heap","heap");
var siSql="CREATE UNIQUE INDEX ux_heap ON vtest.heap USING btree (id)";
var siEvidence=PostgreSqlAdapter.StandaloneUniqueIndexEvidence(siKey,"id",siSql);
Check(siEvidence is not null,"PG standalone UNIQUE actual canonical index definition proven");
foreach(var bad in new[]{siSql.Replace("UNIQUE ",""),siSql.Replace("(id)","(id DESC)"),siSql+" INCLUDE (code)",siSql+" WHERE id>0",siSql+" WITH (fillfactor=90)",siSql+" NULLS NOT DISTINCT",siSql.Replace("(id)","((id+1))")})
    Check(PostgreSqlAdapter.StandaloneUniqueIndexEvidence(siKey,"id",bad) is null,"PG standalone UNIQUE noncanonical/native shape refused");
Check(PostgreSqlAdapter.StandaloneUniqueIndexEvidence(new(ObjectKind.Constraint,"vtest","ux_heap","heap"),"id",siSql) is null,"PG constraint-owned index cannot become standalone");
var siObj=Obj(siKey,new{Sql=siSql,Valid=true,Method="btree",Clustered=false,ReplicaIdentity=false},true,pvTable.Id,puCol.Id);
var siIndex=PgIndexEvidence(true,true,("vtest","heap","ux_heap","dbcmp_writer",new[]{"id"},false));
var siRel=PgRelationNames(true,("vtest","heap","r"),("vtest","ux_heap","i"));
CatalogObject[] siS=[..puBase,siObj,siIndex,siRel];
CatalogObject[] siT=[..puBase,puTargetIndex,puTargetRel];
var siReport=PvReport(siS,siT,[..puContext,siEvidence!],[..puContext,..puRemoved]);
var siPlan=PostgreSqlAdapter.Plan(siReport,Select(siReport,false,siKey.Id));
var siSpec=PostgreSqlAdapter.PrepareStandaloneUniqueIndexApply(siPlan,siReport);
Check(siSpec is not null&&siSpec.RequiredOwner=="dbcmp_writer"&&siSpec.Table==pvTable&&siSpec.Expected.Length==3&&
    siSpec.ExpectedCoverage.SequenceEqual([siEvidence!])&&siSpec.RemovedCoverage.ToHashSet().SetEquals(puRemoved)&&
    siSpec.Expected.Single(o=>o.Id==siIndex.Id).Definition==siIndex.Definition&&siSpec.Expected.Single(o=>o.Id==siRel.Id).Definition==siRel.Definition&&
    siSpec.Sql=="SET LOCAL default_tablespace = '';\nCREATE UNIQUE INDEX \"ux_heap\" ON \"vtest\".\"heap\" USING btree (\"id\");",
    "PG standalone UNIQUE exact SQL, lock, owner, namespace/coverage, no PK/constraint");
Check(PostgreSqlAdapter.PrepareIndexApply(siPlan,siReport) is null,"PG standalone UNIQUE cannot fall back to nonunique executor");
Check(PostgreSqlAdapter.PrepareStandaloneUniqueIndexApply(siPlan with{Script=siPlan.Script.Replace("UNIQUE INDEX","INDEX")},siReport) is null,"PG standalone UNIQUE altered approved SQL rejected");
Check(PostgreSqlAdapter.PrepareStandaloneUniqueIndexApply(siPlan with{TargetFingerprint="other"},siReport) is null,"PG standalone UNIQUE stale fingerprint rejected");
foreach(var siCase in new[]{
    PvReport(siS,siT,puContext,[..puContext,..puRemoved]),
    PvReport(siS,siT,[..puContext,siEvidence!,siEvidence!],[..puContext,..puRemoved]),
    PvReport(siS,siT,[..puContext,siEvidence!],[..puContext,puRemoved[0]]),
    PvReport(siS,siT,[..puContext,siEvidence!,puRemoved[1]],[..puContext,..puRemoved]),
    PvReport(siS,siT,[..puContext,siEvidence!],[..puContext.Where(x=>!x.StartsWith("PostgreSQL UNIQUE table outbound",StringComparison.Ordinal)),..puRemoved]),
    PvReport(siS.Select(o=>o.Id==siIndex.Id?PgIndexEvidence(true,true,("vtest","heap","ux_heap","other",new[]{"id"},false)):o).ToArray(),siT,[..puContext,siEvidence!],[..puContext,..puRemoved]),
    PvReport(siS.Select(o=>o.Id==siIndex.Id?PgIndexEvidence(true,true,("vtest","heap","ux_heap","dbcmp_writer",new[]{"code"},false)):o).ToArray(),siT,[..puContext,siEvidence!],[..puContext,..puRemoved]),
    PvReport(siS.Select(o=>o.Id==siIndex.Id?PgIndexEvidence(true,true,("vtest","heap","ux_heap","dbcmp_writer",new[]{"id"},true)):o).ToArray(),siT,[..puContext,siEvidence!],[..puContext,..puRemoved]),
    PvReport(siS,siT.Select(o=>o.Id==puTargetRel.Id?PgRelationNames(true,("vtest","heap","r"),("vtest","ux_heap","S")):o).ToArray(),[..puContext,siEvidence!],[..puContext,..puRemoved]),
    PvReport(siS,siT.Select(o=>o.Id==puTargetIndex.Id?PgIndexEvidence(true,false):o).ToArray(),[..puContext,siEvidence!],[..puContext,..puRemoved]),
    PvReport(siS,siT.Select(o=>o.Id==Roles().Id?Roles(createDb:true):o).ToArray(),[..puContext,siEvidence!],[..puContext,..puRemoved]),
    PvReport([..siS,PgCheck(pvTable,"additional")],siT,[..puContext,siEvidence!],[..puContext,..puRemoved]),
    PvReport(siS.Select(o=>o.Id==siObj.Id?o with{Dependencies=o.Dependencies.Remove(puCol.Id)}:o).ToArray(),siT,[..puContext,siEvidence!],[..puContext,..puRemoved]),
    PvReport(siS.Select(o=>o.Id==pvTable.Id?WithReplicaIdentity(o,"f"):o).ToArray(),siT.Select(o=>o.Id==pvTable.Id?WithReplicaIdentity(o,"f"):o).ToArray(),[..puContext,siEvidence!],[..puContext,..puRemoved])
})
    Check(PostgreSqlAdapter.PrepareStandaloneUniqueIndexApply(PostgreSqlAdapter.Plan(siCase,Select(siCase,false,siKey.Id)),siCase) is null,"PG standalone UNIQUE missing proof, role, column, namespace, closure or replica identity stays manual");
Check(PostgreSqlAdapter.ExplainIndexApply(siPlan,siReport) is null,"PG standalone UNIQUE eligible no manual-only reason");

var siNullSource=siS.Select(o=>o.Id==puCol.Id?pvId:o).ToArray();
var siNullTarget=siT.Select(o=>o.Id==puCol.Id?pvId:o).ToArray();
var siNullReport=PvReport(siNullSource,siNullTarget,[..puContext,siEvidence!],[..puContext,..puRemoved]);
var siNullPlan=PostgreSqlAdapter.Plan(siNullReport,Select(siNullReport,false,siKey.Id));
Check(PostgreSqlAdapter.PrepareStandaloneUniqueIndexApply(siNullPlan,siNullReport)?.Sql==siSpec!.Sql,
    "PG standalone UNIQUE preserves the default NULLS DISTINCT on a nullable key");

var siNndSql=siSql+" NULLS NOT DISTINCT";
var siNndEvidence=PostgreSqlAdapter.StandaloneUniqueIndexEvidence(siKey,["id"],siNndSql,true);
Check(siNndEvidence is not null&&PostgreSqlAdapter.StandaloneUniqueIndexEvidence(siKey,["id"],siSql,true) is null,
    "PG standalone UNIQUE requires matching native NULLS NOT DISTINCT flag and canonical SQL");
var siNndObject=Obj(siKey,new{Sql=siNndSql,Valid=true,Method="btree",Clustered=false,ReplicaIdentity=false},true,pvTable.Id,puCol.Id);
var siNndSource=siNullSource.Select(o=>o.Id==siKey.Id?siNndObject:o).ToArray();
var siNndReport=PvReport(siNndSource,siNullTarget,[..puContext,siNndEvidence!],[..puContext,..puRemoved]);
var siNndPlan=PostgreSqlAdapter.Plan(siNndReport,Select(siNndReport,false,siKey.Id));
var siNndSpec=PostgreSqlAdapter.PrepareStandaloneUniqueIndexApply(siNndPlan,siNndReport);
Check(siNndSpec is not null&&siNndSpec.Sql.Contains("(\"id\") NULLS NOT DISTINCT;",StringComparison.Ordinal)
    &&siNndSpec.ExpectedCoverage.SequenceEqual([siNndEvidence!]),"PG standalone UNIQUE applies the exact reviewed NULLS NOT DISTINCT policy");
Check(PostgreSqlAdapter.PrepareStandaloneUniqueIndexApply(siNndPlan with{Script=siNndPlan.Script.Replace(" NULLS NOT DISTINCT","")},siNndReport) is null,
    "PG standalone UNIQUE refuses approval for an altered NULL policy");
var siMismatchedPolicy=PvReport(siNndSource,siNullTarget,[..puContext,siEvidence!],[..puContext,..puRemoved]);
Check(PostgreSqlAdapter.PrepareStandaloneUniqueIndexApply(PostgreSqlAdapter.Plan(siMismatchedPolicy,Select(siMismatchedPolicy,false,siKey.Id)),siMismatchedPolicy) is null,
    "PG standalone UNIQUE refuses mismatched NULL policy metadata");

var siCompositeSql=siSql.Replace("(id)","(code, id)");
var siCompositeEvidence=PostgreSqlAdapter.StandaloneUniqueIndexEvidence(siKey,["code","id"],siCompositeSql,false);
Check(siCompositeEvidence is not null&&PostgreSqlAdapter.StandaloneUniqueIndexEvidence(siKey,["id","code"],siCompositeSql,false) is null,
    "PG standalone composite UNIQUE observes native key order");
Check(PostgreSqlAdapter.StandaloneUniqueIndexEvidence(siKey,["id","id"],siSql.Replace("(id)","(id, id)"),false) is null,
    "PG standalone composite UNIQUE refuses repeated key columns");
var siCompositeObject=Obj(siKey,new{Sql=siCompositeSql,Valid=true,Method="btree",Clustered=false,ReplicaIdentity=false},true,pvTable.Id,puCol.Id,pvCode.Id);
var siCompositeIndex=PgIndexEvidence(true,true,("vtest","heap","ux_heap","dbcmp_writer",new[]{"code","id"},false));
CatalogObject[] siCompositeSource=[..puBase,siCompositeObject,siCompositeIndex,siRel];
var siCompositeReport=PvReport(siCompositeSource,siT,[..puContext,siCompositeEvidence!],[..puContext,..puRemoved]);
var siCompositePlan=PostgreSqlAdapter.Plan(siCompositeReport,Select(siCompositeReport,false,siKey.Id));
var siCompositeSpec=PostgreSqlAdapter.PrepareStandaloneUniqueIndexApply(siCompositePlan,siCompositeReport);
Check(siCompositeSpec is not null&&siCompositeSpec.Sql.Contains("(\"code\", \"id\");",StringComparison.Ordinal)
    &&siCompositeSpec.ExpectedCoverage.SequenceEqual([siCompositeEvidence!]),"PG standalone composite UNIQUE preserves reviewed native key order");
var siCompositeWrongOrder=PvReport([..puBase,siCompositeObject,PgIndexEvidence(true,true,("vtest","heap","ux_heap","dbcmp_writer",new[]{"id","code"},false)),siRel],
    siT,[..puContext,siCompositeEvidence!],[..puContext,..puRemoved]);
var siCompositeMissingDependency=PvReport([..puBase,siCompositeObject with{Dependencies=siCompositeObject.Dependencies.Remove(pvCode.Id)},siCompositeIndex,siRel],
    siT,[..puContext,siCompositeEvidence!],[..puContext,..puRemoved]);
foreach(var compositeCase in new[]{siCompositeWrongOrder,siCompositeMissingDependency})
    Check(PostgreSqlAdapter.PrepareStandaloneUniqueIndexApply(PostgreSqlAdapter.Plan(compositeCase,Select(compositeCase,false,siKey.Id)),compositeCase) is null,
        "PG standalone composite UNIQUE refuses mismatched native dependencies or key order");

var siAlternateTypes=puBase
    .Select(o=>o.Id==puCol.Id?PgIndexColumn(pvTable,"id",1,"smallint"):o.Id==pvCode.Id?PgIndexColumn(pvTable,"code",2,"bigint"):o).ToArray();
var siIntegerReport=PvReport([..siAlternateTypes,siCompositeObject,siCompositeIndex,siRel],
    [..siAlternateTypes,puTargetIndex,puTargetRel],[..puContext,siCompositeEvidence!],[..puContext,..puRemoved]);
var siIntegerSpec=PostgreSqlAdapter.PrepareStandaloneUniqueIndexApply(PostgreSqlAdapter.Plan(siIntegerReport,Select(siIntegerReport,false,siKey.Id)),siIntegerReport);
Check(siIntegerSpec is not null&&siIntegerSpec.Sql==siCompositeSpec!.Sql,"PG UNIQUE accepts exact composite int2 and int8 keys");
var siNumeric=siAlternateTypes.Select(o=>o.Id==puCol.Id?PgIndexColumn(pvTable,"id",1,"numeric"):o).ToArray();
var siNumericReport=PvReport([..siNumeric,siCompositeObject,siCompositeIndex,siRel],
    [..siNumeric,puTargetIndex,puTargetRel],[..puContext,siCompositeEvidence!],[..puContext,..puRemoved]);
Check(PostgreSqlAdapter.PrepareStandaloneUniqueIndexApply(PostgreSqlAdapter.Plan(siNumericReport,Select(siNumericReport,false,siKey.Id)),siNumericReport) is null,
    "PG UNIQUE refuses unproved numeric key types");

var siSortedSql=siSql.Replace("(id)","(code DESC NULLS LAST, id NULLS FIRST)");
var siSortedKeys=System.Collections.Immutable.ImmutableArray.Create(new PostgreSqlAdapter.StandaloneUniqueIndexKey("code",1),
    new PostgreSqlAdapter.StandaloneUniqueIndexKey("id",2));
var siSortedEvidence=PostgreSqlAdapter.StandaloneUniqueIndexEvidence(siKey,siSortedKeys,siSortedSql,false);
Check(siSortedEvidence is not null&&PostgreSqlAdapter.StandaloneUniqueIndexEvidence(siKey,siSortedKeys,siCompositeSql,false) is null,
    "PG UNIQUE verifies each native order option against canonical SQL");
Check(PostgreSqlAdapter.StandaloneUniqueIndexEvidence(siKey,siSortedKeys.SetItem(0,new("code",4)),siSortedSql,false) is null,
    "PG UNIQUE rejects an unproved key option");
var siSortedObject=Obj(siKey,new{Sql=siSortedSql,Valid=true,Method="btree",Clustered=false,ReplicaIdentity=false},true,pvTable.Id,puCol.Id,pvCode.Id);
var siSortedReport=PvReport([..puBase,siSortedObject,siCompositeIndex,siRel],siT,[..puContext,siSortedEvidence!],[..puContext,..puRemoved]);
var siSortedPlan=PostgreSqlAdapter.Plan(siSortedReport,Select(siSortedReport,false,siKey.Id));
var siSortedSpec=PostgreSqlAdapter.PrepareStandaloneUniqueIndexApply(siSortedPlan,siSortedReport);
Check(siSortedSpec is not null&&siSortedSpec.Sql.Contains("(\"code\" DESC NULLS LAST, \"id\" NULLS FIRST);",StringComparison.Ordinal)
    &&siSortedSpec.ExpectedCoverage.SequenceEqual([siSortedEvidence!]),"PG UNIQUE preserves direction and NULL placement per key");
Check(PostgreSqlAdapter.PrepareStandaloneUniqueIndexApply(siSortedPlan with{Script=siSortedPlan.Script.Replace(" NULLS LAST","")},siSortedReport) is null,
    "PG UNIQUE rejects changed NULL placement after review");

// UUID: exactly one existing NOT NULL key, default ordering/NULL behaviour.
// The destination-specific proof may not be replaced by an integer marker.
var siUuidCol=WithDefault(PgIndexColumn(pvTable,"id",1,"uuid"),null,false);
var siUuidBase=puBase.Select(o=>o.Id==puCol.Id?siUuidCol:o).ToArray();
var siUuidMarker="PostgreSQL independent standalone UUID index column: "+siUuidCol.Id;
var siUuidRemoved=puRemoved.Select(m=>m==puRemoved[1]?siUuidMarker:m).ToArray();
CatalogObject[] siUuidSource=[..siUuidBase,siObj,siIndex,siRel];
CatalogObject[] siUuidTarget=[..siUuidBase,puTargetIndex,puTargetRel];
var siUuidReport=PvReport(siUuidSource,siUuidTarget,[..puContext,siEvidence!],[..puContext,..siUuidRemoved]);
var siUuidPlan=PostgreSqlAdapter.Plan(siUuidReport,Select(siUuidReport,false,siKey.Id));
var siUuidSpec=PostgreSqlAdapter.PrepareStandaloneUniqueIndexApply(siUuidPlan,siUuidReport);
Check(siUuidSpec is not null&&siUuidSpec.Sql==siSpec!.Sql&&siUuidSpec.Table==pvTable&&siUuidSpec.RequiredOwner=="dbcmp_writer"&&
    siUuidSpec.Expected.Length==3&&siUuidSpec.ExpectedCoverage.SequenceEqual([siEvidence!])&&
    siUuidSpec.RemovedCoverage.ToHashSet().SetEquals(siUuidRemoved)&&!siUuidSpec.RemovedCoverage.Contains(puRemoved[1]),
    "PG standalone UUID UNIQUE exact isolated SQL, owner, namespace and dedicated dependency evidence");
Check(PostgreSqlAdapter.PrepareIndexApply(siUuidPlan,siUuidReport) is null&&
    PostgreSqlAdapter.ExplainStandaloneUniqueIndexApply(siUuidPlan,siUuidReport) is null,"PG standalone UUID UNIQUE cannot use ordinary nonunique path");
Check(PostgreSqlAdapter.PrepareStandaloneUniqueIndexApply(siUuidPlan with{Script=siUuidPlan.Script.Replace("UNIQUE INDEX","INDEX")},siUuidReport) is null,
    "PG standalone UUID UNIQUE rejects altered SQL after review");
Check(PostgreSqlAdapter.PrepareStandaloneUniqueIndexApply(siUuidPlan with{TargetFingerprint="stale"},siUuidReport) is null,
    "PG standalone UUID UNIQUE rejects stale fingerprint");
bool UuidEligible(ComparisonReport report)=>PostgreSqlAdapter.PrepareStandaloneUniqueIndexApply(PostgreSqlAdapter.Plan(report,Select(report,false,siKey.Id)),report) is not null;
foreach(var uuidCase in new[]{
    PvReport(siUuidSource,siUuidTarget,[..puContext,siEvidence!],[..puContext,..puRemoved]),
    PvReport(siUuidSource,siUuidTarget,[..puContext,siEvidence!,siUuidMarker],[..puContext,..siUuidRemoved]),
    PvReport(siUuidSource,siUuidTarget,[..puContext,siEvidence!],[..puContext,..siUuidRemoved.Where(m=>m!=siUuidMarker)]),
    PvReport(siUuidSource,siUuidTarget,puContext,[..puContext,..siUuidRemoved]),
    PvReport(siUuidSource.Select(o=>o.Id==siUuidCol.Id?WithDefault(siUuidCol,null,true):o).ToArray(),
        siUuidTarget.Select(o=>o.Id==siUuidCol.Id?WithDefault(siUuidCol,null,true):o).ToArray(),[..puContext,siEvidence!],[..puContext,..siUuidRemoved]),
    PvReport(siUuidSource.Select(o=>o.Id==siUuidCol.Id?WithDefault(siUuidCol,"gen_random_uuid()"):o).ToArray(),
        siUuidTarget.Select(o=>o.Id==siUuidCol.Id?WithDefault(siUuidCol,"gen_random_uuid()"):o).ToArray(),[..puContext,siEvidence!],[..puContext,..siUuidRemoved]),
    PvReport(siUuidSource.Select(o=>o.Id==siObj.Id?o with{Dependencies=o.Dependencies.Remove(siUuidCol.Id)}:o).ToArray(),
        siUuidTarget,[..puContext,siEvidence!],[..puContext,..siUuidRemoved]),
    PvReport(siUuidSource.Select(o=>o.Id==pvTable.Id?WithReplicaIdentity(o,"f"):o).ToArray(),
        siUuidTarget.Select(o=>o.Id==pvTable.Id?WithReplicaIdentity(o,"f"):o).ToArray(),[..puContext,siEvidence!],[..puContext,..siUuidRemoved]),
    PvReport(siUuidSource.Select(o=>o.Id==pvCode.Id?WithDefault(PgIndexColumn(pvTable,"code",2,"uuid"),null,false):o).ToArray(),
        siUuidTarget.Select(o=>o.Id==pvCode.Id?WithDefault(PgIndexColumn(pvTable,"code",2,"uuid"),null,false):o).ToArray(),[..puContext,siEvidence!],[..puContext,..siUuidRemoved]),
    PvReport([..siUuidBase,siCompositeObject,siCompositeIndex,siRel],siUuidTarget,
        [..puContext,siCompositeEvidence!],[..puContext,..siUuidRemoved]),
    PvReport(siUuidSource.Select(o=>o.Id==siKey.Id?siNndObject:o).ToArray(),siUuidTarget,
        [..puContext,siNndEvidence!],[..puContext,..siUuidRemoved])
})
    Check(!UuidEligible(uuidCase),"PG standalone UUID UNIQUE missing exact marker, nullable/default, dependency, replica identity, payload UUID, composite or alternate NULL policy stays manual");
var uuidDescSql=siSql.Replace("(id)","(id DESC)");
var uuidDescEvidence=PostgreSqlAdapter.StandaloneUniqueIndexEvidence(siKey,[new PostgreSqlAdapter.StandaloneUniqueIndexKey("id",3)],uuidDescSql,false);
var uuidDescObj=Obj(siKey,new{Sql=uuidDescSql,Valid=true,Method="btree",Clustered=false,ReplicaIdentity=false},true,pvTable.Id,puCol.Id);
Check(uuidDescEvidence is not null&&!UuidEligible(PvReport([..siUuidBase,uuidDescObj,siIndex,siRel],siUuidTarget,
    [..puContext,uuidDescEvidence!],[..puContext,..siUuidRemoved])),"PG standalone UUID UNIQUE refuses descending order in this recorte");


var fkIndexKey=new ObjectKey(ObjectKind.Index,"vtest","uq_parent","parent");
var fkIndex=Obj(fkIndexKey,new{Sql=pfUniqueSql,Valid=true,Method="btree",Clustered=false,ReplicaIdentity=false},true,pfParent.Id,pfParentId.Id);
var fkIndexProof=PostgreSqlAdapter.StandaloneUniqueIndexEvidence(fkIndexKey,"id",pfUniqueSql)!;
var fkIndexFkProof=PostgreSqlAdapter.ForeignKeyEvidence(pfKey,"id","parent","id","uq_parent",pfSql,null,pfUniqueSql,"i");
Check(fkIndexFkProof is not null&&fkIndexFkProof!=pfEvidence&&fkIndexFkProof!=ppFk,"PG FK standalone index has distinct typed proof");
Check(PostgreSqlAdapter.ForeignKeyEvidence(pfKey,"id","parent","id","uq_parent",pfSql,"UNIQUE (id)",pfUniqueSql,"i") is null,
    "PG FK standalone index cannot stand in for a constraint-owned index");
Check(PostgreSqlAdapter.ForeignKeyEvidence(pfKey,"id","parent","id","uq_parent",pfSql,null,pfUniqueSql+" INCLUDE (code)","i") is null,
    "PG FK standalone index requires exact native definition");
var fkIndexFk=pfObj with{Dependencies=pfObj.Dependencies.Remove(pfUnique.Id).Add(fkIndexKey.Id)};
CatalogObject[] fkIndexBase=[..pfBase.Where(o=>o.Id!=pfUnique.Id),fkIndex];
CatalogObject[] fkIndexSource=[..fkIndexBase,fkIndexFk];
var fkIndexReport=PvReport(fkIndexSource,fkIndexBase,[..pfContext,fkIndexFkProof!],[..pfContext,..puRemoved,fkIndexProof]);
var fkIndexPlan=PostgreSqlAdapter.Plan(fkIndexReport,Select(fkIndexReport,false,pfKey.Id));
var fkIndexSpec=PostgreSqlAdapter.PrepareForeignKeyApply(fkIndexPlan,fkIndexReport);
Check(fkIndexSpec is not null&&fkIndexSpec.Sql==pfSpec!.Sql&&fkIndexSpec.Tables.SequenceEqual(pfSpec.Tables)&&
    fkIndexSpec.Expected.Length==1&&fkIndexSpec.Expected[0].Id==pfKey.Id&&fkIndexSpec.Expected[0].Definition==fkIndexFk.Definition&&
    fkIndexSpec.ExpectedCoverage.SequenceEqual([fkIndexFkProof!])&&
    fkIndexSpec.RemovedCoverage.ToHashSet().SetEquals([..puRemoved,fkIndexProof]),
    "PG FK standalone index only adds the selected FK and updates exact coverage");
foreach(var fkIndexCase in new[]{
    PvReport(fkIndexSource,fkIndexBase,[..pfContext,fkIndexFkProof!],[..pfContext,..puRemoved,pfUniqueProof]),
    PvReport(fkIndexSource,fkIndexBase,[..pfContext,fkIndexFkProof!,fkIndexProof],[..pfContext,..puRemoved,fkIndexProof]),
    PvReport(fkIndexSource,fkIndexBase,[..pfContext,fkIndexFkProof!],[..pfContext,..puRemoved]),
    PvReport(fkIndexSource,fkIndexBase.Select(o=>o.Id==pfIndex.Id?PgIndexEvidence(true,true,("vtest","parent","uq_parent","dbcmp_writer",new[]{"code"},false)):o).ToArray(),
        [..pfContext,fkIndexFkProof!],[..pfContext,..puRemoved,fkIndexProof]),
    PvReport(fkIndexSource,fkIndexBase.Select(o=>o.Id==fkIndexKey.Id?o with{Dependencies=o.Dependencies.Remove(pfParentId.Id)}:o).ToArray(),
        [..pfContext,fkIndexFkProof!],[..pfContext,..puRemoved,fkIndexProof])
})
    Check(PostgreSqlAdapter.PrepareForeignKeyApply(PostgreSqlAdapter.Plan(fkIndexCase,Select(fkIndexCase,false,pfKey.Id)),fkIndexCase) is null,
        "PG FK standalone index refuses missing or mismatched key evidence and dependency closure");
var fkIndexMissingBase=fkIndexBase.Where(o=>o.Id!=fkIndexKey.Id&&o.Id!=pfIndex.Id&&o.Id!=pfRel.Id)
    .Concat([PgIndexEvidence(true,true),PgRelationNames(true,("vtest","heap","r"),("vtest","parent","r"))]).ToArray();
var fkIndexMissing=PvReport(fkIndexSource,fkIndexMissingBase,[..pfContext,fkIndexFkProof!],[..pfContext,..puRemoved]);
Block(()=>PostgreSqlAdapter.Plan(fkIndexMissing,Select(fkIndexMissing,false,pfKey.Id)),"dependencies_required","PG FK requires explicit dependency selection for a missing standalone index");
var fkIndexClosure=PostgreSqlAdapter.Plan(fkIndexMissing,Select(fkIndexMissing,true,pfKey.Id));
Check(PostgreSqlAdapter.PrepareForeignKeyApply(fkIndexClosure,fkIndexMissing) is null&&PostgreSqlAdapter.PrepareStandaloneUniqueIndexApply(fkIndexClosure,fkIndexMissing) is null,
    "PG FK with missing standalone index remains manual even when the dependency is selected");

// A new PK is distinct from an existing reference, even if its native index is
// identical. DEFAULT replica identity changes effectively when PK appears.
var pcKey=new ObjectKey(ObjectKind.Constraint,"vtest","pk_id","heap");
var pcObj=Obj(pcKey,new{Type="p",Sql="PRIMARY KEY (id)",Valid=true},true,pvTable.Id,puCol.Id);
var pcEvidence=PostgreSqlAdapter.ReferenceKeyEvidence(pcKey,"id","pk_id","PRIMARY KEY (id)","CREATE UNIQUE INDEX pk_id ON vtest.heap USING btree (id)","p")!;
var pcIndex=PgIndexEvidence(true,true,("vtest","heap","pk_id","dbcmp_writer",new[]{"id"},false));
var pcNames=PgRelationNames(true,("vtest","heap","r"),("vtest","pk_id","i"));
CatalogObject[] pcSource=[..puBase,pcObj,pcIndex,pcNames];
string[] pcContext=[..puContext,PostgreSqlAdapter.PrimaryCreationEnvironmentEvidence];
var pcReport=PvReport(pcSource,puT,[..pcContext,pcEvidence],[..pcContext,..puRemoved]);
var pcPlan=PostgreSqlAdapter.Plan(pcReport,Select(pcReport,false,pcKey.Id));
var pcSpec=PostgreSqlAdapter.PreparePrimaryKeyApply(pcPlan,pcReport);
Check(pcSpec is not null&&pcSpec.RequiredOwner=="dbcmp_writer"&&pcSpec.Table==pvTable&&pcSpec.Expected.Length==3&&
    pcSpec.ExpectedCoverage.SequenceEqual([pcEvidence])&&pcSpec.RemovedCoverage.ToHashSet().SetEquals(puRemoved)&&
    pcSpec.Expected.Single(o=>o.Id==pcIndex.Id).Definition==pcIndex.Definition&&pcSpec.Expected.Single(o=>o.Id==pcNames.Id).Definition==pcNames.Definition&&
    pcSpec.Sql=="SET LOCAL default_tablespace = '';\nALTER TABLE \"vtest\".\"heap\" ADD CONSTRAINT \"pk_id\" PRIMARY KEY (\"id\");",
    "PG PK exact logical SQL, lock, owner, constraint/backing index/namespace and coverage delta");
Check(pcPlan.Warnings.Any(x=>x.Contains("DEFAULT replica identity"))&&!pcPlan.Script.Contains("SET NOT NULL")&&!pcPlan.Script.Contains("REPLICA IDENTITY"),"PG PK explicit effective identity warning without config/nullability changes");
Check(PostgreSqlAdapter.PrepareUniqueApply(pcPlan,pcReport) is null&&PostgreSqlAdapter.PreparePrimaryKeyApply(puPlan,puReport) is null,"PG PK and UNIQUE require distinct policies");
Check(PostgreSqlAdapter.PreparePrimaryKeyApply(pcPlan with {Script=pcPlan.Script.Replace("PRIMARY KEY","UNIQUE")},pcReport) is null,"PG PK changed approved SQL blocked");
Check(PostgreSqlAdapter.PreparePrimaryKeyApply(pcPlan with {TargetFingerprint="other"},pcReport) is null,"PG PK stale fingerprint blocked");
foreach(var pcCase in new[]{
    PvReport(pcSource,puT,[..puContext,pcEvidence],[..pcContext,..puRemoved]),
    PvReport(pcSource,puT,[..pcContext,pcEvidence],[..puContext,..puRemoved]),
    PvReport(pcSource,puT,[..pcContext,pcEvidence],[..pcContext.Where(x=>x!=PostgreSqlAdapter.CheckEnvironmentEvidence),..puRemoved]),
    PvReport(pcSource,puT,pcContext,[..pcContext,..puRemoved]),
    PvReport(pcSource,puT,[..pcContext,pcEvidence],[..pcContext,puRemoved[0]]),
    PvReport(pcSource.Select(o=>o.Id==pcIndex.Id?PgIndexEvidence(true,true,("vtest","heap","pk_id","other",new[]{"id"},false)):o).ToArray(),puT,[..pcContext,pcEvidence],[..pcContext,..puRemoved]),
    PvReport(pcSource,puT.Select(o=>o.Id==puTargetRel.Id?PgRelationNames(true,("vtest","heap","r"),("vtest","pk_id","S")):o).ToArray(),[..pcContext,pcEvidence],[..pcContext,..puRemoved]),
    PvReport(pcSource.Select(o=>o.Id==pvTable.Id?WithReplicaIdentity(o,"f"):o).ToArray(),puT.Select(o=>o.Id==pvTable.Id?WithReplicaIdentity(o,"f"):o).ToArray(),[..pcContext,pcEvidence],[..pcContext,..puRemoved]),
    PvReport(pcSource.Select(o=>o.Id==puCol.Id?pvId:o).ToArray(),puT.Select(o=>o.Id==puCol.Id?pvId:o).ToArray(),[..pcContext,pcEvidence],[..pcContext,..puRemoved]),
    PvReport([..pcSource,PgCheck(pvTable,"another_check")],puT,[..pcContext,pcEvidence],[..pcContext,..puRemoved])
})
    Check(PostgreSqlAdapter.PreparePrimaryKeyApply(PostgreSqlAdapter.Plan(pcCase,Select(pcCase,false,pcKey.Id)),pcCase) is null,"PG PK incomplete replication/dependency/index/nullability proof remains manual");

// Ordinal reconstruction pure review contract; no actual database writes.

var ordTable=new ObjectKey(ObjectKind.Table,"ord_rebuild","items");
CatalogObject[] OrdObjects(bool reverse)=>
 [Obj(Schema(ordTable.Schema),new{Kind="schema"}),SchemaPermission(ordTable.Schema,"dbcmp_writer"),Defaults(version:170012),Roles(),PgIndexTable(ordTable),PgIndexPermission(ordTable),
  WithDefault(PgIndexColumn(ordTable,"a",reverse?2:1),null,false),WithDefault(PgIndexColumn(ordTable,"b",reverse?1:2),null,false)];
string[] ordCoverage=[PostgreSqlAdapter.CheckEnvironmentEvidence,PostgreSqlAdapter.ViewEnvironmentEvidence,PostgreSqlAdapter.UniqueEnvironmentEvidence,
    "PostgreSQL independent CHECK table: "+ordTable.Id,"PostgreSQL direct view base type context: "+ordTable.Id,"PostgreSQL UNIQUE table outbound context: "+ordTable.Id];
var ordSource=CatalogSnapshot.Create(Engine.PostgreSql,OrdObjects(false),ordCoverage);
var ordTarget=CatalogSnapshot.Create(Engine.PostgreSql,OrdObjects(true),ordCoverage);
var ordSe=new EndpointIdentity("source","dbcmp");var ordTe=new EndpointIdentity("target","dbcmp");
var ordNativeS=new PostgreSqlAdapter.OrdinalReorderNative(ordSe,ordTable,"dbcmp_writer",1,100,200,300,400,500,600,700,["a","b"],ordSource.Fingerprint,true,true,170012,new string('a',64),AttributeVersions:[]);
var ordNativeT=new PostgreSqlAdapter.OrdinalReorderNative(ordTe,ordTable,"dbcmp_writer",2,100,200,300,400,500,600,700,["b","a"],ordTarget.Fingerprint,true,true,170012,new string('a',64),AttributeVersions:[]);
var ordinalTriggerTarget=ordNativeT with{ReaderAcl=new("review_reader","table-acl","schema-acl",true)};
var ordinalTriggerEvidence=new PostgreSqlAdapter.OrdinalEventTriggerEvidence(2,100,"dbcmp","review_reader","review_reader",true,true,true,0);
bool OrdinalTriggerSafe(PostgreSqlAdapter.OrdinalEventTriggerEvidence? evidence)=>PostgreSqlAdapter.MatchesOrdinalEventTriggerEvidence(ordinalTriggerTarget,evidence);
Check(OrdinalTriggerSafe(ordinalTriggerEvidence),"PG ordinal current zero-trigger proof bound to exact reviewed independent reader");
Check(!OrdinalTriggerSafe(null),"PG ordinal absent observation denied");
foreach(var evidence in new[]{ordinalTriggerEvidence with{SystemIdentifier=0},ordinalTriggerEvidence with{SystemIdentifier=3},
    ordinalTriggerEvidence with{DatabaseOid=0},ordinalTriggerEvidence with{DatabaseOid=101},ordinalTriggerEvidence with{Database="other"},
    ordinalTriggerEvidence with{Login="other_reader"},ordinalTriggerEvidence with{EffectiveUser="other_reader"},
    ordinalTriggerEvidence with{ReadOnly=false},ordinalTriggerEvidence with{ReadCommitted=false},ordinalTriggerEvidence with{CatalogReadable=false},
    ordinalTriggerEvidence with{EnabledCount=-1},ordinalTriggerEvidence with{EnabledCount=1}})
    Check(!OrdinalTriggerSafe(evidence),"PG ordinal incomplete or mismatching zero-trigger evidence denied");
Check(!PostgreSqlAdapter.MatchesOrdinalEventTriggerEvidence(ordNativeT,ordinalTriggerEvidence),"PG ordinal missing reviewed reader denied");
Check(!PostgreSqlAdapter.MatchesOrdinalEventTriggerEvidence(ordinalTriggerTarget with{ReaderAcl=ordinalTriggerTarget.ReaderAcl! with{ExactOrdinaryReadOnlyAssignment=false}},ordinalTriggerEvidence),"PG ordinal unqualified reviewed reader denied");
var ordRequest=new SelectionRequest(ordSource.Fingerprint,ordTarget.Fingerprint,[ordTable.Id],false,false,ordSe,ordTe);
ImmutableArray<PostgreSqlAdapter.OrdinalIntRow> ordRows=[new(int.MaxValue,int.MinValue),new(8,2),new(8,2),new(int.MinValue,int.MaxValue)];
var ordDraft=PostgreSqlAdapter.DescribeOrdinalReorderDraft(ordSource,ordTarget,ordRequest,ordTable,ordNativeS,ordNativeT,ordRows);
Check(ordDraft is {Count:4}&&ordDraft.First.Name=="a"&&ordDraft.First.From==2&&ordDraft.Second.Name=="b"&&ordDraft.Second.From==1,"PG ordinal pure draft maps by name and native order");
Check(ordDraft!.Map(ordRows[0])==new PostgreSqlAdapter.OrdinalIntRow(int.MinValue,int.MaxValue)&&ordDraft.MatchesMappedRows([new(int.MinValue,int.MaxValue),new(2,8),new(2,8),new(int.MaxValue,int.MinValue)]),"PG ordinal pure expected destination multiset retains duplicates and signed extremes");
Check(!ordDraft.MatchesMappedRows([new(int.MinValue,int.MaxValue),new(2,8),new(int.MaxValue,int.MinValue)]),"PG ordinal pure expected multiset retains count");
Check(ordDraft.Preview.Contains("Non-executable review only")&&ordDraft.Preview.Contains("New OID/file"),"PG ordinal pure draft is explicitly non-executable and describes identity change");
Check(ordDraft.ExpectedCatalogFingerprint==ordSource.Fingerprint,"PG ordinal pure expected logical catalog changes only reversed columns");
Check(PostgreSqlAdapter.DescribeOrdinalReorderDraft(ordSource,ordTarget,ordRequest,ordTable,ordNativeS,ordNativeT,ordRows.Reverse().ToImmutableArray())?.ReviewDigest==ordDraft.ReviewDigest,"PG ordinal pure review is stable across row iteration order");
Check(PostgreSqlAdapter.DescribeOrdinalReorderDraft(ordSource,ordTarget,ordRequest,ordTable,ordNativeS,ordNativeT with{CompleteReadObservation=false},ordRows) is null,"PG ordinal pure draft refuses incomplete observation");
Check(PostgreSqlAdapter.DescribeOrdinalReorderDraft(ordSource,ordTarget,ordRequest,ordTable,ordNativeS,ordNativeT with{Columns=["a","b"]},ordRows) is null,"PG ordinal pure draft checks observed target order");
Check(PostgreSqlAdapter.DescribeOrdinalReorderDraft(ordSource,ordTarget,ordRequest,ordTable,ordNativeS,ordNativeT with{SystemIdentifier=ordNativeS.SystemIdentifier},ordRows) is null,"PG ordinal pure draft requires distinct physical databases");
var ordTargetExtra=CatalogSnapshot.Create(Engine.PostgreSql,[..OrdObjects(true),PgIndex(ordTable,"extra","a")],ordCoverage);
Check(PostgreSqlAdapter.DescribeOrdinalReorderDraft(ordSource,ordTargetExtra,ordRequest with{TargetFingerprint=ordTargetExtra.Fingerprint},ordTable,ordNativeS,ordNativeT with{CatalogFingerprint=ordTargetExtra.Fingerprint},ordRows) is null,"PG ordinal pure draft excludes dependent objects");
var ordAcl=CatalogSnapshot.Create(Engine.PostgreSql,OrdObjects(true).Select(o=>o.Key==new ObjectKey(ObjectKind.Permission,ordTable.Schema,"Table:"+ordTable.Name)?Obj(o.Key,new{Kind="Table",Owner="dbcmp_writer",Acl="{reader=r/dbcmp_writer}"},false,ordTable.Id):o),ordCoverage);
Check(PostgreSqlAdapter.DescribeOrdinalReorderDraft(ordSource,ordAcl,ordRequest with{TargetFingerprint=ordAcl.Fingerprint},ordTable,ordNativeS,ordNativeT with{CatalogFingerprint=ordAcl.Fingerprint},ordRows) is null,"PG ordinal pure draft excludes an explicit ACL without matching native witness");
var ordCommands=PostgreSqlAdapter.DescribeOrdinalCommands(ordDraft);
Check(ordCommands is {Commands.Length:5}&&ordCommands.Commands[0].Contains("\"a\" pg_catalog.int4 NOT NULL, \"b\" pg_catalog.int4 NOT NULL")&&ordCommands.Commands[1].Contains("SELECT \"a\", \"b\" FROM ONLY \"ord_rebuild\".\"items\"")&&ordCommands.Commands[^1].EndsWith(" RESTRICT;"),"PG ordinal closed command review uses generic typed names, exact mapping, RESTRICT");
Check(ordCommands!.StoppedArtifact.Contains("RAISE EXCEPTION")&&ordCommands.StoppedArtifact.Split('\n').Skip(2).All(x=>x.StartsWith("-- ")),"PG ordinal closed command artifact is non-executable and cannot serve as execution SQL");
Check(ordCommands.Confirmed(ordDraft.ReviewDigest,ordCommands.PlanDigest,true,true,true)&&!ordCommands.Confirmed(ordDraft.ReviewDigest,ordCommands.PlanDigest,true,true,false),"PG ordinal closed command hash and specific replacement consent");
Check(PostgreSqlAdapter.DescribeOrdinalCommands(ordDraft with{First=ordDraft.First with{Name="invalid name"}}) is null,"PG ordinal closed plan excludes unsupported identifiers");

// Research-only differentiation: CLUSTER ON is preference metadata; CLUSTER
// itself rewrites the heap/index once and does not maintain physical order.
var clBase=pcSource.Where(o=>o.Id!=pvCode.Id).ToArray();
var clReport=PvReport(clBase,clBase,pcContext,[..pcContext,pcEvidence]);
var clSourcePhysical=new PostgreSqlAdapter.ClusterPhysicalIdentity("123456789",16384,20001,20002,20003,30001,30003);
var clTargetPhysical=new PostgreSqlAdapter.ClusterPhysicalIdentity("987654321",16385,21001,21002,21003,31001,31003);
var clSource=new PostgreSqlAdapter.ClusterPreferenceObservation(pvTable,pcKey,"id","dbcmp_writer","PRIMARY KEY (id)","CREATE UNIQUE INDEX pk_id ON vtest.heap USING btree (id)",true,clSourcePhysical,clReport.Source,[1,2]);
var clTarget=clSource with{Clustered=false,Physical=clTargetPhysical,Catalog=clReport.Target,Rows=[10,20]};
var clMark=PostgreSqlAdapter.PrepareClusterPreferenceDraft(clReport,clSource,clTarget,PostgreSqlAdapter.ClusterPreferenceAction.MarkPreference);
var clRewrite=PostgreSqlAdapter.PrepareClusterPreferenceDraft(clReport,clSource,clTarget,PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce);
Check(clMark is not null&&clMark.Command=="ALTER TABLE \"vtest\".\"heap\" CLUSTER ON \"pk_id\";"&&clMark.Warnings.Any(x=>x.Contains("does not rewrite")),"PG CLUSTER preference-only draft does not rewrite heap");
Check(clRewrite is not null&&clRewrite.Command=="CLUSTER \"vtest\".\"heap\" USING \"pk_id\";"&&clRewrite.Warnings.Any(x=>x.Contains("Rewrites the heap"))&&clRewrite.Warnings.Any(x=>x.Contains("Future writes do not preserve"))&&
    clRewrite.Risks.Contains(Risk.Locking)&&clRewrite.ReviewSha256!=clMark!.ReviewSha256&&!clRewrite.CanApply&&!clMark.CanApply&&!PostgreSqlAdapter.ClusterPreferenceNativeGatePassed,
    "PG one-off CLUSTER rewrite risk and scope bound separately, never automatic");
Check(PostgreSqlAdapter.PrepareClusterPreferenceDraft(clReport,clSource,clTarget with{Physical=clSourcePhysical},PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce) is null&&
    PostgreSqlAdapter.PrepareClusterPreferenceDraft(clReport,clSource,clTarget with{Clustered=true},PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce) is null&&
    PostgreSqlAdapter.PrepareClusterPreferenceDraft(clReport,clSource,clTarget with{Catalog=clReport.Source},PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce) is null,
    "PG CLUSTER refuses same physical database, already marked target, or stale observation");
Check(PostgreSqlAdapter.PrepareClusterPreferenceDraft(clReport,clSource,clTarget with{Rows=[10,30]},PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce)?.ReviewSha256!=clRewrite!.ReviewSha256,
    "PG CLUSTER review digest binds target rows without copying source rows");
foreach(var bad in new[]{clTarget with{Rows=[10,10]},clTarget with{Rows=[20,10]},clTarget with{Rows=default},clTarget with{Rows=Enumerable.Range(0,4097).ToImmutableArray()},clTarget with{Physical=clTargetPhysical with{TableFile=0}},clTarget with{IndexSql=clTarget.IndexSql+" INCLUDE (code)"}})
    Check(PostgreSqlAdapter.PrepareClusterPreferenceDraft(clReport,clSource,bad,PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce) is null,"PG CLUSTER draft refuses incomplete/malformed row, physical or PK evidence");
var clAfterMark=clTarget with{Clustered=true,Catalog=clReport.Source};
var clAfterRewrite=clAfterMark with{Physical=clTargetPhysical with{TableFile=32001,IndexFile=32003}};
var clMarkedReport=PvReport(clBase,clBase,pcContext,pcContext);
var clMarkedTarget=clAfterMark with{Catalog=clMarkedReport.Target};
Check(PostgreSqlAdapter.PrepareClusterPreferenceDraft(clMarkedReport,clSource,clMarkedTarget,PostgreSqlAdapter.ClusterPreferenceAction.MarkPreference) is null&&
    PostgreSqlAdapter.PrepareClusterPreferenceDraft(clMarkedReport,clSource,clMarkedTarget,PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce) is not null&&
    PostgreSqlAdapter.CheckClusterResult(clMarkedTarget,clMarkedTarget with{Physical=clAfterRewrite.Physical},PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce,PostgreSqlAdapter.ClusterPreferenceOutcome.Committed),
    "PG already marked target needs explicit one-off rewrite, never an automatic repeat or redundant marker");
Check(PostgreSqlAdapter.CheckClusterResult(clTarget,clAfterMark,PostgreSqlAdapter.ClusterPreferenceAction.MarkPreference,PostgreSqlAdapter.ClusterPreferenceOutcome.Committed)&&
    !PostgreSqlAdapter.CheckClusterResult(clTarget,clAfterMark,PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce,PostgreSqlAdapter.ClusterPreferenceOutcome.Committed),"PG CLUSTER mark-only expected files unchanged, rewrite requires different physical files");
Check(PostgreSqlAdapter.CheckClusterResult(clTarget,clAfterRewrite,PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce,PostgreSqlAdapter.ClusterPreferenceOutcome.Committed)&&
    !PostgreSqlAdapter.CheckClusterResult(clTarget,clAfterRewrite,PostgreSqlAdapter.ClusterPreferenceAction.MarkPreference,PostgreSqlAdapter.ClusterPreferenceOutcome.Committed),"PG CLUSTER intended rewrite keeps OIDs/rows and changes files, not equivalent to mark");
Check(PostgreSqlAdapter.CheckClusterResult(clTarget,clTarget,PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce,PostgreSqlAdapter.ClusterPreferenceOutcome.RolledBack)&&
    !PostgreSqlAdapter.CheckClusterResult(clTarget,clAfterRewrite,PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce,PostgreSqlAdapter.ClusterPreferenceOutcome.RolledBack),"PG CLUSTER intended rollback exact selected physical and catalog snapshot");
foreach(var bad in new[]{clAfterRewrite with{Rows=[10]},clAfterRewrite with{Rows=[1,2]},clAfterRewrite with{Physical=clAfterRewrite.Physical with{IndexOid=999}},
    clAfterRewrite with{Physical=clAfterRewrite.Physical with{IndexFile=clTargetPhysical.IndexFile}},
    clAfterRewrite with{Catalog=CatalogSnapshot.Create(Engine.PostgreSql,[..clReport.Source.Objects,Obj(new(ObjectKind.Other,"vtest","unexpected"),new{Changed=true})],clReport.Source.CoverageLimits)}})
    Check(!PostgreSqlAdapter.CheckClusterResult(clTarget,bad,PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce,PostgreSqlAdapter.ClusterPreferenceOutcome.Committed),"PG CLUSTER draft postcondition refuses data copy/change, identity, missing rewrite or unselected catalog delta");
// A UNIQUE constraint's backing btree is distinct from a PK or arbitrary
// standalone index. No native parity claim; both research gates stay closed.
var cuBase=puS.Where(o=>o.Id!=pvCode.Id).ToArray();
var cuReport=PvReport(cuBase,cuBase,puContext,[..puContext,puEvidence!]);
var cuSource=clSource with {Constraint=puKey,ConstraintSql="UNIQUE (id)",IndexSql="CREATE UNIQUE INDEX uq_id ON vtest.heap USING btree (id)",Catalog=cuReport.Source,KeyKind=PostgreSqlAdapter.ClusterKeyKind.UniqueConstraint};
var cuTarget=cuSource with {Clustered=false,Catalog=cuReport.Target,Physical=clTargetPhysical,Rows=[11,21]};
var cuMark=PostgreSqlAdapter.PrepareClusterPreferenceDraft(cuReport,cuSource,cuTarget,PostgreSqlAdapter.ClusterPreferenceAction.MarkPreference);
var cuRewrite=PostgreSqlAdapter.PrepareClusterPreferenceDraft(cuReport,cuSource,cuTarget,PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce);
Check(cuMark is not null&&cuMark.KeyKind==PostgreSqlAdapter.ClusterKeyKind.UniqueConstraint&&cuMark.Command=="ALTER TABLE \"vtest\".\"heap\" CLUSTER ON \"uq_id\";"&&!cuMark.CanApply&&cuMark.Warnings.Any(x=>x.Contains("DEFAULT replica identity remains without a primary key")),
    "PG UNIQUE CLUSTER preference is typed and distinct from PK, never executable");
Check(cuRewrite is not null&&cuRewrite.Command=="CLUSTER \"vtest\".\"heap\" USING \"uq_id\";"&&!cuRewrite.CanApply&&cuRewrite.Warnings.Any(x=>x.Contains("Future writes do not preserve"))&&cuRewrite.Warnings.Any(x=>x.Contains("CTIDs"))&&cuRewrite.ReviewSha256!=cuMark!.ReviewSha256,
    "PG UNIQUE one-off rewrite binds explicit physical rewrite risk and separate action");
foreach(var bad in new[]{cuTarget with{KeyKind=PostgreSqlAdapter.ClusterKeyKind.PrimaryKey},cuTarget with{Constraint=new(ObjectKind.Index,"vtest","uq_id","heap")},
    cuTarget with{ConstraintSql="UNIQUE (id) DEFERRABLE"},cuTarget with{ConstraintSql="UNIQUE NULLS NOT DISTINCT (id)"},cuTarget with{IndexSql=cuTarget.IndexSql+" INCLUDE (code)"},
    cuTarget with{Catalog=CatalogSnapshot.Create(Engine.PostgreSql,cuReport.Target.Objects,puContext)},cuTarget with{Rows=[11,11]}})
    Check(PostgreSqlAdapter.PrepareClusterPreferenceDraft(cuReport,cuSource,bad,PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce) is null,
        "PG UNIQUE CLUSTER refuses mixed kind, standalone index, unsupported definition, proof or row state");
var cuAfterMark=cuTarget with{Clustered=true,Catalog=cuReport.Source};
var cuAfterRewrite=cuAfterMark with{Physical=clTargetPhysical with{TableFile=33001,IndexFile=33003}};
Check(PostgreSqlAdapter.CheckClusterResult(cuTarget,cuAfterMark,PostgreSqlAdapter.ClusterPreferenceAction.MarkPreference,PostgreSqlAdapter.ClusterPreferenceOutcome.Committed)&&
    PostgreSqlAdapter.CheckClusterResult(cuTarget,cuAfterRewrite,PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce,PostgreSqlAdapter.ClusterPreferenceOutcome.Committed)&&
    PostgreSqlAdapter.CheckClusterResult(cuTarget,cuTarget,PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce,PostgreSqlAdapter.ClusterPreferenceOutcome.RolledBack),
    "PG UNIQUE CLUSTER intended metadata, rewrite and rollback postconditions are distinct");
Check(!PostgreSqlAdapter.CheckClusterResult(cuTarget,cuAfterRewrite with{Rows=cuSource.Rows},PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce,PostgreSqlAdapter.ClusterPreferenceOutcome.Committed)&&
    !PostgreSqlAdapter.CheckClusterResult(cuTarget,cuAfterRewrite with{KeyKind=PostgreSqlAdapter.ClusterKeyKind.PrimaryKey},PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce,PostgreSqlAdapter.ClusterPreferenceOutcome.Committed)&&
    !PostgreSqlAdapter.CheckClusterResult(cuTarget,cuAfterRewrite,PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce,PostgreSqlAdapter.ClusterPreferenceOutcome.RolledBack),
    "PG UNIQUE CLUSTER refuses copied rows, kind change and false rollback");

// Product contract stays deliberately separate from normal DDL/export.
var clusterCapability=PostgreSqlAdapter.ClusterCapability();
Check(clusterCapability.Mode=="postgresql_cluster"&&clusterCapability.NativeValidated&&clusterCapability.CanPreview&&clusterCapability.CanApply&&!clusterCapability.CanExport&&
    clusterCapability.MaxRowsPerEndpoint==4096&&clusterCapability.Actions.Length==2&&clusterCapability.Warnings.Any(x=>x.Contains("ACCESS EXCLUSIVE")),
    "PG native CLUSTER capability admits separately confirmed bounded native Apply, never generic export");
Check(PostgreSqlAdapter.ClusterCatalogSelection(cuReport,puKey.Id)==puKey&&PostgreSqlAdapter.ClusterCatalogSelection(clReport,pcKey.Id)==pcKey&&
    PostgreSqlAdapter.ClusterCatalogSelection(cuReport,pvTable.Id) is null&&PostgreSqlAdapter.ClusterCatalogSelection(cuReport,pcKey.Id) is null&&
    PostgreSqlAdapter.ClusterCatalogSelection(cuReport,"CLUSTER vtest.heap") is null,
    "PG native CLUSTER product selection resolves identical typed PK or UNIQUE constraint IDs only");
var clusterProduct=PostgreSqlAdapter.ClusterProductReview(cuReport,cuSource,cuTarget,PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce);
Check(clusterProduct is not null&&!clusterProduct.CanApply&&!clusterProduct.CanExport&&clusterProduct.ReviewSha256==cuRewrite!.ReviewSha256&&
    clusterProduct.SourceRows==2&&clusterProduct.TargetRows==2&&clusterProduct.KeyKind==PostgreSqlAdapter.ClusterKeyKind.UniqueConstraint,
    "PG native CLUSTER preview exposes only bounded row counts and bound typed review, never raw data or executable route");
Check(PostgreSqlAdapter.ClusterProductReview(cuReport,cuSource,cuTarget with{Rows=Enumerable.Range(0,4097).ToImmutableArray()},PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce) is null,
    "PG native CLUSTER product refuses exceeded row bound");
try
{
    // Intentionally null endpoints prove invalid typed selection is refused
    // before inspecting credentials or connecting.
    await PostgreSqlAdapter.PrepareClusterProductPreviewAsync(null!,null!,cuReport,"CLUSTER arbitrary",PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce,CancellationToken.None);
    Check(false,"PG native CLUSTER invalid selection blocked before connection");
}
catch(PlanBlockedException e){Check(e.Code=="cluster_selection","PG native CLUSTER invalid selection blocked before connection");}

// Internal closed writer protocol: no native connection or SQL dispatch.
var clusterWriterReport=cuReport with{SourceEndpoint=new("source.example:5432","source"),TargetEndpoint=new("target.example:5432","target")};
var writerMark=PostgreSqlAdapter.PrepareClusterWriterDraft(clusterWriterReport,cuSource,cuTarget,PostgreSqlAdapter.ClusterPreferenceAction.MarkPreference);
var writerRewrite=PostgreSqlAdapter.PrepareClusterWriterDraft(clusterWriterReport,cuSource,cuTarget,PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce);
Check(writerMark is not null&&writerRewrite is not null&&!writerMark.CanApply&&!writerRewrite.CanApply&&
    writerMark.LockCommand=="LOCK TABLE ONLY \"vtest\".\"heap\" IN ACCESS EXCLUSIVE MODE;"&&
    writerRewrite.LockCommand==writerMark.LockCommand&&writerMark.ApprovalHash!=writerRewrite.ApprovalHash&&
    !writerMark.RequiresSpaceConfirmation&&writerRewrite.RequiresSpaceConfirmation&&
    !writerMark.RequiresPhysicalRewriteConfirmation&&writerRewrite.RequiresPhysicalRewriteConfirmation,
    "PG CLUSTER writer binds distinct mode, exact lock and space risk without enabling write");
if(writerMark is null||writerRewrite is null)throw new InvalidOperationException("cluster writer fixture");
var writerApproval=new PostgreSqlAdapter.ClusterWriterApproval(writerRewrite.ApprovalHash,true,true,true,true,true);
var markApproval=writerApproval with{ReviewSha256=writerMark.ApprovalHash,SpaceConfirmed=false,PhysicalRewriteConfirmed=false};
Check(PostgreSqlAdapter.ClusterWriterApprovalMatches(writerMark,markApproval)&&
    PostgreSqlAdapter.ClusterWriterApprovalMatches(writerRewrite,writerApproval),
    "PG CLUSTER writer requires specific reviewed operation and backup/maintenance, physical rewrite acknowledgement and space for rewrite");
foreach(var approval in new[]{writerApproval with{ReviewSha256=writerMark.ApprovalHash},writerApproval with{ReviewSha256=cuRewrite!.ReviewSha256},
    writerApproval with{Reviewed=false},writerApproval with{BackupConfirmed=false},writerApproval with{MaintenanceConfirmed=false},writerApproval with{SpaceConfirmed=false},writerApproval with{PhysicalRewriteConfirmed=false}})
    Check(!PostgreSqlAdapter.ClusterWriterApprovalMatches(writerRewrite,approval),"PG CLUSTER writer refuses missing or another mode's approval");
Check(PostgreSqlAdapter.PrepareClusterWriterDraft(cuReport,cuSource,cuTarget,PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce) is null&&
    PostgreSqlAdapter.PrepareClusterWriterDraft(clusterWriterReport with{TargetEndpoint=clusterWriterReport.SourceEndpoint},cuSource,cuTarget,PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce) is null,
    "PG CLUSTER writer requires two distinct configured endpoint identities");
Check(PostgreSqlAdapter.PrepareClusterWriterDraft(clusterWriterReport with{TargetEndpoint=new("other.example:5432","target")},cuSource,cuTarget,PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce)?.ApprovalHash!=writerRewrite.ApprovalHash,
    "PG CLUSTER writer approval binds configured endpoint identities");
Check(PostgreSqlAdapter.PrepareClusterWriterDraft(clusterWriterReport,cuSource,cuTarget with{Rows=[11,22]},PostgreSqlAdapter.ClusterPreferenceAction.RewriteHeapOnce)?.ApprovalHash!=writerRewrite.ApprovalHash,
    "PG CLUSTER writer approval binds exact original destination rows");
var tamperedWriter=new PostgreSqlAdapter.ClusterWriterDraft(clusterWriterReport,cuSource,cuTarget,writerRewrite.Operation,writerMark.LockCommand+" SELECT 1;",writerRewrite.ApprovalHash);
Check(!PostgreSqlAdapter.ClusterWriterApprovalMatches(tamperedWriter,writerApproval),"PG CLUSTER writer rejects changed lock text even with approved review hash");
var tamperedWarning=new PostgreSqlAdapter.ClusterWriterDraft(clusterWriterReport,cuSource,cuTarget,writerRewrite.Operation with{Warnings=[]},writerRewrite.LockCommand,writerRewrite.ApprovalHash);
Check(!PostgreSqlAdapter.ClusterWriterApprovalMatches(tamperedWarning,writerApproval),"PG CLUSTER writer rejects missing reviewed warnings");
var writerWitness=new PostgreSqlAdapter.ClusterWriterObservation(cuSource,cuTarget,"dbcmp_reader","dbcmp_reader","dbcmp_writer","dbcmp_writer",
    "target.example:5432","target",true,true,true,4321,"synthetic-txn");
Check(PostgreSqlAdapter.CheckClusterWriterBefore(writerRewrite,writerApproval,writerWitness),"PG CLUSTER writer intended fresh locked owner and complete independent endpoint observations");
foreach(var bad in new[]{
    writerWitness with{TargetReader="dbcmp_writer"},writerWitness with{SourceReader="dbcmp_writer"},writerWitness with{CurrentUser="other"},
    writerWitness with{SessionUser="other"},writerWitness with{WriterOrdinaryOwner=false},writerWitness with{OwnExclusiveTableLock=false},
    writerWitness with{FreshUnderLock=false},writerWitness with{BackendPid=0},writerWitness with{TransactionWitness=""},
    writerWitness with{TargetServer="other.example:5432"},writerWitness with{TargetDatabase="another"},
    writerWitness with{Source=cuSource with{Rows=[2,3]}},writerWitness with{Source=cuSource with{Physical=cuSource.Physical with{TableFile=90000}}},
    writerWitness with{Target=cuTarget with{Rows=[11,22]}},writerWitness with{Target=cuTarget with{Physical=cuTarget.Physical with{ConstraintOid=90000}}},
    writerWitness with{Target=cuTarget with{Catalog=cuReport.Source}}})
    Check(!PostgreSqlAdapter.CheckClusterWriterBefore(writerRewrite,writerApproval,bad),"PG CLUSTER writer refuses stale, wrong writer, endpoint, lock or incomplete transaction witness");
var writerAfter=writerWitness with{Target=cuAfterRewrite};
var markAfter=writerWitness with{Target=cuAfterMark};
Check(PostgreSqlAdapter.CheckClusterWriterBeforeCommit(writerRewrite,writerApproval,writerWitness,writerAfter)&&
    PostgreSqlAdapter.CheckClusterWriterBeforeCommit(writerMark,markApproval,writerWitness,markAfter),
    "PG CLUSTER writer intended per-mode in-transaction postconditions with same lock witness");
foreach(var bad in new[]{markAfter,writerAfter with{BackendPid=4322},writerAfter with{TransactionWitness="other"},writerAfter with{OwnExclusiveTableLock=false},
    writerAfter with{Source=cuSource with{Rows=[2,3]}},
    writerAfter with{Target=cuAfterRewrite with{Rows=cuSource.Rows}},writerAfter with{Target=cuAfterRewrite with{Physical=cuAfterRewrite.Physical with{IndexOid=999}}},
    writerAfter with{Target=cuAfterRewrite with{Catalog=CatalogSnapshot.Create(Engine.PostgreSql,[..cuReport.Source.Objects,Obj(new(ObjectKind.Other,"vtest","unexpected_writer"),new{Changed=true})],cuReport.Source.CoverageLimits)}}})
    Check(!PostgreSqlAdapter.CheckClusterWriterBeforeCommit(writerRewrite,writerApproval,writerWitness,bad),"PG CLUSTER writer refuses different transaction, source drift, copy/identity or catalog changes, and mark-only rewrite");
Check(!PostgreSqlAdapter.CheckClusterWriterBeforeCommit(writerMark,markApproval,writerWitness,writerAfter),"PG CLUSTER writer rejects physical rewrite for mark-only review");
Check(PostgreSqlAdapter.ClassifyClusterWriterResult(writerRewrite,writerApproval,writerWitness,writerAfter,true,false,cuSource,cuAfterRewrite)==PostgreSqlAdapter.ClusterWriterResult.Committed&&
    PostgreSqlAdapter.ClassifyClusterWriterResult(writerRewrite,writerApproval,writerWitness,null,false,true,cuSource,cuTarget)==PostgreSqlAdapter.ClusterWriterResult.RolledBack,
    "PG CLUSTER writer intended confirmed commit or rollback plus independent observations");
Check(PostgreSqlAdapter.ClassifyClusterWriterResult(writerRewrite,writerApproval,writerWitness,writerAfter,false,false,cuSource,cuAfterRewrite)==PostgreSqlAdapter.ClusterWriterResult.Unknown&&
    PostgreSqlAdapter.ClassifyClusterWriterResult(writerRewrite,writerApproval,writerWitness,writerAfter,true,true,cuSource,cuAfterRewrite)==PostgreSqlAdapter.ClusterWriterResult.Unknown&&
    PostgreSqlAdapter.ClassifyClusterWriterResult(writerRewrite,writerApproval,writerWitness,null,true,false,cuSource,cuAfterRewrite)==PostgreSqlAdapter.ClusterWriterResult.Unknown&&
    PostgreSqlAdapter.ClassifyClusterWriterResult(writerRewrite,writerApproval,writerWitness,writerAfter,true,false,null,cuAfterRewrite)==PostgreSqlAdapter.ClusterWriterResult.Unknown&&
    PostgreSqlAdapter.ClassifyClusterWriterResult(writerRewrite,writerApproval,writerWitness,writerAfter,false,true,cuSource,cuAfterRewrite)==PostgreSqlAdapter.ClusterWriterResult.Unknown,
    "PG CLUSTER writer never infers outcome from snapshot, conflicting/missing receipt, or missing in-transaction postcondition");
Check(PostgreSqlAdapter.ClassifyClusterWriterResult(writerRewrite,writerApproval,writerWitness,writerAfter,true,false,cuSource,cuAfterRewrite with{Physical=cuAfterRewrite.Physical with{TableFile=39001}})==PostgreSqlAdapter.ClusterWriterResult.Unknown,
    "PG CLUSTER writer cannot classify changed post-commit physical identity as exact observed commit");
Check(!PostgreSqlAdapter.ClusterPreferenceNativeGatePassed&&!PostgreSqlAdapter.ClusterPreferenceWriterNativeGatePassed,"PG CLUSTER native and independent writer gates stay closed");
Block(PostgreSqlAdapter.RequireClusterWriterNativeQualification,"cluster_writer_validation_pending","PG CLUSTER writer permit hard block before any transaction");

// Logical creation and physical CLUSTER admission are separate contracts.
var logicalProductCapability=PostgreSqlAdapter.ClusterCapability();
Check(logicalProductCapability.CanPreviewLogicalKey&&logicalProductCapability.CanApplyLogicalKey==PostgreSqlAdapter.ClusterLogicalKeyNativeWriterQualified&&
    logicalProductCapability.CanPreviewLogicalExecution==PostgreSqlAdapter.ClusterLogicalKeyNativeWriterQualified&&!logicalProductCapability.CanExport,
    "PG native logical key reviewed creation has independent writer admission and no export");
try{await PostgreSqlAdapter.PrepareClusterLogicalKeyNativeProductExecutionAsync(null!,null!,null!,cuReport,"arbitrary SQL",CancellationToken.None);
Check(false,"PG logical key writer/invalid selection before connection");}
catch(PlanBlockedException e){Check(e.Code==(PostgreSqlAdapter.ClusterLogicalKeyNativeWriterQualified?"cluster_logical_key_selection":"cluster_logical_key_writer_pending"),"PG logical key writer/invalid selection before connection");}
if(!PostgreSqlAdapter.ClusterLogicalKeyNativeWriterQualified)
{var closed=await PostgreSqlAdapter.ExecuteClusterLogicalKeyNativeProductAsync(null!,"",false,false,false,false,null!,null!,null!,null!,CancellationToken.None);
Check(closed.State=="rejected"&&closed.Code=="cluster_logical_key_writer_pending","PG logical key writer closed before handle or credentials");}
