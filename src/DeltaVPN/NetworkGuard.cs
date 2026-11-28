using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
namespace DeltaVPN;
internal static class NetworkGuard {
    public static string Binary=>Path.Combine(AppContext.BaseDirectory,"core","DeltaGuard.exe");
    public static async Task<int> Run(string action,CancellationToken ct=default){
        if(!File.Exists(Binary))return 2;
        var info=new ProcessStartInfo(Binary){UseShellExecute=false,CreateNoWindow=true};
        info.ArgumentList.Add(action);
        if(action=="on"){
            info.ArgumentList.Add(Environment.ProcessPath!);
            info.ArgumentList.Add(Engine.Binary);
            info.ArgumentList.Add(Engine.XrayBinary);
        }
        using var p=Process.Start(info)??throw new InvalidOperationException("GUARD_START");
        try{await p.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(15),ct);return p.ExitCode;}
        catch{try{p.Kill(true);}catch{}throw;}
    }
}