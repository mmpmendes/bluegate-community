using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using DbCompare.Core;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DbCompare.SqlServer;

// Closed F1-03 typed literal vocabulary. No default expressions, functions,
// casts, runtime evaluation, native catalogue proof or product admission.
// F1-04 may reuse the literal leaf contract but must separately prove its AST,
// native return type/semantics/dependencies and deterministic result.
internal static class SqlServerTypedLiteralDefault
{
    internal enum Operation { ExistingAdd, ExistingReplace, AppendNullable, AppendRequired, AppendNullableWithValues }
    internal enum HistoricalEffect { PreserveRows, AppendNull, AppendLiteral }
    internal sealed record Literal(NativeScalarSpec Type,NativeScalarValue Value,string Sql,string ObservedDefinitionSha256,string ValueSha256)
    { internal bool CanApply=>false; }
    internal sealed record Effect(ObjectKey Table,ObjectKey Constraint,Operation Operation,HistoricalEffect Historical,
        ImmutableArray<NativeScalarColumn> Before,ImmutableArray<NativeScalarColumn> After,NativeScalarColumn Column,Literal Literal,
        Literal? OldLiteral,ImmutableArray<string> Commands,string EffectIdentitySha256)
    {
        internal bool CanApply=>false;
        internal bool RequiresHistoricalConfirmation=>Historical==HistoricalEffect.AppendLiteral;
    }
    internal sealed record RowReview(Effect Effect,NativeScalarRowWitness Before,string? ConfirmationSha256)
    { internal bool CanApply=>false; }
    private static readonly StringComparer Ordinal=StringComparer.Ordinal;
    private static readonly StringComparer Fold=StringComparer.OrdinalIgnoreCase;
    private static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
    private static readonly Encoding Utf16=new UnicodeEncoding(false,false,true);
    private static string Q(string s)=>"["+s.Replace("]","]]",StringComparison.Ordinal)+"]";
    private static string StringSql(string value,bool national=false)=>(national?"N":"")+"'"+value.Replace("'","''",StringComparison.Ordinal)+"'";
    private static string N(int i)=>i.ToString(Invariant);
    private static bool Name(string? s)
    {
        if(string.IsNullOrWhiteSpace(s)||s.Length>128||s.Any(c=>char.IsControl(c)||c is '\u2028' or '\u2029')||
            s.StartsWith("<system-generated:",StringComparison.Ordinal))return false;
        try{_=new UTF8Encoding(false,true).GetByteCount(s);return true;}catch(EncoderFallbackException){return false;}
    }
    private static bool Finite(NativeScalarSpec type)=>type.Engine==Engine.SqlServer&&!type.Unbounded&&
        (type.Collation is null||type.Collation.Schema==""&&Name(type.Collation.Name)&&
         Regex.IsMatch(type.Collation.Name,@"\A[A-Za-z0-9_]+\z",RegexOptions.CultureInvariant));

