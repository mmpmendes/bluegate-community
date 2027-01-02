using System.Collections.Immutable;
using System.Data;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.Data.SqlClient;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using static DbCompare.SqlServer.SqlServerTypedLiteralDefault;
using Literal = DbCompare.SqlServer.SqlServerTypedLiteralDefault.Literal;
using IsolationLevel = System.Data.IsolationLevel;

namespace DbCompare.SqlServer;

// Independent, closed atomic append of an exact selected ordinal suffix.
// Nullable columns with DEFAULT retain historical NULL without WITH VALUES;
// required columns get their individual named typed literal. No generic
// writer, imported DDL, arbitrary expressions, or one-column fallback.
internal static class SqlServerMultiDefaultAppend
{
    internal static bool NativeGatePassed=>true;
    internal static bool OperationAllowed(Proposal p)=>p.Added.Length>=2&&p.Added.Any(x=>x.Literal is not null)&&
        !p.Old.IsDefaultOrEmpty&&p.Old.All(x=>SqlServerTypedDefaultNative.FiniteKind(x.Type))&&
        p.SourceColumns.All(x=>SqlServerTypedDefaultNative.FiniteKind(x.Type))&&
        p.Added.All(x=>SqlServerTypedDefaultNative.FiniteKind(x.Column.Type)&&
            (x.Literal is null?x.Column.Nullable&&x.Constraint is null:
                x.Constraint is not null&&x.Literal.Type==x.Column.Type&&(x.Column.Nullable||x.Literal.Value.Kind!=NativeScalarValueKind.Null&&!RequiredVarCharTrailingSpace(Operation.AppendRequired,x.Literal))));
    internal static bool WebQualified(Proposal p)=>NativeGatePassed&&OperationAllowed(p);
    internal sealed record Entry(NativeScalarColumn Column,CatalogObject Raw,CatalogObject? Constraint,Literal? Literal,string Definition)
    {
        internal NativeScalarValue Historical=>Column.Nullable?NativeScalarValue.Null:Literal!.Value;
    }
    internal sealed record Proposal(ObjectKey Table,ImmutableArray<NativeScalarColumn> Old,ImmutableArray<NativeScalarColumn> SourceColumns,
        ImmutableArray<Entry> Added,ImmutableArray<CatalogObject> OldComponents,ImmutableArray<CatalogObject> SourceComponents,
        ImmutableArray<CatalogObject> NewComponents,ImmutableArray<CatalogObject> ExpectedSelected,CatalogSnapshot ExpectedTarget,
        string Sql,string Digest)
    {
        internal bool CanApply=>false;
        internal ImmutableArray<NativeScalarColumn> After=>Old.AddRange(Added.Select(x=>x.Column));
        internal bool RequiresHistoricalConfirmation=>Added.Any(x=>!x.Column.Nullable);
    }
    internal sealed record ColumnEffect(string ColumnId,bool ExistingRowsBecomeNull,string? LiteralValueSha256,int RowCount);
    internal sealed record RowReview(Proposal Proposal,NativeScalarRowWitness Before,NativeScalarRowWitness Expected,
        ImmutableArray<ColumnEffect> Effects,long RequiredHistoricalCells,string ConfirmationSha256);
    internal sealed record Consent(string ConfirmationSha256,int RowCount,long RequiredHistoricalCells,bool Reviewed,bool HistoricalEffectConfirmed,
        bool BackupConfirmed,bool MaintenanceConfirmed,string? NativeReviewSha256=null);
    internal sealed record NativeDefault(int Id,int TableId,int ColumnId,string Name,string Definition,int? CodePage);
    internal sealed record Side(SqlServerAppendNullableColumns.Side Native,ImmutableArray<NativeDefault> Defaults,
        string SecuritySha256,string AllocationSha256,NativeScalarRowWitness Rows,ImmutableArray<ImmutableArray<NativeScalarValue>> Values);
    internal sealed class Review(Proposal proposal,Side source,Side target,RowReview historical,string digest)
    {
        internal Proposal Proposal{get;}=proposal;internal Side Source{get;}=source;internal Side Target{get;}=target;
        internal RowReview Historical{get;}=historical;internal string Digest{get;}=digest;
        int used;internal bool Consume()=>Interlocked.Exchange(ref used,1)==0;
    }
    internal sealed class Witness(Review review,SqlConnection writer,SqlTransaction tx)
    {internal Review Review{get;}=review;internal SqlConnection Writer{get;}=writer;internal SqlTransaction Transaction{get;}=tx;internal Side? After{get;set;}}
    static readonly StringComparer Ordinal=StringComparer.Ordinal;
    static readonly StringComparer Fold=StringComparer.OrdinalIgnoreCase;
    static readonly NativeScalarWitnessLimits Limit=new(10000,8L*1024*1024);
    const string Projection="sql_multi_default_append_rows_v1";
    static string Q(string s)=>"["+s.Replace("]","]]",StringComparison.Ordinal)+"]";
    static string? S(JsonNode? j,string n)=>j?[n]?.GetValue<string>();
    static bool B(JsonNode j,string n,bool v)=>j[n] is JsonValue x&&x.TryGetValue<bool>(out var b)&&b==v;
    static bool Same(CatalogObject a,CatalogObject b)=>a.Key==b.Key&&a.Definition==b.Definition&&a.Supported==b.Supported&&
        a.UnsupportedReason==b.UnsupportedReason&&a.Dependencies.SequenceEqual(b.Dependencies);
    static bool Name(string? s)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=128&&!s.Any(c=>char.IsControl(c)||c is '\u2028' or '\u2029')&&!s.StartsWith("<system-generated:",StringComparison.Ordinal);
    static bool Child(CatalogObject o,ObjectKey table)=>Fold.Equals(o.Key.Schema,table.Schema)&&Fold.Equals(o.Key.Parent,table.Name);
    // Ordinary non-trigger table roots are the raw native SQL FOR JSON text;
    // only the separately exported column/constraint children are canonical
    // JsonNode text. A JsonNode rewrite of the root can change apostrophe,
    // Unicode, slash and escape spelling without changing JSON meaning, and
    // the actual catalog fingerprint intentionally includes the native root.
    // Project only the two selected arrays using exact source token text;
    // retain the original UTF-8 bytes of every other property and separator.
    internal static string? ProjectRawTable(string source,int columnCount,IReadOnlySet<string> retained)
    {
        try
        {
            var utf8=new UTF8Encoding(false,true);var bytes=utf8.GetBytes(source);
            using var doc=JsonDocument.Parse(bytes);
            var root=doc.RootElement;
            if(root.ValueKind!=JsonValueKind.Object||root.EnumerateObject().Select(x=>x.Name).Distinct(Ordinal).Count()!=root.EnumerateObject().Count()||
                !root.TryGetProperty("columns",out var columns)||columns.ValueKind!=JsonValueKind.Array||columnCount<1||columnCount>columns.GetArrayLength()||
                !root.TryGetProperty("children",out var children)||children.ValueKind is not (JsonValueKind.Array or JsonValueKind.Null))return null;
            var chosen=children.ValueKind==JsonValueKind.Array?children.EnumerateArray().Where(x=>x.ValueKind==JsonValueKind.Object&&
                x.TryGetProperty("name",out var name)&&name.ValueKind==JsonValueKind.String&&retained.Contains(name.GetString()!)).ToArray():[];
            if(chosen.Length!=retained.Count)return null;
            var columnsText="["+string.Join(",",columns.EnumerateArray().Take(columnCount).Select(x=>x.GetRawText()))+"]";
            var childrenText=chosen.Length==0?"null":"["+string.Join(",",chosen.Select(x=>x.GetRawText()))+"]";
            var edits=new List<(int Start,int End,byte[] Bytes)>();var reader=new Utf8JsonReader(bytes);
            while(reader.Read())
            {
                if(reader.TokenType!=JsonTokenType.PropertyName||reader.CurrentDepth!=1)continue;
                string? name=reader.GetString();if(!reader.Read())return null;
                int start=checked((int)reader.TokenStartIndex);reader.Skip();
                int end=checked((int)reader.BytesConsumed);
                if(name is "columns" or "children")edits.Add((start,end,utf8.GetBytes(name=="columns"?columnsText:childrenText)));
            }
            if(edits.Count!=2)return null;
            using var output=new MemoryStream(bytes.Length);int last=0;
            foreach(var edit in edits.OrderBy(x=>x.Start))
            {
                if(edit.Start<last||edit.End<edit.Start||edit.End>bytes.Length)return null;
                output.Write(bytes.AsSpan(last,edit.Start-last));output.Write(edit.Bytes);last=edit.End;
            }
            output.Write(bytes.AsSpan(last));return utf8.GetString(output.ToArray());
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or OverflowException){return null;}
    }

