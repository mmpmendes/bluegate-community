using System.Collections.Immutable;
using System.Data;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;
using static DbCompare.SqlServer.SqlServerIntegerDefaultContract;

namespace DbCompare.SqlServer;

// Closed native review and boundary checks. No public Apply registration and
// no method that dispatches DDL. The separately labelled test driver consumes
// the exact typed commands; a real product admission requires native receipts.
internal static class SqlServerIntegerDefaultNative
{
    internal static bool NativeGatePassed=>false;
    internal sealed record Candidate(Proposal Proposal,bool Replacement,Literal? OldLiteral,ImmutableArray<string> Commands)
    {
        internal bool CanApply=>false;
        internal bool Append=>Proposal.Operation!=Operation.ExistingColumn;
        internal bool ExistingRowsEffect=>Proposal.RequiresExistingRowsConfirmation;
        internal string Sql=>string.Join("\n",Commands);
    }
    internal sealed record NativeColumn(int Ordinal,int SystemType,int UserType,int Length,int Precision,int Scale,bool Nullable);
    internal sealed record Shape(int TableId,int SchemaId,string TableCreated,int HighWater,NativeColumn BaseColumn,NativeColumn? Column,
        int? DefaultId,string? DefaultCreated,string? Definition);
    internal sealed record Observation(CatalogSnapshot Catalog,DropObservation Physical,SqlServerWideningStatistics.Observation Stats,
        Shape Shape,string SecuritySha256,string CountersSha256,ImmutableArray<Row> Rows);
    internal sealed record Review(Candidate Candidate,Observation Source,Observation Target,string ReviewSha256,string? EffectSha256)
    { internal bool CanApply=>false; }
    internal sealed record Witness(Review Review,SqlConnection Connection,SqlTransaction Transaction,Observation Before);
    private static readonly StringComparer Ordinal=StringComparer.Ordinal;
    private static string Q(string x)=>"["+x.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static string? S(JsonNode? n,string key)=>n?[key]?.GetValue<string>();
    private static CatalogObject? One(CatalogSnapshot snap,ObjectKey key)=>snap.Objects.SingleOrDefault(o=>o.Key==key);
    private static void Need(bool ok,string code){if(!ok)throw new PlanBlockedException(code,"Exact closed integer DEFAULT native evidence not established.");}

    // Replacement is a distinct future-only operation. Normalize ONLY the
    // observed old named default in a temporary structural comparison to
    // reuse the existing-column ADD predicate; no normalized snapshot is
    // used as a physical observation or actual reviewed fingerprint.
    internal static Candidate? Describe(CatalogSnapshot source,CatalogSnapshot target,ObjectKey column,ObjectKey constraint,Operation op,bool replace=false)
    {
        try
        {
            if(!replace)return Analyze(source,target,column,constraint,op) is {} ordinary?new(ordinary,false,null,[ordinary.Sql]):null;
            if(op!=Operation.ExistingColumn||column.Parent is null)return null;
            var table=new ObjectKey(ObjectKind.Table,column.Schema,column.Parent);
            var a=One(source,constraint);var old=One(target,constraint);var tc=One(target,column);var tt=One(target,table);
            if(a is not {Supported:true}||old is not {Supported:true}||tc is not {Supported:true}||tt is not {Supported:true}||
                !old.Dependencies.SequenceEqual([table.Id])||!tc.Dependencies.SequenceEqual([table.Id])||
                JsonNode.Parse(old.Definition) is not JsonObject od||JsonNode.Parse(a.Definition) is not JsonObject nd||
                JsonNode.Parse(tc.Definition) is not JsonObject col||JsonNode.Parse(tt.Definition) is not JsonObject root||
                root["columns"] is not JsonArray{Count:1} cols||root["children"] is not JsonArray{Count:1} children||
                !JsonNode.DeepEquals(cols[0],col)||!JsonNode.DeepEquals(children[0],od)||
                S(od,"type_desc")!="DEFAULT_CONSTRAINT"||S(od,"name")!=constraint.Name||S(od,"constraintColumn")!=column.Name||
                S(od,"definition") is not {} oldText||S(col,"defaultDefinition")!=oldText||S(nd,"definition") is not {} newText||
                S(col,"typeName") is not ("int" or "bigint")||Parse(oldText,S(col,"typeName")=="int"?OrdinaryIntegerType.Int:OrdinaryIntegerType.BigInt) is not {} oldLiteral||
                target.Objects.Any(o=>o.Key!=table&&o.Key!=column&&o.Key!=constraint&&o.Dependencies.Any(d=>d==table.Id||d==column.Id||d==constraint.Id)))return null;
            od["definition"]=newText;if(!JsonNode.DeepEquals(od,nd))return null;
            col["defaultDefinition"]=null;cols[0]!["defaultDefinition"]=null;root["children"]=null;
            var normalized=CatalogSnapshot.Create(Engine.SqlServer,target.Objects.Where(o=>o.Key!=constraint)
                .Select(o=>o.Key==column?o with{Definition=col.ToJsonString()}:o.Key==table?o with{Definition=root.ToJsonString()}:o),target.CoverageLimits);
            if(Analyze(source,normalized,column,constraint,Operation.ExistingColumn) is not {} p||
                p.Literal.Type!=oldLiteral.Type||p.Literal.Value==oldLiteral.Value)return null;
            return new(p,true,oldLiteral,["ALTER TABLE "+Q(table.Schema)+"."+Q(table.Name)+" DROP CONSTRAINT "+Q(constraint.Name)+";",p.Sql]);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException){return null;}
    }

