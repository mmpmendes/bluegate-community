using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DbCompare.SqlServer;

// F1-03 closed direct NULL/NOT NULL descriptor for an ordinary existing table.
// No UPDATE/fill, rebuilding, grants, owner changes, permission elevation,
// native query execution or Apply capability. A separately qualified provider
// must observe native identities/permissions under locks and verify them.
internal static class SqlServerDirectNullabilityContract
{
    internal enum Direction { Tighten, Relax }
    internal enum AclProfile { Ordinary, ExplicitAssignments }
    internal sealed record ApplicablePermission(int Class,int Ordinal,string Name,string State);
    internal sealed record AclShape(AclProfile Profile,string PermissionsSha256,string PrincipalsSha256,int PermissionCount,
        ImmutableArray<ApplicablePermission> Applicable);
    internal sealed record Proposal(ObjectKey Table,ObjectKey Column,Direction Direction,ImmutableArray<NativeScalarColumn> Before,
        ImmutableArray<NativeScalarColumn> After,AclShape SourceAcl,AclShape TargetAcl,ImmutableArray<ObjectKey> PreservedComponents,
        string Sql,ImmutableArray<CatalogObject> ExpectedSelected,CatalogSnapshot ExpectedTarget)
    {
        internal bool CanApply=>false;
        internal bool PreservesAllValues=>true;
        internal bool RequiresNoHistoricalNulls=>Direction==Direction.Tighten;
    }
    // Native evidence is local to one physical database; never compare
    // principal/object IDs cross-database or join named JSON ACL by position.
    // Explicit owner/visibility/effective access are separate observed facts,
    // not inferences from visible permission rows.
    internal sealed record EffectiveAccess(bool? OriginalLogin,bool? Sysadmin,bool? DbOwner,bool? ControlServer,bool? ControlDatabase,
        bool? Alter,bool? Select,bool? Update);
    internal sealed record NativeAclObservation(string CatalogFingerprint,DropObservation Physical,
        SqlServerAdapter.PermissionVisibility Visibility,ImmutableArray<SqlServerAdapter.PermissionRow> Rows,
        string SecurityInventorySha256,string PrincipalIdentitySha256,bool CompleteMetadata,bool ActualOwnerReference,EffectiveAccess? Access=null);
    internal sealed record Review(Proposal Proposal,NativeAclObservation Source,NativeAclObservation Target,string ReviewSha256)
    { internal bool CanApply=>false; }
    internal sealed record RowProof(NativeScalarRowWitness Before,NativeScalarRowWitness After)
    { internal bool CanApply=>false; }
    private sealed record Local(ImmutableArray<NativeScalarColumn> Columns,ImmutableArray<CatalogObject> Children,
        JsonObject TableShape,JsonObject SelectedShape,AclShape Acl);
    private static readonly StringComparer Ordinal=StringComparer.Ordinal;
    private static readonly StringComparer Fold=StringComparer.OrdinalIgnoreCase;
    private static string Q(string value)=>"["+value.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static string? S(JsonNode? n,string p)=>n?[p]?.GetValue<string>();
    private static bool KnownFlag(JsonNode? n,string p,bool expected)=>n?[p] is JsonValue v&&v.TryGetValue<bool>(out var b)&&b==expected;
    private static bool Null(JsonObject n,string p)=>n.ContainsKey(p)&&n[p] is null;
    private static JsonArray? Array(JsonObject n,string p)=>!n.ContainsKey(p)?null:n[p] is null?new JsonArray():n[p] as JsonArray;
    private static bool Same(CatalogObject a,CatalogObject b)=>a.Key==b.Key&&a.Definition==b.Definition&&a.Supported==b.Supported&&
        a.UnsupportedReason==b.UnsupportedReason&&a.Dependencies.SequenceEqual(b.Dependencies);
    private static CatalogObject? One(CatalogSnapshot s,ObjectKey key)=>s.Objects.SingleOrDefault(o=>o.Key==key);
    private static bool Name(string? value)
    {
        if(string.IsNullOrWhiteSpace(value)||value.Length>128||value.Any(c=>char.IsControl(c)||c is '\u2028' or '\u2029')||
            value.StartsWith("<system-generated:",StringComparison.Ordinal))return false;
        try{_ = new System.Text.UTF8Encoding(false,true).GetByteCount(value);return true;}
        catch(System.Text.EncoderFallbackException){return false;}
    }
    private static bool LocalChild(CatalogObject o,ObjectKey table)=>Fold.Equals(o.Key.Schema,table.Schema)&&Fold.Equals(o.Key.Parent,table.Name);

