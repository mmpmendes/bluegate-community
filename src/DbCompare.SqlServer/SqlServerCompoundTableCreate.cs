using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DbCompare.SqlServer;

// Separate reviewed transaction contract for one new existing-dbo heap:
// one ordinary integral IDENTITY and one int NOT NULL value column,
// named compatible integer DEFAULT and named simple CHECK >= integer. No prior
// one-feature writer or eligibility policy is changed.
internal static class SqlServerCompoundTableCreate
{
    // The fixed and two nonfixed ordinary native references passed rollback,
    // fresh review, commit and independent catalog observation. The bounded
    // parameter candidate still needs normal Web qualification; the gate alone
    // supplies no executable plan.
    internal static bool NativeGatePassed=>true;
    // New integral/signed configuration candidates are independently gated.
    // Legacy positive bounded int admission remains exactly as qualified.
    internal static bool ExtendedIdentityGatePassed=>true;
    internal static bool IsAdmitted(Scope scope)=>scope.Parameters.Valid?NativeGatePassed:
        ExtendedIdentityGatePassed&&scope.Parameters.ExtendedValid;
    internal const string ApplicationGranularity="Independent reviewed SQL Server compound IDENTITY DEFAULT CHECK table creation";
    private static readonly ConditionalWeakTable<ExportPlan,Review> QualifiedPlans=new();
    internal static bool IsScope(ExportPlan plan)=>For(plan) is not null||plan.Changes.Any(c=>c.SelectionGranularity==ApplicationGranularity);
    internal static async Task<ExportPlan> Qualify(ExportPlan plan,string source,string target,CancellationToken token)
    {
        if(For(plan) is not { } scope||!IsAdmitted(scope))return plan;
        try
        {
            var review=await CaptureReview(scope,source,target,token);
            if(review is null||!MatchesFreshPlan(review,plan))return plan;
            var warnings=plan.Warnings.Where(w=>!w.StartsWith("Manual extended table creation is atomic:",StringComparison.Ordinal)&&
                !w.StartsWith("Recheck SQL, backup and exclusive maintenance window.",StringComparison.Ordinal)).Append(
                FormattableString.Invariant($"Reviewed exact ordinary SQL Server 2022 two-column {scope.Parameters.Type} IDENTITY({scope.Parameters.Seed},{scope.Parameters.Increment}), named literal DEFAULT {scope.Parameters.Default}, and named CHECK >= {scope.Parameters.Minimum} creation only. New table is empty and the live source allocator is not copied.")).Append(
                "Requires a separate already-authorized ordinary writer, exact native identity/catalog, no schema or selected object ACL, DDL trigger checks, verified backup and exclusive maintenance. No grants copied.").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToImmutableArray();
            var qualified=plan with{Warnings=warnings,Changes=[plan.Changes.Single() with{SelectionGranularity=ApplicationGranularity}]};
            var bound=review with{Scope=scope with{Plan=qualified}};
            QualifiedPlans.Add(qualified,bound);return qualified;
        }
        catch(SqlException){return plan;}catch(PlanBlockedException){return plan;}catch(InvalidOperationException){return plan;}
    }
    internal static SqlServerCompoundTableExecution? Prepare(ExportPlan plan,ComparisonReport report)
    {
        if(!QualifiedPlans.TryGetValue(plan,out var review)||!IsAdmitted(review.Scope)||!ReferenceEquals(review.Scope.Plan,plan)||
            plan.Engine!=Engine.SqlServer||report.Engine!=Engine.SqlServer||plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||
            plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||plan.DestructiveAllowed||
            plan.Changes is not [var c]||c.Key!=review.Scope.Table||c.Action!=ChangeAction.Add||c.SelectionGranularity!=ApplicationGranularity||
            c.Id!=review.Scope.Table.Id||plan.Requested is not [var requested]||plan.Included is not [var included]||requested!=c.Id||included!=c.Id||!plan.AddedDependencies.IsEmpty||
            !MatchesFreshPlan(review,plan)||!SameReview(review,review.Source,review.Before))return null;
        return new(review);
    }
    internal static bool QualifiedMatches(Review review,ExportPlan plan)=>IsAdmitted(review.Scope)&&QualifiedPlans.TryGetValue(plan,out var fresh)&&
        MatchesFreshPlan(review,plan)&&Digest(review)==Digest(fresh);
    internal sealed record Scope(ExportPlan Plan,ObjectKey Table,ObjectKey Identity,ObjectKey Value,ObjectKey Default,ObjectKey Check,
        ParameterValues Parameters,string DefaultDefinition,string Predicate,bool UsesCollation,string Collation,string Body,
        CatalogSnapshot Source,CatalogSnapshot Before,CatalogSnapshot After,ImmutableArray<CatalogObject> Expected,
        DropObservation SourcePhysical,DropObservation BeforePhysical,string? ExtendedSpecSha256=null);
    private static readonly ConditionalWeakTable<ExportPlan,Scope> Drafts=new();
    internal static Scope? For(ExportPlan plan)=>Drafts.TryGetValue(plan,out var scope)?scope:null;
    internal static void Remember(ExportPlan plan,ComparisonReport report,DropObservation? source,DropObservation? target)
    {
        if(Bind(plan,report,source,target) is { } scope)Drafts.Add(plan,scope);
    }
    private static string? S(JsonNode? n,string k)=>n?[k]?.GetValue<string>();
    private static bool Flag(JsonNode? n,string k,bool value)=>n?[k] is JsonValue j&&j.TryGetValue<bool>(out var v)&&v==value;
    private static bool Int(JsonNode? n,string k,int value)=>n?[k] is JsonValue j&&j.TryGetValue<int>(out var v)&&v==value;
    private static bool Null(JsonObject n,string k)=>n.ContainsKey(k)&&n[k] is null;
    private static bool OrdinaryInt(JsonObject n,int ordinal)=>S(n,"typeName")=="int"&&S(n,"typeSchema")=="sys"&&
        Int(n,"ordinal",ordinal)&&Int(n,"max_length",4)&&Int(n,"precision",10)&&Int(n,"scale",0)&&Flag(n,"is_nullable",false)&&Null(n,"collation_name");
    // Valid is the legacy admitted positive bounded-int contract. ExtendedValid
    // expands identity configuration only (the value DEFAULT/CHECK stays the
    // earlier conservative integer domain); it is not public admission.
    internal sealed record ParameterValues(long Seed,long Increment,int Default,int Minimum,string Type="int")
    {
        internal SqlServerCompoundIdentity Identity=>new(Type,Seed,Increment);
        internal bool ValueValid=>Default is >=-1_000_000 and <=1_000_000&&Minimum is >=-1_000_000 and <=1_000_000&&Default>=Minimum;
        internal bool Valid=>Identity.Legacy&&ValueValid;
        internal bool ExtendedValid=>Identity.Valid&&ValueValid;
    }
    private static OrdinaryTableSpec? TypedSpec(ObjectKey table,ObjectKey id,ObjectKey value,ObjectKey df,ObjectKey ck,ParameterValues p)
    {
        var type=p.Type switch {"tinyint"=>OrdinaryIntegerType.TinyInt,"smallint"=>OrdinaryIntegerType.SmallInt,"int"=>OrdinaryIntegerType.Int,"bigint"=>OrdinaryIntegerType.BigInt,_=>(OrdinaryIntegerType?)null};
        if(type is null||!p.ExtendedValid)return null;
        return OrdinaryTableContract.Validate(new(Engine.SqlServer,table,
            [new(id,1,type.Value,false,new(OrdinaryIdentityMode.SqlServer,p.Seed,p.Increment)),
             new(value,2,OrdinaryIntegerType.Int,false,Default:new(df,p.Default))],
            [],[],[new(ck,value.Id,OrdinaryIntegerComparison.GreaterOrEqual,p.Minimum)]));
    }
    internal static bool MatchesExtendedSpec(Scope scope)
    {
        if(scope.Parameters.Valid)return scope.ExtendedSpecSha256 is null;
        try
        {
            return scope.Expected.Length==5&&TypedSpec(scope.Table,scope.Identity,scope.Value,scope.Default,scope.Check,scope.Parameters) is {} spec&&
                scope.ExtendedSpecSha256==OrdinaryTableContract.Digest(spec)&&
                OrdinaryTableContract.Members(spec).Where(m=>m.Kind!=OrdinarySchemaKind.Schema).Select(m=>m.Key.Id).ToHashSet(StringComparer.Ordinal)
                    .SetEquals(scope.Expected.Select(o=>o.Id));
        }
        catch(PlanBlockedException){return false;}
    }
    private static ScalarExpression Strip(ScalarExpression expression)
    {while(expression is ParenthesisExpression p)expression=p.Expression;return expression;}
    private static int? LiteralInteger(ScalarExpression expression)
    {
        var e=Strip(expression);var negative=false;
        if(e is UnaryExpression{UnaryExpressionType:UnaryExpressionType.Negative,Expression:IntegerLiteral operand}){e=operand;negative=true;}
        if(e is not IntegerLiteral i||!int.TryParse(i.Value,NumberStyles.None,CultureInfo.InvariantCulture,out var magnitude)||
            magnitude is <0 or >1_000_000||magnitude.ToString(CultureInfo.InvariantCulture)!=i.Value||negative&&magnitude==0)return null;
        return negative?-magnitude:magnitude;
    }
    private static int? CheckMinimum(BooleanExpression condition,string name)
    {
        while(condition is BooleanParenthesisExpression p)condition=p.Expression;
        return condition is BooleanComparisonExpression {ComparisonType:BooleanComparisonType.GreaterThanOrEqualTo} compare&&
            Strip(compare.FirstExpression) is ColumnReferenceExpression {ColumnType:ColumnType.Regular,MultiPartIdentifier.Identifiers:[var col]}&&col.Value==name?
            LiteralInteger(compare.SecondExpression):null;
    }
    private static ParameterValues? ParametersFromAst(string body,ObjectKey table,ObjectKey id,ObjectKey value,ObjectKey df,ObjectKey ck)
    {
        using var reader=new StringReader(body);
        var fragment=new TSql160Parser(true).Parse(reader,out var errors);
        if(errors.Count!=0||fragment is not TSqlScript{Batches:[var batch]}||
            batch.Statements is not [IfStatement,IfStatement,IfStatement,IfStatement,IfStatement,CreateTableStatement create]||
            create.SchemaObjectName.Identifiers is not [var schema,var name]||schema.Value!=table.Schema||name.Value!=table.Name||
            create.OnFileGroupOrPartitionScheme is not {Name.Value:"PRIMARY",PartitionSchemeColumns.Count:0}||
            create.Options.Count!=0||create.Definition.TableConstraints.Count!=0||
            create.Definition.ColumnDefinitions is not [var first,var next])return null;
        static bool Plain(ColumnDefinition column,ObjectKey key)=>column.ColumnIdentifier.Value==key.Name&&column.Index is null;
        if(!Plain(first,id)||!Plain(next,value)||next.DataType is not SqlDataTypeReference{SqlDataTypeOption:SqlDataTypeOption.Int,Parameters.Count:0}||
            SqlServerCompoundIdentity.FromAst(first) is not {} identity||
            first.DefaultConstraint is not null||first.Constraints is not [NullableConstraintDefinition{Nullable:false}]||
            next.IdentityOptions is not null||next.DefaultConstraint is not {ConstraintIdentifier.Value:var d,WithValues:false} def||d!=df.Name||
            LiteralInteger(def.Expression) is not int literal||next.Constraints.Count!=2||
            next.Constraints.OfType<NullableConstraintDefinition>().SingleOrDefault() is not {Nullable:false}||
            next.Constraints.OfType<CheckConstraintDefinition>().SingleOrDefault() is not {ConstraintIdentifier.Value:var c,NotForReplication:false} check||
            c!=ck.Name||CheckMinimum(check.CheckCondition,value.Name) is not int minimum)return null;
        var result=new ParameterValues(identity.Seed,identity.Increment,literal,minimum,identity.Type);return result.ExtendedValid?result:null;
    }
    // Reparse the raw catalog definitions separately, then require numerical
    // equality with the complete generated CREATE AST. The native observer
    // also requires exact original strings, not a normalized guess.
    private static bool CatalogParametersMatch(ParameterValues parameters,string defaultText,string predicate,string column)
    {
        var parser=new TSql160Parser(true);
        using var a=new StringReader(defaultText);using var b=new StringReader(predicate);
        var literal=parser.ParseExpression(a,out var ae);var check=parser.ParseBooleanExpression(b,out var be);
        return ae.Count==0&&be.Count==0&&literal is not null&&check is not null&&
            LiteralInteger(literal)==parameters.Default&&CheckMinimum(check,column)==parameters.Minimum;
    }
    internal static Scope? Bind(ExportPlan plan,ComparisonReport report,DropObservation? sourcePhysical,DropObservation? targetPhysical)
    {
        if(plan.Engine!=Engine.SqlServer||report.Engine!=Engine.SqlServer||plan.SourceEndpoint is null||plan.TargetEndpoint is null||
            plan.SourceEndpoint==plan.TargetEndpoint||plan.SourceEndpoint!=report.SourceEndpoint||plan.TargetEndpoint!=report.TargetEndpoint||
            plan.SourceFingerprint!=report.SourceFingerprint||plan.TargetFingerprint!=report.TargetFingerprint||plan.DestructiveAllowed||
            plan.Changes is not [var change]||change.Action!=ChangeAction.Add||change.Key is not {Kind:ObjectKind.Table,Schema:"dbo",Parent:null} table||
            change.Id!=table.Id||!change.Dependencies.IsEmpty||change.Risks.Contains(Risk.PossibleDataLoss)||
            plan.Requested is not [var requested]||plan.Included is not [var included]||requested!=table.Id||included!=table.Id||!plan.AddedDependencies.IsEmpty||
            sourcePhysical is not {DdlSafe:true,Identity:not null}||targetPhysical is not {DdlSafe:true,Identity:not null}||
            !SqlServerDropExport.Distinct(sourcePhysical.Identity,targetPhysical.Identity)||
            sourcePhysical.Identity.Database!=plan.SourceEndpoint.Database||targetPhysical.Identity.Database!=plan.TargetEndpoint.Database)return null;
        try
        {
            const string version="SQL Server catalog major version: 16";
            var marker=SqlServerSimpleIndexApply.UniqueTableEvidence(table);
            var a=report.Source;var b=report.Target;
            if(!new[]{a,b}.All(s=>s.CoverageLimits.Contains(version)&&s.CoverageLimits.Contains(SqlServerEmptySchemaApply.DboPrincipalEvidence))||
                !a.CoverageLimits.Contains(marker)||b.CoverageLimits.Contains(marker))return null;
            var ac=a.CoverageLimits.Single(s=>s.StartsWith(SqlServerExtendedTableExport.ContextPrefix,StringComparison.Ordinal));
            var bc=b.CoverageLimits.Single(s=>s.StartsWith(SqlServerExtendedTableExport.ContextPrefix,StringComparison.Ordinal));
            if(ac!=bc||JsonNode.Parse(ac[SqlServerExtendedTableExport.ContextPrefix.Length..]) is not JsonObject context||
               !Int(context,"compatibilityLevel",160)||!Int(context,"serverDefaultFillFactor",0)||S(context,"defaultTableFilegroup")!="PRIMARY"||
               S(context,"databaseCollation") is not {Length:>0} collation)return null;
            var schema=new ObjectKey(ObjectKind.Schema,"dbo","dbo");
            CatalogObject? Get(CatalogSnapshot snap,ObjectKey key)=>snap.Objects.SingleOrDefault(x=>x.Id==key.Id);
            var parent=Get(a,table);var schemaA=Get(a,schema);var schemaB=Get(b,schema);
            if(parent is not {Supported:true}||!parent.Dependencies.IsEmpty||schemaA is null||schemaB is null||schemaA.Definition!=schemaB.Definition||
                !SqlServerNullabilityExport.DboSchema(schemaA)||!SqlServerNullabilityExport.DboSchema(schemaB)||Get(b,table) is not null||
                b.Objects.Any(o=>o.Key.Schema.Equals("dbo",StringComparison.OrdinalIgnoreCase)&&string.Equals(o.Key.Parent,table.Name,StringComparison.OrdinalIgnoreCase)))return null;
            if(JsonNode.Parse(parent.Definition) is not JsonObject root||root["columns"] is not JsonArray{Count:2} columns||
                columns[0] is not JsonObject id||columns[1] is not JsonObject v||SqlServerCompoundIdentity.FromCatalog(id) is not {} catalogIdentity||!OrdinaryInt(v,2)||
                !Null(id,"defaultDefinition")||!Flag(v,"is_identity",false)||
                S(id,"name") is not {Length:>0} idName||S(v,"name") is not {Length:>0} vName||idName.Equals(vName,StringComparison.OrdinalIgnoreCase)||
                S(v,"defaultDefinition") is not {Length:>0} defaultText||root["children"] is not JsonArray{Count:2} children||
                !root.ContainsKey("indexes")||root["indexes"] is not(null or JsonArray{Count:0}))return null;
            var df=children.OfType<JsonObject>().SingleOrDefault(c=>S(c,"type_desc")=="DEFAULT_CONSTRAINT");
            var ck=children.OfType<JsonObject>().SingleOrDefault(c=>S(c,"type_desc")=="CHECK_CONSTRAINT");
            if(df is null||ck is null||S(df,"name") is not {Length:>0} dfName||S(ck,"name") is not {Length:>0} ckName||
                S(df,"constraintColumn")!=vName||S(df,"definition")!=defaultText||S(ck,"constraintColumn")!=vName||
                !Flag(ck,"check_disabled",false)||!Flag(ck,"check_not_trusted",false)||!Flag(ck,"check_not_for_replication",false)||
                ck["check_uses_database_collation"] is not JsonValue coll||!coll.TryGetValue<bool>(out var usesCollation)||
                S(ck,"definition") is not {Length:>0} predicate)return null;
            var ik=new ObjectKey(ObjectKind.Column,"dbo",idName,table.Name);
            var vk=new ObjectKey(ObjectKind.Column,"dbo",vName,table.Name);
            var dk=new ObjectKey(ObjectKind.Constraint,"dbo",dfName,table.Name);
            var ckKey=new ObjectKey(ObjectKind.Constraint,"dbo",ckName,table.Name);
            var expected=ImmutableArray.CreateBuilder<CatalogObject>();expected.Add(parent);
            foreach(var (key,json) in new[]{(ik,id),(vk,v),(dk,df),(ckKey,ck)})
            {
                var obj=Get(a,key);
                if(obj is not {Supported:true}||!obj.Dependencies.SequenceEqual([table.Id])||!JsonNode.DeepEquals(JsonNode.Parse(obj.Definition),json))return null;
                expected.Add(obj);
            }
            var ids=expected.Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
            if(!a.Objects.Where(o=>o.Key.Schema=="dbo"&&o.Key.Parent==table.Name).Select(o=>o.Id).ToHashSet(StringComparer.Ordinal).SetEquals(ids.Where(i=>i!=table.Id))||
                a.Objects.Concat(b.Objects).Any(o=>!ids.Contains(o.Id)&&o.Dependencies.Any(ids.Contains)))return null;
            // Strip only these explicitly checked features in a temporary
            // catalog used for ordinary-heap/dependency analysis; never in the
            // actual expected definitions.
            var ordinaryRoot=(JsonObject)root.DeepClone();
            var ordinaryId=ordinaryRoot["columns"]![0]!.AsObject();
            ordinaryId["is_identity"]=false;ordinaryId["identitySeed"]=null;ordinaryId["identityIncrement"]=null;ordinaryId["identityNotForReplication"]=null;
            ordinaryRoot["columns"]![1]!.AsObject()["defaultDefinition"]=null;ordinaryRoot["children"]=null;
            if(!SqlServerNullabilityExport.OrdinaryTable(parent,ordinaryRoot))return null;
            var stripped=CatalogSnapshot.Create(a.Engine,a.Objects.Where(o=>o.Id!=dk.Id&&o.Id!=ckKey.Id).Select(o=>o.Id==table.Id?o with{Definition=ordinaryRoot.ToJsonString()}:o),a.CoverageLimits);
            if(!SqlServerNullabilityExport.Independent(stripped,table)||!SqlServerNullabilityExport.Independent(b,table))return null;
            var exports=SqlServerExtendedTableExport.Build(a,b,new HashSet<string>(StringComparer.Ordinal));
            var diff=report.Differences.SingleOrDefault(d=>d.Id==table.Id);
            if(!exports.TryGetValue(table.Id,out var export)||!export.Dependencies.IsEmpty||export.AutoConstraintTable is not null||
                diff is not {ExportSupported:true,Action:ChangeAction.Add}||diff.Key!=table||diff.SourceDefinition!=export.Sql||
                !diff.Dependencies.SequenceEqual(change.Dependencies)||!diff.Risks.SequenceEqual(change.Risks)||diff.SelectionGranularity!=change.SelectionGranularity||
                plan.Script!=SqlServerModuleExport.Script(plan.TargetEndpoint.Database,plan.Included,exports)||
                ParametersFromAst(export.Sql,table,ik,vk,dk,ckKey) is not { } parameters||
                parameters.Identity!=catalogIdentity||!CatalogParametersMatch(parameters,defaultText,predicate,vName))return null;
            var ordered=expected.ToImmutable();
            var after=CatalogSnapshot.Create(b.Engine,b.Objects.Concat(ordered),b.CoverageLimits.Append(marker));
            string? extendedSpec=null;
            if(!parameters.Valid)
            {
                if(TypedSpec(table,ik,vk,dk,ckKey,parameters) is not {} spec||
                    !OrdinaryTableContract.Members(spec).Where(m=>m.Kind!=OrdinarySchemaKind.Schema).Select(m=>m.Key.Id).ToHashSet(StringComparer.Ordinal)
                        .SetEquals(ordered.Select(o=>o.Id)))return null;
                extendedSpec=OrdinaryTableContract.Digest(spec);
            }
            return new(plan,table,ik,vk,dk,ckKey,parameters,defaultText,predicate,usesCollation,collation,export.Sql,a,b,after,ordered,sourcePhysical,targetPhysical,extendedSpec);
        }
        catch(Exception e) when(e is InvalidOperationException or ArgumentException or System.Text.Json.JsonException or KeyNotFoundException or FormatException or OverflowException or PlanBlockedException){return null;}
    }

