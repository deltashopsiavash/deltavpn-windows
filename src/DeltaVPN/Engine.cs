using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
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
    private string? temp,xrayTemp;
    private Process? xray;
    private SafeFileHandle? xrayJob;
    public static string XrayBinary=>Path.Combine(AppContext.BaseDirectory,"core","xray","xray.exe");
    public bool Running=>process is {HasExited:false}&&(xray==null||!xray.HasExited);
    public static string Binary=>Path.Combine(AppContext.BaseDirectory,"core","sing-box.exe");
    static int Port(){var l=new TcpListener(IPAddress.Loopback,0);l.Start();int p=((IPEndPoint)l.LocalEndpoint).Port;l.Stop();return p;}
    public async Task Start(Profile profile,bool tun,CancellationToken ct,string stack="mixed"){
        Stop();if(!File.Exists(Binary))throw new InvalidOperationException("VPN engine missing");
        Directory.CreateDirectory(SessionStore.Root);temp=Path.Combine(SessionStore.Root,"config-"+Guid.NewGuid().ToString("N")+".json");
        port=Port();mixedPort=Port();while(mixedPort==port)mixedPort=Port();string secret=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));lastFailure="";
        try{
            int xp=0;string xpass="";
            if(profile.Xray!=null){
                if(!File.Exists(XrayBinary))throw new InvalidOperationException("Xray engine missing");
                xp=Port();while(xp==port||xp==mixedPort)xp=Port();xpass=Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
                xrayTemp=Path.Combine(SessionStore.Root,"xray-"+Guid.NewGuid().ToString("N")+".json");
                File.WriteAllText(xrayTemp,XrayProfiles.Build(profile,xp,xpass).ToJsonString());
                using(var test=Process.Start(InfoFor(XrayBinary,"run","-test","-c",xrayTemp))??throw new InvalidOperationException()){
                    try{await test.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(15),ct);}catch{try{test.Kill(true);}catch{}throw;}
                    if(test.ExitCode!=0)throw new InvalidOperationException("XRAY_CONFIG_REJECTED");
                }
                xray=Process.Start(InfoFor(XrayBinary,"run","-c",xrayTemp))??throw new InvalidOperationException();
                xrayJob=KillJob.Create(xray);
                bool ready=false;
                for(int i=0;i<40;i++){
                    ct.ThrowIfCancellationRequested();if(xray.HasExited)throw new InvalidOperationException("Xray exited");
                    try{using var socket=new TcpClient();await socket.ConnectAsync("127.0.0.1",xp,ct);ready=true;break;}catch(SocketException){}
                    await Task.Delay(200,ct);
                }
                if(!ready)throw new TimeoutException("XRAY_NOT_READY");
            }
            File.WriteAllText(temp,Profiles.Build(profile,tun,port,secret,xp,xpass,stack,mixedPort).ToJsonString());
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
                try{using var ping=await http.GetAsync("/version",ct);if(ping.IsSuccessStatusCode&&(!tun||TunnelPresent())){DeleteConfig();if(xrayTemp!=null){try{File.Delete(xrayTemp);}catch{}xrayTemp=null;}return;}}catch(HttpRequestException){}
                await Task.Delay(200,ct);
            }throw new TimeoutException(tun?"TUN_NOT_READY":"CONTROLLER_NOT_READY");
        }catch{Stop();throw;}
    }
    // Retain a small safe error code only: never log a subscription URL, UUID or raw engine error.
    static string Classify(string line){
        if(line.Contains("access is denied",StringComparison.OrdinalIgnoreCase)||line.Contains("permission denied",StringComparison.OrdinalIgnoreCase))return "ACCESS_DENIED";
        if(line.Contains("wintun",StringComparison.OrdinalIgnoreCase)||line.Contains("create tun",StringComparison.OrdinalIgnoreCase))return "TUN_DRIVER";
        if(line.Contains("address already in use",StringComparison.OrdinalIgnoreCase))return "PORT_IN_USE";
        if(line.Contains("no such host",StringComparison.OrdinalIgnoreCase))return "DNS_RESOLUTION";
        return "";
    }
    public static bool TunnelPresent()=>System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.Name.Equals("DeltaVPN",StringComparison.OrdinalIgnoreCase)&&n.GetIPProperties().UnicastAddresses.Any(u=>u.Address.ToString()=="172.19.0.1"));
    static ProcessStartInfo Info(params string[] args)=>InfoFor(Binary,args);
    static ProcessStartInfo InfoFor(string binary,params string[] args){var i=new ProcessStartInfo(binary){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(binary)!};foreach(var arg in args)i.ArgumentList.Add(arg);return i;}
    public async Task<int> Ping(CancellationToken ct){
        if(http==null||!Running)return -1;
        // Test a real HTTP request through the private authenticated loopback proxy.
        if(probeHttp!=null)foreach(var url in new[]{"https://cp.cloudflare.com/generate_204","https://www.gstatic.com/generate_204"}){
            try{var watch=Stopwatch.StartNew();using var r=await probeHttp.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,ct);if(r.IsSuccessStatusCode)return (int)Math.Max(1,watch.ElapsedMilliseconds);}
            catch(HttpRequestException){}catch(TaskCanceledException)when(!ct.IsCancellationRequested){}
        }
        foreach(var url in new[]{"https://www.google.com/generate_204","https://www.microsoft.com/favicon.ico"}){
            try{using var r=await http.GetAsync("/proxies/proxy/delay?timeout=6000&url="+Uri.EscapeDataString(url),ct);if(r.IsSuccessStatusCode){using var j=JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));if(j.RootElement.TryGetProperty("delay",out var d)&&d.GetInt32()>0)return d.GetInt32();}}catch(HttpRequestException){}catch(TaskCanceledException)when(!ct.IsCancellationRequested){}
        }return -1;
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