    private static ScalarExpression? Ast(string observed)
    {
        // A bounded single structural statement. Comments outside literals
        // are deliberately excluded, but characters inside a string token
        // have normal SQL string semantics and cannot inject a statement.
        using var r=new StringReader("ALTER TABLE [probe].[probe] ADD CONSTRAINT [probe] DEFAULT "+observed+" FOR [probe];");
        var fragment=new TSql160Parser(true).Parse(r,out var errors);
        if(errors.Count!=0||fragment is not TSqlScript{Batches:[var batch]}||
            fragment.ScriptTokenStream.Any(t=>t.TokenType is TSqlTokenType.SingleLineComment or TSqlTokenType.MultilineComment)||
            batch.Statements is not [AlterTableAddTableElementStatement add]||
            add.Definition.ColumnDefinitions.Count!=0||
            add.Definition.TableConstraints is not [DefaultConstraintDefinition{WithValues:false,Column.Value:"probe"} d]||
            d.ConstraintIdentifier?.Value!="probe")return null;
        return d.Expression;
    }
    private static ScalarExpression Unwrap(ScalarExpression e)
    {while(e is ParenthesisExpression p)e=p.Expression;return e;}
    // A single sign around one literal is allowed, never arithmetic,
    // nested unary signs, CAST/CONVERT or expression folding.
    private static (int Sign,string Token)? Number(ScalarExpression e)
    {
        e=Unwrap(e);int sign=1;
        if(e is UnaryExpression u&&u.UnaryExpressionType is UnaryExpressionType.Positive or UnaryExpressionType.Negative)
        {sign=u.UnaryExpressionType==UnaryExpressionType.Negative?-1:1;e=Unwrap(u.Expression);}
        return e switch{IntegerLiteral i=>(sign,i.Value),NumericLiteral n=>(sign,n.Value),_=>null};
    }
    private static (NativeScalarValue Value,string Sql)? Integer(NativeScalarSpec type,ScalarExpression ast)
    {
        if(Number(ast) is not {} n||!Regex.IsMatch(n.Token,@"\A(?:0|[1-9][0-9]{0,18})\.?\z",RegexOptions.CultureInvariant))return null;
        bool dot=n.Token.EndsWith(".",StringComparison.Ordinal);
        if(!BigInteger.TryParse(dot?n.Token[..^1]:n.Token,NumberStyles.None,Invariant,out var magnitude)||
            dot&&magnitude<=int.MaxValue)return null;
        var value=n.Sign*magnitude;
        if(type.Kind==NativeScalarKind.Bit)
            return value==0||value==1?(NativeScalarValue.Boolean(value==1),value.ToString(Invariant)):null;
        var (min,max)=NativeScalarContract.IntegerRange(type);
        return value>=min&&value<=max?(NativeScalarValue.Integer((long)value),value.ToString(Invariant)):null;
    }
    private static (NativeScalarValue Value,string Sql)? Numeric(NativeScalarSpec s,ScalarExpression ast)
    {
        if(Number(ast) is not {} n||!Regex.IsMatch(n.Token,@"\A(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)\z",RegexOptions.CultureInvariant))return null;
        var whole=n.Token.Split('.');
        var digits=string.Concat(whole);var inputScale=whole.Length==2?whole[1].Length:0;
        if(digits.Length is <1 or >38||!BigInteger.TryParse(digits,NumberStyles.None,Invariant,out var coefficient))return null;
        var declared=s.Scale!.Value;
        if(inputScale>declared)
        {
            var divisor=BigInteger.Pow(10,inputScale-declared);
            coefficient=BigInteger.DivRem(coefficient,divisor,out var remainder);
            if(remainder!=0)return null; // no rounding
        }
        else coefficient*=BigInteger.Pow(10,declared-inputScale);
        if(coefficient>=BigInteger.Pow(10,s.Precision!.Value))return null;
        coefficient*=n.Sign;
        var signed=coefficient.ToString(Invariant);
        var abs=BigInteger.Abs(coefficient).ToString(Invariant).PadLeft(declared+1,'0');
        string rendered=(coefficient.Sign<0?"-":"")+(declared==0?abs:abs[..^declared]+"."+abs[^declared..]);
        return (NativeScalarValue.ExactNumeric(signed,declared),rendered);
    }
    private static (NativeScalarValue Value,string Sql)? Text(NativeScalarSpec s,ScalarExpression ast)
    {
        if(ast is not StringLiteral literal||literal.Value.Any(char.IsControl))return null;
        var unicode=s.Kind is NativeScalarKind.NChar or NativeScalarKind.NVarChar;
        var fixedWidth=s.Kind is NativeScalarKind.Char or NativeScalarKind.NChar;
        if(literal.IsNational!=unicode||!unicode&&literal.Value.Any(c=>c>127))return null;
        var bytes=unicode?Utf16.GetBytes(literal.Value):Encoding.ASCII.GetBytes(literal.Value);
        int units=unicode?bytes.Length/2:bytes.Length;
        if(units>s.Length||fixedWidth&&units!=s.Length)return null;
        // Restricted first proof scope: ASCII single-byte text only. Native
        // codepage/collation roundtrip evidence must extend this later.
        // Fixed-width literals must already fit exactly, never infer padding.
        return (NativeScalarValue.NativeBytes(bytes.ToImmutableArray()),StringSql(literal.Value,unicode));
    }
    private static (NativeScalarValue Value,string Sql)? Binary(NativeScalarSpec s,ScalarExpression ast)
    {
        if(ast is not BinaryLiteral b||b.Value is not {} hex||
            !Regex.IsMatch(hex,@"\A0[xX](?:[0-9a-fA-F]{2})*\z",RegexOptions.CultureInvariant))return null;
        var bytes=Convert.FromHexString(hex[2..]);
        if(bytes.Length>s.Length||s.Kind==NativeScalarKind.Binary&&bytes.Length!=s.Length)return null;
        return (NativeScalarValue.NativeBytes(bytes.ToImmutableArray()),"0x"+Convert.ToHexString(bytes));
    }
    private static bool Fraction(long ticks,int scale)
    {long unit=1;for(int i=scale;i<7;i++)unit*=10;return ticks%unit==0;}
    private static string TimeFormat(int scale)=>"HH:mm:ss"+(scale==0?"":"."+new string('f',scale));
    private static string LocalFormat(int scale)=>"yyyy-MM-dd'T'HH:mm:ss"+(scale==0?"":"."+new string('f',scale));
    private static (NativeScalarValue Value,string Sql)? Temporal(NativeScalarSpec s,ScalarExpression ast)
    {
        if(ast is not StringLiteral {IsNational:false} text)return null;
        var value=text.Value;
        if(s.Kind==NativeScalarKind.Date)
        {
            if(!DateOnly.TryParseExact(value,["yyyy-MM-dd","yyyyMMdd"],Invariant,DateTimeStyles.None,out var date))return null;
            return(new(NativeScalarValueKind.Temporal,date.ToString("yyyy-MM-dd",Invariant)),StringSql(date.ToString("yyyyMMdd",Invariant)));
        }
        var scale=s.Scale!.Value;
        var formats=Enumerable.Range(0,8).Select(TimeFormat).ToArray();
        if(s.Kind==NativeScalarKind.Time)
        {
            if(!TimeOnly.TryParseExact(value,formats,Invariant,DateTimeStyles.None,out var time)||!Fraction(time.Ticks,scale))return null;
            return(new(NativeScalarValueKind.Temporal,time.ToString(TimeFormat(7),Invariant)),StringSql(time.ToString(TimeFormat(scale),Invariant)));
        }
        var local=Enumerable.Range(0,8).Select(LocalFormat).ToArray();
        if(s.Kind==NativeScalarKind.DateTime2)
        {
            if(!DateTime.TryParseExact(value,local,Invariant,DateTimeStyles.None,out var dt)||dt.Kind!=DateTimeKind.Unspecified||!Fraction(dt.Ticks,scale))return null;
            return(new(NativeScalarValueKind.Temporal,dt.ToString(LocalFormat(7),Invariant)),StringSql(dt.ToString(LocalFormat(scale),Invariant)));
        }
        if(s.Kind==NativeScalarKind.DateTimeOffset)
        {
            if(!Regex.IsMatch(value,@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?[+-][0-9]{2}:[0-9]{2}\z",RegexOptions.CultureInvariant)||
                !DateTimeOffset.TryParseExact(value,local.Select(x=>x+"zzz").ToArray(),Invariant,DateTimeStyles.None,out var offset)||
                !Fraction(offset.Ticks,scale))return null;
            return(new(NativeScalarValueKind.Temporal,offset.ToString(LocalFormat(7)+"zzz",Invariant)),StringSql(offset.ToString(LocalFormat(scale)+"zzz",Invariant)));
        }
        return null;
    }

    internal static Literal? Parse(NativeScalarSpec type,bool nullable,string? observedDefinition)
    {
        try
        {
            if(!Finite(NativeScalarContract.Validate(type))||observedDefinition is not {Length:>0 and <=40000} text||Ast(text) is not {} raw)return null;
            var ast=Unwrap(raw);
            (NativeScalarValue Value,string Sql)? parsed;
            if(ast is NullLiteral)parsed=nullable?(NativeScalarValue.Null,"NULL"):null;
            else if(NativeScalarContract.IsInteger(type.Kind)||type.Kind==NativeScalarKind.Bit)parsed=Integer(type,ast);
            else if(NativeScalarContract.IsNumeric(type.Kind))parsed=Numeric(type,ast);
            else if(NativeScalarContract.IsText(type.Kind))parsed=Text(type,ast);
            else if(NativeScalarContract.IsBinary(type.Kind))parsed=Binary(type,ast);
            else if(NativeScalarContract.IsTemporal(type.Kind))parsed=Temporal(type,ast);
            else if(type.Kind==NativeScalarKind.UniqueIdentifier&&ast is StringLiteral {IsNational:false} guid&&
                guid.Value.Length==36&&Guid.TryParseExact(guid.Value,"D",out var g)&&Fold.Equals(guid.Value,g.ToString("D")))
                parsed=(new(NativeScalarValueKind.Guid,g.ToString("D")),StringSql(g.ToString("D")));
            else return null;
            if(parsed is not {} result)return null;
            // Independent Core typed-domain check and semantic digest. A
            // literal digest retains value identity, not raw SQL spelling.
            var column=new NativeScalarColumn(new(ObjectKind.Column,"probe","value","table"),1,type,nullable,ModelJson.Hash(text));
            var witness=NativeScalarWitness.Capture([column],[[result.Value]],projection:"sql_default_literal_v1");
            return new(type,result.Value,"("+result.Sql+")",ModelJson.Hash(text),witness.ValueSha256);
        }
        catch(Exception e) when(e is ArgumentException or FormatException or InvalidOperationException or OverflowException or PlanBlockedException){return null;}
    }
    private static string TypeSql(NativeScalarSpec t)=>t.Kind switch
    {
        NativeScalarKind.TinyInt=>"tinyint",NativeScalarKind.SmallInt=>"smallint",NativeScalarKind.Int=>"int",NativeScalarKind.BigInt=>"bigint",
        NativeScalarKind.Bit=>"bit",NativeScalarKind.UniqueIdentifier=>"uniqueidentifier",NativeScalarKind.Date=>"date",
        NativeScalarKind.Char=>"char("+N(t.Length!.Value)+") COLLATE "+t.Collation!.Name,
        NativeScalarKind.VarChar=>"varchar("+N(t.Length!.Value)+") COLLATE "+t.Collation!.Name,
        NativeScalarKind.NChar=>"nchar("+N(t.Length!.Value)+") COLLATE "+t.Collation!.Name,
        NativeScalarKind.NVarChar=>"nvarchar("+N(t.Length!.Value)+") COLLATE "+t.Collation!.Name,
        NativeScalarKind.Binary=>"binary("+N(t.Length!.Value)+")",NativeScalarKind.VarBinary=>"varbinary("+N(t.Length!.Value)+")",
        NativeScalarKind.Decimal=>"decimal("+N(t.Precision!.Value)+","+N(t.Scale!.Value)+")",
        NativeScalarKind.Numeric=>"numeric("+N(t.Precision!.Value)+","+N(t.Scale!.Value)+")",
        NativeScalarKind.Time=>"time("+N(t.Scale!.Value)+")",NativeScalarKind.DateTime2=>"datetime2("+N(t.Scale!.Value)+")",
        NativeScalarKind.DateTimeOffset=>"datetimeoffset("+N(t.Scale!.Value)+")",
        _=>throw new ArgumentException("Unknown finite SQL scalar.")
    };
    // Actual SQL Server 16 independently observed native ADD NOT NULL
    // VARCHAR historical rows strip a final ASCII space while the named
    // DEFAULT and future literal remain the original bytes. This operation
    // promises one identical literal, not distinct historical/future values.
    // Refuse the exact affected type and operation; never trim or normalize.
    internal const string RequiredVarCharTrailingSpaceReason="Required VARCHAR ADD DEFAULT with a trailing ASCII space is unsupported: SQL Server can remove that space from historical values. The exact reviewed literal cannot be guaranteed.";
    internal static bool RequiredVarCharTrailingSpace(Operation op,Literal literal)=>
        op==Operation.AppendRequired&&literal.Type.Engine==Engine.SqlServer&&literal.Type.Kind==NativeScalarKind.VarChar&&!literal.Type.Unbounded&&
        literal.Value.Kind==NativeScalarValueKind.NativeBytes&&!literal.Value.Bytes.IsDefaultOrEmpty&&literal.Value.Bytes[^1]==0x20;

    // Pure typed model. Actual provider catalogue must separately prove named
    // constraint/column identity, old association/absence and any dependency.
    // WITH VALUES is not inferred from the source's DEFAULT definition.
    // Only the explicit separate operation and explicit intent flag together
    // can model it. Existing operation values never accept that flag.
    internal static Effect? BindEffect(Operation op,ObjectKey table,ObjectKey constraint,ImmutableArray<NativeScalarColumn> before,
        NativeScalarColumn desired,string observedDefinition,string? oldObservedDefinition=null,bool withValues=false)
    {
        try
        {
            if(!Enum.IsDefined(op)||withValues!=(op==Operation.AppendNullableWithValues)||table.Kind!=ObjectKind.Table||table.Parent is not null||!Name(table.Schema)||!Name(table.Name)||
                constraint.Kind!=ObjectKind.Constraint||constraint.Schema!=table.Schema||constraint.Parent!=table.Name||!Name(constraint.Name)||
                Fold.Equals(constraint.Name,table.Name)||before.IsDefaultOrEmpty||before.Length>=1024||
                before.Any(c=>c is null||!Name(c.Key.Name)||c.Key.Schema!=table.Schema||c.Key.Parent!=table.Name||
                    !Finite(NativeScalarContract.ValidateColumn(c).Type))||
                !before.Select(c=>c.Ordinal).SequenceEqual(Enumerable.Range(1,before.Length))||
                before.Select(c=>c.Key.Name).Distinct(Fold).Count()!=before.Length||
                desired.Key.Schema!=table.Schema||desired.Key.Parent!=table.Name||!Name(desired.Key.Name)||
                !Finite(NativeScalarContract.ValidateColumn(desired).Type)||
                Parse(desired.Type,desired.Nullable,observedDefinition) is not {} literal||RequiredVarCharTrailingSpace(op,literal))return null;
            var append=op is Operation.AppendNullable or Operation.AppendRequired or Operation.AppendNullableWithValues;
            Literal? old=null;
            ImmutableArray<NativeScalarColumn> after;
            if(append)
            {
                if(oldObservedDefinition is not null||desired.Ordinal!=before.Length+1||before.Any(c=>Fold.Equals(c.Key.Name,desired.Key.Name))||
                    desired.Nullable!=(op is Operation.AppendNullable or Operation.AppendNullableWithValues)||
                    (op is Operation.AppendRequired or Operation.AppendNullableWithValues)&&literal.Value.Kind==NativeScalarValueKind.Null)return null;
                after=before.Add(desired);
            }
            else
            {
                var prior=before.SingleOrDefault(c=>c.Key==desired.Key);
                if(prior is null||prior.Type!=desired.Type||prior.Nullable!=desired.Nullable||prior.Ordinal!=desired.Ordinal)return null;
                if(op==Operation.ExistingReplace)
                {
                    old=Parse(prior.Type,prior.Nullable,oldObservedDefinition);
                    if(old is null||old.ValueSha256==literal.ValueSha256)return null;
                }
                else if(oldObservedDefinition is not null)return null;
                after=before.SetItem(desired.Ordinal-1,desired);
            }
            var historical=op is Operation.AppendRequired or Operation.AppendNullableWithValues?HistoricalEffect.AppendLiteral:op==Operation.AppendNullable?HistoricalEffect.AppendNull:HistoricalEffect.PreserveRows;
            var t=Q(table.Schema)+"."+Q(table.Name);var col=Q(desired.Key.Name);var named=Q(constraint.Name);
            var add=append?"ALTER TABLE "+t+" ADD "+col+" "+TypeSql(desired.Type)+(desired.Nullable?" NULL":" NOT NULL")+" CONSTRAINT "+named+" DEFAULT "+literal.Sql+(withValues?" WITH VALUES":"")+";":
                "ALTER TABLE "+t+" ADD CONSTRAINT "+named+" DEFAULT "+literal.Sql+" FOR "+col+";";
            ImmutableArray<string> commands=op==Operation.ExistingReplace?["ALTER TABLE "+t+" DROP CONSTRAINT "+named+";",add]:[add];
            var digest=Identity(op,table,constraint,before,after,literal,old,historical,commands);
            return new(table,constraint,op,historical,before,after,desired,literal,old,commands,digest);
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or InvalidOperationException){return null;}
    }

    private static string Identity(Operation op,ObjectKey table,ObjectKey constraint,ImmutableArray<NativeScalarColumn> before,
        ImmutableArray<NativeScalarColumn> after,Literal literal,Literal? old,HistoricalEffect historical,ImmutableArray<string> commands)=>
        ModelJson.Hash(ModelJson.Serialize(new{Scope="sql_typed_literal_effect_closed_v1",op,table,constraint,before,after,
            Value=literal.ValueSha256,Observed=literal.ObservedDefinitionSha256,Old=old?.ValueSha256,OldObserved=old?.ObservedDefinitionSha256,historical,commands}));

    private static bool LiteralValid(Literal literal,bool nullable)
    {
        if(!NativeScalarContract.IsDigest(literal.ObservedDefinitionSha256)||Parse(literal.Type,nullable,literal.Sql) is not {} typed||
            typed.Sql!=literal.Sql||typed.ValueSha256!=literal.ValueSha256)return false;
        var column=new NativeScalarColumn(new(ObjectKind.Column,"probe","value","table"),1,literal.Type,nullable,literal.ObservedDefinitionSha256);
        return NativeScalarWitness.Capture([column],[[literal.Value]],projection:"sql_default_literal_v1").ValueSha256==literal.ValueSha256;
    }
    private static bool ValidEffect(Effect e)
    {
        if(!LiteralValid(e.Literal,e.Column.Nullable)||e.OldLiteral is {} old&&!LiteralValid(old,e.Column.Nullable))return false;
        // Re-derive from canonical typed literals, not arbitrary command
        // strings or a caller-edited effect. Raw source hashes remain bound
        // separately; this is not a substitute for native AST/catalogue proof.
        var fresh=BindEffect(e.Operation,e.Table,e.Constraint,e.Before,e.Column,e.Literal.Sql,e.OldLiteral?.Sql,withValues:e.Operation==Operation.AppendNullableWithValues);
        return fresh is not null&&fresh.Historical==e.Historical&&fresh.After.SequenceEqual(e.After)&&
            fresh.Commands.SequenceEqual(e.Commands)&&fresh.Literal.ValueSha256==e.Literal.ValueSha256&&
            fresh.OldLiteral?.ValueSha256==e.OldLiteral?.ValueSha256&&
            Identity(e.Operation,e.Table,e.Constraint,e.Before,e.After,e.Literal,e.OldLiteral,e.Historical,e.Commands)==e.EffectIdentitySha256;
    }
    internal static IEnumerable<ImmutableArray<NativeScalarValue>> ExactRows(ImmutableArray<NativeScalarColumn> columns,IEnumerable<ImmutableArray<NativeScalarValue>> rows)
    {
        foreach(var row in rows)
        {
            if(row.IsDefault||row.Length!=columns.Length)throw new PlanBlockedException("sql_typed_default_rows","Whole ordered tuple required.");
            for(int i=0;i<row.Length;i++)
            {
                var type=columns[i].Type;var cell=row[i];
                if(cell is null)throw new PlanBlockedException("sql_typed_default_rows","Missing typed native value.");
                if(cell.Kind!=NativeScalarValueKind.Null&&type.Kind is NativeScalarKind.Char or NativeScalarKind.NChar or NativeScalarKind.Binary&&
                    (cell.Kind!=NativeScalarValueKind.NativeBytes||cell.Bytes.IsDefault||cell.Bytes.Length!=type.Length*(type.Kind==NativeScalarKind.NChar?2:1)))
                    throw new PlanBlockedException("sql_typed_default_rows","Exact native fixed-width bytes required, not inferred padding.");
            }
            yield return row;
        }
    }

    private static readonly NativeScalarWitnessLimits Limit=new(10000,8L*1024*1024);
    private const string Projection="sql_typed_default_full_tuple_v1";
    internal static RowReview? ReviewRows(Effect effect,IEnumerable<ImmutableArray<NativeScalarValue>> before)
    {
        try
        {
            if(before is null||!ValidEffect(effect))return null;
            var witness=NativeScalarWitness.Capture(effect.Before,ExactRows(effect.Before,before),Limit,projection:Projection);
            var confirm=effect.RequiresHistoricalConfirmation?ModelJson.Hash(ModelJson.Serialize(new{effect.EffectIdentitySha256,witness.RowCount,witness.ValueSha256,witness.ShapeSha256})):null;
            return new(effect,witness,confirm);
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or InvalidOperationException){return null;}
    }
    private static bool ValidReview(RowReview review)
    {
        var e=review.Effect;
        if(!ValidEffect(e)||review.Before.RowCount<0||review.Before.RowCount>Limit.MaxRows||review.Before.ByteCount<0||review.Before.ByteCount>Limit.MaxBytes||
            !NativeScalarContract.IsDigest(review.Before.ValueSha256))return false;
        var empty=NativeScalarWitness.Capture(e.Before,[],Limit,projection:Projection);
        if(empty.ShapeSha256!=review.Before.ShapeSha256||empty.ColumnSemanticsSha256!=review.Before.ColumnSemanticsSha256)return false;
        var expected=e.RequiresHistoricalConfirmation?ModelJson.Hash(ModelJson.Serialize(new{e.EffectIdentitySha256,review.Before.RowCount,review.Before.ValueSha256,review.Before.ShapeSha256})):null;
        return expected==review.ConfirmationSha256;
    }
    internal static bool Consent(RowReview review,string? digest,bool confirmed)
    {
        try{return ValidReview(review)&&(review.Effect.RequiresHistoricalConfirmation?
            confirmed&&digest is not null&&digest==review.ConfirmationSha256:!confirmed&&digest is null);}
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or InvalidOperationException){return false;}
    }

