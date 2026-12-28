using System.Net;
using Microsoft.Data.SqlClient;
using Npgsql;
using DbCompare.Core;

sealed class EphemeralRoot : IDisposable
{
    readonly FileStream ownership;
    public string Runtime { get; }
    public EphemeralRoot(string root)
    {
        root=Path.GetFullPath(root);
        Directory.CreateDirectory(root);
        if(!OperatingSystem.IsWindows())File.SetUnixFileMode(root,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
        ownership=new FileStream(Path.Combine(root,".dbcompare-m5.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        try {
            // Recover only directories marked by a previous M5 instance; never
            // remove legacy history or arbitrary directories in the chosen root.
            foreach(var dir in Directory.EnumerateDirectories(root,"session-*"))
                if(Guid.TryParseExact(Path.GetFileName(dir)[8..],"N",out _) &&
                   (File.GetAttributes(dir)&FileAttributes.ReparsePoint)==0 &&
                   File.Exists(Path.Combine(dir,".dbcompare-m5-runtime")))Directory.Delete(dir,true);
            Runtime=Path.Combine(root,"session-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Runtime);
            if(!OperatingSystem.IsWindows())File.SetUnixFileMode(Runtime,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
            File.WriteAllText(Path.Combine(Runtime,".dbcompare-m5-runtime"),"");
        } catch {ownership.Dispose();throw;}
    }
    public void Dispose(){try{Directory.Delete(Runtime,true);}finally{ownership.Dispose();}}
}

sealed class SessionRegistry(string runtime,TimeSpan ttl,TimeSpan reviewTtl,bool lab,bool containerMode)
{
    readonly object gate=new();
    string? sid; Workspace? current; bool stopped;
    void ExpireLocked(){
        if(current is null)return;
        if(current.TryExpire(ttl)||current.CanErase)TryEraseLocked();
    }
    bool TryEraseLocked(){
        try{current!.Erase();current=null;sid=null;return true;}
        catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
    }
    public bool Open(string? cookie,out string id,out Workspace? ws){lock(gate){
        ExpireLocked();
        if(stopped||current is not null&&cookie!=sid){id="";ws=null;return false;}
        if(current is null){sid=Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));current=new Workspace(Path.Combine(runtime,sid),reviewTtl,lab,containerMode);}
        if(!current.ResumeSession()){id="";ws=null;return false;}id=sid!;ws=current;return true;
    }}
    public bool TryEnter(string cookie,string token,bool touch,out Workspace? ws){lock(gate){
        ExpireLocked();ws=null;if(stopped||sid!=cookie||current is null||!current.TryEnterRequest(token,touch))return false;
        ws=current;return true;
    }}
    public void Close(string cookie,Workspace ws){lock(gate){
        if(cookie!=sid||current!=ws||!ws.TryEnd())throw new PlanBlockedException("busy","Finish or cancel the current operation before ending the session");
        if(!TryEraseLocked())throw new PlanBlockedException("cleanup_pending","Session revoked; local cleanup pending. No new session until cleanup succeeds.");
    }}
    public async Task SweepAsync(CancellationToken token){
        try{using var timer=new PeriodicTimer(TimeSpan.FromSeconds(Math.Clamp(ttl.TotalSeconds/2,1,10)));while(await timer.WaitForNextTickAsync(token))lock(gate)ExpireLocked();}
        catch(OperationCanceledException)when(token.IsCancellationRequested){}
    }
    public void BeginShutdown(){lock(gate){stopped=true;current?.BeginShutdown();}}
    public async Task DisposeAsync(){Workspace? ws;lock(gate){stopped=true;ws=current;}
        if(ws is not null)await ws.DrainAndEraseAsync();
        lock(gate){current=null;sid=null;}
    }
}

static class ContainerNetwork
{
    // Reject direct calls from other bridge containers. The loopback-published
    // Docker port reaches Kestrel from the bridge gateway, or loopback when
    // invoked inside the isolated container. No forwarded-header trust.
    public static IPAddress DefaultGateway(){
        if(!OperatingSystem.IsLinux())throw new InvalidOperationException("Container mode requires Linux");
        foreach(var line in File.ReadLines("/proc/net/route").Skip(1)){
            var parts=line.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            if(parts.Length>=4&&parts[1]=="00000000"&&uint.TryParse(parts[2],System.Globalization.NumberStyles.HexNumber,null,out var address)&&address!=0){
                var bytes=BitConverter.GetBytes(address);if(!BitConverter.IsLittleEndian)Array.Reverse(bytes);
                return new IPAddress(bytes);
            }
        }
        throw new InvalidOperationException("Cannot determine Docker bridge gateway; refusing container listener");
    }
    static bool TcpHost(string host)=>host.Length is >0 and <=253 &&
        (IPAddress.TryParse(host.Trim('[',']'),out _) || Uri.CheckHostName(host)==UriHostNameType.Dns) &&
        !host.Contains('/')&&!host.Contains('\\')&&!host.Contains('%')&&!host.Contains(',')&&!host.Contains(' ');
    static void CheckHost(string host,bool lab){
        if(!TcpHost(host)||!lab&&(host.Equals("localhost",StringComparison.OrdinalIgnoreCase)||IPAddress.TryParse(host.Trim('[',']'),out var address)&&
            (IPAddress.IsLoopback(address)||address.Equals(IPAddress.Any)||address.Equals(IPAddress.IPv6Any)||address.IsIPv6LinkLocal||address.IsIPv4MappedToIPv6&&IPAddress.IsLoopback(address.MapToIPv4())||address.GetAddressBytes() is [169,254,_,_])))
            throw new PlanBlockedException("connection","Container connections require one explicit TCP database host");
    }
    public static void CheckSql(SqlConnectionStringBuilder b,bool lab){
        var host=b.DataSource;
        if(host.StartsWith("tcp:",StringComparison.OrdinalIgnoreCase))host=host[4..];
        var comma=host.LastIndexOf(',');
        if(comma>=0){if(!int.TryParse(host[(comma+1)..],out var port)||port is <1 or >65535)throw new PlanBlockedException("connection","Invalid SQL Server TCP port");host=host[..comma];}
        CheckHost(host,lab);
        if(b.IntegratedSecurity||string.IsNullOrEmpty(b.UserID)||string.IsNullOrEmpty(b.Password)||
           b.Authentication is not (SqlAuthenticationMethod.NotSpecified or SqlAuthenticationMethod.SqlPassword)||!string.IsNullOrEmpty(b.FailoverPartner))
            throw new PlanBlockedException("connection","Container SQL Server requires named SQL credentials and a single TCP endpoint");
    }
    public static void CheckPg(NpgsqlConnectionStringBuilder b,bool lab){
        CheckHost(b.Host!,lab);
        if(string.IsNullOrEmpty(b.Username)||string.IsNullOrEmpty(b.Password)||!string.IsNullOrEmpty(b.Passfile)||!string.IsNullOrEmpty(b.SslCertificate)||!string.IsNullOrEmpty(b.SslKey)||!string.IsNullOrEmpty(b.RootCertificate))
            throw new PlanBlockedException("connection","Container PostgreSQL requires explicit credentials; local credential or certificate files are not admitted");
    }
}