    internal sealed record NativeNamespace(int SchemaId,string OwnerSid,int FilegroupId,string Collation,int Compatibility);
    internal sealed record NativeObject(int TableId,string Created,int IdentityColumnId,int ValueColumnId,string? IdentityLastValue,
        int DefaultId,string DefaultCreated,string DefaultDefinition,int CheckId,string CheckCreated,string Predicate,bool UsesCollation,long Seed,long Increment,string IdentityType);
    internal sealed record Bound(CatalogSnapshot Catalog,DropObservation Physical,NativeNamespace Namespace,NativeObject? Object,bool? Empty);
    internal static bool Valid(Scope scope,Bound? b,bool present,bool after=false)
    {
        if(!scope.Parameters.ExtendedValid||!MatchesExtendedSpec(scope)||b is null||b.Catalog.Engine!=Engine.SqlServer||b.Physical.Identity is null||!b.Physical.DdlSafe||
            b.Namespace is not {SchemaId:>0,FilegroupId:>0,Compatibility:160} n||string.IsNullOrWhiteSpace(n.OwnerSid)||n.Collation!=scope.Collation||
            !b.Physical.Objects.TryGetValue(new ObjectKey(ObjectKind.Schema,"dbo","dbo").Id,out var s)||s.Type!="SCHEMA"||s.SchemaId!=n.SchemaId||
            b.Empty!=(after?true:null)||after&&!present)return false;
        if(!present)return b.Object is null&&!b.Physical.Objects.ContainsKey(scope.Table.Id);
        return b.Object is {TableId:>0,IdentityColumnId:1,ValueColumnId:2,DefaultId:>0,CheckId:>0} o&&
            new[]{o.TableId,o.DefaultId,o.CheckId}.Distinct().Count()==3&&!string.IsNullOrWhiteSpace(o.Created)&&
            !string.IsNullOrWhiteSpace(o.DefaultCreated)&&!string.IsNullOrWhiteSpace(o.CheckCreated)&&
            o.Seed==scope.Parameters.Seed&&o.Increment==scope.Parameters.Increment&&o.IdentityType==scope.Parameters.Type&&o.DefaultDefinition==scope.DefaultDefinition&&o.Predicate==scope.Predicate&&o.UsesCollation==scope.UsesCollation&&
            (!after||o.IdentityLastValue is null)&&b.Physical.Objects.TryGetValue(scope.Table.Id,out var t)&&t.Type=="U"&&
            t.SchemaId==n.SchemaId&&t.ObjectId==o.TableId&&!string.IsNullOrWhiteSpace(t.Modified);
    }
    internal static bool MatchesBefore(Scope scope,Bound? b,bool source)=>Valid(scope,b,source)&&
        b!.Catalog.Fingerprint==(source?scope.Source:scope.Before).Fingerprint&&
        SqlServerDropExport.SameObservation(source?scope.SourcePhysical:scope.BeforePhysical,b.Physical);
    internal sealed record Review(Scope Scope,Bound Source,Bound Before);
    internal static Review? MakeReview(Scope scope,Bound? a,Bound? b)=>MatchesBefore(scope,a,true)&&MatchesBefore(scope,b,false)?new(scope,a!,b!):null;
    internal static bool MatchesFreshPlan(Review review,ExportPlan plan)=>plan.PlanSha256==review.Scope.Plan.PlanSha256&&plan.Script==review.Scope.Plan.Script;
    internal static bool SameReview(Review review,Bound? a,Bound? b)=>MakeReview(review.Scope,a,b) is not null&&
        review.Source.Namespace==a!.Namespace&&review.Source.Object==a.Object&&review.Before.Namespace==b!.Namespace;
    internal static string Digest(Review review)
    {
        object Side(Bound b)=>new{Fingerprint=b.Catalog.Fingerprint,b.Physical.Identity,b.Physical.DdlSafe,b.Namespace,b.Object,Physical=b.Physical.Objects.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value).ToArray()};
        return ModelJson.Hash(ModelJson.Serialize(new{review.Scope.Plan.PlanSha256,Sql=ModelJson.Hash(review.Scope.Body),review.Scope.Parameters,review.Scope.ExtendedSpecSha256,Expected=review.Scope.After.Fingerprint,Source=Side(review.Source),Target=Side(review.Before)}));
    }
    internal static bool MatchesAfter(Review review,Bound? after)
    {
        var scope=review.Scope;var before=review.Before;
        return MatchesBefore(scope,before,false)&&Valid(scope,after,true,true)&&after!.Catalog.Fingerprint==scope.After.Fingerprint&&
            after.Namespace==before.Namespace&&after.Physical.Identity==before.Physical.Identity&&
            after.Physical.Objects.Count==before.Physical.Objects.Count+1&&before.Physical.Objects.All(p=>after.Physical.Objects.TryGetValue(p.Key,out var v)&&v==p.Value)&&
            after.Object is { } o&&!before.Physical.Objects.Values.Any(p=>p.ObjectId==o.TableId||p.ObjectId==o.DefaultId||p.ObjectId==o.CheckId);
    }

    private static SqlCommand Query(SqlConnection db,SqlTransaction tx,string sql,Scope? scope=null)
    {
        var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=30;q.CommandText=sql;
        if(scope is not null)foreach(var (key,value) in new[]{("@table",scope.Table.Name),("@id",scope.Identity.Name),("@value",scope.Value.Name),("@default",scope.Default.Name),("@check",scope.Check.Name),("@collation",scope.Collation)})
            q.Parameters.Add(key,SqlDbType.NVarChar,128).Value=value;
        return q;
    }
    // Native observation remains unqualified. It requires all catalog and
    // native association/heap/namespace checks, not an inferred empty scope.
    internal static async Task<Bound?> Read(SqlConnection db,SqlTransaction tx,Scope scope,bool present,bool after,CancellationToken token)
    {
        if(!ReferenceEquals(db,tx.Connection)||after&&!present)return null;
        var observed=await SqlServerAdapter.ObserveCatalogInTransaction(db,tx,token);
        if(!observed.Drop.DdlSafe||observed.Drop.Identity is null)return null;
        NativeNamespace ns;
        await using(var q=Query(db,tx,"""
SELECT s.schema_id,CONVERT(varchar(170),p.sid,2),f.data_space_id,d.collation_name,CONVERT(int,d.compatibility_level)
FROM sys.schemas s JOIN sys.database_principals p ON p.principal_id=s.principal_id JOIN sys.databases d ON d.database_id=DB_ID() AND d.owner_sid=p.sid
CROSS JOIN sys.filegroups f
WHERE s.name=N'dbo' AND p.principal_id=1 AND p.name=N'dbo' AND p.type='S' AND p.is_fixed_role=0
 AND CONVERT(int,SERVERPROPERTY('ProductMajorVersion'))=16 AND CONVERT(int,SERVERPROPERTY('EngineEdition')) IN(2,3,4) AND d.compatibility_level=160
 AND CONVERT(varbinary(256),d.collation_name)=CONVERT(varbinary(256),@collation) AND f.name=N'PRIMARY' AND f.is_default=1 AND f.type='FG'
 AND EXISTS(SELECT 1 FROM sys.configurations WHERE name=N'fill factor (%)' AND CONVERT(int,value_in_use)=0)
 AND HAS_PERMS_BY_NAME('sys.sql_expression_dependencies','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.synonyms','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.database_permissions','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.objects','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.types','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.extended_properties','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.check_constraints','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.default_constraints','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.identity_columns','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.columns','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.indexes','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.stats','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.partitions','OBJECT','SELECT')=1 AND HAS_PERMS_BY_NAME('sys.xml_schema_collections','OBJECT','SELECT')=1
 AND HAS_PERMS_BY_NAME('sys.foreign_keys','OBJECT','SELECT')=1
 AND NOT EXISTS(SELECT 1 FROM sys.database_permissions WHERE class=3 AND major_id=s.schema_id)
 AND NOT EXISTS(SELECT 1 FROM sys.extended_properties WHERE class=3 AND major_id=s.schema_id);
""",scope))
        await using(var r=await q.ExecuteReaderAsync(token))
        {
            if(!await r.ReadAsync(token)||r.IsDBNull(1))return null;
            ns=new(r.GetInt32(0),r.GetString(1),r.GetInt32(2),r.GetString(3),r.GetInt32(4));if(await r.ReadAsync(token))return null;
        }
        NativeObject? obj=null;
        if(present)
        {
            await using var q=Query(db,tx,"""
SELECT t.object_id,CONVERT(nvarchar(30),t.create_date,126),i.column_id,v.column_id,CONVERT(varchar(30),i.last_value),
 d.object_id,CONVERT(nvarchar(30),d.create_date,126),d.definition,k.object_id,CONVERT(nvarchar(30),k.create_date,126),k.definition,k.uses_database_collation,CONVERT(bigint,i.seed_value),CONVERT(bigint,i.increment_value),TYPE_NAME(i.system_type_id)
FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id
JOIN sys.identity_columns i ON i.object_id=t.object_id
JOIN sys.columns v ON v.object_id=t.object_id AND v.column_id=2
JOIN sys.default_constraints d ON d.parent_object_id=t.object_id AND d.parent_column_id=v.column_id AND d.object_id=v.default_object_id
JOIN sys.check_constraints k ON k.parent_object_id=t.object_id AND k.parent_column_id=v.column_id
JOIN sys.indexes ix ON ix.object_id=t.object_id AND ix.index_id=0 AND ix.type=0 JOIN sys.filegroups f ON f.data_space_id=ix.data_space_id
WHERE s.name=N'dbo' AND CONVERT(varbinary(256),t.name)=CONVERT(varbinary(256),@table)
 AND CONVERT(varbinary(256),i.name)=CONVERT(varbinary(256),@id) AND CONVERT(varbinary(256),v.name)=CONVERT(varbinary(256),@value)
 AND CONVERT(varbinary(256),d.name)=CONVERT(varbinary(256),@default) AND CONVERT(varbinary(256),k.name)=CONVERT(varbinary(256),@check)
 AND t.principal_id IS NULL AND d.principal_id IS NULL AND k.principal_id IS NULL AND f.name=N'PRIMARY' AND f.is_default=1 AND f.type='FG'
 AND i.column_id=1 AND i.user_type_id=i.system_type_id AND i.system_type_id=@idtype AND i.max_length=@idlength AND i.precision=@idprecision AND i.scale=0 AND i.is_nullable=0
 AND i.is_identity=1 AND i.is_computed=0 AND i.is_not_for_replication=0 AND CONVERT(bigint,i.seed_value)=@seed AND CONVERT(bigint,i.increment_value)=@increment AND i.default_object_id=0 AND i.rule_object_id=0
 AND v.user_type_id=v.system_type_id AND v.system_type_id=56 AND v.max_length=4 AND v.precision=10 AND v.scale=0 AND v.is_nullable=0
 AND v.is_identity=0 AND v.is_computed=0 AND v.rule_object_id=0 AND d.is_system_named=0
 AND k.is_system_named=0 AND k.is_disabled=0 AND k.is_not_trusted=0 AND k.is_not_for_replication=0
 AND (SELECT COUNT_BIG(*) FROM sys.columns WHERE object_id=t.object_id)=2 AND (SELECT COUNT_BIG(*) FROM sys.identity_columns WHERE object_id=t.object_id)=1
 AND (SELECT COUNT_BIG(*) FROM sys.objects WHERE parent_object_id=t.object_id)=2
 AND (SELECT COUNT_BIG(*) FROM sys.indexes WHERE object_id=t.object_id)=1 AND (SELECT COUNT_BIG(*) FROM sys.partitions WHERE object_id=t.object_id AND index_id=0)=1
 AND NOT EXISTS(SELECT 1 FROM sys.partitions WHERE object_id=t.object_id AND data_compression<>0)
 AND NOT EXISTS(SELECT 1 FROM sys.stats WHERE object_id=t.object_id)
 AND NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=t.object_id OR referenced_object_id=t.object_id)
 AND NOT EXISTS(SELECT 1 FROM sys.database_permissions WHERE class=1 AND major_id IN(t.object_id,d.object_id,k.object_id));
""",scope);
            if(SqlServerCompoundIdentity.Shape(scope.Parameters.Type) is not {} shape)return null;
            q.Parameters.Add("@idtype",SqlDbType.Int).Value=shape.SystemTypeId;
            q.Parameters.Add("@idlength",SqlDbType.Int).Value=shape.Length;
            q.Parameters.Add("@idprecision",SqlDbType.Int).Value=shape.Precision;
            q.Parameters.Add("@seed",SqlDbType.BigInt).Value=scope.Parameters.Seed;
            q.Parameters.Add("@increment",SqlDbType.BigInt).Value=scope.Parameters.Increment;
            await using var r=await q.ExecuteReaderAsync(token);
            if(!await r.ReadAsync(token)||Enumerable.Range(0,15).Where(i=>i!=4).Any(r.IsDBNull))return null;
            obj=new(r.GetInt32(0),r.GetString(1),r.GetInt32(2),r.GetInt32(3),r.IsDBNull(4)?null:r.GetString(4),r.GetInt32(5),r.GetString(6),r.GetString(7),r.GetInt32(8),r.GetString(9),r.GetString(10),r.GetBoolean(11),r.GetInt64(12),r.GetInt64(13),r.GetString(14));if(await r.ReadAsync(token))return null;
        }
        await using(var q=Query(db,tx,"""
SELECT CASE WHEN
 (SELECT COUNT_BIG(*) FROM sys.objects WHERE schema_id=@schemaid AND name IN(@table,@default,@check))=CASE WHEN @present=1 THEN 3 ELSE 0 END
 AND NOT EXISTS(SELECT 1 FROM sys.types WHERE schema_id=@schemaid AND name IN(@table,@default,@check))
 AND NOT EXISTS(SELECT 1 FROM sys.xml_schema_collections WHERE schema_id=@schemaid AND name IN(@table,@default,@check))
 AND NOT EXISTS(SELECT 1 FROM sys.synonyms WHERE PARSENAME(base_object_name,1) IS NULL OR (PARSENAME(base_object_name,1) IN(@table,@default,@check) AND (PARSENAME(base_object_name,2) IS NULL OR PARSENAME(base_object_name,2)=N'dbo')))
 AND NOT EXISTS(SELECT 1 FROM sys.sql_expression_dependencies x
  WHERE (x.referencing_id IN(@tableid,@defaultid,@checkid) OR x.referenced_id IN(@tableid,@defaultid,@checkid) OR
   (x.referenced_id IS NULL AND (x.referenced_entity_name IS NULL OR x.referenced_entity_name IN(@table,@default,@check)) AND (x.referenced_schema_name IS NULL OR x.referenced_schema_name=N'dbo')))
  AND NOT(x.referencing_id=@checkid AND x.referenced_id IS NOT NULL AND x.referenced_id=@tableid)) THEN 1 ELSE 0 END;
""",scope))
        {
            q.Parameters.Add("@schemaid",SqlDbType.Int).Value=ns.SchemaId;q.Parameters.Add("@present",SqlDbType.Bit).Value=present;
            q.Parameters.Add("@tableid",SqlDbType.Int).Value=obj?.TableId??-1;q.Parameters.Add("@defaultid",SqlDbType.Int).Value=obj?.DefaultId??-1;q.Parameters.Add("@checkid",SqlDbType.Int).Value=obj?.CheckId??-1;
            if(await q.ExecuteScalarAsync(token) is not int okay||okay!=1)return null;
        }
        bool? empty=null;
        if(after)
        {
            static string Q(string name)=>"["+name.Replace("]","]]",StringComparison.Ordinal)+"]";
            var qualified="[dbo]."+Q(scope.Table.Name);
            await using(var q=Query(db,tx,"SELECT HAS_PERMS_BY_NAME(@table,N'OBJECT',N'SELECT');"))
            {
                q.Parameters.Add("@table",SqlDbType.NVarChar,517).Value=qualified;
                if(await q.ExecuteScalarAsync(token) is not int allowed||allowed!=1)return null;
            }
            await using var read=Query(db,tx,"SELECT COUNT_BIG(*) FROM "+qualified+";");
            if(await read.ExecuteScalarAsync(token) is not long count||count!=0)return null;
            empty=true;
        }
        var result=new Bound(observed.Snapshot,observed.Drop,ns,obj,empty);return Valid(scope,result,present,after)?result:null;
    }
    internal static async Task<Review?> CaptureReview(Scope scope,string source,string target,CancellationToken token)
    {
        async Task<Bound?> Side(string connection,bool present)
        {
            await using var db=new SqlConnection(connection);await db.OpenAsync(token);await using var tx=(SqlTransaction)await db.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,token);
            var result=await Read(db,tx,scope,present,false,token);await tx.CommitAsync(token);return result;
        }
        return MakeReview(scope,await Side(source,true),await Side(target,false));
    }
    internal sealed class Witness
    {
        internal readonly Review Review;
        internal readonly SqlConnection Writer;
        internal readonly SqlTransaction WriterTx;
        internal Witness(Review review,SqlConnection writer,SqlTransaction writerTx){Review=review;Writer=writer;WriterTx=writerTx;}
    }
    private static async Task CheckWriter(SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        if(!ReferenceEquals(tx.Connection,db)||tx.IsolationLevel!=System.Data.IsolationLevel.Serializable)throw new PlanBlockedException("compound_create_transaction","Active serializable writer required");
        await using var q=Query(db,tx,"SELECT CASE WHEN ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")=1 AND XACT_STATE()=1 AND IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','CREATE TABLE')=1 AND HAS_PERMS_BY_NAME(N'dbo','SCHEMA','ALTER')=1 THEN 1 ELSE 0 END;");
        if(await q.ExecuteScalarAsync(token) is not int allowed||allowed!=1)throw new PlanBlockedException("compound_create_writer","Existing ordinary CREATE TABLE and ALTER schema permissions and complete metadata required; no rights granted");
    }
    internal static async Task<Witness> VerifyBefore(Review review,SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)
    {
        if(!ReferenceEquals(sourceTx.Connection,source)||ReferenceEquals(source,writer))throw new PlanBlockedException("compound_create_transaction","Distinct active source and writer required");
        await CheckWriter(writer,writerTx,token);
        var scope=review.Scope;var left=await Read(source,sourceTx,scope,true,false,token);var before=await Read(writer,writerTx,scope,false,false,token);
        if(!SameReview(review,left,before))throw new PlanBlockedException("compound_create_precondition","Exact reviewed source or target namespace changed");
        return new(review,writer,writerTx);
    }
    internal static async Task VerifyAfter(Review review,Witness witness,SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)
    {
        if(!ReferenceEquals(witness.Review,review)||!ReferenceEquals(witness.Writer,writer)||!ReferenceEquals(witness.WriterTx,writerTx)||!ReferenceEquals(sourceTx.Connection,source)||ReferenceEquals(source,writer))
            throw new PlanBlockedException("compound_create_transaction","Exact original active writer witness required");
        await CheckWriter(writer,writerTx,token);
        var scope=review.Scope;var left=await Read(source,sourceTx,scope,true,false,token);var after=await Read(writer,writerTx,scope,true,true,token);
        if(!SameReview(review,left,review.Before)||!MatchesAfter(review,after))throw new PlanBlockedException("compound_create_postcondition","Source, expected empty table, unused allocator or untouched catalog differs");
    }
}

