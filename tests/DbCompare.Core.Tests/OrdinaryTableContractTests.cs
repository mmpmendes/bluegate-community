using System.Collections.Immutable;
using DbCompare.Core;

internal static class OrdinaryTableContractTests
{
    internal static void Run(Action<bool,string> check)
    {
        void Block(string code,OrdinaryTableSpec s,string label)
        {
            try{OrdinaryTableContract.Validate(s);check(false,label);}
            catch(PlanBlockedException e){check(e.Code==code,label);}
        }
        foreach(var engine in new[]{Engine.SqlServer,Engine.PostgreSql})
        {
            var t=new ObjectKey(ObjectKind.Table,"lab","quoted.table");
            ObjectKey Col(string n)=>new(ObjectKind.Column,t.Schema,n,t.Name);
            ObjectKey Con(string n)=>new(ObjectKind.Constraint,t.Schema,n,t.Name);
            ObjectKey Ix(string n)=>new(ObjectKind.Index,t.Schema,n,t.Name);
            ObjectKey Seq(string n)=>new(ObjectKind.Sequence,t.Schema,n);
            var id=Col("id");var value=Col("value");var other=Col("other");
            var allocator=engine==Engine.SqlServer?new OrdinaryTableIdentity(OrdinaryIdentityMode.SqlServer,-5,-2):
                new OrdinaryTableIdentity(OrdinaryIdentityMode.PostgreSqlAlways,9,-2,1,99,4,true,Seq("owned_seq"));
            var lit=new OrdinaryTableDefault(engine==Engine.SqlServer?Con("df_value"):null,7);
            var pk=new OrdinaryTableKey(Con("pk_t"),true,[id.Id],Ix("pk_t"));
            var unique=new OrdinaryTableKey(Con("uq_t"),false,[value.Id,other.Id],Ix("uq_t"));
            var ix=new OrdinaryTableIndex(Ix("ix_t"),[other.Id,value.Id]);
            var ck=new OrdinaryTableCheck(Con("ck_value"),value.Id,OrdinaryIntegerComparison.GreaterOrEqual,-1);
            var a=new OrdinaryTableSpec(engine,t,
                [new(id,1,OrdinaryIntegerType.BigInt,false,allocator),new(value,2,OrdinaryIntegerType.Int,true,Default:lit),new(other,3,OrdinaryIntegerType.SmallInt,false)],
                [unique,pk],[ix],[ck]);
            var normal=OrdinaryTableContract.Validate(a);
            var digest=OrdinaryTableContract.Digest(a);
            check(!normal.CanApply&&digest.Length==64,engine+" ordinary table pure non-executable digest");
            check(OrdinaryTableContract.Digest(a with{Columns=a.Columns.Reverse().ToImmutableArray(),Keys=a.Keys.Reverse().ToImmutableArray()})==digest,
                engine+" inventory order normalized, declared ordinals preserved");
            OrdinaryTableSpec ChangeCol(int i,Func<OrdinaryTableColumn,OrdinaryTableColumn> f)=>a with{Columns=a.Columns.SetItem(i,f(a.Columns[i]))};
            check(OrdinaryTableContract.Digest(ChangeCol(0,c=>c with{Identity=c.Identity! with{Start=11}}))!=digest,engine+" start bound to digest");
            check(OrdinaryTableContract.Digest(ChangeCol(0,c=>c with{Identity=c.Identity! with{Increment=3}}))!=digest,engine+" increment bound to digest");
            check(OrdinaryTableContract.Digest(ChangeCol(1,c=>c with{Default=c.Default! with{Value=6}}))!=digest,engine+" default bound to digest");
            check(OrdinaryTableContract.Digest(a with{Keys=a.Keys.SetItem(0,unique with{ColumnIds=unique.ColumnIds.Reverse().ToImmutableArray()})})!=digest,
                engine+" ordered composite key changes digest");
            check(OrdinaryTableContract.Digest(a with{Columns=[a.Columns[0],a.Columns[1] with{Ordinal=3},a.Columns[2] with{Ordinal=2}]})!=digest,
                engine+" column ordinal is semantic");
            check(OrdinaryTableContract.Digest(a with{Checks=[ck with{Operator=OrdinaryIntegerComparison.LessOrEqual}]})!=digest,engine+" typed check changes digest");
            var members=OrdinaryTableContract.Members(a);
            var owned=OrdinaryTableContract.OwnedSequences(a);
            check(members.Single(m=>m.Key==pk.Key).Dependencies.ToHashSet().SetEquals([t.Id,id.Id])&&
                members.Single(m=>m.Key==unique.Key).Dependencies.ToHashSet().SetEquals([t.Id,value.Id,other.Id])&&
                members.Single(m=>m.Key==ck.Key).Dependencies.ToHashSet().SetEquals([t.Id,value.Id])&&
                members.Single(m=>m.Key==ix.Key).Dependencies.ToHashSet().SetEquals([t.Id,other.Id,value.Id]),
                engine+" structural component IDs resolve exact local dependencies");
            check(engine==Engine.SqlServer?members.Count(m=>m.Kind==OrdinarySchemaKind.BackingIndex)==2&&owned.IsEmpty&&members.Any(m=>m.Kind==OrdinarySchemaKind.Default):
                members.All(m=>m.Kind is not(OrdinarySchemaKind.BackingIndex or OrdinarySchemaKind.Default))&&owned.SequenceEqual([allocator.Sequence!]),
                engine+" native implicit/explicit ownership stays distinct");
            var graphObjects=members.Select(m=>new CatalogObject(m.Key,"typed specimen",true,null,m.Dependencies)).ToArray();
            var left=CatalogSnapshot.Create(engine,graphObjects,[]);var right=CatalogSnapshot.Create(engine,[],[]);
            var report=new ComparisonReport(engine,left,right,graphObjects.Select(o=>new Difference(o.Id,o.Key,ChangeAction.Add,o.Definition,null,true,null,o.Dependencies,[])).ToImmutableArray(),[]);
            var schema=members.Single(m=>m.Kind==OrdinarySchemaKind.Schema).Key;
            var graph=OrdinarySchemaGraph.Build(report,new(left.Fingerprint,right.Fingerprint,[schema.Id],true,false),schema,members,true);
            check(graph.Ordered.Length==members.Length&&!graph.CanApply&&graph.Ordered.All(n=>n.State==OrdinarySchemaState.Absent),
                engine+" shared graph accepts representable subset without admission");
            Block("ordinary_table_column",ChangeCol(1,c=>c with{Ordinal=3}),engine+" duplicate ordinal rejected");
            Block("ordinary_table_column",ChangeCol(1,c=>c with{Ordinal=5}),engine+" skipped ordinal rejected");
            Block("ordinary_table_column",ChangeCol(1,c=>c with{Key=id}),engine+" duplicate column identity rejected");
            Block("ordinary_table_column",ChangeCol(1,c=>c with{Key=c.Key with{Parent="elsewhere"}}),engine+" foreign parent column rejected");
            Block("ordinary_table_column",ChangeCol(1,c=>c with{Key=c.Key with{Name="bad\nname"}}),engine+" newline identifier rejected");
            Block("ordinary_table_column",ChangeCol(1,c=>c with{Key=c.Key with{Name="bad\uD800"}}),engine+" malformed Unicode identifier rejected");
            Block("ordinary_table_column",ChangeCol(1,c=>c with{Key=c.Key with{Name=new string('x',engine==Engine.SqlServer?129:64)}}),engine+" native identifier bound");
            Block("ordinary_table_inventory",a with{Columns=[]},engine+" empty table rejected");
            Block("ordinary_table_inventory",a with{Checks=default},engine+" unobserved checks rejected");
            Block("ordinary_table_allocator",ChangeCol(0,c=>c with{Nullable=true}),engine+" nullable identity rejected");
            Block("ordinary_table_allocator",ChangeCol(0,c=>c with{Default=lit}),engine+" identity and default rejected");
            Block("ordinary_table_allocator",ChangeCol(0,c=>c with{Identity=c.Identity! with{Increment=0}}),engine+" zero increment rejected");
            Block("ordinary_table_allocator",ChangeCol(0,c=>c with{Type=OrdinaryIntegerType.SmallInt,Identity=c.Identity! with{Start=32768}}),engine+" overflow start rejected");
            Block("ordinary_table_default",ChangeCol(1,c=>c with{Type=OrdinaryIntegerType.SmallInt,Default=c.Default! with{Value=32768}}),engine+" overflow default rejected");
            Block("ordinary_table_default",ChangeCol(1,c=>c with{Default=c.Default! with{Key=engine==Engine.SqlServer?null:Con("df_value")}}),engine+" invalid native default form rejected");
            Block("ordinary_table_key",a with{Keys=[pk with{ColumnIds=[value.Id]}]},engine+" nullable primary key rejected");
            Block("ordinary_table_key",a with{Keys=[pk with{ColumnIds=[id.Id,id.Id]}]},engine+" repeated key column rejected");
            Block("ordinary_table_key",a with{Keys=[pk with{ColumnIds=[Col("missing").Id]}]},engine+" unknown key column rejected");
            Block("ordinary_table_key",a with{Keys=[pk,pk with{Key=Con("second_pk"),BackingIndex=Ix("second_pk")}]},engine+" two primary keys rejected");
            Block("ordinary_table_key",a with{Keys=[pk with{BackingIndex=Ix("wrong_name")}]},engine+" incorrect backing identity rejected");
            Block("ordinary_table_index",a with{Indexes=[new(Ix("pk_t"),[value.Id])]},engine+" duplicate backing/standalone index rejected");
            Block("ordinary_table_index",a with{Indexes=[ix with{ColumnIds=[new ObjectKey(ObjectKind.Column,"lab","other","another_table").Id]}]},engine+" index dependency to other table rejected");
            Block("ordinary_table_check",a with{Checks=[ck with{ColumnId=Col("nonexistent").Id}]},engine+" unresolved check dependency rejected");
            Block("ordinary_table_check",a with{Checks=[ck with{Operator=(OrdinaryIntegerComparison)99}]},engine+" unknown check operator rejected");
            Block("ordinary_table_check",a with{Checks=[ck with{Value=(long)int.MaxValue+1}]},engine+" overflow check operand rejected");
            Block("ordinary_table_check",a with{Checks=[ck with{Key=pk.Key}]},engine+" duplicate constraint identity rejected");
            if(engine==Engine.SqlServer)
            {
                Block("ordinary_table_allocator",ChangeCol(0,c=>c with{Identity=c.Identity! with{Cache=1}}),"SQL identity excludes PG options");
                Block("ordinary_table_allocator",ChangeCol(0,c=>c with{Identity=c.Identity! with{Mode=OrdinaryIdentityMode.PostgreSqlAlways}}),"SQL identity excludes PG mode");
                Block("ordinary_table_allocator",ChangeCol(0,c=>c with{Type=OrdinaryIntegerType.TinyInt}),"SQL tinyint negative start rejected");
                var tiny=ChangeCol(0,c=>c with{Type=OrdinaryIntegerType.TinyInt,Identity=c.Identity! with{Start=0,Increment=255}});
                check(OrdinaryTableContract.Validate(tiny).Columns[0].Identity!.Increment==255,"SQL tinyint zero seed and max step");
                Block("ordinary_table_allocator",tiny with{Columns=tiny.Columns.SetItem(0,tiny.Columns[0] with{Identity=tiny.Columns[0].Identity! with{Increment=256}})},"SQL tinyint overflow step rejected");
                check(OrdinaryTableContract.Validate(ChangeCol(0,c=>c with{Identity=c.Identity! with{Start=long.MinValue,Increment=long.MinValue}})).Columns[0].Identity!.Start==long.MinValue,
                    "SQL bigint signed boundaries no abs/overflow computation");
                Block("ordinary_table_column",ChangeCol(1,c=>c with{Key=Col("ID")}),"SQL conservative case-insensitive column collision");
                Block("ordinary_table_key",a with{Keys=[pk with{BackingIndex=null}]},"SQL missing backing index rejected");
            }
            else
            {
                Block("ordinary_table_type",ChangeCol(0,c=>c with{Type=OrdinaryIntegerType.TinyInt}),"PG tinyint unsupported");
                Block("ordinary_table_allocator",ChangeCol(0,c=>c with{Identity=c.Identity! with{Sequence=null}}),"PG identity requires observed sequence name");
                Block("ordinary_table_allocator",ChangeCol(0,c=>c with{Identity=c.Identity! with{Sequence=Seq(t.Name)}}),"PG sequence relation collision rejected");
                Block("ordinary_table_allocator",ChangeCol(0,c=>c with{Identity=c.Identity! with{Min=100}}),"PG min/max ordering rejected");
                Block("ordinary_table_allocator",ChangeCol(0,c=>c with{Identity=c.Identity! with{Start=0}}),"PG start outside chosen range rejected");
                Block("ordinary_table_allocator",ChangeCol(0,c=>c with{Identity=c.Identity! with{Cache=0}}),"PG zero cache rejected");
                Block("ordinary_table_allocator",ChangeCol(0,c=>c with{Identity=c.Identity! with{Mode=OrdinaryIdentityMode.SqlServer}}),"PG identity excludes SQL mode");
                check(OrdinaryTableContract.Validate(ChangeCol(0,c=>c with{Type=OrdinaryIntegerType.SmallInt,Identity=c.Identity! with{Increment=long.MinValue,Cache=long.MaxValue}})).Columns[0].Identity!.Increment==long.MinValue,
                    "PG sequence increment/cache are signed bigint metadata, native proof remains separate");
                check(OrdinaryTableContract.Digest(ChangeCol(0,c=>c with{Identity=c.Identity! with{Mode=OrdinaryIdentityMode.PostgreSqlByDefault}}))!=digest,
                    "PG ALWAYS and BY DEFAULT distinct");
                check(OrdinaryTableContract.Digest(ChangeCol(0,c=>c with{Identity=c.Identity! with{Cycle=false}}))!=digest,"PG CYCLE bound to digest");
                check(OrdinaryTableContract.Digest(ChangeCol(0,c=>c with{Identity=c.Identity! with{Cache=5}}))!=digest,"PG cache bound to digest");
                Block("ordinary_table_column",ChangeCol(1,c=>c with{Key=Col(new string('é',32))}),"PG identifier UTF8 byte limit");
                Block("ordinary_table_index",a with{Indexes=[new(Ix("owned_seq"),[value.Id])]},"PG identity-sequence index collision");
                Block("ordinary_table_index",a with{Keys=[pk with{BackingIndex=null}],Indexes=[new(Ix("pk_t"),[value.Id])]},"PG implicit backing namespace held");
            }
        }
    }
}