    internal static Proposal? Project(CatalogSnapshot source,CatalogSnapshot target,ObjectKey table,ImmutableArray<string> selection)
    {
        try
        {
            if(source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||table is not{Kind:ObjectKind.Table,Schema:"dbo",Parent:null}||!Name(table.Name)||
                selection.IsDefault||selection.Length<2||selection.Distinct(Ordinal).Count()!=selection.Length||
                source.Objects.Select(x=>x.Id).Distinct(Ordinal).Count()!=source.Objects.Length||target.Objects.Select(x=>x.Id).Distinct(Ordinal).Count()!=target.Objects.Length)return null;
            var marker=SqlServerSimpleIndexApply.UniqueTableEvidence(table);
            if(!new[]{source,target}.All(s=>s.CoverageLimits.Contains("SQL Server catalog major version: 16")&&
                s.CoverageLimits.Contains(SqlServerEmptySchemaApply.DboPrincipalEvidence)&&s.CoverageLimits.Contains(marker)))return null;
            var contextA=source.CoverageLimits.Single(x=>x.StartsWith(SqlServerExtendedTableExport.ContextPrefix,StringComparison.Ordinal));
            var contextB=target.CoverageLimits.Single(x=>x.StartsWith(SqlServerExtendedTableExport.ContextPrefix,StringComparison.Ordinal));
            if(contextA!=contextB||JsonNode.Parse(contextA[SqlServerExtendedTableExport.ContextPrefix.Length..]) is not JsonObject ctx||
                ctx["compatibilityLevel"]?.GetValue<int>()!=160||ctx["serverDefaultFillFactor"]?.GetValue<int>()!=0||S(ctx,"defaultTableFilegroup")!="PRIMARY"||
                S(ctx,"databaseCollation") is not {Length:>0} coll)return null;
            var schema=new ObjectKey(ObjectKind.Schema,"dbo","dbo");var sa=source.Objects.SingleOrDefault(x=>x.Key==schema);var sb=target.Objects.SingleOrDefault(x=>x.Key==schema);
            if(sa is null||sb is null||!Same(sa,sb)||!SqlServerNullabilityExport.DboSchema(sa))return null;
            var a=source.Objects.SingleOrDefault(x=>x.Key==table);var b=target.Objects.SingleOrDefault(x=>x.Key==table);
            if(a is null||b is null||!a.Supported||!b.Supported||a.UnsupportedReason is not null||b.UnsupportedReason is not null||
                !a.Dependencies.IsEmpty||!b.Dependencies.IsEmpty||
                source.Objects.Concat(target.Objects).Any(o=>o.Key!=table&&o.Key.Kind==ObjectKind.Table&&Fold.Equals(o.Key.Schema,table.Schema)&&Fold.Equals(o.Key.Name,table.Name))||
                JsonNode.Parse(a.Definition) is not JsonObject ar||JsonNode.Parse(b.Definition) is not JsonObject br||
                S(ar,"databaseCollation")!=coll||S(br,"databaseCollation")!=coll||S(ar,"defaultTableFilegroup")!="PRIMARY"||S(br,"defaultTableFilegroup")!="PRIMARY"||
                ar["serverDefaultFillFactor"]?.GetValue<int>()!=0||br["serverDefaultFillFactor"]?.GetValue<int>()!=0||
                !SqlServerAppendNullableColumns.OrdinaryRoot(a,ar)||!SqlServerAppendNullableColumns.OrdinaryRoot(b,br)||
                !SqlServerAppendNullableColumns.Inventory(source,a,ar,out var sourceCols,out var sourceComponents)||
                !SqlServerAppendNullableColumns.Inventory(target,b,br,out var targetCols,out var targetComponents)||
                sourceCols.Length<=targetCols.Length||sourceCols.Length>1024||selection.Length>sourceCols.Length-targetCols.Length||
                targetComponents.Any(x=>!sourceComponents.Any(y=>Same(x,y)))||
                !SqlServerAppendNullableColumns.OldLocalComponents(targetComponents,targetCols)||
                !SqlServerAppendNullableColumns.IndependentlyOrdinary(source,a,sourceComponents)||
                !SqlServerAppendNullableColumns.IndependentlyOrdinary(target,b,targetComponents))return null;
            var all=ImmutableArray.CreateBuilder<NativeScalarColumn>();var old=ImmutableArray.CreateBuilder<NativeScalarColumn>();
            var added=ImmutableArray.CreateBuilder<Entry>();var newComponents=ImmutableArray.CreateBuilder<CatalogObject>();
            var allNew=new HashSet<string>(Ordinal);var names=new HashSet<string>(Fold);var constraintNames=new HashSet<string>(Fold);
            foreach(var comp in sourceComponents.Where(x=>x.Key.Kind==ObjectKind.Constraint))
                if(!Name(comp.Key.Name)||!constraintNames.Add(comp.Key.Name))return null;
            for(int i=0;i<sourceCols.Length;i++)
            {
                var c=sourceCols[i];
                if(!names.Add(c.Key.Name)||JsonNode.Parse(c.Definition) is not JsonObject raw||
                    SqlServerAppendNullableColumns.Column(c,raw,i+1,false) is not {} typed)return null;
                all.Add(typed);
                if(i<targetCols.Length){if(!Same(c,targetCols[i]))return null;old.Add(typed);continue;}
                if(!B(raw,"is_identity",false)||target.Objects.Any(o=>o.Id==c.Id))return null;
                var plain=(JsonObject)raw.DeepClone();plain["defaultDefinition"]=null;
                var definition=SqlServerAdapter.SafeColumnDefinition(c with{Definition=plain.ToJsonString()},false);
                if(definition is null)return null;
                CatalogObject? constraint=null;Literal? literal=null;
                if(S(raw,"defaultDefinition") is {} expr)
                {
                    constraint=sourceComponents.SingleOrDefault(x=>x.Key.Kind==ObjectKind.Constraint&&
                        S(JsonNode.Parse(x.Definition),"type_desc")=="DEFAULT_CONSTRAINT"&&S(JsonNode.Parse(x.Definition),"constraintColumn")==c.Key.Name);
                    if(constraint is null||!Name(constraint.Key.Name)||S(JsonNode.Parse(constraint.Definition),"definition")!=expr||
                        target.Objects.Any(o=>o.Key!=table&&Fold.Equals(o.Key.Schema,table.Schema)&&Fold.Equals(o.Key.Name,constraint.Key.Name)&&
                            o.Key.Kind is not(ObjectKind.Column or ObjectKind.Index or ObjectKind.Schema or ObjectKind.Principal or ObjectKind.Permission))||
                        source.Objects.Any(o=>o.Key!=constraint.Key&&Fold.Equals(o.Key.Schema,table.Schema)&&Fold.Equals(o.Key.Name,constraint.Key.Name)&&
                            o.Key.Kind is not(ObjectKind.Column or ObjectKind.Index or ObjectKind.Schema or ObjectKind.Principal or ObjectKind.Permission))||
                        !allNew.Add(constraint.Id)||BindEffect(typed.Nullable?Operation.AppendNullable:Operation.AppendRequired,table,constraint.Key,
                            all.Take(i).ToImmutableArray(),typed,expr) is not {} effect)return null;
                    literal=effect.Literal;definition+=" CONSTRAINT "+Q(constraint.Key.Name)+" DEFAULT "+literal.Sql;
                    if(effect.Commands is not [var step]||step!="ALTER TABLE "+Q(table.Schema)+"."+Q(table.Name)+" ADD "+definition+";")return null;
                }
                else if(!typed.Nullable||!raw.ContainsKey("defaultDefinition")||raw["defaultDefinition"] is not null)return null;
                if(i<targetCols.Length+selection.Length)
                {
                    added.Add(new(typed,c,constraint,literal,definition));
                    if(constraint is not null)newComponents.Add(constraint);
                }
            }
            if(added.Count!=selection.Length||!added.Select(x=>x.Column.Key.Id).ToHashSet(Ordinal).SetEquals(selection)||
                added.All(x=>x.Literal is null)||sourceComponents.Where(x=>!targetComponents.Any(y=>Same(x,y))).Any(x=>!allNew.Contains(x.Id)))return null;
            // Compare unrelated root metadata exactly. Retain the source's
            // observed native constraint sort order for the selected prefix,
            // not a fabricated ordinal/numeric name sort.
            var rawA=(JsonObject)ar.DeepClone();var rawB=(JsonObject)br.DeepClone();rawA.Remove("columns");rawB.Remove("columns");rawA.Remove("children");rawB.Remove("children");
            if(!JsonNode.DeepEquals(rawA,rawB))return null;
            var oldNames=targetComponents.Where(x=>x.Key.Kind==ObjectKind.Constraint).Select(x=>x.Key.Name).ToHashSet(Ordinal);
            var srcChildren=ar["children"]?.AsArray()??new JsonArray();var dstChildren=br["children"]?.AsArray()??new JsonArray();
            if(!JsonNode.DeepEquals(new JsonArray(srcChildren.Where(x=>oldNames.Contains(S(x,"name")??"")).Select(x=>x?.DeepClone()).ToArray()),dstChildren))return null;
            var retained=oldNames.Union(newComponents.Select(x=>x.Key.Name),Ordinal).ToHashSet(Ordinal);
            var projected=(JsonObject)ar.DeepClone();
            projected["columns"]=new JsonArray(ar["columns"]!.AsArray().Take(targetCols.Length+selection.Length).Select(x=>x?.DeepClone()).ToArray());
            projected["children"]=retained.Count==0?null:new JsonArray(srcChildren.Where(x=>retained.Contains(S(x,"name")??"")).Select(x=>x?.DeepClone()).ToArray());
            var rawProjected=ProjectRawTable(a.Definition,targetCols.Length+selection.Length,retained);
            if(rawProjected is null||!JsonNode.DeepEquals(projected,JsonNode.Parse(rawProjected)))return null;
            var parent=b with{Definition=rawProjected};
            var selected=ImmutableArray.Create(parent).AddRange(added.Select(x=>x.Raw)).AddRange(newComponents);
            var expected=CatalogSnapshot.Create(Engine.SqlServer,target.Objects.Select(x=>x.Key==table?parent:x).Concat(selected.Skip(1)),target.CoverageLimits);
            if(source.Objects.Any(x=>!Child(x,table)&&x.Key!=table&&x.Dependencies.Any(d=>selection.Contains(d)||allNew.Contains(d)))||
                target.Objects.Any(x=>x.Dependencies.Any(d=>selection.Contains(d)||allNew.Contains(d))))return null;
            var sql="ALTER TABLE "+Q(table.Schema)+"."+Q(table.Name)+" ADD "+string.Join(", ",added.Select(x=>x.Definition))+";";
            var ast=new TSql160Parser(true).Parse(new StringReader(sql),out var errors);
            if(errors.Count!=0||ast is not TSqlScript{Batches:[var batch]}||batch.Statements is not [AlterTableAddTableElementStatement statement]||
                statement.Definition.ColumnDefinitions.Count!=added.Count||statement.Definition.TableConstraints.Count!=0)return null;
            var digest=ModelJson.Hash(ModelJson.Serialize(new{Scope="sql_multi_default_append_closed_v1",table,Source=source.Fingerprint,Target=target.Fingerprint,
                Selected=added.Select(x=>new{x.Column,x.Constraint,Value=x.Literal?.ValueSha256,Observed=x.Literal?.ObservedDefinitionSha256,x.Definition}),
                Expected=expected.Fingerprint,Sql=sql}));
            return new(table,old.ToImmutable(),all.ToImmutable(),added.ToImmutable(),targetComponents,sourceComponents,newComponents.ToImmutable(),selected,expected,sql,digest);
        }
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException or FormatException or PlanBlockedException or KeyNotFoundException){return null;}
    }
    internal static RowReview? ReviewRows(Proposal p,ImmutableArray<ImmutableArray<NativeScalarValue>> rows)
    {
        try
        {
            if(rows.IsDefault||p.Added.IsDefaultOrEmpty)return null;
            var before=NativeScalarWitness.Capture(p.Old,ExactRows(p.Old,rows),Limit,projection:Projection);
            var expectedRows=rows.Select(row=>row.AddRange(p.Added.Select(x=>x.Historical)));
            var expected=NativeScalarWitness.Capture(p.After,ExactRows(p.After,expectedRows),Limit,projection:Projection);
            var effects=p.Added.Select(x=>new ColumnEffect(x.Column.Key.Id,x.Column.Nullable,x.Literal?.ValueSha256,before.RowCount)).ToImmutableArray();
            long historicalCells=checked((long)before.RowCount*p.Added.Count(x=>!x.Column.Nullable));
            var digest=EffectDigest(p,before,expected,effects,historicalCells);
            return new(p,before,expected,effects,historicalCells,digest);
        }
        catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException or OverflowException){return null;}
    }
    static string EffectDigest(Proposal p,NativeScalarRowWitness before,NativeScalarRowWitness expected,ImmutableArray<ColumnEffect> effects,long historicalCells)=>
        ModelJson.Hash(ModelJson.Serialize(new{Scope="sql_multi_default_append_effect_v1",p.Digest,Before=before,Expected=expected,Effects=effects,RequiredHistoricalCells=historicalCells}));
    static bool ValidReview(RowReview r)
    {
        try
        {
            var p=r.Proposal;
            if(!NativeScalarContract.IsDigest(p.Digest)||r.Before.RowCount<0||r.Before.RowCount>Limit.MaxRows||
                r.Expected.RowCount!=r.Before.RowCount||r.Before.ByteCount<0||r.Expected.ByteCount<0||
                r.Before.ByteCount>Limit.MaxBytes||r.Expected.ByteCount>Limit.MaxBytes||!NativeScalarContract.IsDigest(r.Before.ValueSha256)||
                !NativeScalarContract.IsDigest(r.Expected.ValueSha256))return false;
            var before=NativeScalarWitness.Capture(p.Old,[],Limit,projection:Projection);
            var after=NativeScalarWitness.Capture(p.After,[],Limit,projection:Projection);
            var effects=p.Added.Select(x=>new ColumnEffect(x.Column.Key.Id,x.Column.Nullable,x.Literal?.ValueSha256,r.Before.RowCount));
            return before.ShapeSha256==r.Before.ShapeSha256&&before.ColumnSemanticsSha256==r.Before.ColumnSemanticsSha256&&
                after.ShapeSha256==r.Expected.ShapeSha256&&after.ColumnSemanticsSha256==r.Expected.ColumnSemanticsSha256&&r.Effects.SequenceEqual(effects)&&
                r.RequiredHistoricalCells==checked((long)r.Before.RowCount*p.Added.Count(x=>!x.Column.Nullable))&&
                EffectDigest(p,r.Before,r.Expected,r.Effects,r.RequiredHistoricalCells)==r.ConfirmationSha256;
        }
        catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException or OverflowException){return false;}
    }
    internal static bool Accepts(RowReview r,Consent c)=>ValidReview(r)&&c.Reviewed&&c.BackupConfirmed&&c.MaintenanceConfirmed&&c.ConfirmationSha256==r.ConfirmationSha256&&
        c.RowCount==r.Before.RowCount&&c.RequiredHistoricalCells==r.RequiredHistoricalCells&&c.HistoricalEffectConfirmed==r.Proposal.RequiresHistoricalConfirmation;
    internal static bool Accepts(Review r,Consent c)=>c.NativeReviewSha256==r.Digest&&Accepts(r.Historical,c);
    internal static bool VerifyRows(RowReview review,ImmutableArray<ImmutableArray<NativeScalarValue>> rows)
    {
        try
        {
            if(rows.IsDefault||!ValidReview(review))return false;
            var actual=NativeScalarWitness.Capture(review.Proposal.After,ExactRows(review.Proposal.After,rows),Limit,projection:Projection);
            return !rows.IsDefault&&actual.ShapeSha256==review.Expected.ShapeSha256&&NativeScalarWitness.SameValues(review.Expected,actual);
        }
        catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException){return false;}
    }
    static SqlCommand Query(SqlConnection db,SqlTransaction tx,string sql){var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=45;q.CommandText=sql;return q;}
    static void Need(bool ok,string code){if(!ok)throw new PlanBlockedException(code,"Exact closed multi-column DEFAULT append evidence unavailable.");}
    static async Task<ImmutableArray<ImmutableArray<NativeScalarValue>>> Rows(SqlConnection db,SqlTransaction tx,ObjectKey table,ImmutableArray<NativeScalarColumn> shapes,bool locked,CancellationToken token)
    {
        Need(tx.Connection==db&&(!locked||tx.IsolationLevel==IsolationLevel.Serializable),"multi_default_transaction");
        var expressions=shapes.Select(s=>NativeScalarContract.IsText(s.Type.Kind)||NativeScalarContract.IsBinary(s.Type.Kind)?"CONVERT(varbinary(8000),"+Q(s.Key.Name)+")":Q(s.Key.Name));
        await using var q=Query(db,tx,"SELECT TOP (10001) "+string.Join(",",expressions)+" FROM "+Q(table.Schema)+"."+Q(table.Name)+(locked?" WITH (TABLOCKX,HOLDLOCK)":"")+";");
        await using var reader=await q.ExecuteReaderAsync(token);var rows=ImmutableArray.CreateBuilder<ImmutableArray<NativeScalarValue>>();long bytes=0;
        while(await reader.ReadAsync(token))
        {
            Need(rows.Count<Limit.MaxRows,"multi_default_row_limit");var row=ImmutableArray.CreateBuilder<NativeScalarValue>();
            for(int i=0;i<shapes.Length;i++){var v=SqlServerTypedDefaultNative.Value(reader,i,shapes[i].Type);bytes+=5+(v.Bytes.IsDefault?(v.Text?.Length??0)*3:v.Bytes.Length);Need(bytes<=Limit.MaxBytes,"multi_default_row_limit");row.Add(v);}
            rows.Add(row.ToImmutable());
        }
        return rows.ToImmutable();
    }
    internal static async Task<Side?> Read(SqlConnection db,SqlTransaction tx,Proposal p,CatalogSnapshot expected,bool source,bool after,bool locked,CancellationToken token,Action<string>? diagnostic=null)
    {
        Side? Reject(string reason){diagnostic?.Invoke(reason);return null;}
        if(source&&after)return Reject("invalid_observation_scope");
        var columns=source?p.SourceColumns:after?p.After:p.Old;
        var components=source?p.SourceComponents:after?p.OldComponents.AddRange(p.NewComponents):p.OldComponents;
        // Writer obtains the full table lock before native catalogue and
        // dependency observation, not after reviewing stale metadata.
        var values=await Rows(db,tx,p.Table,columns,locked,token);
        var native=await SqlServerAppendNullableColumns.ReadShape(db,tx,p.Table,expected,columns,components,token,diagnostic);
        if(native is null)return null;
        var actual=ImmutableArray.CreateBuilder<NativeDefault>();
        await using(var q=Query(db,tx,"""
SELECT d.object_id,d.parent_object_id,d.parent_column_id,d.name,d.definition,CONVERT(int,COLLATIONPROPERTY(c.collation_name,'CodePage'))
FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id AND c.default_object_id=d.object_id
WHERE d.parent_object_id=@oid AND d.is_system_named=0 ORDER BY d.object_id;
"""))
        {
            q.Parameters.Add("@oid",SqlDbType.Int).Value=native.Native.Id;
            await using var r=await q.ExecuteReaderAsync(token);
            while(await r.ReadAsync(token))
            {
                if(actual.Count>=1024||Enumerable.Range(0,5).Any(r.IsDBNull))return Reject("native_default_inventory");
                actual.Add(new(r.GetInt32(0),r.GetInt32(1),r.GetInt32(2),r.GetString(3),r.GetString(4),r.IsDBNull(5)?null:r.GetInt32(5)));
            }
        }
        var defaults=components.Where(x=>x.Key.Kind==ObjectKind.Constraint&&S(JsonNode.Parse(x.Definition),"type_desc")=="DEFAULT_CONSTRAINT").ToArray();
        if(actual.Count!=defaults.Length)return Reject("native_default_count");
        foreach(var d in actual)
        {
            var obj=defaults.SingleOrDefault(x=>x.Key.Name==d.Name);var col=columns.SingleOrDefault(x=>x.Ordinal==d.ColumnId);
            if(obj is null||col is null||d.TableId!=native.Native.Id||S(JsonNode.Parse(obj.Definition),"definition")!=d.Definition||
                S(JsonNode.Parse(obj.Definition),"constraintColumn")!=col.Key.Name||!native.Native.Columns.Any(c=>c.Id==d.ColumnId&&c.DefaultId==d.Id))return Reject("native_default_association");
            // New ANSI literal semantics limited to the independently modeled
            // ASCII-compatible codepage of the existing typed literal parser.
            if(col.Type.Kind is NativeScalarKind.Char or NativeScalarKind.VarChar&&p.SourceColumns.Skip(p.Old.Length).Any(c=>c.Key==col.Key)&&
                d.CodePage is not (1252 or 65001))return Reject("native_default_codepage");
        }
        string security,allocation;
        await using(var q=Query(db,tx,"""
SELECT class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,permission_name,state FROM sys.database_permissions
ORDER BY class,major_id,minor_id,grantee_principal_id,grantor_principal_id,type,state FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT principal_id,name,type,default_schema_name,CONVERT(varchar(256),sid,2) AS sid,owning_principal_id,authentication_type,is_fixed_role
FROM sys.database_principals ORDER BY principal_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT role_principal_id,member_principal_id FROM sys.database_role_members ORDER BY role_principal_id,member_principal_id FOR JSON PATH,INCLUDE_NULL_VALUES;
SELECT p.index_id,p.partition_number,a.allocation_unit_id,a.type,a.container_id,a.data_space_id
FROM sys.partitions p JOIN sys.allocation_units a ON (a.type IN(1,3) AND a.container_id=p.hobt_id) OR (a.type=2 AND a.container_id=p.partition_id)
WHERE p.object_id=@oid ORDER BY p.index_id,p.partition_number,a.allocation_unit_id FOR JSON PATH,INCLUDE_NULL_VALUES;
"""))
        {
            q.Parameters.Add("@oid",SqlDbType.Int).Value=native.Native.Id;
            await using(var visible=Query(db,tx,"SELECT CASE WHEN HAS_PERMS_BY_NAME('sys.allocation_units','OBJECT','SELECT')=1 THEN 1 ELSE 0 END;"))
                if(await visible.ExecuteScalarAsync(token)is not 1)return Reject("allocation_visibility");
            _=await SqlServerAdapter.ObserveNullabilityPermissions(db,tx,native.Catalog,token);
            var parts=new List<string>();await using var r=await q.ExecuteReaderAsync(token);
            do{var text=new System.Text.StringBuilder();while(await r.ReadAsync(token)){if(r.IsDBNull(0))return Reject("acl_allocation_missing");text.Append(r.GetString(0));if(text.Length>8*1024*1024)return Reject("acl_allocation_bound");}
                var value=text.Length==0?"[]":text.ToString();if(JsonNode.Parse(value)is not JsonArray)return Reject("acl_allocation_shape");parts.Add(value);
            }while(await r.NextResultAsync(token));
            if(parts.Count!=4)return Reject("acl_allocation_inventory");security=ModelJson.Hash(ModelJson.Serialize(parts.Take(3)));allocation=ModelJson.Hash(parts[3]);
        }
        return new(native,actual.ToImmutable(),security,allocation,NativeScalarWitness.Capture(columns,ExactRows(columns,values),Limit,projection:Projection),values);
    }
    static string Digest(Side s)=>ModelJson.Hash(ModelJson.Serialize(new{s.Native.Catalog.Fingerprint,s.Native.Physical.Identity,
        Objects=s.Native.Physical.Objects.OrderBy(x=>x.Key,Ordinal).Select(x=>x.Value),s.Native.Native,s.Defaults,s.SecuritySha256,s.AllocationSha256,s.Rows}));
    internal static bool Same(Side? a,Side? b)=>a is not null&&b is not null&&Digest(a)==Digest(b)&&SqlServerDropExport.SameObservation(a.Native.Physical,b.Native.Physical);
    // Planning.CreatePlan commits to a canonical exact ID set (sorted by
    // ordinal string comparer), while Project binds the selected SQL suffix
    // and effects in observed native ordinal order. The fresh Web request
    // uses plan.Requested, not the arbitrary arrival order of the initial
    // request. Hash the complete ID array in the same canonical order; do
    // not deduplicate, replace, widen or reorder native ordinal effects.
    internal static string ReviewDigest(Proposal p,ComparisonReport report,SelectionRequest request,Side source,Side target,RowReview historical)=>
        ModelJson.Hash(ModelJson.Serialize(new{p.Digest,report.SourceEndpoint,report.TargetEndpoint,
            ObjectIds=request.ObjectIds.Order(Ordinal).ToImmutableArray(),Source=Digest(source),Target=Digest(target),historical.ConfirmationSha256}));
    internal static async Task<Review?> Capture(ComparisonReport report,SelectionRequest request,ObjectKey table,SqlConnection source,SqlTransaction st,
        SqlConnection target,SqlTransaction tt,CancellationToken token)
    {
        Planning.ValidateFingerprints(report,request);
        if(source==target||report.Engine!=Engine.SqlServer||report.SourceEndpoint is null||report.TargetEndpoint is null||report.SourceEndpoint==report.TargetEndpoint||
            request.SourceEndpoint!=report.SourceEndpoint||request.TargetEndpoint!=report.TargetEndpoint||request.AllowDestructive||
            Project(report.Source,report.Target,table,request.ObjectIds) is not {} p||
            p.Added.Any(x=>report.Differences.SingleOrDefault(d=>d.Id==x.Column.Key.Id) is not {Action:ChangeAction.Add,TargetDefinition:null} d||
                d.Key!=x.Column.Key||d.Risks.IsDefault||d.Risks.Contains(Risk.PossibleDataLoss)||!d.Dependencies.IsEmpty))return null;
        var a=await Read(source,st,p,report.Source,true,false,false,token);var b=await Read(target,tt,p,report.Target,false,false,false,token);
        if(a is null||b is null||!SqlServerDropExport.Distinct(a.Native.Physical.Identity,b.Native.Physical.Identity)||
            a.Native.Physical.Identity!.Database!=report.SourceEndpoint.Database||b.Native.Physical.Identity!.Database!=report.TargetEndpoint.Database||
            ReviewRows(p,b.Values) is not {} historical)return null;
        var digest=ReviewDigest(p,report,request,a,b,historical);
        return new(p,a,b,historical,digest);
    }
    internal static bool After(Review r,Side? side)=>AfterFailure(r,side) is null;
    // Fixed diagnostic vocabulary. Same strict conjunction as the original
    // postcondition; no hashes, values, names or SQL are emitted on rejection.
    internal static string? AfterFailure(Review r,Side? side)
    {
        if(side is null)return "observation_missing";
        if(side.Native.Catalog.Fingerprint!=r.Proposal.ExpectedTarget.Fingerprint)return "catalog";
        if(side.Native.Physical.Identity!=r.Target.Native.Physical.Identity||!side.Native.Physical.DdlSafe)return "physical_database";
        if(side.SecuritySha256!=r.Target.SecuritySha256)return "security";
        if(side.AllocationSha256!=r.Target.AllocationSha256)return "allocation";
        if(side.Native.Physical.Objects.Count!=r.Target.Native.Physical.Objects.Count)return "physical_object_count";
        if(!VerifyRows(r.Historical,side.Values))return HistoricalFailure(r.Historical,side.Values);
        var b=r.Target.Native.Native;var n=side.Native.Native;
        if(n.Id!=b.Id||n.SchemaId!=b.SchemaId||n.Created!=b.Created||n.Filegroup!=b.Filegroup)return "table_identity";
        if(n.MaxColumnId!=b.MaxColumnId+r.Proposal.Added.Length)return "ordinal_high_water";
        if(!n.Columns.Take(b.Columns.Length).SequenceEqual(b.Columns))return "old_native_columns";
        if(!b.Children.All(c=>n.Children.Contains(c))||n.Children.Length!=b.Children.Length+r.Proposal.NewComponents.Length)return "native_children";
        if(!n.Indexes.SequenceEqual(b.Indexes))return "native_indexes";
        if(!n.Partitions.SequenceEqual(b.Partitions))return "native_partitions";
        if(!n.Keys.SequenceEqual(b.Keys))return "native_index_columns";
        if(!n.Statistics.SequenceEqual(b.Statistics))return "native_statistics";
        if(!r.Target.Defaults.All(x=>side.Defaults.Contains(x)))return "existing_named_defaults";
        foreach(var entry in r.Proposal.Added.Where(x=>x.Constraint is not null))
        {
            var d=side.Defaults.SingleOrDefault(x=>x.Name==entry.Constraint!.Key.Name);
            var src=r.Source.Defaults.SingleOrDefault(x=>x.Name==entry.Constraint!.Key.Name);
            if(d is null||src is null||d.ColumnId!=entry.Column.Ordinal)return "added_default_association";
            if(d.Definition!=src.Definition)return "added_default_definition";
            if(d.CodePage!=src.CodePage)return "added_default_codepage";
        }
        if(!r.Target.Native.Physical.Objects.All(x=>side.Native.Physical.Objects.TryGetValue(x.Key,out var current)&&
            (x.Key==r.Proposal.Table.Id?!string.IsNullOrWhiteSpace(current.Modified)&&string.CompareOrdinal(current.Modified,x.Value.Modified)>=0&&
                     (current with{Modified=x.Value.Modified})==x.Value:current==x.Value)))return "physical_objects";
        return null;
    }
    internal static string HistoricalFailure(RowReview review,ImmutableArray<ImmutableArray<NativeScalarValue>> rows)
    {
        try
        {
            if(rows.IsDefault||rows.Length!=review.Before.RowCount)return "historical_row_count";
            if(rows.Any(row=>row.IsDefault||row.Length!=review.Proposal.After.Length||row.Any(cell=>cell is null)))return "historical_width";
            int old=review.Proposal.Old.Length;
            var prefix=rows.Select(row=>row.Take(old).ToImmutableArray());
            var witness=NativeScalarWitness.Capture(review.Proposal.Old,ExactRows(review.Proposal.Old,prefix),Limit,projection:Projection);
            if(witness.ShapeSha256!=review.Before.ShapeSha256||!NativeScalarWitness.SameValues(review.Before,witness))return "old_tuple_bytes";
            var expected=review.Proposal.Added.Select(x=>x.Historical).ToImmutableArray();
            static bool SameCell(NativeScalarValue a,NativeScalarValue b)=>a.Kind==b.Kind&&a.Text==b.Text&&a.Scale==b.Scale&&
                a.Bytes.IsDefault==b.Bytes.IsDefault&&(a.Bytes.IsDefault||a.Bytes.AsSpan().SequenceEqual(b.Bytes.AsSpan()));
            if(rows.Any(row=>row.Skip(old).Zip(expected).Any(x=>!SameCell(x.First,x.Second))))return "appended_native_value";
            return "historical_witness";
        }
        catch(Exception e) when(e is PlanBlockedException or InvalidOperationException or ArgumentException){return "historical_unavailable";}
    }

    static async Task CheckWriter(Review r,SqlConnection db,SqlTransaction tx,CancellationToken token)
    {
        Need(tx.Connection==db&&tx.IsolationLevel==IsolationLevel.Serializable,"multi_default_transaction");
        await using var q=Query(db,tx,"SELECT CASE WHEN ("+SqlServerCatalogVisibility.CompleteMetadataQuery+")=1 AND XACT_STATE()=1"+
            " AND IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND SUSER_SID()=SUSER_SID(ORIGINAL_LOGIN()) AND OBJECT_ID(@name,'U')=@id"+
            " AND HAS_PERMS_BY_NAME(@name,'OBJECT','ALTER')=1 AND HAS_PERMS_BY_NAME(@name,'OBJECT','SELECT')=1"+
            (r.Proposal.RequiresHistoricalConfirmation?" AND HAS_PERMS_BY_NAME(@name,'OBJECT','UPDATE')=1":"")+" THEN 1 ELSE 0 END;");
        q.Parameters.Add("@name",SqlDbType.NVarChar,517).Value=Q(r.Proposal.Table.Schema)+"."+Q(r.Proposal.Table.Name);
        q.Parameters.Add("@id",SqlDbType.Int).Value=r.Target.Native.Native.Id;
        Need(await q.ExecuteScalarAsync(token)is 1,"multi_default_writer");
    }
    internal static async Task<Witness> VerifyBefore(Review r,Consent consent,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        Need(source!=writer&&st.Connection==source&&Accepts(r,consent)&&r.Consume(),"multi_default_consent");
        await CheckWriter(r,writer,wt,token);
        var b=await Read(writer,wt,r.Proposal,r.Target.Native.Catalog,false,false,true,token);
        var a=await Read(source,st,r.Proposal,r.Source.Native.Catalog,true,false,false,token);
        Need(Same(r.Target,b)&&Same(r.Source,a),"multi_default_stale");return new(r,writer,wt);
    }
    internal static async Task VerifyAfter(Review r,Witness w,SqlConnection source,SqlTransaction st,SqlConnection writer,SqlTransaction wt,CancellationToken token)
    {
        Need(w.Review==r&&w.Writer==writer&&w.Transaction==wt&&w.After is null,"multi_default_witness");
        await CheckWriter(r,writer,wt,token);
        string? targetFailure=null,sourceFailure=null;
        var b=await Read(writer,wt,r.Proposal,r.Proposal.ExpectedTarget,false,true,true,token,reason=>targetFailure=reason);
        var a=await Read(source,st,r.Proposal,r.Source.Native.Catalog,true,false,false,token,reason=>sourceFailure=reason);
        Need(Same(r.Source,a),"multi_default_postcondition_after_source_"+(sourceFailure??"changed"));
        var failure=AfterFailure(r,b);
        Need(failure is null,"multi_default_postcondition_after_target_"+(targetFailure??failure??"changed"));w.After=b;
    }
    internal static async Task VerifyRolledBack(Review r,Witness w,SqlConnection read,SqlTransaction tx,CancellationToken token)=>
        Need(w.Review==r&&w.After is not null&&Same(r.Target,await Read(read,tx,r.Proposal,r.Target.Native.Catalog,false,false,false,token)),"multi_default_rollback");
    internal static async Task VerifyCommitted(Review r,Witness w,SqlConnection read,SqlTransaction tx,CancellationToken token)=>
        Need(w.Review==r&&w.After is not null&&Same(w.After,await Read(read,tx,r.Proposal,r.Proposal.ExpectedTarget,false,true,false,token))&&After(r,w.After),"multi_default_commit");
}
