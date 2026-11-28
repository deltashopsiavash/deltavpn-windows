using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DeltaVPN;
internal sealed class ApiException(int status, string reason) : Exception(reason) {
    public bool Revoked => status == 401 && reason == "session";
    public string Reason => reason;
}
internal sealed record Account(string Token,string Name,long Limit,long Used,long Remaining,long Deadline,bool Allowed,string[] Configs,bool Ready,long Revision,long Reconnect,int Minutes) {
    public long Seconds => Math.Max(0,(Deadline-Environment.TickCount64+999)/1000);
    public bool CanConnect => Allowed && Remaining>0 && Seconds>0;
}
internal sealed class Api {
    public const string Endpoint="https://bot.deltajanebishop.ir/deltabotvps/delta_app_api.php";
    private readonly HttpClient http=new(new HttpClientHandler { AllowAutoRedirect=false,UseProxy=false }) { Timeout=TimeSpan.FromSeconds(30) };
    public async Task<JsonElement> Call(object body,CancellationToken ct=default) {
        using var req=new HttpRequestMessage(HttpMethod.Post,Endpoint){Content=JsonContent.Create(body)};
        using var response=await http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct);
        await using var stream=await response.Content.ReadAsStreamAsync(ct);
        using var data=new MemoryStream(); var buf=new byte[8192];
        int n; while((n=await stream.ReadAsync(buf,ct))>0){if(data.Length+n>4_000_000)throw new InvalidDataException();data.Write(buf,0,n);}
        using var json=JsonDocument.Parse(data.ToArray());var root=json.RootElement;
        if(!response.IsSuccessStatusCode)throw new ApiException((int)response.StatusCode,root.TryGetProperty("error",out var err)?err.GetString()??"":"");
        return root.Clone();
    }
    static Account Decode(JsonElement r) {
        string S(string k)=>r.GetProperty(k).GetString()??"";
        long N(string k)=>r.GetProperty(k).GetInt64();
        var token=S("token");long limit=N("limit_bytes"),used=N("used_bytes"),remaining=N("remaining_bytes"),seconds=N("expires")-N("server_now");
        var configs=r.GetProperty("configs").EnumerateArray().Select(x=>x.GetString()??"").ToArray();
        bool allowed=r.GetProperty("can_connect").GetBoolean();
        long revision=N("refresh_revision"), reconnect=N("reconnect_revision");int minutes=(int)N("refresh_minutes");
        if(!Regex.IsMatch(token,"^[a-f0-9]{64}$")||!r.GetProperty("quota_enforced").GetBoolean()||limit<=0||used<0||remaining!=Math.Max(0,limit-used)||seconds>315360000||configs.Length>1000||revision<0||reconnect<0||reconnect>revision||minutes is <1 or >1440||allowed&&(remaining<=0||S("panel_status")!="active"))throw new InvalidDataException("Invalid account response");
        return new(token,S("username"),limit,used,remaining,Environment.TickCount64+Math.Max(0,seconds)*1000,allowed,configs,!r.TryGetProperty("configs_ready",out var ready)||ready.GetBoolean(),revision,reconnect,minutes);
    }
    public async Task<Account> Login(string username,string password,CancellationToken ct)=>Decode(await Call(new {action="login",username,password,device_id=SessionStore.DeviceId(),device_model="Windows desktop",allow_partial=true},ct));
    public async Task<Account> Session(string token,CancellationToken ct)=>Decode(await Call(new {action="session",token,allow_partial=true},ct));
    public async Task<Account> Status(string token,CancellationToken ct)=>Decode(await Call(new {action="status",token},ct));
}
internal static class SessionStore {
    internal static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DeltaVPN");
    static string FileName=>Path.Combine(Root,"session.bin");
    public static string DeviceId(){
        Directory.CreateDirectory(Root);var p=Path.Combine(Root,"device.id");
        if(File.Exists(p)){var id=File.ReadAllText(p).Trim();if(Regex.IsMatch(id,"^[a-f0-9]{64}$"))return id;}
        var value=Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();File.WriteAllText(p,value);return value;
    }
    public static void Save(string token){Directory.CreateDirectory(Root);File.WriteAllBytes(FileName,ProtectedData.Protect(Encoding.UTF8.GetBytes(token),null,DataProtectionScope.CurrentUser));}
    public static string? Read(){try{return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(FileName),null,DataProtectionScope.CurrentUser));}catch{return null;}}
    public static void Clear(){try{File.Delete(FileName);}catch{}}
}