internal sealed class SqlServerCompoundTableExecution
{
    private readonly SqlServerCompoundTableCreate.Review review;
    internal SqlServerCompoundTableExecution(SqlServerCompoundTableCreate.Review review)=>this.review=review;
    internal string Sql=>review.Scope.Body;
    internal ObjectKey Table=>review.Scope.Table;
    internal ImmutableArray<CatalogObject> Expected=>review.Scope.Expected;
    internal ImmutableArray<string> ExpectedCoverage=>[SqlServerSimpleIndexApply.UniqueTableEvidence(Table)];
    internal string EvidenceSha256=>SqlServerCompoundTableCreate.Digest(review);
    internal bool MatchesFreshPlan(ExportPlan plan)=>SqlServerCompoundTableCreate.QualifiedMatches(review,plan);
    internal Task<SqlServerCompoundTableCreate.Witness> VerifyBefore(SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)=>
        SqlServerCompoundTableCreate.VerifyBefore(review,source,sourceTx,writer,writerTx,token);
    internal Task VerifyAfter(SqlServerCompoundTableCreate.Witness witness,SqlConnection source,SqlTransaction sourceTx,SqlConnection writer,SqlTransaction writerTx,CancellationToken token)=>
        SqlServerCompoundTableCreate.VerifyAfter(review,witness,source,sourceTx,writer,writerTx,token);
    internal async Task VerifyCommitted(SqlConnection reader,SqlTransaction tx,CancellationToken token)
    {
        var after=await SqlServerCompoundTableCreate.Read(reader,tx,review.Scope,true,true,token);
        if(!SqlServerCompoundTableCreate.MatchesAfter(review,after))throw new PlanBlockedException("compound_create_committed","Independent post-commit native catalog differs from reviewed new table.");
    }
}