    private static bool Column(NativeColumn? c,int ordinal,OrdinaryIntegerType type,bool nullable)=>c is not null&&c.Ordinal==ordinal&&
        c.UserType==c.SystemType&&c.SystemType==(type==OrdinaryIntegerType.Int?56:127)&&
        c.Length==(type==OrdinaryIntegerType.Int?4:8)&&c.Precision==(type==OrdinaryIntegerType.Int?10:19)&&c.Scale==0&&c.Nullable==nullable;
    private static bool ShapeMatches(Candidate c,Shape s,bool sourceOrAfter)
    {
        var p=c.Proposal;var hasColumn=!c.Append||sourceOrAfter;var hasDefault=sourceOrAfter||c.Replacement;
        if(s.TableId<=0||s.SchemaId<=0||string.IsNullOrWhiteSpace(s.TableCreated)||
            s.HighWater!=(c.Append&&hasColumn?2:1)||
            !Column(s.BaseColumn,1,c.Append?OrdinaryIntegerType.BigInt:p.Literal.Type,c.Append?false:p.Nullable))return false;
        if(hasColumn?!Column(s.Column,c.Append?2:1,p.Literal.Type,p.Nullable):s.Column is not null)return false;
        if(hasDefault)
        {
            var literal=sourceOrAfter?p.Literal:c.OldLiteral;
            return literal is not null&&s.DefaultId is >0&&!string.IsNullOrWhiteSpace(s.DefaultCreated)&&
                s.Definition is {} def&&ModelJson.Hash(def)==literal.ObservedDefinitionSha256&&
                Parse(def,literal.Type)?.Value==literal.Value;
        }
        return s.DefaultId is null&&s.DefaultCreated is null&&s.Definition is null;
    }