    private static ImmutableArray<ApplicablePermission> Canonical(IEnumerable<ApplicablePermission> rows)=>rows.OrderBy(r=>r.Class)
        .ThenBy(r=>r.Ordinal).ThenBy(r=>r.Name,Ordinal).ThenBy(r=>r.State,Ordinal).ToImmutableArray();
    private static string? State(string? state)=>state switch
    { "GRANT"=>"G","GRANT_WITH_GRANT_OPTION"=>"W","DENY"=>"D","REVOKE"=>"R",_=>null };

    private static AclShape? DescribeAcl(CatalogSnapshot snapshot,ObjectKey table,ImmutableArray<NativeScalarColumn> columns)
    {
        var permissions=snapshot.Objects.SingleOrDefault(o=>o.Key.Kind==ObjectKind.Permission&&o.Key.Name=="database_permissions");
        var principals=snapshot.Objects.SingleOrDefault(o=>o.Key.Kind==ObjectKind.Principal&&o.Key.Name=="database_principals");
        if(permissions is null||principals is null||!permissions.Dependencies.IsEmpty||!principals.Dependencies.IsEmpty||
            JsonNode.Parse(permissions.Definition) is not JsonArray rows||JsonNode.Parse(principals.Definition) is not JsonArray users)return null;
        var names=new HashSet<string>(Ordinal);
        foreach(var user in users)
            if(S(user,"name") is not {} name||!Name(name)||!names.Add(name))return null;
        if(names.Count==0)return null;
        var found=ImmutableArray.CreateBuilder<ApplicablePermission>();
        foreach(var value in rows)
        {
            if(value is not JsonObject p||!p.ContainsKey("objectSchema")||!p.ContainsKey("objectName")||!p.ContainsKey("columnName")||
                S(p,"grantee") is not {} grantee||S(p,"grantor") is not {} grantor||!names.Contains(grantee)||!names.Contains(grantor)||
                S(p,"permission_name") is not {} permission||string.IsNullOrWhiteSpace(permission)||State(S(p,"state_desc")) is not {} state)return null;
            var schema=S(p,"objectSchema");var obj=S(p,"objectName");var col=S(p,"columnName");
            switch(S(p,"class_desc"))
            {
                case "DATABASE":if(schema is not null||obj is not null||col is not null)return null;break;
                case "SCHEMA":
                    if(obj is null||schema is not null||col is not null)return null;
                    if(Fold.Equals(obj,table.Schema)){if(obj!=table.Schema)return null;found.Add(new(3,0,permission,state));}
                    break;
                case "OBJECT_OR_COLUMN":
                    if(schema is null||obj is null)return null;
                    if(!Fold.Equals(schema,table.Schema)||!Fold.Equals(obj,table.Name))break;
                    if(schema!=table.Schema||obj!=table.Name)return null;
                    int ordinal=0;
                    if(col is not null)
                    {
                        var c=columns.SingleOrDefault(x=>x.Key.Name==col);if(c is null)return null;ordinal=c.Ordinal;
                    }
                    found.Add(new(1,ordinal,permission,state));break;
                default:return null; // native inventory has unmodelled scopes
            }
        }
        return new(found.Count==0?AclProfile.Ordinary:AclProfile.ExplicitAssignments,ModelJson.Hash(permissions.Definition),
            ModelJson.Hash(principals.Definition),rows.Count,Canonical(found));
    }

