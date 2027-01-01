using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.PostgreSql;
using static DbCompare.PostgreSql.PostgreSqlAdapter;

internal static class PgClusterPrimaryMissingOffline
{
    internal static int Run()
    {
        var n=0;
        void Must(bool good,string label)
        {
            if(!good)throw new InvalidOperationException("PK cluster draft: "+label);
            Console.WriteLine("PASS "+label); n++;
        }
        var schema=new ObjectKey(ObjectKind.Schema,"lab","lab");
        var table=new ObjectKey(ObjectKind.Table,"lab","scores");
        var column=new ObjectKey(ObjectKind.Column,"lab","id","scores");
        var key=new ObjectKey(ObjectKind.Constraint,"lab","pk_scores","scores");
        var tablePermission=new ObjectKey(ObjectKind.Permission,"lab","Table:scores");
        var schemaPermission=new ObjectKey(ObjectKind.Permission,"lab","Schema:lab");
        var roles=new ObjectKey(ObjectKind.Permission,"(engine)","PostgreSQL enum owner role evidence");
        var env=new ObjectKey(ObjectKind.Permission,"(engine)","PostgreSQL default type privileges");
        var ix=new ObjectKey(ObjectKind.Permission,"(engine)","PostgreSQL ordinary index evidence");
        var names=new ObjectKey(ObjectKind.Permission,"(engine)","PostgreSQL relation namespaces");
        CatalogObject Obj<T>(ObjectKey k,T d,bool supported=true,params string[] dependencies)=>
            new(k,ModelJson.Serialize(d),supported,supported?null:"inventory only",dependencies.ToImmutableArray());
        CatalogObject[] objects=[
            Obj(schema,new{Kind="schema"}),Obj(schemaPermission,new{Kind="Schema",Owner="writer",Acl=(string?)null},false,schema.Id),
            Obj(table,new{Kind="r",Persistence="p",Partition=false,Rls=false,ForceRls=false,Options=(string?)null,
                PartitionKey=(string?)null,PartitionBound=(string?)null,AccessMethod="heap",Tablespace=(string?)null,ReplicaIdentity="d",Inheritance=false},true,schema.Id),
            Obj(column,new{Position=1,Type="integer",TypeSchema="pg_catalog",NotNull=true,Default=(string?)null,
                Identity="",Generated="",CollationSchema=(string?)null,Collation=(string?)null,OwnedSequence=false,Storage="p",TypeStorage="p",
                Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0},true,table.Id),
            Obj(tablePermission,new{Kind="Table",Owner="writer",Acl=(string?)null},false,table.Id),
            Obj(roles,new{Observed=true,Roles=new[]{new{Name="writer",CanLogin=true,Inherit=true,Superuser=false,CreateRole=false,CreateDb=false,
                Replication=false,BypassRls=false,ConnectionLimit=-1,NoPasswordExpiry=true,HasMembership=false,HasRoleConfig=false,IsDatabaseOwner=false}}},false),
            Obj(env,new{HasCustomTypeDefaults=false,ServerEncoding="UTF8",MaxIdentifierLength=63,ServerVersionNum=170012,HasActiveEventTriggers=false},false)
        ];
        var cons=Obj(key,new{Type="p",Sql="PRIMARY KEY (id)",Valid=true},true,table.Id,column.Id);
        var srcIx=Obj(ix,new{Observed=true,DefaultTablespace=true,Indexes=new[]{new{Schema="lab",Table="scores",Name="pk_scores",Owner="writer",Keys=new[]{"id"},Ordinary=false}}},false);
        var dstIx=Obj(ix,new{Observed=true,DefaultTablespace=true,Indexes=Array.Empty<object>()},false);
        var srcNames=Obj(names,new{Observed=true,Names=new[]{new{Schema="lab",Name="pk_scores",Kind="i"},new{Schema="lab",Name="scores",Kind="r"}}},false);
        var dstNames=Obj(names,new{Observed=true,Names=new[]{new{Schema="lab",Name="scores",Kind="r"}}},false);
        string[] ctx=[CheckEnvironmentEvidence,DefaultEnvironmentEvidence,ViewEnvironmentEvidence,
            "PostgreSQL direct view base type context: "+table.Id,UniqueEnvironmentEvidence,
            "PostgreSQL UNIQUE table outbound context: "+table.Id,PrimaryCreationEnvironmentEvidence];
        string[] absentCtx=[..ctx,"PostgreSQL independent CHECK table: "+table.Id,"PostgreSQL independent DEFAULT column: "+column.Id];
        var sourceCat=CatalogSnapshot.Create(Engine.PostgreSql,[..objects,cons,srcIx,srcNames],ctx);
        var targetCat=CatalogSnapshot.Create(Engine.PostgreSql,[..objects,dstIx,dstNames],absentCtx);
        ComparisonReport Pair(CatalogSnapshot a,CatalogSnapshot b)=>Compare(a,b) with {SourceEndpoint=new("left","dbcmp"),TargetEndpoint=new("right","dbcmp")};
        var report=Pair(sourceCat,targetCat);
        var source=new ClusterPreferenceObservation(table,key,"id","writer","PRIMARY KEY (id)",
            "CREATE UNIQUE INDEX pk_scores ON lab.scores USING btree (id)",true,new("100",10,11,12,13,14,15),sourceCat,[-5,1,8],ClusterKeyKind.PrimaryKey);
        var target=new ClusterMissingHeapObservation(table,"id","writer","200",20,21,22,targetCat,[-8,7,42]);
        var draft=PrepareClusterPrimaryMissingDraft(report,source,target);
        Must(draft is not null,"Marked source to independently empty-key destination");
        Must(!draft!.CanApply&&!ClusterMissingKeyWriterNativeGatePassed,"Closed contract remains incapable of dispatch");
        Must(draft.Command=="SET LOCAL default_tablespace = '';\nALTER TABLE ONLY \"lab\".\"scores\" ADD CONSTRAINT \"pk_scores\" PRIMARY KEY (\"id\");",
            "One exact logical PK command; no physical rewrite");
        Must(!draft.Command.Contains("REPLICA IDENTITY")&&!draft.Command.Contains("SET NOT NULL"),"No replica setting or nullability change");
        var approval=new ClusterMissingKeyApproval(draft.ReviewSha256,true,true,true,true);
        Must(ClusterMissingKeyApprovalMatches(draft,approval),"Approval explicitly reviews native logical identity effect");
        Must(!ClusterMissingKeyApprovalMatches(draft,approval with {ReplicaIdentityAcknowledged=false}),"Primary identity acknowledgement mandatory");
        Must(!ClusterMissingKeyApprovalMatches(draft,approval with {BackupConfirmed=false}),"Backup confirmation mandatory");
        Must(!ClusterMissingKeyApprovalMatches(draft,approval with {MaintenanceConfirmed=false}),"Maintenance confirmation mandatory");
        Must(!ClusterMissingKeyApprovalMatches(draft,approval with {ReviewSha256="stale"}),"Exact reviewed digest mandatory");
        var proof=ReferenceKeyEvidence(key,"id","pk_scores","PRIMARY KEY (id)","CREATE UNIQUE INDEX pk_scores ON lab.scores USING btree (id)","p")!;
        Must(!sourceCat.CoverageLimits.Contains(proof)&&!targetCat.CoverageLimits.Contains(proof)&&draft.Expected.CoverageLimits.Contains(proof),
            "Only expected newly created unmarked destination has ordinary marker");
        Must(draft.Expected.Fingerprint==CatalogSnapshot.Create(Engine.PostgreSql,[..objects,cons,srcIx,srcNames],[..ctx,proof]).Fingerprint,
            "Exact projected catalog, not copied source");
        Must(PrepareClusterKeyCreationDraft(report,source,target,ClusterKeyKind.UniqueConstraint) is null,"PK cannot become UNIQUE");
        Must(PrepareClusterPrimaryMissingDraft(report,source with {Clustered=false},target) is null,"Marked source witness mandatory");
        Must(PrepareClusterPrimaryMissingDraft(report,source,target with {Rows=[7,7]}) is null,"Duplicate key rejected before review");
        Must(PrepareClusterPrimaryMissingDraft(report,source,target with {Rows=[7,-8]}) is null,"Canonical ascending complete rows required");
        Must(PrepareClusterPrimaryMissingDraft(report,source,target with {Rows=Enumerable.Range(1,4097).ToImmutableArray()}) is null,"Oversized table refused");
        Must(PrepareClusterPrimaryMissingDraft(report,source,target with {SystemIdentifier="100",DatabaseOid=10}) is null,"Endpoint physical alias rejected");
        Must(PrepareClusterPrimaryMissingDraft(report with {TargetEndpoint=report.SourceEndpoint},source,target) is null,"Endpoint configured alias rejected");
        Must(PrepareClusterPrimaryMissingDraft(report,source,target with {Catalog=sourceCat}) is null,"Stale target report rejected");
        var altered=PrepareClusterPrimaryMissingDraft(report,source,target with {Rows=[-8,7,43]});
        Must(altered is not null&&altered.ReviewSha256!=draft.ReviewSha256,"Approval digest binds exact target data");
        var newCat=draft.Expected;
        var after=source with {Clustered=false,Catalog=newCat,Physical=new("200",20,21,31,32,22,33),Rows=target.Rows};
        Must(CheckClusterKeyCreated(draft,target,after),"Expected fresh logical key preserves heap identity and exact destination rows");
        Must(!CheckClusterKeyCreated(draft,target,after with {Clustered=true}),"Logical key outcome must not include clustering");
        Must(!CheckClusterKeyCreated(draft,target,after with {Rows=source.Rows}),"Source data cannot replace destination data");
        Must(!CheckClusterKeyCreated(draft,target,after with {Physical=after.Physical with {TableFile=25}}),"Unexpected heap rewrite rejected");
        Must(!CheckClusterKeyCreated(draft,target,after with {Physical=after.Physical with {TableOid=25}}),"Table replacement rejected");
        Must(!CheckClusterKeyCreated(draft,target,after with {Catalog=sourceCat}),"Unexpected catalog delta rejected");
        Console.WriteLine($"{n} PK clustering logical review assertions passed");
        return 0;
    }
}