    // Read physical identity, full logical catalogue, native scalar/dependency
    // association, complete empty stats and native security/counter inventory
    // in the same caller transaction. No permissions granted by this reader.
    internal static async Task<Observation?> Read(SqlConnection db,SqlTransaction tx,Candidate c,bool sourceOrAfter,bool locked,CancellationToken token)
    {
        if(tx.Connection!=db||locked&&tx.IsolationLevel!=IsolationLevel.Serializable)return null;
        var p=c.Proposal;var table=p.Table;var qualified=Q(table.Schema)+"."+Q(table.Name);
        var observed=await SqlServerAdapter.ObserveCatalogInTransaction(db,tx,token);
        if(observed.Drop.Identity is null||!observed.Drop.DdlSafe||!observed.Drop.Objects.TryGetValue(table.Id,out var physical)||physical.Type!="U"||
            physical.ObjectId<=0||physical.SchemaId<=0||string.IsNullOrWhiteSpace(physical.Modified))return null;
        var stats=await SqlServerWideningStatistics.Read(db,tx,table,token);
        if(!SqlServerWideningStatistics.Empty(stats,table)||stats!.ObjectId!=physical.ObjectId)return null;
        var hasColumn=!c.Append||sourceOrAfter;var hasDefault=sourceOrAfter||c.Replacement;
        Shape shape;
        await using(var q=db.CreateCommand())
        {
            q.Transaction=tx;q.CommandTimeout=45;
            q.CommandText="""
SELECT t.object_id,s.schema_id,CONVERT(nvarchar(30),t.create_date,126),CONVERT(int,t.max_column_id_used),
 seed.column_id,CONVERT(int,seed.system_type_id),seed.user_type_id,CONVERT(int,seed.max_length),CONVERT(int,seed.precision),CONVERT(int,seed.scale),seed.is_nullable,
 n.column_id,CONVERT(int,n.system_type_id),n.user_type_id,CONVERT(int,n.max_length),CONVERT(int,n.precision),CONVERT(int,n.scale),n.is_nullable,
 d.object_id,CONVERT(nvarchar(30),d.create_date,126),d.definition
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id
JOIN sys.columns seed ON seed.object_id=t.object_id AND CONVERT(varbinary(512),seed.name)=CONVERT(varbinary(512),@base)
LEFT JOIN sys.columns n ON n.object_id=t.object_id AND CONVERT(varbinary(512),n.name)=CONVERT(varbinary(512),@column)
LEFT JOIN sys.default_constraints d ON d.object_id=n.default_object_id AND d.parent_object_id=t.object_id AND d.parent_column_id=n.column_id
WHERE CONVERT(int,SERVERPROPERTY('ProductMajorVersion'))=16
 AND HAS_PERMS_BY_NAME('sys.sql_expression_dependencies','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.synonyms','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.security_predicates','OBJECT','SELECT')=1
 AND CONVERT(varbinary(512),s.name)=CONVERT(varbinary(512),@schema) AND CONVERT(varbinary(512),t.name)=CONVERT(varbinary(512),@table)
 AND USER_NAME(s.principal_id)=N'dbo' AND t.principal_id IS NULL AND seed.column_id=1
 AND (@append=0 OR seed.default_object_id=0)
 AND (SELECT COUNT(*) FROM sys.columns WHERE object_id=t.object_id)=CASE WHEN @append=1 AND @columnPresent=1 THEN 2 ELSE 1 END
 AND (SELECT COUNT(*) FROM sys.objects WHERE parent_object_id=t.object_id)=CASE WHEN @defaultPresent=1 THEN 1 ELSE 0 END
 AND ((@columnPresent=1 AND n.column_id=CASE WHEN @append=1 THEN 2 ELSE 1 END) OR (@columnPresent=0 AND n.column_id IS NULL))
 AND ((@defaultPresent=1 AND d.is_system_named=0 AND CONVERT(varbinary(512),d.name)=CONVERT(varbinary(512),@constraint))
   OR (@defaultPresent=0 AND d.object_id IS NULL AND (n.default_object_id IS NULL OR n.default_object_id=0)
       AND NOT EXISTS(SELECT 1 FROM sys.objects o WHERE o.schema_id=s.schema_id AND o.name=@constraint)))
 AND NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=t.object_id AND index_id>0)
 AND NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=t.object_id OR referenced_object_id=t.object_id)
 AND NOT EXISTS(SELECT 1 FROM sys.security_predicates WHERE target_object_id=t.object_id)
 AND NOT EXISTS(SELECT 1 FROM sys.sql_expression_dependencies x WHERE x.referencing_id IN(t.object_id,ISNULL(d.object_id,-1)) OR x.referenced_id IN(t.object_id,ISNULL(d.object_id,-1)) OR (x.referenced_id IS NULL AND (x.referenced_entity_name IS NULL OR x.referenced_entity_name IN(t.name,@constraint))))
 AND NOT EXISTS(SELECT 1 FROM sys.synonyms)
 AND NOT EXISTS(SELECT 1 FROM sys.objects WHERE is_ms_shipped=0 AND type IN('V','P','PC','FN','IF','TF','FS','FT','TR','TA'))
 AND NOT EXISTS(SELECT 1 FROM sys.database_permissions x WHERE (x.class=1 AND x.major_id IN(t.object_id,ISNULL(d.object_id,-1))) OR(x.class=3 AND x.major_id=s.schema_id))
 AND NOT EXISTS(SELECT 1 FROM sys.extended_properties e WHERE (e.class=1 AND e.major_id IN(t.object_id,ISNULL(d.object_id,-1))) OR(e.class=3 AND e.major_id=s.schema_id) OR(e.class=7 AND e.major_id=t.object_id));
""";
            foreach(var (key,value) in new[]{("@schema",table.Schema),("@table",table.Name),("@base",(p.Seed??p.Column).Name),("@column",p.Column.Name),("@constraint",p.Constraint.Name)})
                q.Parameters.Add(new SqlParameter(key,SqlDbType.NVarChar,128){Value=value});
            foreach(var (key,value) in new[]{("@append",c.Append),("@columnPresent",hasColumn),("@defaultPresent",hasDefault)})
                q.Parameters.Add(new SqlParameter(key,SqlDbType.Bit){Value=value});
            await using var r=await q.ExecuteReaderAsync(token);
            if(!await r.ReadAsync(token))return null;
            NativeColumn ReadColumn(int at)=>new(r.GetInt32(at),r.GetInt32(at+1),r.GetInt32(at+2),r.GetInt32(at+3),r.GetInt32(at+4),r.GetInt32(at+5),r.GetBoolean(at+6));
            shape=new(r.GetInt32(0),r.GetInt32(1),r.GetString(2),r.GetInt32(3),ReadColumn(4),r.IsDBNull(11)?null:ReadColumn(11),
                r.IsDBNull(18)?null:r.GetInt32(18),r.IsDBNull(19)?null:r.GetString(19),r.IsDBNull(20)?null:r.GetString(20));
            if(await r.ReadAsync(token))return null;
        }
        if(shape.TableId!=physical.ObjectId||shape.SchemaId!=physical.SchemaId||!ShapeMatches(c,shape,sourceOrAfter))return null;
        // The existing permission observer requires visible complete known
        // native assignments. The additional native security hash preserves
        // actual principal IDs, role memberships and permission rows.
        _=await SqlServerAdapter.ObserveNullabilityPermissions(db,tx,observed.Snapshot,token);
        string[] state;
        await using(var q=db.CreateCommand())
        {
            q.Transaction=tx;q.CommandTimeout=30;q.CommandText="""
SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,permission_name,state
FROM sys.database_permissions ORDER BY class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT principal_id,name,type,default_schema_name,CONVERT(varchar(256),sid,2) AS sid,owning_principal_id,authentication_type,is_fixed_role
FROM sys.database_principals ORDER BY principal_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT role_principal_id,member_principal_id FROM sys.database_role_members ORDER BY role_principal_id,member_principal_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT object_id,column_id,CONVERT(varchar(100),last_value) AS last_value FROM sys.identity_columns ORDER BY object_id,column_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT object_id,CONVERT(varchar(100),current_value) AS current_value,CONVERT(varchar(100),last_used_value) AS last_used_value,is_exhausted
FROM sys.sequences ORDER BY object_id FOR JSON PATH,INCLUDE_NULL_VALUES;
""";
            await using var r=await q.ExecuteReaderAsync(token);var parts=new List<string>();
            do{var text=new StringBuilder();while(await r.ReadAsync(token))text.Append(r.GetString(0));parts.Add(text.Length==0?"[]":text.ToString());}while(await r.NextResultAsync(token));
            if(parts.Count!=5||parts.Any(x=>JsonNode.Parse(x) is not JsonArray))return null;
            state=parts.ToArray();
        }
        var rows=ImmutableArray.CreateBuilder<Row>();
        await using(var q=db.CreateCommand())
        {
            q.Transaction=tx;q.CommandTimeout=30;
            q.CommandText="SELECT TOP (10001) "+Q((p.Seed??p.Column).Name)+(c.Append&&hasColumn?","+Q(p.Column.Name):"")+
                " FROM "+qualified+(locked?" WITH (TABLOCKX,HOLDLOCK)":"")+";";
            await using var r=await q.ExecuteReaderAsync(token);
            var baseType=c.Append?OrdinaryIntegerType.BigInt:p.Literal.Type;
            static Type Clr(OrdinaryIntegerType t)=>t==OrdinaryIntegerType.Int?typeof(int):typeof(long);
            static long? Value(SqlDataReader r,int at,OrdinaryIntegerType t)=>r.IsDBNull(at)?null:t==OrdinaryIntegerType.Int?r.GetInt32(at):r.GetInt64(at);
            if(r.GetFieldType(0)!=Clr(baseType)||c.Append&&hasColumn&&r.GetFieldType(1)!=Clr(p.Literal.Type))return null;
            while(await r.ReadAsync(token))
            {
                if(rows.Count==10000)return null;
                var old=Value(r,0,baseType);var next=c.Append&&hasColumn?Value(r,1,p.Literal.Type):null;
                if((c.Append||!p.Nullable)&&old is null||c.Append&&hasColumn&&!p.Nullable&&next is null)return null;
                rows.Add(new(old,next));
            }
        }
        return new(observed.Snapshot,observed.Drop,stats,shape,ModelJson.Hash(ModelJson.Serialize(state.Take(3))),
            ModelJson.Hash(ModelJson.Serialize(state.Skip(3))),Canonical(rows.ToImmutable()));
    }