    private static Local? DescribeLocal(CatalogSnapshot snapshot,ObjectKey table,ObjectKey selected,CatalogObject parent,bool fill=false,bool typedFill=false)
    {
        if(!parent.Supported||!parent.Dependencies.IsEmpty||JsonNode.Parse(parent.Definition) is not JsonObject root||
            root["columns"] is not JsonArray cols||(cols.Count<(fill?1:2)||cols.Count>128)||Array(root,"children") is not {} constraints||
            Array(root,"indexes") is not {} indexes)return null;
        var children=snapshot.Objects.Where(o=>LocalChild(o,table)).ToImmutableArray();
        if(children.Length!=cols.Count+constraints.Count+indexes.Count||children.Any(o=>!o.Supported||o.Key.Schema!=table.Schema||o.Key.Parent!=table.Name||
            !Name(o.Key.Name)||!o.Dependencies.SequenceEqual([table.Id])||o.Key.Kind is not(ObjectKind.Column or ObjectKind.Constraint or ObjectKind.Index))||
            children.Select(o=>o.Id).Distinct(Ordinal).Count()!=children.Length)return null;
        var graphs=new Dictionary<ObjectKind,Dictionary<string,CatalogObject>>();
        foreach(var (kind,items) in new[]{(ObjectKind.Column,cols),(ObjectKind.Constraint,constraints),(ObjectKind.Index,indexes)})
        {
            var matched=new Dictionary<string,CatalogObject>(Fold);
            foreach(var entry in items)
            {
                if(entry is not JsonObject j||S(j,"name") is not {} name||children.SingleOrDefault(o=>o.Key.Kind==kind&&o.Key.Name==name) is not {} child||
                    !JsonNode.DeepEquals(JsonNode.Parse(child.Definition),j)||!matched.TryAdd(name,child))return null;
            }
            graphs.Add(kind,matched);
        }
        var byColumn=graphs[ObjectKind.Column];
        var checks=graphs[ObjectKind.Constraint].Values.ToArray();
        var consumed=new HashSet<string>(Ordinal);
        var defaults=new HashSet<string>(Ordinal);
        foreach(var item in checks)
        {
            var d=JsonNode.Parse(item.Definition)?.AsObject();
            switch(S(d,"type_desc"))
            {
                case "DEFAULT_CONSTRAINT":
                    if(S(d,"constraintColumn") is not {} dn||!byColumn.TryGetValue(dn,out var dc)||dc.Key.Name!=dn||
                        (SqlServerNewTableComponentContract.Default(item,dc) is null&&
                            !(fill&&dc.Key==selected&&JsonNode.Parse(dc.Definition) is JsonObject dj&&S(dj,"typeName") is "int" or "bigint"&&
                            S(d,"definition") is {} literal&&S(dj,"defaultDefinition")==literal&&
                            SqlServerIntegerDefaultContract.Parse(literal,S(dj,"typeName")=="int"?OrdinaryIntegerType.Int:OrdinaryIntegerType.BigInt) is not null)&&
                            !(typedFill&&dc.Key==selected&&TypedFillDefault(dc,d!)))||!defaults.Add(dc.Id))return null;
                    consumed.Add(item.Id);break;
                case "CHECK_CONSTRAINT":
                    if(S(d,"constraintColumn") is not {} cn||!byColumn.TryGetValue(cn,out var cc)||cc.Key.Name!=cn||cc.Key==selected||
                        SqlServerNewTableComponentContract.Check(item,cc) is not {Form:SqlServerNewTableComponentContract.CheckForm.Comparison})return null;
                    consumed.Add(item.Id);break;
                case "PRIMARY_KEY_CONSTRAINT":case "UNIQUE_CONSTRAINT":break;
                default:return null; // FK, external dependency, unknown expression
            }
        }
        foreach(var index in graphs[ObjectKind.Index].Values)
        {
            var j=JsonNode.Parse(index.Definition)?.AsObject();
            var keys=j is null?null:SqlServerConstraintExport.OrderedKeys(j);
            if(keys is null)return null;
            var indexColumns=new List<CatalogObject>();
            foreach(var key in keys)
                if(S(key,"name") is not {} k||!byColumn.TryGetValue(k,out var c)||c.Key.Name!=k||c.Key==selected)return null;
                else indexColumns.Add(c);
            var backing=checks.SingleOrDefault(o=>o.Key.Name==index.Key.Name&&S(JsonNode.Parse(o.Definition),"type_desc") is "PRIMARY_KEY_CONSTRAINT" or "UNIQUE_CONSTRAINT");
            if(SqlServerNewTableComponentContract.Index(index,backing,indexColumns) is not {} recognized||recognized.Filegroup!=S(root,"defaultTableFilegroup"))return null;
            if(backing is not null&&!consumed.Add(backing.Id))return null;
        }
        if(consumed.Count!=checks.Length)return null;

        var typed=ImmutableArray.CreateBuilder<NativeScalarColumn>();
        JsonObject? selectedShape=null;
        foreach(var item in cols)
        {
            var c=item!.AsObject();var raw=byColumn[S(c,"name")!];
            if(!KnownFlag(c,"is_identity",false)||!c.ContainsKey("defaultDefinition")||
                (c["defaultDefinition"] is not null)!=defaults.Contains(raw.Id))return null;
            var plain=(JsonObject)c.DeepClone();plain["defaultDefinition"]=null;
            // The default is a separately recognised, unchanged named
            // constraint. It is not an instruction to populate NULLs.
            // Nullability changes do not require a widening-capable type.
            // Reuse the finite native scalar metadata mapper, independently
            // require the same ordinary flags and exact ordered local key.
            if(!SqlServerNullabilityExport.OrdinaryColumn(plain)||
                SqlServerAppendColumnType.FromCatalog(plain) is not {} shape||
                plain["ordinal"] is not JsonValue ov||!ov.TryGetValue<int>(out var ordinal)||ordinal!=typed.Count+1||
                plain["is_nullable"] is not JsonValue nv||!nv.TryGetValue<bool>(out var nullable))return null;
            typed.Add(NativeScalarContract.ValidateColumn(new(raw.Key,ordinal,shape.Spec,nullable,ModelJson.Hash(raw.Definition))));
            if(raw.Key==selected)selectedShape=(JsonObject)c.DeepClone();
        }
        if(selectedShape is null)return null;
        // These are the only independently recognized unselected local
        // components. The original table catalogue remains unmodified.
        var ordinary=(JsonObject)root.DeepClone();
        ordinary["children"]=null;ordinary["indexes"]=null;
        foreach(var c in ordinary["columns"]!.AsArray())c!["defaultDefinition"]=null;
        if(!SqlServerNullabilityExport.OrdinaryTable(parent,ordinary))return null;
        var all=typed.ToImmutable();
        if(DescribeAcl(snapshot,table,all) is not {} acl)return null;
        // Explicit module/dependency inventory is separate from ACL facts.
        // Do not admit a hidden or unparsed module, or inbound FK/edge.
        if(snapshot.Objects.Any(o=>o.Key.Kind is ObjectKind.View or ObjectKind.Function or ObjectKind.Procedure or ObjectKind.Trigger or ObjectKind.Other)||
            snapshot.Objects.Any(o=>o.Key!=table&&!children.Contains(o)&&
                (o.Dependencies.Any(dep=>dep==table.Id||children.Any(c=>c.Id==dep))||
                 o.Key.Kind==ObjectKind.Constraint&&S(JsonNode.Parse(o.Definition),"type_desc")=="FOREIGN_KEY_CONSTRAINT"&&
                 (S(JsonNode.Parse(o.Definition),"referenceSchema") is null||S(JsonNode.Parse(o.Definition),"referenceTable") is null||
                  Fold.Equals(S(JsonNode.Parse(o.Definition),"referenceSchema"),table.Schema)&&Fold.Equals(S(JsonNode.Parse(o.Definition),"referenceTable"),table.Name)))))return null;
        return new(all,children,root,selectedShape,acl);
    }

