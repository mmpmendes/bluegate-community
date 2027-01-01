using DbCompare.PostgreSql;
using Approved=DbCompare.PostgreSql.PostgreSqlAdapter.DateProtectionIdentity;
using Actual=DbCompare.PostgreSql.PostgreSqlAdapter.IdentityDatabase;

internal static class PgDateProtectionIdentityOffline
{
    internal static int Run()
    {
        void Check(bool good,string label){if(!good)throw new InvalidOperationException(label);Console.WriteLine("PASS date protection identity: "+label);}
        var expected=new Approved("dbcmp","100","123456789","127.0.0.1", "5432");
        var observed=new Actual("dbcmp",100,"123456789","127.0.0.1",5432);
        Check(expected.Matches(observed),"exact approved physical identity");
        Check(!expected.Matches(observed with{Oid=101}),"different same-name database OID rejected");
        Check(!expected.Matches(observed with{Cluster="123456790"}),"different cluster rejected even at same address");
        Check(!expected.Matches(observed with{Address="127.0.0.2"}),"different observed transport rejected");
        Check(!expected.Matches(observed with{Port=5433}),"different observed port rejected");
        Check(!expected.Matches(observed with{Name="other"}),"different database name rejected");
        Check(!expected.Matches(observed with{Cluster=""}),"unavailable cluster identity rejected");
        Check(!(expected with{ClusterId=""}).Matches(observed with{Cluster=""}),"matching missing cluster identities rejected");
        Check(!(expected with{Port="0"}).Matches(observed with{Port=0}),"matching unavailable port rejected");
        return 0;
    }
}