    private static ImmutableArray<Row> Canonical(ImmutableArray<Row> rows)=>rows.OrderBy(r=>r.Old).ThenBy(r=>r.New).ToImmutableArray();
    private static bool SameRows(ImmutableArray<Row> x,ImmutableArray<Row> y)=>!x.IsDefault&&!y.IsDefault&&x.Length<=10000&&x.SequenceEqual(y);
    internal static bool SameBefore(Observation a,Observation? b,ObjectKey table)=>b is not null&&a.Catalog.Fingerprint==b.Catalog.Fingerprint&&a.Shape==b.Shape&&
        SqlServerDropExport.SameObservation(a.Physical,b.Physical)&&SqlServerWideningStatistics.SameEmptyTable(a.Stats,b.Stats,table)&&
        a.SecuritySha256==b.SecuritySha256&&a.CountersSha256==b.CountersSha256&&SameRows(a.Rows,b.Rows);
    internal static bool After(Review r,Observation? writer)
    {
        var c=r.Candidate;var p=c.Proposal;var before=r.Target;
        if(writer is null||writer.Catalog.Fingerprint!=p.ExpectedTarget.Fingerprint||writer.Physical.Identity!=before.Physical.Identity||
            !writer.Physical.DdlSafe||writer.Physical.Objects.Count!=before.Physical.Objects.Count||
            writer.SecuritySha256!=before.SecuritySha256||writer.CountersSha256!=before.CountersSha256||
            !SqlServerWideningStatistics.SameEmptyTable(before.Stats,writer.Stats,p.Table)||!ShapeMatches(c,writer.Shape,true)||
            writer.Shape.TableId!=before.Shape.TableId||writer.Shape.SchemaId!=before.Shape.SchemaId||writer.Shape.TableCreated!=before.Shape.TableCreated||
            writer.Shape.BaseColumn!=before.Shape.BaseColumn||c.Replacement&&writer.Shape.DefaultId==before.Shape.DefaultId||
            !HistoricalRowsMatch(p,before.Rows,writer.Rows))return false;
        return before.Physical.Objects.All(x=>writer.Physical.Objects.TryGetValue(x.Key,out var actual)&&
            (x.Key==p.Table.Id?!string.IsNullOrWhiteSpace(actual.Modified)&&actual==x.Value with{Modified=actual.Modified}:actual==x.Value));
    }
    private static string Digest(Observation o)=>ModelJson.Hash(ModelJson.Serialize(new{o.Catalog.Fingerprint,o.Physical.Identity,o.Physical.DdlSafe,
        Objects=o.Physical.Objects.OrderBy(x=>x.Key,Ordinal).Select(x=>x.Value),o.Stats,o.Shape,o.SecuritySha256,o.CountersSha256,o.Rows}));
    internal static Review? Bind(ComparisonReport report,SelectionRequest request,Candidate candidate,Observation? source,Observation? target)
    {
        try
        {
            Planning.ValidateFingerprints(report,request);
            var p=candidate.Proposal;
            if(report.Engine!=Engine.SqlServer||report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
                request.SourceEndpoint!=report.SourceEndpoint||request.TargetEndpoint!=report.TargetEndpoint||request.AllowDestructive||
                !request.ObjectIds.SequenceEqual([candidate.Append?p.Column.Id:p.Constraint.Id])||source is null||target is null||
                source.Catalog.Fingerprint!=report.SourceFingerprint||target.Catalog.Fingerprint!=report.TargetFingerprint||
                !SqlServerDropExport.Distinct(source.Physical.Identity,target.Physical.Identity)||!source.Physical.DdlSafe||!target.Physical.DdlSafe||
                source.Physical.Identity!.Database!=report.SourceEndpoint.Database||target.Physical.Identity!.Database!=report.TargetEndpoint.Database||
                !ShapeMatches(candidate,source.Shape,true)||!ShapeMatches(candidate,target.Shape,false)||
                !SqlServerWideningStatistics.Empty(source.Stats,p.Table)||!SqlServerWideningStatistics.Empty(target.Stats,p.Table)||
                source.Stats.ObjectId!=source.Shape.TableId||target.Stats.ObjectId!=target.Shape.TableId||
                !source.Physical.Objects.TryGetValue(p.Table.Id,out var a)||!target.Physical.Objects.TryGetValue(p.Table.Id,out var b)||
                a.ObjectId!=source.Shape.TableId||b.ObjectId!=target.Shape.TableId||a.SchemaId!=source.Shape.SchemaId||b.SchemaId!=target.Shape.SchemaId||
                source.Rows.IsDefault||target.Rows.IsDefault||source.Rows.Length>10000||target.Rows.Length>10000)return null;
            var fresh=Describe(report.Source,report.Target,p.Column,p.Constraint,p.Operation,candidate.Replacement);
            if(fresh is null||ModelJson.Serialize(fresh)!=ModelJson.Serialize(candidate))return null;
            var d=report.Differences.SingleOrDefault(x=>x.Id==request.ObjectIds[0]);
            if(d is null||d.Key!=(candidate.Append?p.Column:p.Constraint)||d.Action!=(candidate.Replacement?ChangeAction.Change:ChangeAction.Add)||
                !d.Dependencies.IsEmpty||d.Risks.IsDefault||d.Risks.Contains(Risk.PossibleDataLoss))return null;
            var effect=candidate.ExistingRowsEffect?ModelJson.Hash(ModelJson.Serialize(new{
                Scope="required_default_historical_literal_v1",p.Table,p.Column,p.Literal,Rows=target.Rows.Length,Before=Digest(target)})):null;
            var digest=ModelJson.Hash(ModelJson.Serialize(new{Scope="closed_sql_integer_default_native_v1",report.SourceEndpoint,report.TargetEndpoint,
                request.ObjectIds,request.IncludeDependencies,request.AllowDestructive,Candidate=candidate,Source=Digest(source),Target=Digest(target),Effect=effect}));
            return new(candidate,source,target,digest,effect);
        }
        catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException){return null;}
    }
    internal static bool Consent(Review r,string? effect,bool confirmed)=>r.Candidate.ExistingRowsEffect?
        confirmed&&effect is not null&&effect==r.EffectSha256:effect is null&&!confirmed;

    internal static async Task CheckWriter(Review r,SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        Need(tx.Connection==db&&tx.IsolationLevel==IsolationLevel.Serializable,"integer_default_writer_transaction");
        await using var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=10;
        q.CommandText="SELECT CASE WHEN ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")=1 AND XACT_STATE()=1 AND IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND SUSER_SID()=SUSER_SID(ORIGINAL_LOGIN()) AND OBJECT_ID(@table,'U')=@id AND HAS_PERMS_BY_NAME(@table,'OBJECT','ALTER')=1 AND HAS_PERMS_BY_NAME(@table,'OBJECT','SELECT')=1"+
            (r.Candidate.ExistingRowsEffect?" AND HAS_PERMS_BY_NAME(@table,'OBJECT','UPDATE')=1":"")+" THEN 1 ELSE 0 END;";
        q.Parameters.Add("@table",SqlDbType.NVarChar,517).Value=Q(r.Candidate.Proposal.Table.Schema)+"."+Q(r.Candidate.Proposal.Table.Name);
        q.Parameters.Add("@id",SqlDbType.Int).Value=r.Target.Shape.TableId;
        Need(await q.ExecuteScalarAsync(token) is 1,"integer_default_writer_permission");
    }
    internal static async Task<Witness> VerifyBefore(Review r,SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction tx,
        string? effect,bool confirmed,CancellationToken token)
    {
        Need(!ReferenceEquals(source,writer)&&sourceTx.Connection==source&&Consent(r,effect,confirmed),"integer_default_consent_or_identity");
        await CheckWriter(r,writer,tx,token);
        var a=await Read(source,sourceTx,r.Candidate,true,false,token);
        var b=await Read(writer,tx,r.Candidate,false,true,token);
        Need(SameBefore(r.Source,a,r.Candidate.Proposal.Table)&&SameBefore(r.Target,b,r.Candidate.Proposal.Table),"integer_default_stale_or_rows");
        await CheckWriter(r,writer,tx,token);
        var fresh=await Read(writer,tx,r.Candidate,false,true,token);
        Need(SameBefore(r.Target,fresh,r.Candidate.Proposal.Table),"integer_default_locked_witness_changed");
        return new(r,writer,tx,fresh!);
    }
    internal static async Task VerifyAfter(Review r,Witness w,SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction tx,CancellationToken token)
    {
        Need(w.Review.ReviewSha256==r.ReviewSha256&&ReferenceEquals(w.Connection,writer)&&ReferenceEquals(w.Transaction,tx)&&
            !ReferenceEquals(source,writer)&&sourceTx.Connection==source&&SameBefore(r.Target,w.Before,r.Candidate.Proposal.Table),"integer_default_witness_binding");
        await CheckWriter(r,writer,tx,token);
        var a=await Read(source,sourceTx,r.Candidate,true,false,token);
        var b=await Read(writer,tx,r.Candidate,true,true,token);
        Need(SameBefore(r.Source,a,r.Candidate.Proposal.Table)&&After(r,b),"integer_default_postcondition");
        // Re-observe after the bounded scan; never accept newly created stats.
        var after=await Read(writer,tx,r.Candidate,true,true,token);
        Need(After(r,after)&&SameBefore(b!,after,r.Candidate.Proposal.Table),"integer_default_postscan");
    }
}
