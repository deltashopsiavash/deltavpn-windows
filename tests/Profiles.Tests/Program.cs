using DeltaVPN;
using System.Text.Json.Nodes;
namespace DeltaVPN { internal static class Api { public const string Endpoint="https://example.invalid/api"; } }
internal static class Program {
 static void Main(string[] args){
   var sample="vless://11111111-1111-4111-8111-111111111111@example.com:443?security=tls&type=ws&host=example.com&path=%2Fws#Germany";
   var profile=Profiles.Parse(sample)??throw new Exception("VLESS rejected");
   if(profile.Name!="Germany"||profile.Outbound["transport"]?["path"]?.ToString()!="/ws")throw new Exception("VLESS mapping");
   var xhttp=Profiles.Parse(sample.Replace("type=ws","type=xhttp"))??throw new Exception("XHTTP rejected");
   if(xhttp.Xray?["streamSettings"]?["xhttpSettings"]?["path"]?.ToString()!="/ws")throw new Exception("XHTTP mapping");
   if(Profiles.Parse(sample.Replace("type=ws","type=unknown"))!=null)throw new Exception("unsupported transport accepted");
   var json=new JsonObject{["remarks"]="Test JSON",["inbounds"]=new JsonArray(),["routing"]=new JsonObject(),["outbounds"]=new JsonArray(xhttp.Xray!.DeepClone(),new JsonObject{["protocol"]="freedom",["tag"]="direct"})};
   var native=Profiles.Parse(json.ToJsonString())??throw new Exception("JSON rejected");
   if(native.Name!="Test JSON"||native.Xray==null)throw new Exception("JSON mapping");
   // Query options precede the URI fragment. A fragment is only the display name.
   foreach(var option in new[]{"allowInsecure=1","allowInsecure=true","insecure=1","insecure=True","allowInsecure=yes"}){
     if(Profiles.Parse(sample.Replace("#Germany","&"+option+"#Germany"))!=null)throw new Exception("insecure TLS accepted: "+option);
   }
   if(Profiles.Parse(sample.Replace("#Germany","&allowInsecure=0#Germany"))==null)throw new Exception("secure TLS rejected");
   if(Profiles.Parse(sample+"&allowInsecure=1")?.Name!="Germany&allowInsecure=1")throw new Exception("fragment handling");
   var vmess=new JsonObject{["add"]="example.com",["port"]="443",["id"]="11111111-1111-4111-8111-111111111111",["net"]="tcp",["tls"]="tls",["allowInsecure"]=true};
   if(Profiles.Parse("vmess://"+Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(vmess.ToJsonString())))!=null)throw new Exception("insecure VMess accepted");
   if(Profiles.Parse("trojan://example@example.com:443?security=tls#Test")==null)throw new Exception("trojan rejected");
   var reality=Profiles.Parse("vless://11111111-1111-4111-8111-111111111111@example.com:443?security=reality&pbk=AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA&sid=1234&fp=chrome&flow=xtls-rprx-vision#Test");
   if(reality?.Outbound["tls"]?["reality"]?["enabled"]?.GetValue<bool>()!=true)throw new Exception("Reality rejected");
   if(args.Length>0){Directory.CreateDirectory(args[0]);File.WriteAllText(Path.Combine(args[0],"probe.json"),Profiles.Build(profile,false,19701,"fixture-only").ToJsonString());File.WriteAllText(Path.Combine(args[0],"mixed.json"),Profiles.Build(profile,true,19705,"fixture-only",0,"","system",19706).ToJsonString());File.WriteAllText(Path.Combine(args[0],"tun.json"),Profiles.Build(profile,true,19702,"fixture-only").ToJsonString());File.WriteAllText(Path.Combine(args[0],"xray.json"),XrayProfiles.Build(native,19703,"fixture-only-password").ToJsonString());File.WriteAllText(Path.Combine(args[0],"bridge.json"),Profiles.Build(native,true,19704,"fixture-only",19703,"fixture-only-password").ToJsonString());}
   var bootstrap=new JsonObject{["example.com"]=new JsonArray("192.0.2.1"),["example.invalid"]=new JsonArray("192.0.2.2")};
   var fallback=Profiles.Alternatives(profile).ToArray();
   if(fallback.Length!=2||fallback[1].Xray==null)throw new Exception("native fallback missing");
   var nativeConfig=XrayProfiles.Build(fallback[1],19709,"fixture-only-password",bootstrap);
   if(nativeConfig["outbounds"]?[0]?["settings"]?["vnext"]?[0]?["address"]?.ToString()!="192.0.2.1")throw new Exception("bootstrap address");
   if(nativeConfig["outbounds"]?[0]?["streamSettings"]?["tlsSettings"]?["serverName"]?.ToString()!="example.com")throw new Exception("TLS identity changed");
   var bootConfig=Profiles.Build(profile,true,19707,"fixture-only",0,"","system",19708,bootstrap);
   if(bootConfig["outbounds"]?[0]?["domain_resolver"]?.ToString()!="bootstrap")throw new Exception("bootstrap resolver");
   if(args.Length>0){File.WriteAllText(Path.Combine(args[0],"bootstrap.json"),bootConfig.ToJsonString());File.WriteAllText(Path.Combine(args[0],"xray-bootstrap.json"),nativeConfig.ToJsonString());}
   var fixedTun=Profiles.Build(profile,true,19710,"fixture-only",0,"","mixed",19711,bootstrap,"TestUplink","TestLoopback");
   if(fixedTun["route"]?["auto_detect_interface"]?.GetValue<bool>()!=false||fixedTun["outbounds"]?[0]?["bind_interface"]?.ToString()!="TestUplink"||fixedTun["outbounds"]?[1]?["bind_interface"]?.ToString()!="TestUplink")throw new Exception("fixed uplink");
   var bridge=Profiles.Build(native,true,19712,"fixture-only",19713,"fixture-password","mixed",19714,bootstrap,"TestUplink","TestLoopback");
   if(bridge["outbounds"]?[0]?["bind_interface"]?.ToString()!="TestLoopback"||bridge["outbounds"]?[0]?["inet4_bind_address"]?.ToString()!="127.0.0.1")throw new Exception("loopback routing");
   var fixedXray=XrayProfiles.Build(fallback[1],19715,"fixture-password",bootstrap,"TestUplink");
   if(fixedXray["outbounds"]?[0]?["streamSettings"]?["sockopt"]?["interface"]?.ToString()!="TestUplink")throw new Exception("Xray uplink");
   if(args.Length>0){File.WriteAllText(Path.Combine(args[0],"fixed-tun.json"),fixedTun.ToJsonString());File.WriteAllText(Path.Combine(args[0],"fixed-bridge.json"),bridge.ToJsonString());File.WriteAllText(Path.Combine(args[0],"fixed-xray.json"),fixedXray.ToJsonString());}
   var webTun=Profiles.Build(profile,true,19716,"fixture-only",0,"","system",19717,bootstrap,"TestUplink","TestLoopback");
   if(webTun["inbounds"]?[0]?["mtu"]?.GetValue<int>()!=1400||webTun["inbounds"]?[0]?["dns_mode"]?.ToString()!="hijack"||webTun["inbounds"]?[0]?["dns_address"]?[0]?.ToString()!="172.19.0.2")throw new Exception("TUN DNS setup");
   var remote=webTun["dns"]?["servers"]?[1];
   if(remote?["server"]?.ToString()!="8.8.8.8"||remote?["detour"]?.ToString()!="proxy"||remote?["tls"]?["server_name"]?.ToString()!="dns.google")throw new Exception("encrypted DNS fallback");
   if(!webTun["route"]!["rules"]!.AsArray().Any(r=>r?["action"]?.ToString()=="reject"&&r?["network"]?.ToString()=="udp"))throw new Exception("QUIC compatibility");
   if(args.Length>0)File.WriteAllText(Path.Combine(args[0],"web-tun.json"),webTun.ToJsonString());
   var dns=webTun["dns"]!.AsObject();
   if(dns["strategy"]?.ToString()!="ipv4_only")throw new Exception("TUN IPv4 strategy");
   var aaaa=dns["rules"]![0]!;
   if(aaaa["query_type"]?[0]?.ToString()!="AAAA"||aaaa["action"]?.ToString()!="predefined"||aaaa["rcode"]?.ToString()!="NOERROR"||aaaa["answer"]!.AsArray().Count!=0)throw new Exception("AAAA empty response");
   var route=webTun["route"]!["rules"]!.AsArray();
   if(route[0]?["action"]?.ToString()!="hijack-dns"||route[1]?["ip_version"]?.GetValue<int>()!=6||route[1]?["action"]?.ToString()!="reject"||route[1]?["no_drop"]?.GetValue<bool>()!=true)throw new Exception("IPv6 rejected before sniff, DNS preserved");
   if(webTun["inbounds"]?[0]?["address"]?[1]?.ToString()!="fdfe:dcba:9876::1/126"||webTun["inbounds"]?[0]?["strict_route"]?.GetValue<bool>()!=true||webTun["inbounds"]?[0]?["auto_route"]?.GetValue<bool>()!=true)throw new Exception("IPv6 capture removed");
   var preflight=Profiles.Build(profile,false,19718,"fixture-only",mixedPort:19719,bootstrap:bootstrap);
   if(preflight["dns"]?["strategy"]?.ToString()!="prefer_ipv4"||preflight["dns"]!["rules"]!.AsArray().Any(r=>r?["query_type"]!=null))throw new Exception("outer preflight changed");
   Console.WriteLine("PROFILE_TESTS_OK");
 }
}