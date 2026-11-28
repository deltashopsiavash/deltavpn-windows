using DeltaVPN;
using System.Text.Json.Nodes;
namespace DeltaVPN { internal static class Api { public const string Endpoint="https://example.invalid/api"; } }
internal static class Program {
 static void Main(string[] args){
   var sample="vless://11111111-1111-4111-8111-111111111111@example.com:443?security=tls&type=ws&host=example.com&path=%2Fws#Germany";
   var profile=Profiles.Parse(sample)??throw new Exception("VLESS rejected");
   if(profile.Name!="Germany"||profile.Outbound["transport"]?["path"]?.ToString()!="/ws")throw new Exception("VLESS mapping");
   if(Profiles.Parse(sample.Replace("type=ws","type=xhttp"))!=null)throw new Exception("unsupported transport accepted");
   if(Profiles.Parse(sample+"&allowInsecure=1")!=null)throw new Exception("insecure TLS accepted");
   if(Profiles.Parse("trojan://example@example.com:443?security=tls#Test")==null)throw new Exception("trojan rejected");
   var reality=Profiles.Parse("vless://11111111-1111-4111-8111-111111111111@example.com:443?security=reality&pbk=AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA&sid=1234&fp=chrome&flow=xtls-rprx-vision#Test");
   if(reality?.Outbound["tls"]?["reality"]?["enabled"]?.GetValue<bool>()!=true)throw new Exception("Reality rejected");
   if(args.Length>0){Directory.CreateDirectory(args[0]);File.WriteAllText(Path.Combine(args[0],"probe.json"),Profiles.Build(profile,false,19701,"fixture-only").ToJsonString());File.WriteAllText(Path.Combine(args[0],"tun.json"),Profiles.Build(profile,true,19702,"fixture-only").ToJsonString());}
   Console.WriteLine("PROFILE_TESTS_OK");
 }
}