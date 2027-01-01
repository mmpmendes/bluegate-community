using DbCompare.PostgreSql;
internal static class PgSchemaScopeCapabilityOffline
{
    internal static int Run()
    {
        foreach(var a in new[]{false,true})
        foreach(var b in new[]{false,true})
        foreach(var c in new[]{false,true})
        foreach(var d in new[]{false,true})
        {
            if(PostgreSqlAdapter.SchemaScopeWriterQualified(false,false,a,b,c,d)!=a||
               PostgreSqlAdapter.SchemaScopeWriterQualified(false,true,a,b,c,d)!=b||
               PostgreSqlAdapter.SchemaScopeWriterQualified(true,false,a,b,c,d)!=c||
               PostgreSqlAdapter.SchemaScopeWriterQualified(true,true,a,b,c,d)!=d)
                throw new InvalidOperationException("Scope must not inherit another writer gate");
            Console.WriteLine($"PASS scoped gates new independent={a}, new related={b}, existing empty={c}, existing related={d}");
        }
        return 0;
    }
}
