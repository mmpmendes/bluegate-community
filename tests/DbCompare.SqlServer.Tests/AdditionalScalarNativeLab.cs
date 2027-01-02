using System.Collections.Immutable;
using System.Buffers.Binary;
using System.Data;
using System.Text.Json;
using System.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using DbCompare.Core;
using DbCompare.SqlServer;
using Microsoft.Data.SqlClient;
using A=DbCompare.SqlServer.SqlServerAdditionalScalar;

internal static class AdditionalScalarNativeLab
{
    private sealed record Request(string Source,string Target,string Restore,string SourceMarker,string TargetMarker);
    private sealed record Observation(ImmutableArray<A.Bound> Raw,ImmutableArray<A.Bound> Typed,ImmutableArray<ImmutableArray<A.Cell>> Rows,ImmutableArray<ImmutableArray<A.Cell>> TypedRows,A.Witness Witness,A.Witness TypedWitness,string Server);
    private static readonly string[] Names=["r","f","m","sm","dt","sdt","v","nv","b"];
    private static void Need(bool ok,string code){if(!ok)throw new InvalidOperationException(code);}
    private static async Task<Observation> Read(string connection,string marker,CancellationToken ct)
    {
        var b=new SqlConnectionStringBuilder(connection);var p=b.DataSource.Split(',');
        Need(p.Length==2&&p[0]=="127.0.0.1"&&int.TryParse(p[1],out int port)&&port>=1024&&b.InitialCatalog=="dbcmp"&&b.UserID=="dbcmp_reader"&&!b.IntegratedSecurity&&string.IsNullOrEmpty(b.AttachDBFilename)&&!string.IsNullOrEmpty(b.Password),"isolated reader");
        b.Pooling=false;b.ConnectTimeout=5;await using var db=new SqlConnection(b.ConnectionString);await db.OpenAsync(ct);
        await using var tx=(SqlTransaction)await db.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        SqlCommand Q(string sql){var q=db.CreateCommand();q.Transaction=tx;q.CommandTimeout=15;q.CommandText=sql;return q;}
        await using(var q=Q("SELECT marker FROM dbo.bg_identity_lab_marker WHERE IS_SRVROLEMEMBER('sysadmin')=0 AND IS_MEMBER('db_owner')=0 AND USER_NAME()='dbcmp_reader' AND HAS_PERMS_BY_NAME('dbo.bg_additional_scalar','OBJECT','ALTER')=0"))
        await using(var r=await q.ExecuteReaderAsync(ct))Need(await r.ReadAsync(ct)&&r.GetString(0)==marker&&!await r.ReadAsync(ct),"marker and nonadmin reader");
        string server;
        await using(var q=Q("SELECT CONVERT(nvarchar(128),SERVERPROPERTY('MachineName'))+N':'+CONVERT(nvarchar(128),SERVERPROPERTY('ServerName'))"))server=(string)(await q.ExecuteScalarAsync(ct))!;
        var snapshot=await SqlServerAdapter.CatalogInTransaction(db,tx,ct);
        var raw=ImmutableArray.CreateBuilder<A.Bound>();var typed=ImmutableArray.CreateBuilder<A.Bound>();
        await using(var q=Q("""
SELECT c.name,c.column_id,c.system_type_id,c.user_type_id,c.max_length,c.precision,c.scale,c.is_nullable,c.collation_name,
 CONVERT(int,COLLATIONPROPERTY(c.collation_name,'CodePage')),CONVERT(int,SERVERPROPERTY('ProductMajorVersion')),
 USER_NAME(COALESCE(t.principal_id,s.principal_id))
FROM sys.columns c JOIN sys.tables t ON t.object_id=c.object_id JOIN sys.schemas s ON s.schema_id=t.schema_id
WHERE c.object_id=OBJECT_ID(N'dbo.bg_additional_scalar') ORDER BY c.column_id
"""))
        await using(var r=await q.ExecuteReaderAsync(ct))
        while(await r.ReadAsync(ct))
        {
            int i=raw.Count;Need(i<Names.Length&&r.GetString(0)==Names[i]&&r.GetInt32(1)==i+1&&r.GetString(11)=="dbcmp_writer","ordered native owner/catalog");
            var col=snapshot.Objects.Single(x=>x.Key==new ObjectKey(ObjectKind.Column,"dbo",Names[i],"bg_additional_scalar"));
            var shape=A.Describe(col);Need(shape is not null,"native descriptor "+Names[i]+" "+col.Definition);
            var m=new A.NativeMetadata(r.GetInt32(10),r.GetInt32(1),r.GetByte(2),r.GetInt32(3),r.GetInt16(4),r.GetByte(5),r.GetByte(6),r.GetBoolean(7),r.IsDBNull(8)?null:r.GetString(8),r.IsDBNull(9)?null:r.GetInt32(9));
            var rm=i<6?A.Representation.NativeStorageBytes:A.Representation.MaxCompleteBytes;
            var tm=i<2?A.Representation.Ieee754Bits:i<4?A.Representation.MoneyScaledInteger:i<6?A.Representation.LegacyNativeChronons:rm;
            var rb=A.Bind(shape!,m,rm,ModelJson.Hash("convert(varbinary(max),column)+datalength:v1"));
            var tb=A.Bind(shape!,m,tm,ModelJson.Hash("typed native getter and full bytes:v1"));
            Need(rb is not null&&tb is not null,"native exact bind "+Names[i]);raw.Add(rb!);typed.Add(tb!);
        }
        Need(raw.Count==9,"complete native catalog");
        var rows=ImmutableArray.CreateBuilder<ImmutableArray<A.Cell>>();var tr=ImmutableArray.CreateBuilder<ImmutableArray<A.Cell>>();
        var sql="SELECT TOP(101) "+string.Join(",",Names.Select(n=>"DATALENGTH(["+n+"]),CONVERT(varbinary(max),["+n+"])"))+",[r],[f],[m],[sm],[dt],[sdt] FROM dbo.bg_additional_scalar";
        await using(var q=Q(sql))
        await using(var r=await q.ExecuteReaderAsync(ct))
        while(await r.ReadAsync(ct))
        {
            Need(rows.Count<100,"complete bounded rows");var rr=ImmutableArray.CreateBuilder<A.Cell>();var tt=ImmutableArray.CreateBuilder<A.Cell>();
            for(int i=0;i<9;i++)
            {
                if(r.IsDBNull(2*i)){Need(r.IsDBNull(2*i+1),"null projection");rr.Add(A.Cell.Null);tt.Add(A.Cell.Null);continue;}
                long len=Convert.ToInt64(r.GetValue(2*i));Need(len>=0&&len<=100000,"bounded complete actual bytes");
                var bytes=r.GetFieldValue<byte[]>(2*i+1);Need(bytes.LongLength==len,"no native projection truncation");
                var cell=A.Cell.Raw(len,bytes.ToImmutableArray());rr.Add(cell);
                A.Cell? t=i switch
                {
                    0=>A.Ieee(r.GetFloat(18)),1=>A.Ieee(r.GetDouble(19)),2=>A.Money(r.GetSqlMoney(20),A.Kind.Money),3=>A.Money(r.GetSqlMoney(21),A.Kind.SmallMoney),
                    4=>A.Cell.Chronons(len,r.GetSqlDateTime(22).DayTicks,r.GetSqlDateTime(22).TimeTicks),
                    5=>A.Cell.Chronons(len,(r.GetDateTime(23).Date-new DateTime(1900,1,1)).Days,r.GetDateTime(23).Hour*60+r.GetDateTime(23).Minute),
                    _=>cell
                };
                Need(t is not null,"typed exact observation");tt.Add(t!);
            }
            rows.Add(rr.ToImmutable());tr.Add(tt.ToImmutable());
        }
        await using(var q=Q("SELECT COUNT_BIG(*) FROM dbo.bg_additional_scalar"))Need((long)(await q.ExecuteScalarAsync(ct))! ==rows.Count,"exact count");
        var ra=raw.ToImmutable();var ta=typed.ToImmutable();var rv=rows.ToImmutable();var tv=tr.ToImmutable();
        var w=A.Capture(ra,rv);var tw=A.Capture(ta,tv);Need(w is not null&&tw is not null,"complete native witness");
        await tx.CommitAsync(ct);return new(ra,ta,rv,tv,w!,tw!,server);
    }
    internal static async Task<int> Run()
    {
        try
        {
            Need(Environment.GetEnvironmentVariable("BLUEGATE_SQL_ADDITIONAL_SCALAR_NATIVE_ONLY")=="1"&&Environment.GetEnvironmentVariable("BLUEGATE_LAB_TERMS_ACCEPTED")=="1","dedicated lab");
            var req=JsonSerializer.Deserialize<Request>(await Console.In.ReadLineAsync()??"",new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
            Need(req is not null&&Regex.IsMatch(req.SourceMarker,"^[a-f0-9]{48}$")&&Regex.IsMatch(req.TargetMarker,"^[a-f0-9]{48}$")&&req.SourceMarker!=req.TargetMarker,"marker shape");
            Need(new[]{req!.Source,req.Target,req.Restore}.Select(x=>new SqlConnectionStringBuilder(x).DataSource).Distinct().Count()==3,"distinct endpoints");
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));var ct=timeout.Token;
            var s=await Read(req.Source,req.SourceMarker,ct);var t=await Read(req.Target,req.TargetMarker,ct);var r=await Read(req.Restore,req.TargetMarker,ct);
            Need(new[]{s.Server,t.Server,r.Server}.Distinct().Count()==3,"independent physical servers");Console.WriteLine("PASS exact native catalog, owner and reader across three physical servers");
            Need(s.Witness.Rows==5&&A.SameExact(s.Witness,t.Witness)&&A.SameExact(t.Witness,r.Witness)&&A.SameExact(s.TypedWitness,t.TypedWitness)&&A.SameExact(t.TypedWitness,r.TypedWitness),"raw and typed witnesses agree within separate domains");Console.WriteLine("PASS complete native raw and typed tuples match independent restore");
            Need(s.Rows.Any(x=>x.All(c=>c.IsNull))&&s.Rows.Any(x=>x.Skip(6).All(c=>c.NativeLength>8000))&&s.Rows.Any(x=>x.Skip(6).All(c=>c.NativeLength==0)),"NULL empty and large MAX");
            Console.WriteLine("PASS NULL, empty, complete >8000 MAX bytes and UTF16 units");
            var singles=s.TypedRows.Where(x=>!x[0].IsNull).Select(x=>BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32BigEndian(x[0].Bytes.AsSpan()))).ToArray();
            var doubles=s.TypedRows.Where(x=>!x[1].IsNull).Select(x=>BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64BigEndian(x[1].Bytes.AsSpan()))).ToArray();
            Need(singles.Any(v=>v<0&&v>-1e-29f)&&singles.Any(v=>v>1e29f)&&singles.Contains(0)&&doubles.Any(v=>v>0&&v<1e-299)&&doubles.Any(v=>v< -1e299)&&doubles.Contains(0),"finite native IEEE edge observations");
            Need(s.TypedRows.Any(x=>x[2].ScaledMoney==long.MinValue&&x[3].ScaledMoney==int.MinValue)&&s.TypedRows.Any(x=>x[2].ScaledMoney==long.MaxValue&&x[3].ScaledMoney==int.MaxValue),"money bounds");
            Need(s.TypedRows.Any(x=>x[4].NativeUnits==1)&&s.TypedRows.Any(x=>x[5].NativeUnits==1439),"legacy stored units");Console.WriteLine("PASS finite native IEEE edges, money boundaries and actual legacy temporal units");
            Need(A.SameExact(s.Witness,A.Capture(s.Raw,s.Rows.Reverse()))&&!A.SameExact(s.Witness,A.Capture(s.Raw,s.Rows.RemoveAt(0)))&&!A.SameExact(s.Witness,A.Capture(s.Raw,s.Rows.Add(s.Rows[0]))),"tuple count and order");
            var large=s.Rows.First(x=>x[6].NativeLength>8000);Need(A.Capture(s.Raw,[large.SetItem(6,large[6] with{Bytes=large[6].Bytes.Take(8000).ToImmutableArray()})]) is null,"truncation rejected");
            Console.WriteLine("PASS exact multiset order, removal, duplication and prefix truncation controls");
            foreach(var row in s.Rows)
            {
                var text=string.Concat(row.Select(c=>c.IsNull?"NULL;":c.NativeLength!.Value.ToString(CultureInfo.InvariantCulture)+":"+Convert.ToHexString(SHA256.HashData(c.Bytes.AsSpan()))+";"));
                Console.WriteLine("ORACLE "+Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(text))));
            }
            return 0;
        }
        catch(Exception e){Console.WriteLine("FAIL "+e.GetType().Name+" "+(e is InvalidOperationException?e.Message:"native witness"));return 1;}
    }
}