    // Only the new closed typed-fill opt-in may use broader literal forms.
    // Existing direct and signed-int fill recognizers stay unchanged.
    private static bool TypedFillDefault(CatalogObject column,JsonObject def)
    {
        if(JsonNode.Parse(column.Definition) is not JsonObject c||SqlServerAppendColumnType.FromCatalog(c) is not {} shape||
            c["is_nullable"] is not JsonValue v||!v.TryGetValue<bool>(out var nullable)||
            S(def,"definition") is not {} literal||S(c,"defaultDefinition")!=literal)return false;
        return SqlServerTypedLiteralDefault.Parse(shape.Spec,nullable,literal) is {Value.Kind:not NativeScalarValueKind.Null};
    }
    internal static Proposal? Analyze(CatalogSnapshot source,CatalogSnapshot target,ObjectKey column)=>AnalyzeCore(source,target,column,false);
    // Separate closed fill shape. Legacy/direct recognition remains unchanged.
    internal static Proposal? AnalyzeForFill(CatalogSnapshot source,CatalogSnapshot target,ObjectKey column)=>AnalyzeCore(source,target,column,true);
    internal static Proposal? AnalyzeForTypedFill(CatalogSnapshot source,CatalogSnapshot target,ObjectKey column)=>AnalyzeCore(source,target,column,true,true);
    private static Proposal? AnalyzeCore(CatalogSnapshot source,CatalogSnapshot target,ObjectKey column,bool fill,bool typedFill=false)
    {
        try
        {
            if(source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||column.Kind!=ObjectKind.Column||column.Parent is not {} name||
                column.Schema!="dbo"||!Name(name)||!Name(column.Name)||
                source.Objects.Select(o=>o.Id).Distinct(Ordinal).Count()!=source.Objects.Length||target.Objects.Select(o=>o.Id).Distinct(Ordinal).Count()!=target.Objects.Length||
                !source.CoverageLimits.Contains("SQL Server catalog major version: 16")||!target.CoverageLimits.Contains("SQL Server catalog major version: 16"))return null;
            var table=new ObjectKey(ObjectKind.Table,column.Schema,name);var schema=new ObjectKey(ObjectKind.Schema,column.Schema,column.Schema);
            var a=One(source,table);var b=One(target,table);var ss=One(source,schema);var ts=One(target,schema);
            var sc=One(source,column);var tc=One(target,column);
            if(a is null||b is null||sc is null||tc is null||ss is null||ts is null||!Same(ss,ts)||!ss.Dependencies.IsEmpty||
                !SqlServerNullabilityExport.DboSchema(ss)||a.UnsupportedReason!=b.UnsupportedReason||sc.UnsupportedReason!=tc.UnsupportedReason||
                source.Objects.Concat(target.Objects).Any(o=>o.Key.Kind==ObjectKind.Table&&o.Key!=table&&Fold.Equals(o.Key.Schema,table.Schema)&&Fold.Equals(o.Key.Name,table.Name))||
                DescribeLocal(source,table,column,a,fill,typedFill) is not {} left||DescribeLocal(target,table,column,b,fill,typedFill) is not {} right||
                left.Columns.Length!=right.Columns.Length||left.Children.Length!=right.Children.Length)return null;
            var desired=left.Columns.Single(c=>c.Key==column);var current=right.Columns.Single(c=>c.Key==column);
            if(desired.Nullable==current.Nullable||desired.Ordinal!=current.Ordinal||desired.Type!=current.Type||
                left.Children.Where(o=>o.Key!=column).Any(o=>!right.Children.Any(p=>Same(o,p)))||
                right.Children.Where(o=>o.Key!=column).Any(o=>!left.Children.Any(p=>Same(o,p))))return null;
            var actual=(JsonObject)left.SelectedShape.DeepClone();actual["is_nullable"]=current.Nullable;
            if(!JsonNode.DeepEquals(actual,right.SelectedShape))return null;
            var normalized=(JsonObject)left.TableShape.DeepClone();
            normalized["columns"]![desired.Ordinal-1]!["is_nullable"]=current.Nullable;
            if(!JsonNode.DeepEquals(normalized,right.TableShape))return null;
            // Preserve named DEFAULT association, if the independently
            // recognised constraint is unchanged, but do not execute it.
            var plain=(JsonObject)left.SelectedShape.DeepClone();plain["defaultDefinition"]=null;
            var definition=SqlServerAdapter.SafeColumnDefinition(sc with{Definition=plain.ToJsonString()},false);
            if(definition is null)return null;
            var sql="ALTER TABLE "+Q(table.Schema)+"."+Q(table.Name)+" ALTER COLUMN "+definition+";";
            using var reader=new StringReader(sql);
            var parsed=new TSql160Parser(true).Parse(reader,out var errors);
            if(errors.Count!=0||parsed is not TSqlScript{Batches:[var batch]}||batch.Statements is not [AlterTableAlterColumnStatement])return null;
            var expected=CatalogSnapshot.Create(Engine.SqlServer,target.Objects.Select(o=>o.Key==table?a:o.Key==column?sc:o),target.CoverageLimits);
            return new(table,column,desired.Nullable?Direction.Relax:Direction.Tighten,right.Columns,left.Columns,left.Acl,right.Acl,
                right.Children.Where(o=>o.Key!=column).Select(o=>o.Key).OrderBy(k=>k.Id,Ordinal).ToImmutableArray(),sql,[sc,a],expected);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or FormatException or PlanBlockedException or KeyNotFoundException){return null;}
    }

