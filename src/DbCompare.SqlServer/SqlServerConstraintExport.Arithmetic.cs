using System.Globalization;
using System.Text.Json.Nodes;
using DbCompare.Core;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DbCompare.SqlServer;

internal static partial class SqlServerConstraintExport
{
    // Independent gate; no runtime configuration can open the scope.
    internal static bool NativeArithmeticCheckGatePassed=>true;
    private static ScalarExpression ArithUnwrap(ScalarExpression e)
    {
        while(e is ParenthesisExpression p)e=p.Expression;
        return e;
    }
    private static BooleanExpression ArithUnwrapBool(BooleanExpression e)
    {
        while(e is BooleanParenthesisExpression p)e=p.Expression;
        return e;
    }
    private static bool SignedInt(ScalarExpression e,out int value)
    {
        value=0;var sign=1;e=ArithUnwrap(e);
        if(e is UnaryExpression u)
        {
            if(u.UnaryExpressionType is not (UnaryExpressionType.Positive or UnaryExpressionType.Negative))return false;
            sign=u.UnaryExpressionType==UnaryExpressionType.Negative?-1:1;e=ArithUnwrap(u.Expression);
        }
        if(e is not IntegerLiteral l||l.Value.Length is <1 or >7||!int.TryParse(l.Value,NumberStyles.None,CultureInfo.InvariantCulture,out var parsed)||parsed>1_000_000)return false;
        value=sign*parsed;return true;
    }
    // Closed grammar: one actual native int column, one bounded integer
    // arithmetic operand and one bounded integer comparison literal. No
    // arbitrary SQL, nested arithmetic, functions, subquery, cast or division.
    internal static bool ArithmeticPredicate(BooleanExpression e,string name)
    {
        if(ArithUnwrapBool(e) is not BooleanComparisonExpression cmp||cmp.ComparisonType is not
            (BooleanComparisonType.Equals or BooleanComparisonType.GreaterThan or BooleanComparisonType.LessThan or BooleanComparisonType.GreaterThanOrEqualTo or BooleanComparisonType.LessThanOrEqualTo or BooleanComparisonType.NotEqualToBrackets or BooleanComparisonType.NotEqualToExclamation)||
            !SignedInt(cmp.SecondExpression,out _)||ArithUnwrap(cmp.FirstExpression) is not BinaryExpression binary||
            binary.BinaryExpressionType is not (BinaryExpressionType.Add or BinaryExpressionType.Subtract or BinaryExpressionType.Multiply or BinaryExpressionType.Modulo)||
            ArithUnwrap(binary.FirstExpression) is not ColumnReferenceExpression column||column.ColumnType!=ColumnType.Regular||
            column.MultiPartIdentifier?.Identifiers.Count!=1||column.MultiPartIdentifier.Identifiers[0].Value!=name||!SignedInt(binary.SecondExpression,out var operand))return false;
        return binary.BinaryExpressionType!=BinaryExpressionType.Modulo||operand>0;
    }
    internal static bool IsArithmeticCheck(CatalogObject o)
    {
        if(o.Key.Kind!=ObjectKind.Constraint||o.Key.Parent is null)return false;
        try
        {
            var c=JsonNode.Parse(o.Definition);if(Text(c,"type_desc")!="CHECK_CONSTRAINT"||Text(c,"constraintColumn") is not {Length:>0} name||Text(c,"definition") is not { } definition)return false;
            var sql="ALTER TABLE "+Qualified(o.Key)+" WITH CHECK ADD CONSTRAINT "+Q(o.Key.Name)+" CHECK "+definition+";";
            return ParseConstraint(sql,o.Key.Name) is CheckConstraintDefinition check&&ArithmeticPredicate(check.CheckCondition,name);
        }
        catch(Exception ex) when(ex is System.Text.Json.JsonException or InvalidOperationException or ArgumentException or FormatException){return false;}
    }
    private static bool ArithmeticCheckAdmission(CatalogSnapshot source,CatalogSnapshot target,CatalogObject constraint,CatalogObject sourceTable,CatalogObject targetTable,JsonObject a,JsonObject b,JsonObject c,CheckConstraintDefinition check)
    {
        if(!NativeArithmeticCheckGatePassed||source.Engine!=Engine.SqlServer||target.Engine!=Engine.SqlServer||
            !source.CoverageLimits.Contains("SQL Server catalog major version: 16")||!target.CoverageLimits.Contains("SQL Server catalog major version: 16")||
            Text(c,"constraintColumn") is not {Length:>0} name||!ArithmeticPredicate(check.CheckCondition,name)||
            a["columns"] is not JsonArray {Count:1} ac||b["columns"] is not JsonArray {Count:1} bc||!JsonNode.DeepEquals(ac,bc)||ac[0] is not JsonObject col||
            Text(col,"name")!=name||Text(col,"typeName")!="int"||col["is_nullable"] is not JsonValue n||!n.TryGetValue<bool>(out var nullable)||!nullable||
            !IntIs(col,"max_length",4)||!IntIs(col,"precision",10)||!IntIs(col,"scale",0)||!IntIs(col,"ordinal",1)||!col.ContainsKey("collation_name")||col["collation_name"] is not null||
            !SqlServerNullabilityExport.OrdinaryTable(targetTable,b)||KnownArray(a,"children") is not {Count:1} children||!JsonNode.DeepEquals(children[0],c)||
            KnownArray(a,"indexes") is not {Count:0}||!constraint.Dependencies.SequenceEqual([sourceTable.Id]))return false;
        var table=sourceTable.Key;var key=new ObjectKey(ObjectKind.Column,table.Schema,name,table.Name);var sc=source.Objects.SingleOrDefault(x=>x.Id==key.Id);var tc=target.Objects.SingleOrDefault(x=>x.Id==key.Id);
        if(sc is not {Supported:true}||tc is not {Supported:true}||!JsonNode.DeepEquals(JsonNode.Parse(sc.Definition),col)||!JsonNode.DeepEquals(JsonNode.Parse(tc.Definition),col)||
            !sc.Dependencies.SequenceEqual([table.Id])||!tc.Dependencies.SequenceEqual([table.Id]))return false;
        bool Child(CatalogObject x)=>x.Key.Schema==table.Schema&&x.Key.Parent==table.Name;
        if(!source.Objects.Where(Child).Select(x=>x.Id).ToHashSet(StringComparer.Ordinal).SetEquals([key.Id,constraint.Id])||
            !target.Objects.Where(Child).Select(x=>x.Id).ToHashSet(StringComparer.Ordinal).SetEquals([key.Id]))return false;
        var stripped=(JsonObject)a.DeepClone();stripped["children"]=b["children"]?.DeepClone();stripped["indexes"]=b["indexes"]?.DeepClone();
        if(!JsonNode.DeepEquals(stripped,b)||!SqlServerNullabilityExport.OrdinaryTable(sourceTable,stripped))return false;
        var strippedSource=CatalogSnapshot.Create(source.Engine,source.Objects.Where(x=>x.Id!=constraint.Id).Select(x=>x.Id==table.Id?x with{Definition=stripped.ToJsonString()}:x),source.CoverageLimits);
        return SqlServerNullabilityExport.Independent(strippedSource,table)&&SqlServerNullabilityExport.Independent(target,table);
    }
}
