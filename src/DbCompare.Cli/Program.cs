using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using DbCompare.Core;
using DbCompare.SqlServer;
using DbCompare.PostgreSql;

bool lab = false;
CancellationTokenSource cts=new();
Console.CancelKeyPress += (_,e)=>{e.Cancel=true;cts.Cancel();};
try
{
    if(args.Length==0 || args[0]=="--help" || args[0]=="help")
    {
        Console.WriteLine("""
Bluegate — DbCompare DDL export (M1; never applies SQL)
  compare --engine sqlserver|postgresql --report NEW_FILE [--filter all|equal|different]
  plan --engine sqlserver|postgresql --from-report FILE --select ID [--select ID ...]
       [--include-dependencies] [--allow-destructive] --script NEW_SQL --plan NEW_JSON
Data commands: data-compare, data-page, data-plan (see docs/M2-ARCHITECTURE.md).
Connection strings: DBCOMPARE_SOURCE and DBCOMPARE_TARGET environment variables.
TLS validation required. --allow-insecure-local-lab is restricted to 127.0.0.1/dbcmp.
""");
        return 0;
    }
    if(args[0].StartsWith("data-",StringComparison.Ordinal)){lab=args.Contains("--allow-insecure-local-lab",StringComparer.Ordinal);return await DataCli.Run(args,cts.Token);}
    var mode=args[0];
    if(mode is not ("compare" or "plan"))throw new PlanBlockedException("invalid_command","Only compare and plan commands are available");
    var values=new Dictionary<string,List<string>>(StringComparer.Ordinal);
    var flags=new HashSet<string>(StringComparer.Ordinal);
    var valueOptions=mode=="compare"?new[]{"--engine","--report","--filter"}:new[]{"--engine","--from-report","--select","--script","--plan"};
    var flagOptions=mode=="compare"?new[]{"--allow-insecure-local-lab"}:new[]{"--allow-insecure-local-lab","--include-dependencies","--allow-destructive"};
    for(int i=1;i<args.Length;i++)
    {
        var option=args[i];
        if(valueOptions.Contains(option,StringComparer.Ordinal))
        {
            if(i+1==args.Length||args[i+1].StartsWith("--",StringComparison.Ordinal))throw new PlanBlockedException("missing_option","Missing value for "+option);
            if(!values.TryGetValue(option,out var data))values[option]=data=[];
            if(option!="--select"&&data.Count!=0)throw new PlanBlockedException("duplicate_option","Duplicate option "+option);
            data.Add(args[++i]);
        }
        else if(flagOptions.Contains(option,StringComparer.Ordinal))
        {
            if(!flags.Add(option))throw new PlanBlockedException("duplicate_option","Duplicate option "+option);
        }
        else throw new PlanBlockedException("unknown_option","Unknown option (connection strings are accepted only via environment)");
    }
    string Required(string name) => values.TryGetValue(name,out var v)&&v.Count>0?v[0]:throw new PlanBlockedException("missing_option","Missing "+name);
    string Secret(string name)=>Environment.GetEnvironmentVariable(name)??throw new PlanBlockedException("missing_connection","Set "+name+" securely");
    var engine=Required("--engine") switch {"sqlserver"=>Engine.SqlServer,"postgresql"=>Engine.PostgreSql,_=>throw new PlanBlockedException("invalid_engine","Use sqlserver or postgresql")};
    lab=flags.Contains("--allow-insecure-local-lab");
    var source=new Endpoint(engine,Secret("DBCOMPARE_SOURCE"),lab);
    var target=new Endpoint(engine,Secret("DBCOMPARE_TARGET"),lab);
    IDdlAdapter adapter=engine==Engine.SqlServer?new SqlServerAdapter():new PostgreSqlAdapter();
    void NewFile(string path,string content)
    {
        var options=new FileStreamOptions{Mode=FileMode.CreateNew,Access=FileAccess.Write,Share=FileShare.None};
        if(!OperatingSystem.IsWindows())options.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
        using var file=new FileStream(path,options);
        using var writer=new StreamWriter(file,new UTF8Encoding(false));writer.Write(content);

    }
    if(mode=="compare")
    {
        var path=Required("--report");
        if(File.Exists(path))throw new PlanBlockedException("output_exists","Report output already exists");
        var result=await adapter.CompareAsync(source,target,cts.Token);
        var filter=values.GetValueOrDefault("--filter")?.SingleOrDefault() switch {
            null or "all"=>AlignmentFilter.All,"equal"=>AlignmentFilter.Equal,"different"=>AlignmentFilter.Different,
            _=>throw new PlanBlockedException("invalid_filter","Use all, equal or different")};
        NewFile(path,ModelJson.Serialize(result with {Filter=filter}));
        Console.WriteLine($"Compared: {result.Differences.Length} observed differences; {result.Differences.Count(x=>x.ExportSupported)} exportable. Global equality is not certified.");
        return 0;
    }
    var reportFile=Required("--from-report");
    var scriptFile=Required("--script");var planFile=Required("--plan");
    if(Path.GetFullPath(scriptFile)==Path.GetFullPath(planFile)||File.Exists(scriptFile)||File.Exists(planFile))
        throw new PlanBlockedException("output_exists","Use two new, distinct output paths");
    using var report=JsonDocument.Parse(await File.ReadAllTextAsync(reportFile,cts.Token));
    var body=report.RootElement;
    if(body.GetProperty("engine").GetString()!=engine.ToString())throw new PlanBlockedException("cross_engine","Report engine does not match");
    var selected=values.GetValueOrDefault("--select")??[];
    var request=new SelectionRequest(body.GetProperty("sourceFingerprint").GetString()!,body.GetProperty("targetFingerprint").GetString()!,selected.ToImmutableArray(),flags.Contains("--include-dependencies"),flags.Contains("--allow-destructive"),
        body.GetProperty("sourceEndpoint").Deserialize<EndpointIdentity>(ModelJson.Options),body.GetProperty("targetEndpoint").Deserialize<EndpointIdentity>(ModelJson.Options));
    var plan=await adapter.ExportAsync(source,target,request,cts.Token);
    NewFile(scriptFile,plan.Script);NewFile(planFile,ModelJson.Serialize(plan));
    Console.WriteLine($"Exported selected DDL script; {plan.Included.Length} selected difference(s), {plan.AddedDependencies.Length} dependency additions. Nothing executed.");
    return 0;
}
catch(PlanBlockedException e){Console.Error.WriteLine("BLOCKED "+e.Code+": "+e.Message);return 2;}
catch(OperationCanceledException){Console.Error.WriteLine("Cancelled");return 130;}
catch(Exception e)
{
    // Do not leak driver error details, connection strings or schema content in ordinary CLI errors.
    Console.Error.WriteLine("FAILED "+e.GetType().Name+"; no SQL executed by Bluegate");
    if(lab&&Environment.GetEnvironmentVariable("DBCOMPARE_LAB_DIAGNOSTICS")=="1")
    {
        // Diagnostic path only for the loopback synthetic fixture. Redact standard password keys.
        var message=e.Message;
        foreach(var name in new[]{"DBCOMPARE_SOURCE","DBCOMPARE_TARGET"})
        {
            var raw=Environment.GetEnvironmentVariable(name);
            if(string.IsNullOrEmpty(raw))continue;
            message=message.Replace(raw,"[redacted]",StringComparison.Ordinal);
            var b=new System.Data.Common.DbConnectionStringBuilder{ConnectionString=raw};
            foreach(var key in new[]{"Password","Pwd"})if(b.TryGetValue(key,out var v)&&v is string value&&!string.IsNullOrEmpty(value))message=message.Replace(value,"[redacted]",StringComparison.Ordinal);
        }
        Console.Error.WriteLine(message);
        Console.Error.WriteLine(e.StackTrace);
    }
    return 1;
}