    private static bool NativeShape(NativeAclObservation? observation,string fingerprint,AclShape named,ObjectKey table,ImmutableArray<NativeScalarColumn> cols)
    {
        if(observation is not {CompleteMetadata:true,Visibility:{ViewDefinition:true,ViewSecurityDefinition:true}}||
            observation.CatalogFingerprint!=fingerprint||!NativeScalarContract.IsDigest(observation.SecurityInventorySha256)||
            !NativeScalarContract.IsDigest(observation.PrincipalIdentitySha256)||!observation.Physical.DdlSafe||
            !observation.Physical.Objects.TryGetValue(table.Id,out var obj)||obj.Type!="U"||obj.Key!=table||obj.ObjectId<=0||obj.SchemaId<=0||string.IsNullOrWhiteSpace(obj.Modified)||
            observation.Rows.IsDefaultOrEmpty||observation.Rows.Length!=named.PermissionCount||observation.Rows.Any(r=>!r.Known))return false;
        var applicable=new List<ApplicablePermission>();
        foreach(var row in observation.Rows)
        {
            var p=row.Target;
            if(p.Scope==SqlServerAdapter.PermissionScope.Schema&&p.MajorId==obj.SchemaId)applicable.Add(new(3,0,row.PermissionName,row.State));
            if(p.Scope is SqlServerAdapter.PermissionScope.Object or SqlServerAdapter.PermissionScope.Column&&p.MajorId==obj.ObjectId)
            {
                if(p.MinorId>0&&!cols.Any(c=>c.Ordinal==p.MinorId))return false;
                applicable.Add(new(1,p.MinorId,row.PermissionName,row.State));
            }
        }
        // This is only a scope/name/state multiplicity check. Numeric IDs and
        // full native permission/role evidence remain separately bound.
        return Canonical(applicable).SequenceEqual(named.Applicable);
    }
    private static string Evidence(NativeAclObservation o)=>ModelJson.Hash(ModelJson.Serialize(new{o.CatalogFingerprint,o.Physical.Identity,
        o.Physical.DdlSafe,Objects=o.Physical.Objects.OrderBy(x=>x.Key,Ordinal).Select(x=>x.Value),o.Visibility,
        Rows=o.Rows.OrderBy(r=>r.Target.ClassId).ThenBy(r=>r.Target.MajorId).ThenBy(r=>r.Target.MinorId).ThenBy(r=>r.GranteeId).ThenBy(r=>r.GrantorId)
            .ThenBy(r=>r.TypeCode,Ordinal).ThenBy(r=>r.PermissionName,Ordinal).ThenBy(r=>r.State,Ordinal),
        o.SecurityInventorySha256,o.PrincipalIdentitySha256,o.CompleteMetadata,o.ActualOwnerReference}));
    internal static Review? Bind(ComparisonReport report,SelectionRequest selection,ObjectKey column,NativeAclObservation? source,NativeAclObservation? target)=>
        BindCore(report,selection,column,source,target,false);
    internal static Review? BindForFill(ComparisonReport report,SelectionRequest selection,ObjectKey column,NativeAclObservation? source,NativeAclObservation? target)=>
        BindCore(report,selection,column,source,target,true);
    internal static Review? BindForTypedFill(ComparisonReport report,SelectionRequest selection,ObjectKey column,NativeAclObservation? source,NativeAclObservation? target)=>
        BindCore(report,selection,column,source,target,true,true);
    private static Review? BindCore(ComparisonReport report,SelectionRequest selection,ObjectKey column,NativeAclObservation? source,NativeAclObservation? target,bool fill,bool typedFill=false)
    {
        try
        {
            Planning.ValidateFingerprints(report,selection);
            if(report.Engine!=Engine.SqlServer||report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
                selection.SourceEndpoint!=report.SourceEndpoint||selection.TargetEndpoint!=report.TargetEndpoint||selection.AllowDestructive||
                !selection.ObjectIds.SequenceEqual([column.Id])||AnalyzeCore(report.Source,report.Target,column,fill,typedFill) is not {} p)return null;
            var delta=report.Differences.SingleOrDefault(d=>d.Id==column.Id);
            if(delta is not {Action:ChangeAction.Change}||delta.Key!=column||!delta.Dependencies.IsEmpty||delta.Risks.IsDefault||delta.Risks.Contains(Risk.PossibleDataLoss)||
                (delta.SourceDefinition!=One(report.Source,column)?.Definition&&delta.SourceDefinition!=p.Sql)||
                delta.TargetDefinition!=One(report.Target,column)?.Definition||
                !NativeShape(source,report.SourceFingerprint,p.SourceAcl,p.Table,p.After)||
                !NativeShape(target,report.TargetFingerprint,p.TargetAcl,p.Table,p.Before)||
                source is null||target is null||!SqlServerDropExport.Distinct(source.Physical.Identity,target.Physical.Identity)||
                source.Physical.Identity!.Database!=report.SourceEndpoint.Database||target.Physical.Identity!.Database!=report.TargetEndpoint.Database||
                p.TargetAcl.Profile==AclProfile.ExplicitAssignments&&!target.ActualOwnerReference)return null;
            return new(p,source,target,ModelJson.Hash(ModelJson.Serialize(new{Scope=typedFill?"sql_typed_default_fill_closed_v1":fill?"sql_existing_default_fill_closed_v1":"sql_direct_nullability_closed_v1",
                report.SourceEndpoint,report.TargetEndpoint,report.SourceFingerprint,report.TargetFingerprint,selection.ObjectIds,selection.IncludeDependencies,
                selection.AllowDestructive,p.Direction,p.Before,p.After,p.SourceAcl,p.TargetAcl,p.PreservedComponents,p.Sql,
                Expected=p.ExpectedTarget.Fingerprint,SourceNative=Evidence(source),TargetNative=Evidence(target),Difference=delta})));
        }
        catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException){return null;}
    }

    // Pure boundary checks only. Provider must capture the actual distinct
    // writer with effective authorization, independent owner, locks and all
    // identities, refresh observations at execution; never grant rights.
    internal static bool WriterMatches(Review review,NativeAclObservation? writer,bool post=false)
    {
        var p=review.Proposal;var before=review.Target;
        if(!NativeShape(writer,post?p.ExpectedTarget.Fingerprint:before.CatalogFingerprint,p.TargetAcl,p.Table,post?p.After:p.Before)||
            writer is null||writer.PrincipalIdentitySha256==review.Source.PrincipalIdentitySha256||writer.PrincipalIdentitySha256==before.PrincipalIdentitySha256||
            writer.ActualOwnerReference||writer.Access is not {OriginalLogin:true,Sysadmin:false,DbOwner:false,ControlServer:false,ControlDatabase:false,Alter:true,Select:true} access||
            p.Direction==Direction.Tighten&&access.Update!=true||
            writer.SecurityInventorySha256!=before.SecurityInventorySha256||writer.Physical.Identity!=before.Physical.Identity)return false;
        try
        {
            var a=new SqlServerAdapter.NullabilityPermissionEvidence(before.Rows,before.Visibility);
            var b=new SqlServerAdapter.NullabilityPermissionEvidence(writer.Rows,writer.Visibility);
            if(!a.PreservedBy(b))return false;
            if(!post)return SqlServerDropExport.SameObservation(before.Physical,writer.Physical);
            var old=before.Physical;var actual=writer.Physical;
            return old.Objects.Count==actual.Objects.Count&&old.Objects.All(x=>actual.Objects.TryGetValue(x.Key,out var o)&&
                (x.Key==p.Table.Id?!string.IsNullOrWhiteSpace(o.Modified)&&o==x.Value with{Modified=o.Modified}:o==x.Value));
        }
        catch(PlanBlockedException){return false;}
    }

    internal static RowProof? HistoricalRows(Proposal p,IEnumerable<ImmutableArray<NativeScalarValue>> before,IEnumerable<ImmutableArray<NativeScalarValue>> after)
    {
        try
        {
            if(before is null||after is null||p.Before.IsDefaultOrEmpty||p.After.IsDefaultOrEmpty||p.Before.Length!=p.After.Length)return null;
            var selected=p.Before.Single(c=>c.Key==p.Column);var wanted=p.After.Single(c=>c.Key==p.Column);
            if(!p.Before.Select(c=>c.Ordinal).SequenceEqual(Enumerable.Range(1,p.Before.Length))||
                !p.After.Select(c=>c.Ordinal).SequenceEqual(Enumerable.Range(1,p.After.Length))||
                selected.Ordinal!=wanted.Ordinal||selected.Type!=wanted.Type||selected.Nullable==wanted.Nullable||
                p.Direction!=(wanted.Nullable?Direction.Relax:Direction.Tighten)||
                p.Before.Where(c=>c.Key!=p.Column).Any(c=>!p.After.Contains(c)))return null;
            // Preserve the entire ordered row tuple including every unselected
            // column. A per-column multiset would miss cross-row value swaps.
            IEnumerable<ImmutableArray<NativeScalarValue>> Guard()
            {
                foreach(var row in before)
                {
                    if(row.IsDefault||row.Length!=p.Before.Length||p.RequiresNoHistoricalNulls&&row[selected.Ordinal-1]?.Kind==NativeScalarValueKind.Null)
                        throw new PlanBlockedException("sql_direct_nullability_rows","Historical NULL prevents direct tightening; no fill or reconstruction.");
                    yield return row;
                }
            }
            var limit=new NativeScalarWitnessLimits(10000,8L*1024*1024);
            const string projection="sql_direct_nullability_full_tuple_v1";
            var old=NativeScalarWitness.Capture(p.Before,Guard(),limit,projection:projection);
            var fresh=NativeScalarWitness.Capture(p.After,after,limit,projection:projection);
            return NativeScalarWitness.SameValues(old,fresh)?new(old,fresh):null;
        }
        catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException){return null;}
    }
}
