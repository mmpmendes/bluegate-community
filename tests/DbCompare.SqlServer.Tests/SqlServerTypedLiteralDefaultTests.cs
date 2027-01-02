using System.Collections.Immutable;
using DbCompare.Core;
using DbCompare.SqlServer;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using static DbCompare.SqlServer.SqlServerTypedLiteralDefault;

internal static class SqlServerTypedLiteralDefaultTests
{
    internal static int Run()
    {
        int n=0;
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);n++;}
        NativeScalarSpec T(NativeScalarKind kind,int? length=null,int? precision=null,int? scale=null,NativeScalarCollation? coll=null,bool max=false)
            =>new(Engine.SqlServer,kind,Length:length,Unbounded:max,Precision:precision,Scale:scale,Collation:coll);
        var collation=new NativeScalarCollation("","Latin1_General_100_CI_AS_SC");
        var tiny=T(NativeScalarKind.TinyInt);var small=T(NativeScalarKind.SmallInt);
        var integer=T(NativeScalarKind.Int);var big=T(NativeScalarKind.BigInt);
        var bit=T(NativeScalarKind.Bit);var guid=T(NativeScalarKind.UniqueIdentifier);
        var varchar=T(NativeScalarKind.VarChar,8,coll:collation);var nvarchar=T(NativeScalarKind.NVarChar,8,coll:collation);
        var chr=T(NativeScalarKind.Char,3,coll:collation);var nchr=T(NativeScalarKind.NChar,3,coll:collation);
        var binary=T(NativeScalarKind.Binary,2);var varbinary=T(NativeScalarKind.VarBinary,8);
        var dec=T(NativeScalarKind.Decimal,precision:38,scale:4);var num=T(NativeScalarKind.Numeric,precision:9,scale:2);
        var date=T(NativeScalarKind.Date);var time=T(NativeScalarKind.Time,scale:7);
        var dt=T(NativeScalarKind.DateTime2,scale:3);var dto=T(NativeScalarKind.DateTimeOffset,scale:6);
        foreach(var (type,expression,value) in new (NativeScalarSpec,string,long)[]
        {
            (tiny,"((0))",0),(tiny,"((255))",255),(small,"((-32768))",short.MinValue),(small,"((32767))",short.MaxValue),
            (integer,"((-2147483648.))",int.MinValue),(big,"((-9223372036854775808.))",long.MinValue),(big,"((9223372036854775807.))",long.MaxValue)
        })
            Check(Parse(type,false,expression) is {CanApply:false} literal&&literal.Value.Kind==NativeScalarValueKind.Integer&&
                literal.Value.Text==value.ToString(System.Globalization.CultureInfo.InvariantCulture)&&literal.ObservedDefinitionSha256==ModelJson.Hash(expression),
                "exact integral native boundary "+expression);
        Check(Parse(tiny,true,"(-1)")is null&&Parse(tiny,true,"(256)")is null&&Parse(small,false,"(32768)")is null,
            "tinyint/smallint overflow/sign rejected");
        Check(Parse(bit,false,"((1))") is {Value.Kind:NativeScalarValueKind.Boolean,Value.Text:"1",Sql:"(1)"}&&
            Parse(bit,false,"((0))") is {Value.Text:"0"}&&Parse(bit,false,"(2)")is null,"bit 0/1 only, no truthiness coercion");
        Check(Parse(guid,false,"('FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF')")is {Value.Kind:NativeScalarValueKind.Guid,Value.Text:"ffffffff-ffff-ffff-ffff-ffffffffffff"}&&
            Parse(guid,false,"('ffffffff-ffff-ffff-ffff-ffffffffffffextra')")is null&&
            Parse(guid,false,"(' 00000000-0000-0000-0000-000000000000 ')")is null,"GUID exact 36-character typed token; no truncation");
        var apostrophe=Parse(varchar,true,"('O''B ')");
        Check(apostrophe is {Sql:"('O''B ')"}&&apostrophe.Value.Bytes.SequenceEqual(new byte[]{79,39,66,32}),"ASCII escaped apostrophe/trailing space preserved");
        Check(Parse(varchar,true,"('')")is {Value.Kind:NativeScalarValueKind.NativeBytes,Value.Bytes.Length:0}&&
            Parse(varchar,true,"(NULL)")is {Value.Kind:NativeScalarValueKind.Null}&&Parse(varchar,false,"(NULL)")is null,"NULL distinct from empty string and NOT NULL literal refused");
        Check(Parse(varchar,true,"('é')")is null&&Parse(varchar,true,"(N'a')")is null&&Parse(varchar,true,"('123456789')")is null,
            "varchar initial ASCII/codepage scope, national conversion and length overflow refused");
        var unicode=Parse(nvarchar,false,"(N'Å漢𝄞 ')");
        Check(unicode is {Sql:"(N'Å漢𝄞 ')"}&&unicode.Value.Bytes.SequenceEqual(new System.Text.UnicodeEncoding(false,false,true).GetBytes("Å漢𝄞 ")),
            "genuine Unicode native UTF16LE including supplementary and trailing units");
        Check(Parse(T(NativeScalarKind.NVarChar,1,coll:collation),false,"(N'𝄞')")is null&&
            Parse(nvarchar,false,"('Å')")is null&&Parse(nvarchar,false,"(N'\uD800')")is null,"Unicode code-unit capacity/national literal/invalid UTF16 guards");
        Check(Parse(chr,false,"('a  ')") is not null&&Parse(chr,false,"('a')")is null&&
            Parse(nchr,false,"(N'𝄞 ')")is not null&&Parse(nchr,false,"(N'a')")is null,"fixed text only already-exact declared width, no inferred padding");
        var bytes=Parse(varbinary,false,"(0x00aF)");
        Check(bytes is {Sql:"(0x00AF)"}&&bytes.Value.Bytes.SequenceEqual(new byte[]{0,175})&&
            Parse(varbinary,true,"(0x)") is {Value.Bytes.Length:0},"canonical varbinary including zero bytes and empty literal");
        Check(Parse(binary,false,"(0x00ff)")is not null&&Parse(binary,false,"(0x00)")is null&&Parse(varbinary,false,"(0xF)")is null,
            "fixed binary exact bytes, odd hex rejected");
        var max=Parse(dec,false,"(9999999999999999999999999999999999.9999)");
        Check(max is {Value.Scale:4,Value.Text:"99999999999999999999999999999999999999"},"SQL decimal precision 38 exact, no CLR decimal");
        Check(Parse(num,false,"(-.10)")is {Value.Text:"-10",Value.Scale:2,Sql:"(-0.10)"}&&
            Parse(num,false,"(1.200)")is {Value.Text:"120",Sql:"(1.20)"}&&Parse(num,false,"(0)")is {Value.Text:"0",Sql:"(0.00)"},
            "exact decimal sign, integral/scale expansion and trailing zero reduction");
        Check(Parse(num,false,"(1.201)")is null&&Parse(num,false,"(10000000)")is null&&
            Parse(num,false,"(1e-2)")is null,"decimal rounding/precision/exponent refused");
        Check(Parse(date,false,"('2024-02-29')")is {Value.Text:"2024-02-29",Sql:"('20240229')"}&&
            Parse(date,false,"('20230229')")is null&&Parse(date,false,"('01/02/2024')")is null,"canonical leap date without language coercion");
        Check(Parse(time,false,"('23:59:59.9999999')")is {Value.Text:"23:59:59.9999999"}&&
            Parse(time,false,"('24:00:00')")is null&&Parse(T(NativeScalarKind.Time,scale:0),false,"('00:00:00.1')")is null,
            "exact time precision without rounding");
        Check(Parse(dt,false,"('2024-02-29T12:30:41.1230000')")is {Value.Text:"2024-02-29T12:30:41.1230000",Sql:"('2024-02-29T12:30:41.123')"}&&
            Parse(dt,false,"('2024-02-29T12:30:41.1230001')")is null&&Parse(dt,false,"('2024-02-29T12:30:41+01:00')")is null,
            "datetime2 exact local fields and declared scale");
        Check(Parse(dto,false,"('2024-02-29T12:30:41.123456+05:30')")is {Value.Text:"2024-02-29T12:30:41.1234560+05:30"}&&
            Parse(dto,false,"('2024-02-29T12:30:41.123456+15:00')")is null&&
            Parse(dto,false,"('2024-02-29T12:30:41.123456Z')")is null,"datetimeoffset explicit retained offset, no zone inference");
        foreach(var bad in new[]{"(1+2)","(-(-1))","(ABS(-1))","(CAST(1 AS int))","(CONVERT(int,1))","(7 /* comment */)",
            "(7) FOR [probe] WITH VALUES","(7); DROP TABLE dbo.items;","(SELECT 1)","(CURRENT_TIMESTAMP)"})
            Check(Parse(integer,false,bad)is null,"reject nonliteral AST "+bad);
        Check(Parse(T(NativeScalarKind.VarChar,coll:collation,max:true),true,"('x')")is null,"MAX not finite literal scope");
        var hostile=Parse(T(NativeScalarKind.NVarChar,128,coll:collation),false,"(N'x''); DROP TABLE dbo.z; --')");
        Check(hostile is not null&&hostile.Value.Bytes.Length>0,"SQL-like characters within actual string literal remain data");
        var parser=new TSql160Parser(true);
        var hostileAst=parser.Parse(new StringReader("ALTER TABLE [dbo].[safe] ADD CONSTRAINT [df] DEFAULT "+hostile!.Sql+" FOR [n];"),out var errors);
        Check(errors.Count==0&&hostileAst is TSqlScript{Batches:[var batch]}&&batch.Statements is [AlterTableAddTableElementStatement],
            "canonical quote rendering remains single native statement");
        var table=new ObjectKey(ObjectKind.Table,"dbo","t]able");
        var constraint=new ObjectKey(ObjectKind.Constraint,"dbo","df]n",table.Name);
        var seed=new NativeScalarColumn(new(ObjectKind.Column,"dbo","seed",table.Name),1,big,false,ModelJson.Hash("seed"));
        var second=new NativeScalarColumn(new(ObjectKind.Column,"dbo","other",table.Name),2,varchar,true,ModelJson.Hash("other"));
        var desired=new NativeScalarColumn(new(ObjectKind.Column,"dbo","n]ame",table.Name),3,nvarchar,false,ModelJson.Hash("new"));
        var required=BindEffect(Operation.AppendRequired,table,constraint,[seed,second],desired,"(N'Å漢𝄞 ')");
        Check(required is {CanApply:false,Historical:HistoricalEffect.AppendLiteral,RequiresHistoricalConfirmation:true,Commands.Length:1}&&
            required.Commands[0].Contains("[n]]ame] nvarchar(8) COLLATE Latin1_General_100_CI_AS_SC NOT NULL",StringComparison.Ordinal),
            "required Unicode append exact typed command and historical effect");
        // A proven engine-16 required VARCHAR ADD with trailing ASCII space
        // changes existing bytes. Parsing the future literal remains exact;
        // refuse only the required historical append operation.
        var requiredVarchar=desired with{Type=varchar};
        var trailingVarchar=Parse(varchar,false,"('ASCII ')")!;
        Check(trailingVarchar.Value.Bytes[^1]==0x20&&RequiredVarCharTrailingSpace(Operation.AppendRequired,trailingVarchar)&&
            BindEffect(Operation.AppendRequired,table,constraint,[seed,second],requiredVarchar,"('ASCII ')") is null&&
            BindEffect(Operation.AppendRequired,table,constraint,[seed,second],requiredVarchar,"(' ')") is null&&
            BindEffect(Operation.AppendRequired,table,constraint,[seed,second],requiredVarchar,"('A SCI')") is {Historical:HistoricalEffect.AppendLiteral},
            "required VARCHAR trailing ASCII space refused without trimming; exact internal-space literal remains supported");
        Check(BindEffect(Operation.AppendNullable,table,constraint,[seed,second],requiredVarchar with{Nullable=true},"('ASCII ')") is {Historical:HistoricalEffect.AppendNull} nullableSpace&&
            nullableSpace.Literal.Value.Bytes[^1]==0x20&&nullableSpace.Literal.Sql=="('ASCII ')"&&
            BindEffect(Operation.ExistingAdd,table,constraint,[seed,second],second,"('ASCII ')") is {Historical:HistoricalEffect.PreserveRows}&&
            BindEffect(Operation.AppendRequired,table,constraint,[seed,second],desired with{Type=chr},"('a  ')") is {Historical:HistoricalEffect.AppendLiteral},
            "nullable future literal, existing DEFAULT and exact fixed-width CHAR preserve trailing space; no blanket rule");
        var other=apostrophe!.Value;
        var rows=ImmutableArray.Create<ImmutableArray<NativeScalarValue>>([NativeScalarValue.Integer(7),other],[NativeScalarValue.Integer(9),NativeScalarValue.Null]);
        var review=ReviewRows(required!,rows);
        Check(review?.ConfirmationSha256 is not null&&Consent(review,review.ConfirmationSha256,true)&&!Consent(review,null,true)&&!Consent(review,review.ConfirmationSha256,false),
            "required historical effect confirmation bound to full before witness");
        Check(VerifyRows(review!,rows.Reverse().Select(r=>r.Add(unicode!.Value))),"required append exact preserved tuple and Unicode fill");
        Check(!VerifyRows(review!,rows.Select(r=>r.Add(NativeScalarValue.Null)))&&
            !VerifyRows(review!,new[]{rows[0].SetItem(1,NativeScalarValue.Null).Add(unicode!.Value),rows[1].SetItem(1,other).Add(unicode.Value)}),
            "required NULL or swapped original tuples refused");
        var nullable=BindEffect(Operation.AppendNullable,table,constraint,[seed,second],desired with{Nullable=true},"(N'Å漢𝄞 ')");
        var nr=ReviewRows(nullable!,rows);
        Check(nullable is {Historical:HistoricalEffect.AppendNull,RequiresHistoricalConfirmation:false}&&Consent(nr!,null,false)&&
            VerifyRows(nr!,rows.Select(r=>r.Add(NativeScalarValue.Null)))&&!VerifyRows(nr!,rows.Select(r=>r.Add(unicode!.Value))),
            "nullable append retains old rows with NULL; default remains future-only");
        Check(BindEffect(Operation.AppendNullable,table,constraint,[seed,second],desired with{Nullable=true},"(N'x')",withValues:true)is null&&
            BindEffect(Operation.AppendRequired,table,constraint,[seed,second],desired,"(NULL)")is null,
            "no implicit WITH VALUES or required NULL default");
        var explicitFill=BindEffect(Operation.AppendNullableWithValues,table,constraint,[seed,second],desired with{Nullable=true},"(N'Å漢𝄞 ')",withValues:true);
        var fillReview=ReviewRows(explicitFill!,rows);
        Check(explicitFill is {Historical:HistoricalEffect.AppendLiteral,RequiresHistoricalConfirmation:true,CanApply:false}&&
            explicitFill.Column.Nullable&&explicitFill.Commands.Single().EndsWith(" WITH VALUES;")&&
            explicitFill.EffectIdentitySha256!=nullable!.EffectIdentitySha256&&explicitFill.After.SequenceEqual(nullable.After),
            "explicit nullable WITH VALUES separate historical identity, same resulting nullable catalogue");
        Check(fillReview is {ConfirmationSha256:not null}&&Consent(fillReview,fillReview.ConfirmationSha256,true)&&
            !Consent(fillReview,null,true)&&!Consent(fillReview,fillReview.ConfirmationSha256,false)&&
            !Consent(fillReview,review!.ConfirmationSha256,true)&&!Consent(nr!,fillReview.ConfirmationSha256,true)&&
            VerifyRows(fillReview,rows.Reverse().Select(r=>r.Add(unicode!.Value)))&&
            !VerifyRows(fillReview,rows.Select(r=>r.Add(NativeScalarValue.Null))),
            "exact nullable fill requires its own historical confirmation and literal in every old row");
        Check(BindEffect(Operation.AppendNullableWithValues,table,constraint,[seed,second],desired with{Nullable=true},"(N'x')") is null&&
            BindEffect(Operation.AppendNullableWithValues,table,constraint,[seed,second],desired with{Nullable=true},"(NULL)",withValues:true) is null&&
            BindEffect(Operation.AppendNullableWithValues,table,constraint,[seed,second],desired,"(N'x')",withValues:true) is null&&
            BindEffect(Operation.AppendRequired,table,constraint,[seed,second],desired,"(N'x')",withValues:true) is null,
            "explicit operation plus intent both required; NULL, required or unrequested effect rejected");
        var exist=BindEffect(Operation.ExistingAdd,table,constraint,[seed,second],second with{NativeDefinitionSha256=ModelJson.Hash("existing with default")},"('a')");
        var er=ReviewRows(exist!,rows);
        Check(exist is {Historical:HistoricalEffect.PreserveRows,RequiresHistoricalConfirmation:false}&&VerifyRows(er!,rows.Reverse())&&
            !VerifyRows(er!,rows.Select(r=>r.SetItem(1,Parse(varchar,true,"('a')")!.Value))),
            "existing ADD never fills historical NULL or alters explicit values");
        var replacement=BindEffect(Operation.ExistingReplace,table,constraint,[seed,second],second with{NativeDefinitionSha256=ModelJson.Hash("replacement")},"('')","('a')");
        Check(replacement is {Historical:HistoricalEffect.PreserveRows,Commands.Length:2,RequiresHistoricalConfirmation:false}&&
            replacement.Commands[0].Contains("DROP CONSTRAINT [df]]n]")&&VerifyRows(ReviewRows(replacement,rows)!,rows),
            "same-type named replacement separate future-only operation");
        Check(BindEffect(Operation.ExistingReplace,table,constraint,[seed,second],second,"('a')","('a')")is null&&
            BindEffect(Operation.ExistingReplace,table,constraint,[seed,second],second with{Type=nvarchar},"(N'a')","('a')")is null&&
            BindEffect(Operation.ExistingAdd,table,constraint,[seed,second],second,"('a')","('b')")is null,"no-op/converted/old association incorrectly selected refused");
        Check(ReviewRows(required!,Enumerable.Repeat(rows[0],10001))is null&&
            !VerifyRows(review!,Enumerable.Repeat(rows[0].Add(unicode!.Value),10001)),"bounded history witness rejects >10000 rows");
        Check(ReviewRows(required! with{Historical=HistoricalEffect.AppendNull},rows)is null&&
            ReviewRows(required! with{Literal=required!.Literal with{Value=NativeScalarValue.Null}},rows)is null&&
            !Consent(review! with{ConfirmationSha256=ModelJson.Hash("forged")},ModelJson.Hash("forged"),true),
            "forged historical effect, typed value and confirmation refused");
        var fixedCol=second with{Type=chr};
        var fixedEffect=BindEffect(Operation.ExistingAdd,table,constraint,[seed,fixedCol],fixedCol with{NativeDefinitionSha256=ModelJson.Hash("fixed with default")},"('a  ')");
        Check(fixedEffect is not null&&ReviewRows(fixedEffect,[[NativeScalarValue.Integer(7),NativeScalarValue.NativeBytes([65,32,32])]])is not null&&
            ReviewRows(fixedEffect,[[NativeScalarValue.Integer(7),NativeScalarValue.NativeBytes([65])]])is null,
            "fixed-width row witness accepts only exact already padded native bytes");
        Console.WriteLine("Total: "+n);return 0;
    }
}
