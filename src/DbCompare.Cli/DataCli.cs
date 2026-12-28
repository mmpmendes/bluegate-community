using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using DbCompare.Core;
using DbCompare.Data;

internal static class DataCli
{
    internal static async Task<int> Run(string[] args,CancellationToken token)
    {
        var mode=args[0];var values=new Dictionary<string,List<string>>(StringComparer.Ordinal);var flags=new HashSet<string>(StringComparer.Ordinal);
        string[] valueOptions=mode switch{
            "data-compare"=>["--engine","--schema","--table","--job","--key","--max-spool-mib"],
            "data-page"=>["--job","--filter","--after","--limit","--report"],
            "data-plan"=>["--engine","--job","--select","--script","--plan"],
            _=>throw new PlanBlockedException("invalid_command","Only data-compare, data-page, data-plan commands are available")
        };
        string[] flagOptions=mode switch{
            "data-compare"=>["--allow-insecure-local-lab","--allow-locking-read"],
            "data-plan"=>["--allow-insecure-local-lab","--allow-locking-read","--allow-destructive","--allow-identity"],
            _=>[]
        };
        for(int i=1;i<args.Length;i++)
        {
            var o=args[i];
            if(valueOptions.Contains(o,StringComparer.Ordinal))
            {
                if(i+1==args.Length||args[i+1].StartsWith("--",StringComparison.Ordinal))throw new PlanBlockedException("missing_option","Missing value for "+o);
                if(!values.TryGetValue(o,out var v))values[o]=v=[];
                if(o is not ("--key" or "--select")&&v.Count!=0)throw new PlanBlockedException("duplicate_option","Duplicate "+o);
                v.Add(args[++i]);
            }
            else if(flagOptions.Contains(o,StringComparer.Ordinal)){if(!flags.Add(o))throw new PlanBlockedException("duplicate_option","Duplicate flag");}
            else throw new PlanBlockedException("unknown_option","Unknown data command option (connections only via environment)");
        }
        string Require(string name)=>values.TryGetValue(name,out var v)&&v.Count>0?v[0]:throw new PlanBlockedException("missing_option","Missing "+name);
        string Secret(string name)=>Environment.GetEnvironmentVariable(name)??throw new PlanBlockedException("missing_connection","Set "+name+" securely");
        string? Option(string name)=>values.GetValueOrDefault(name)?.SingleOrDefault();
        void PrivateFile(string path,string content)
        {
            var options=new FileStreamOptions{Mode=FileMode.CreateNew,Access=FileAccess.Write,Share=FileShare.None};
            if(!OperatingSystem.IsWindows())options.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
            using var file=new FileStream(path,options);using var writer=new StreamWriter(file,new UTF8Encoding(false));writer.Write(content);
        }
        if(mode=="data-page")
        {
            var filter=Option("--filter") switch{null or "all"=>AlignmentFilter.All,"equal"=>AlignmentFilter.Equal,"different"=>AlignmentFilter.Different,_=>throw new PlanBlockedException("invalid_filter","Use all, equal or different")};
            if(!long.TryParse(Option("--after")??"0",NumberStyles.None,CultureInfo.InvariantCulture,out var after)||!int.TryParse(Option("--limit")??"100",NumberStyles.None,CultureInfo.InvariantCulture,out var limit))
                throw new PlanBlockedException("invalid_page","Invalid cursor or limit");
            var report=Require("--report");if(File.Exists(report))throw new PlanBlockedException("output_exists","New report path required");
            var page=DataComparison.Page(Require("--job"),filter,after,limit);
            PrivateFile(report,ModelJson.Serialize(page));Console.WriteLine($"Page exported: {page.Rows.Length} row(s).");return 0;
        }
        var engine=Require("--engine") switch{"sqlserver"=>Engine.SqlServer,"postgresql"=>Engine.PostgreSql,_=>throw new PlanBlockedException("invalid_engine","Use sqlserver or postgresql")};
        var lab=flags.Contains("--allow-insecure-local-lab");var lockRead=flags.Contains("--allow-locking-read");
        var source=new Endpoint(engine,Secret("DBCOMPARE_SOURCE"),lab);var target=new Endpoint(engine,Secret("DBCOMPARE_TARGET"),lab);
        if(mode=="data-compare")
        {
            var table=new TableRef(Require("--schema"),Require("--table"));
            var key=(values.GetValueOrDefault("--key")??[]).ToImmutableArray();
            if(!long.TryParse(Option("--max-spool-mib")??"2048",NumberStyles.None,CultureInfo.InvariantCulture,out var maxMiB)||maxMiB<1||maxMiB>32768)throw new PlanBlockedException("spool_limit","Use max-spool-mib between 1 and 32768");
            var result=await new DataComparison().CompareAsync(source,target,table,key,Require("--job"),lockRead,token,maxMiB*1024*1024);
            if(result.ReportOnly)Console.WriteLine("Report-only: "+result.ReportOnlyReason);
            else Console.WriteLine($"Compared: equal={result.Counts.Equal}, different={result.Counts.Different}, source-only={result.Counts.SourceOnly}, target-only={result.Counts.TargetOnly}; aligned rows stored privately.");
            Console.WriteLine($"Duration={result.Metrics.DurationMs}ms; logical bytes={result.Metrics.LogicalPayloadBytes}; provider bytes read={result.Metrics.ProviderBytesRead?.ToString()??"unavailable"}; peak WS={result.Metrics.PeakWorkingSetBytes}; spool={result.Metrics.SpoolBytes}.");
            return 0;
        }
        var script=Require("--script");var plan=Require("--plan");
        if(Path.GetFullPath(script)==Path.GetFullPath(plan)||File.Exists(script)||File.Exists(plan))throw new PlanBlockedException("output_exists","Use two new distinct output paths");
        var selected=(values.GetValueOrDefault("--select")??[]).ToImmutableArray();
        var export=await new DataPlanning().ExportAsync(source,target,Require("--job"),selected,flags.Contains("--allow-destructive"),flags.Contains("--allow-identity"),lockRead,token);
        PrivateFile(script,export.Script);PrivateFile(plan,ModelJson.Serialize(export));
        Console.WriteLine($"Exported exact reviewed SQL and parameters for {export.Operations.Length} operation(s). Nothing executed.");
        return 0;
    }
}
