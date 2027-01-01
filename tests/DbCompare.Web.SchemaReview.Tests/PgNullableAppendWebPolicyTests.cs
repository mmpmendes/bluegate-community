using System.Collections;
using System.Collections.Immutable;
using System.Reflection;
using DbCompare.Core;
using DbCompare.PostgreSql;

internal static class PgNullableAppendWebPolicyTests
{
    internal static void Run()
    {
        void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
        var assembly=Assembly.Load("DbCompare.Web");var method=assembly.GetType("DdlApply",true)!.GetMethod("Prepare",BindingFlags.Static|BindingFlags.Public)!;
        object? Prepare(ExportPlan plan,ComparisonReport report)=>method.Invoke(null,[plan,report,true,null,null,null]);
        const string schema="bg_id_scope";
        var table=new ObjectKey(ObjectKind.Table,schema,"t");var sk=new ObjectKey(ObjectKind.Schema,schema,schema);
        CatalogObject Obj(ObjectKey k,object d,params string[] deps)=>new(k,ModelJson.Serialize(d),true,null,deps.ToImmutableArray());
        var schemaObject=Obj(sk,new{Kind="schema"});
        var tableObject=Obj(table,new{Kind="r",Persistence="p",Partition=false,Rls=false,ForceRls=false,Options=(string?)null,PartitionKey=(string?)null,PartitionBound=(string?)null,AccessMethod="heap",Tablespace=(string?)null,ReplicaIdentity="d",Inheritance=false},sk.Id);
        CatalogObject Column(string name,int ordinal)=>Obj(new(ObjectKind.Column,schema,name,table.Name),new{Position=ordinal,Type="integer",TypeSchema="pg_catalog",NotNull=false,Default=(string?)null,
            Identity="",Generated="",CollationSchema=(string?)null,Collation=(string?)null,OwnedSequence=false,Storage="p",TypeStorage="p",Compression="",StatisticsTarget=-1,Options=(string?)null,IsLocal=true,InheritanceCount=0},table.Id);
        var id=Column("id",1);var a=Column("a",2);var b=Column("b",3);
        var target=CatalogSnapshot.Create(Engine.PostgreSql,[schemaObject,tableObject,id],[]);
        var se=new EndpointIdentity("source","dbcmp");var te=new EndpointIdentity("target","dbcmp");
        ComparisonReport Report(params CatalogObject[] added)=>new(Engine.PostgreSql,CatalogSnapshot.Create(Engine.PostgreSql,target.Objects.Concat(added),[]),target,
            added.Select(c=>new Difference(c.Id,c.Key,ChangeAction.Add,c.Definition,null,true,null,[table.Id],[Risk.Locking])).ToImmutableArray(),[],SourceEndpoint:se,TargetEndpoint:te);
        ExportPlan Plan(ComparisonReport report)
        {
            var ids=report.Differences.Select(d=>d.Id).Order(StringComparer.Ordinal).ToImmutableArray();
            return Planning.CreatePlan(report,new(report.SourceFingerprint,report.TargetFingerprint,ids,false,false,se,te),ids,
                PostgreSqlAdapter.DdlExportHeader+string.Join("\n",report.Differences.Select(d=>"ALTER TABLE \"bg_id_scope\".\"t\" ADD COLUMN \""+d.Key.Name+"\" integer;"))+"\nCOMMIT;\n",[]);
        }
        var single=Report(a);var legacy=Plan(single);var spec=Prepare(legacy,single);
        Check(spec is not null,"Web DdlApply retains exact legacy PostgreSQL single-tail eligibility");
        var definitions=(IEnumerable)spec!.GetType().GetProperty("ExpectedDefinitions")!.GetValue(spec)!;
        Check(definitions.Cast<object>().All(d=>d.GetType().GetProperty("IgnoreOrdinal")!.GetValue(d) is false),"Web DdlApply legacy PostgreSQL append verifies exact ordinal");
        var multi=Report(a,b);var generic=Plan(multi);
        Check(Prepare(generic,multi) is null,"Web DdlApply blocks detached generic multi-column append");
        var forged=generic with{Changes=generic.Changes.Select(c=>c with{SelectionGranularity="Independent ordered PostgreSQL nullable append (typed review)"}).ToImmutableArray()};
        Check(Prepare(forged,multi) is null,"Web DdlApply blocks forged typed append without captured review");
        var gap=Report(Column("gap",3));Check(Prepare(Plan(gap),gap) is null,"Web DdlApply rejects skipped ordinal rather than ignoring it");
    }
}