    internal static bool VerifyRows(RowReview review,IEnumerable<ImmutableArray<NativeScalarValue>> after)
    {
        try
        {
            if(after is null||!ValidReview(review))return false;
            // Materialize at most the bounded number of row *references*.
            // The full after witness enforces the payload/typed domain bound,
            // then the prefix projection verifies complete original tuples.
            var rows=new List<ImmutableArray<NativeScalarValue>>();
            foreach(var row in ExactRows(review.Effect.After,after)){if(rows.Count==Limit.MaxRows)return false;rows.Add(row);}
            var e=review.Effect;
            var fresh=NativeScalarWitness.Capture(e.After,rows,Limit,projection:Projection);
            if(fresh.RowCount!=review.Before.RowCount)return false;
            if(e.Historical==HistoricalEffect.PreserveRows)return NativeScalarWitness.SameValues(review.Before,fresh);
            if(e.Historical is not (HistoricalEffect.AppendNull or HistoricalEffect.AppendLiteral)||e.After.Length!=e.Before.Length+1)return false;
            var old=NativeScalarWitness.Capture(e.Before,rows.Select(r=>r.Take(e.Before.Length).ToImmutableArray()),Limit,projection:Projection);
            if(!NativeScalarWitness.SameValues(review.Before,old))return false;
            var expected=e.Historical==HistoricalEffect.AppendNull?NativeScalarValue.Null:e.Literal.Value;
            var actualAdded=NativeScalarWitness.Capture([e.Column],rows.Select(r=>ImmutableArray.Create(r[^1])),Limit,projection:"sql_typed_default_added_v1");
            var expectedAdded=NativeScalarWitness.Capture([e.Column],Enumerable.Repeat(ImmutableArray.Create(expected),rows.Count),Limit,projection:"sql_typed_default_added_v1");
            return NativeScalarWitness.SameValues(actualAdded,expectedAdded);
        }
        catch(Exception e) when(e is PlanBlockedException or ArgumentException or InvalidOperationException){return false;}
    }
}
