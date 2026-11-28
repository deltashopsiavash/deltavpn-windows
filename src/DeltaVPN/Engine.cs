using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Collections.Generic;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace DeltaVPN;
internal sealed class Engine : IDisposable {
    private Process? process;private SafeFileHandle? job;private HttpClient? http,probeHttp;private int port,mixedPort;
    private string lastFailure="";
    private bool tunnel;
    internal sealed record Uplink(string Name,string Loopback);
    internal string Failure=>Volatile.Read(ref lastFailure);
    static readonly string[] HealthUrls={"https://www.gstatic.com/generate_204","https://cp.cloudflare.com/generate_204","https://www.microsoft.com/favicon.ico"};
    private string? temp,xrayTemp;
    private Process? xray;
    private SafeFileHandle? xrayJob;
    public static string XrayBinary=>Path.Combine(AppContext.BaseDirectory,"core","xray","xray.exe");
    public bool Running=>process is {HasExited:false}&&(xray==null||!xray.HasExited);
    public static string Binary=>Path.Combine(AppContext.BaseDirectory,"core","sing-box.exe");
    [DllImport("dnsapi.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool DnsFlushResolverCache();
    static int Port(){var l=new TcpListener(IPAddress.Loopback,0);l.Start();int p=((IPEndPoint)l.LocalEndpoint).Port;l.Stop();return p;}
    public async Task Start(Profile profile,bool tun,CancellationToken ct,string stack="mixed",System.Text.Json.Nodes.JsonObject? bootstrap=null,Uplink? uplink=null){
        Stop();tunnel=tun;if(!File.Exists(Binary))throw new InvalidOperationException("ENGINE_MISSING");
        Directory.CreateDirectory(SessionStore.Root);temp=Path.Combine(SessionStore.Root,"config-"+Guid.NewGuid().ToString("N")+".json");
        port=Port();mixedPort=Port();while(mixedPort==port)mixedPort=Port();string secret=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));lastFailure="";
        try{
            int xp=0;string xpass="";
            if(profile.Xray!=null){
                if(!File.Exists(XrayBinary))throw new InvalidOperationException("Xray engine missing");
                xp=Port();while(xp==port||xp==mixedPort)xp=Port();xpass=Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
                xrayTemp=Path.Combine(SessionStore.Root,"xray-"+Guid.NewGuid().ToString("N")+".json");
                File.WriteAllText(xrayTemp,XrayProfiles.Build(profile,xp,xpass,bootstrap,uplink?.Name).ToJsonString());
                using(var test=Process.Start(InfoFor(XrayBinary,"run","-test","-c",xrayTemp))??throw new InvalidOperationException()){
                    try{await test.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(15),ct);}catch{try{test.Kill(true);}catch{}throw;}
                    if(test.ExitCode!=0)throw new InvalidOperationException("XRAY_CONFIG_REJECTED");
                }
                var xi=InfoFor(XrayBinary,"run","-c",xrayTemp);xi.RedirectStandardError=true;xi.RedirectStandardOutput=true;
                xray=Process.Start(xi)??throw new InvalidOperationException("XRAY_START");
                DataReceivedEventHandler capture=(_,args)=>{if(args.Data is string line){var reason=Classify(line);if(reason!="")Volatile.Write(ref lastFailure,reason);}};
                xray.ErrorDataReceived+=capture;xray.OutputDataReceived+=capture;xray.BeginErrorReadLine();xray.BeginOutputReadLine();
                xrayJob=KillJob.Create(xray);
                bool ready=false;
                for(int i=0;i<40;i++){
                    ct.ThrowIfCancellationRequested();if(xray.HasExited)throw new InvalidOperationException("Xray exited");
                    try{using var socket=new TcpClient();await socket.ConnectAsync("127.0.0.1",xp,ct);ready=true;break;}catch(SocketException){}
                    await Task.Delay(200,ct);
                }
                if(!ready)throw new TimeoutException("XRAY_NOT_READY");
            }
            File.WriteAllText(temp,Profiles.Build(profile,tun,port,secret,xp,xpass,stack,mixedPort,bootstrap,uplink?.Name,uplink?.Loopback).ToJsonString());
            var check=Info("check","-c",temp);using(var p=Process.Start(check)??throw new InvalidOperationException()){
                try{await p.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(15),ct);}catch{try{p.Kill(true);}catch{}throw;}
                if(p.ExitCode!=0)throw new InvalidOperationException("SING_CONFIG_REJECTED");
            }
            var run=Info("run","-c",temp);run.RedirectStandardError=true;
            process=Process.Start(run)??throw new InvalidOperationException("ENGINE_START");
            process.ErrorDataReceived+=(_,args)=>{if(args.Data is string line){var reason=Classify(line);if(reason!="")Volatile.Write(ref lastFailure,reason);}};
            process.BeginErrorReadLine();job=KillJob.Create(process);
            probeHttp=new HttpClient(new HttpClientHandler{UseProxy=true,Proxy=new WebProxy("http://127.0.0.1:"+mixedPort){Credentials=new NetworkCredential("delta",secret)},AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(7)};
            http=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false}){BaseAddress=new Uri("http://127.0.0.1:"+port),Timeout=TimeSpan.FromSeconds(15)};
            http.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",secret);
            for(int i=0;i<40;i++){
                ct.ThrowIfCancellationRequested();if(!Running)throw new InvalidOperationException(Volatile.Read(ref lastFailure) is {Length:>0} reason?reason:"ENGINE_EXIT");
                try{using var ping=await http.GetAsync("/version",ct);if(ping.IsSuccessStatusCode&&(!tun||TunnelPresent())){if(tun){try{DnsFlushResolverCache();}catch{}}DeleteConfig();if(xrayTemp!=null){try{File.Delete(xrayTemp);}catch{}xrayTemp=null;}return;}}catch(HttpRequestException){}
                await Task.Delay(200,ct);
            }throw new TimeoutException(tun?"TUN_NOT_READY":"CONTROLLER_NOT_READY");
        }catch{Stop();throw;}
    }
    // Retain a small safe error code only: never log a subscription URL, UUID or raw engine error.
    static string Classify(string line){
        if(line.Contains("access is denied",StringComparison.OrdinalIgnoreCase)||line.Contains("permission denied",StringComparison.OrdinalIgnoreCase))return "ACCESS_DENIED";
        if(line.Contains("wintun",StringComparison.OrdinalIgnoreCase)||line.Contains("create tun",StringComparison.OrdinalIgnoreCase))return "TUN_DRIVER";
        if(line.Contains("address already in use",StringComparison.OrdinalIgnoreCase))return "PORT_IN_USE";
        if(line.Contains("no such host",StringComparison.OrdinalIgnoreCase)||line.Contains("failed to lookup",StringComparison.OrdinalIgnoreCase))return "DNS_RESOLUTION";
        if(line.Contains("certificate",StringComparison.OrdinalIgnoreCase)||line.Contains("tls handshake",StringComparison.OrdinalIgnoreCase))return "TLS_HANDSHAKE";
        if(line.Contains("connection refused",StringComparison.OrdinalIgnoreCase))return "SERVER_REFUSED";
        if(line.Contains("i/o timeout",StringComparison.OrdinalIgnoreCase)||line.Contains("connection timed out",StringComparison.OrdinalIgnoreCase))return "SERVER_TIMEOUT";
        return "";
    }
    public static bool TunnelPresent()=>System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.Name.Equals("DeltaVPN",StringComparison.OrdinalIgnoreCase)&&n.GetIPProperties().UnicastAddresses.Any(u=>u.Address.ToString()=="172.19.0.1"));
    static ProcessStartInfo Info(params string[] args)=>InfoFor(Binary,args);
    static ProcessStartInfo InfoFor(string binary,params string[] args){var i=new ProcessStartInfo(binary){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(binary)!};foreach(var arg in args)i.ArgumentList.Add(arg);return i;}
    static async Task<int> Probe(HttpClient client,CancellationToken ct){
        foreach(var url in HealthUrls){
            ct.ThrowIfCancellationRequested();
            try{
                var watch=Stopwatch.StartNew();
                using var r=await client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,ct);
                bool ok=url.EndsWith("generate_204",StringComparison.Ordinal)?r.StatusCode==HttpStatusCode.NoContent:r.IsSuccessStatusCode;
                if(ok)return (int)Math.Max(1,watch.ElapsedMilliseconds);
            }catch(HttpRequestException){}catch(TaskCanceledException)when(!ct.IsCancellationRequested){}
        }
        return -1;
    }
    public async Task<int> Ping(CancellationToken ct){
        if(probeHttp==null||!Running)return -1;
        return await Probe(probeHttp,ct);
    }
    // This second probe must enter the Windows TUN, rather than the private proxy.
    // Bind its TCP socket to the tunnel's own address; never fall back to the physical NIC.
    public async Task<int> VerifyTunnel(CancellationToken ct){
        if(!tunnel||!Running||!TunnelPresent())return -1;
        var nic=System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n=>n.Name.Equals("DeltaVPN",StringComparison.OrdinalIgnoreCase)&&n.GetIPProperties().UnicastAddresses.Any(u=>u.Address.ToString()=="172.19.0.1"));
        int index=nic?.GetIPProperties().GetIPv4Properties()?.Index??0;
        if(index<=0)return -1;
        using var handler=new SocketsHttpHandler{UseProxy=false,AllowAutoRedirect=false,ConnectTimeout=TimeSpan.FromSeconds(6)};
        handler.ConnectCallback=async (context,cancel)=>{
            var ips=await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host,cancel);
            foreach(var ip in ips.Where(x=>x.AddressFamily==AddressFamily.InterNetwork)){
                var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);
                try{
                    // Windows IP_UNICAST_IF requires the index in network byte order.
                    socket.SetSocketOption(SocketOptionLevel.IP,(SocketOptionName)31,IPAddress.HostToNetworkOrder(index));
                    socket.Bind(new IPEndPoint(IPAddress.Parse("172.19.0.1"),0));
                    await socket.ConnectAsync(new IPEndPoint(ip,context.DnsEndPoint.Port),cancel);
                    return new NetworkStream(socket,true);
                }catch{socket.Dispose();cancel.ThrowIfCancellationRequested();}
            }
            throw new HttpRequestException("TUN TCP probe failed");
        };
        using var client=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(8)};
        return await Probe(client,ct);
    }
    // Check the native DNS path and a real document body, not just a small 204 response.
    // No browser proxy is changed; separately report an existing manual/PAC proxy.
    public async Task<string?> VerifyWeb(CancellationToken ct){
        if(!tunnel||!Running||!TunnelPresent())return "TUN_NOT_READY";
        using var client=new HttpClient(new SocketsHttpHandler{UseProxy=false,AllowAutoRedirect=false,ConnectTimeout=TimeSpan.FromSeconds(7)}){Timeout=TimeSpan.FromSeconds(12)};
        bool dns=false,web=false;
        foreach(var url in new[]{"https://example.com/","https://www.cloudflare.com/","https://www.google.com/"}){
            ct.ThrowIfCancellationRequested();
            try{
                var host=new Uri(url).Host;
                var addresses=await Dns.GetHostAddressesAsync(host,ct).WaitAsync(TimeSpan.FromSeconds(6),ct);
                if(!addresses.Any(x=>x.AddressFamily==AddressFamily.InterNetwork))continue;dns=true;
                // Do not report web readiness while DNS still advertises the unsupported IPv6 path.
                if(addresses.Any(x=>x.AddressFamily==AddressFamily.InterNetworkV6))return "WINDOWS_IPV6_DNS";
                using var response=await client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,ct);
                if(!response.IsSuccessStatusCode)continue;
                await using var body=await response.Content.ReadAsStreamAsync(ct);
                var buffer=new byte[4096];int total=0;
                using var read=CancellationTokenSource.CreateLinkedTokenSource(ct);read.CancelAfter(TimeSpan.FromSeconds(12));
                while(total<512){int n=await body.ReadAsync(buffer.AsMemory(),read.Token);if(n==0)break;total+=n;}
                if(total>=512){web=true;break;}
            }catch(Exception ex)when(!ct.IsCancellationRequested&&(ex is HttpRequestException or SocketException or TimeoutException or OperationCanceledException or IOException)){}
        }
        return web?null:dns?"WEB_BODY_FAILED":"WINDOWS_DNS_FAILED";
    }
    public static bool ExistingSystemProxy(){
        try{
            var target=new Uri("https://example.com/");
            var proxy=HttpClient.DefaultProxy;
            var address=proxy.GetProxy(target);
            return !proxy.IsBypassed(target)&&address!=null&&address!=target;
        }catch{return false;}
    }
    // Resolve control-plane and outer proxy names BEFORE installing strict TUN DNS rules.
    // Preserve TLS hostnames; use these addresses only as a bootstrap DNS cache.
    // Discover the interface Windows actually routes the remote server through before TUN exists.
    // UDP Connect selects a local source address without sending a datagram.
    public static Uplink FindUplink(Profile profile,System.Text.Json.Nodes.JsonObject bootstrap){
        var interfaces=NetworkInterface.GetAllNetworkInterfaces();
        var loop=interfaces.FirstOrDefault(n=>n.NetworkInterfaceType==NetworkInterfaceType.Loopback&&n.GetIPProperties().UnicastAddresses.Any(a=>a.Address.Equals(IPAddress.Loopback)));
        if(loop==null)throw new InvalidOperationException("LOOPBACK_INTERFACE");
        foreach(var host in Profiles.RemoteHosts(profile).Distinct(StringComparer.OrdinalIgnoreCase)){
            IEnumerable<string?> values=IPAddress.TryParse(host,out _)?new[]{host}:bootstrap[host] is System.Text.Json.Nodes.JsonArray arr?arr.Select(v=>v?.ToString()):Array.Empty<string?>();
            foreach(var value in values.OrderBy(v=>IPAddress.TryParse(v,out var addr)&&addr.AddressFamily==AddressFamily.InterNetwork?0:1)){
                if(!IPAddress.TryParse(value,out var remote)||IPAddress.IsLoopback(remote))continue;
                try{
                    using var socket=new Socket(remote.AddressFamily,SocketType.Dgram,ProtocolType.Udp);
                    socket.Connect(new IPEndPoint(remote,443));
                    if(socket.LocalEndPoint is not IPEndPoint local)continue;
                    var nic=interfaces.FirstOrDefault(n=>n.OperationalStatus==OperationalStatus.Up&&n.NetworkInterfaceType!=NetworkInterfaceType.Loopback&&!n.Name.Equals("DeltaVPN",StringComparison.OrdinalIgnoreCase)&&n.GetIPProperties().UnicastAddresses.Any(a=>a.Address.Equals(local.Address)));
                    if(nic!=null)return new Uplink(nic.Name,loop.Name);
                }catch(SocketException){}
            }
        }
        throw new InvalidOperationException("UPLINK_NOT_FOUND");
    }
    public static async Task<System.Text.Json.Nodes.JsonObject> Bootstrap(Profile p,CancellationToken ct){
        var result=new System.Text.Json.Nodes.JsonObject();
        foreach(var host in Profiles.BootstrapHosts(p).Distinct(StringComparer.OrdinalIgnoreCase)){
            if(string.IsNullOrWhiteSpace(host)||IPAddress.TryParse(host,out _))continue;
            var addresses=await Dns.GetHostAddressesAsync(host,ct);
            var usable=addresses.Where(x=>!IPAddress.IsLoopback(x)&&!x.Equals(IPAddress.Any)&&!x.Equals(IPAddress.IPv6Any)).Distinct().Take(16).ToArray();
            if(usable.Length==0)throw new InvalidOperationException("BOOTSTRAP_DNS");
            result[host]=new System.Text.Json.Nodes.JsonArray(usable.Select(x=>(System.Text.Json.Nodes.JsonNode?)System.Text.Json.Nodes.JsonValue.Create(x.ToString())).ToArray());
        }
        return result;
    }
    public async Task<(long Down,long Up)> Traffic(CancellationToken ct){
        if(http==null||!Running)return(0,0);
        using var r=await http.GetAsync("/traffic",HttpCompletionOption.ResponseHeadersRead,ct);r.EnsureSuccessStatusCode();
        await using var s=await r.Content.ReadAsStreamAsync(ct);using var reader=new StreamReader(s);
        var line=await reader.ReadLineAsync(ct);if(line==null)return(0,0);
        using var j=JsonDocument.Parse(line);return(j.RootElement.GetProperty("down").GetInt64(),j.RootElement.GetProperty("up").GetInt64());
    }
    private void DeleteConfig(){if(temp!=null){try{File.Delete(temp);}catch{}temp=null;}}
    public void Stop(){probeHttp?.Dispose();probeHttp=null;http?.Dispose();http=null;if(process!=null){try{if(!process.HasExited){process.Kill(true);process.WaitForExit(3000);}}catch{}process.Dispose();process=null;}job?.Dispose();job=null;if(xray!=null){try{if(!xray.HasExited){xray.Kill(true);xray.WaitForExit(3000);}}catch{}xray.Dispose();xray=null;}xrayJob?.Dispose();xrayJob=null;if(xrayTemp!=null){try{File.Delete(xrayTemp);}catch{}xrayTemp=null;}DeleteConfig();}
    public void Dispose()=>Stop();
}
internal static class KillJob {
    [StructLayout(LayoutKind.Sequential)]struct Basic {public long A,B;public uint Flags;public UIntPtr Min,Max;public uint Active;public UIntPtr Affinity;public uint Priority,Scheduling;}
    [StructLayout(LayoutKind.Sequential)]struct Io {public ulong A,B,C,D,E,F;}
    [StructLayout(LayoutKind.Sequential)]struct Extended {public Basic Basic;public Io Io;public UIntPtr A,B,C,D;}
    [DllImport("kernel32.dll",SetLastError=true)]static extern SafeFileHandle CreateJobObject(IntPtr attrs,string? name);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool SetInformationJobObject(SafeFileHandle job,int cls,ref Extended value,uint size);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool AssignProcessToJobObject(SafeFileHandle job,IntPtr process);
    public static SafeFileHandle Create(Process p){var j=CreateJobObject(IntPtr.Zero,null);var info=new Extended{Basic=new Basic{Flags=0x2000}};
        if(j.IsInvalid||!SetInformationJobObject(j,9,ref info,(uint)Marshal.SizeOf<Extended>())||!AssignProcessToJobObject(j,p.Handle)){j.Dispose();throw new InvalidOperationException("Cannot supervise VPN process");}return j;}
}