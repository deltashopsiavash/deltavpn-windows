using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DeltaVPN;
internal sealed record Profile(string Name,string Raw,JsonObject Outbound,JsonObject? Xray=null) {
    public override string ToString()=>Name;
}
internal static class Profiles {
    static string Decode(string s)=>Uri.UnescapeDataString(s);
    // Fail closed on any unrecognized request to relax certificate validation.
    static bool RequestsInsecure(string value)=>!string.IsNullOrWhiteSpace(value)&&!new[]{"0","false","no","off"}.Contains(value.Trim(),StringComparer.OrdinalIgnoreCase);
    static Dictionary<string,string> Query(string q)=>q.TrimStart('?').Split('&',StringSplitOptions.RemoveEmptyEntries).Select(s=>s.Split('=',2)).ToDictionary(x=>Decode(x[0]),x=>x.Length==2?Decode(x[1]):"",StringComparer.OrdinalIgnoreCase);
    static string B64(string s){s=s.Replace('-','+').Replace('_','/');return Encoding.UTF8.GetString(Convert.FromBase64String(s.PadRight((s.Length+3)/4*4,'=')));}
    public static Profile? Parse(string raw) {
        var native=XrayProfiles.Parse(raw);
        if(native!=null)return native;
        return ParseSing(raw);
    }
    internal static Profile? ParseSing(string raw) {
        try{
            if(raw.Length>16384)return null;
            if(raw.StartsWith("vmess://",StringComparison.OrdinalIgnoreCase)){
                var j=JsonNode.Parse(B64(raw[8..]))!.AsObject();
                string G(string k,string d="")=>j[k]?.ToString()??d;
                if(j.Any(kv=>(kv.Key.Equals("allowInsecure",StringComparison.OrdinalIgnoreCase)||kv.Key.Equals("insecure",StringComparison.OrdinalIgnoreCase))&&RequestsInsecure(kv.Value?.ToString()??"")))return null;
                if(!int.TryParse(G("port"),out int port)||port is <1 or >65535||!Guid.TryParse(G("id"),out _))return null;
                var o=new JsonObject {["type"]="vmess",["tag"]="proxy",["server"]=G("add"),["server_port"]=port,["uuid"]=G("id"),["security"]=G("scy","auto"),["alter_id"]=int.Parse(G("aid","0"))};
                if(string.IsNullOrWhiteSpace(G("add")))return null;
                if(G("tls")=="tls")o["tls"]=Tls(G("sni",G("add")),G("fp"),"", "",G("alpn"));
                if(!Transport(o,G("net","tcp"),G("host"),G("path"),G("type")))return null;
                return new(G("ps","VMess"),raw,o);
            }
            if(!Uri.TryCreate(raw,UriKind.Absolute,out var u)||u.Port is <1 or >65535||string.IsNullOrWhiteSpace(u.Host))return null;
            var q=Query(u.Query);string Q(string k,string d="")=>q.TryGetValue(k,out var v)?v:d;
            string scheme=u.Scheme.ToLowerInvariant(), secret=Decode(u.UserInfo),name=Decode(u.Fragment.TrimStart('#'));
            var outb=new JsonObject {["type"]=scheme,["tag"]="proxy",["server"]=u.IdnHost,["server_port"]=u.Port};
            switch(scheme){
                case "vless":if(!Guid.TryParse(secret,out _)||Q("encryption","none")!="none")return null;outb["uuid"]=secret;if(Q("flow")!="")outb["flow"]=Q("flow");break;
                case "trojan":if(secret=="")return null;outb["password"]=secret;break;
                case "ss":
                    if(Q("plugin")!="")return null;
                    if(!secret.Contains(':'))secret=B64(secret);
                    var parts=secret.Split(':',2);if(parts.Length!=2)return null;
                    outb["type"]="shadowsocks";outb["method"]=parts[0];outb["password"]=parts[1];break;
                case "hysteria2":case "hy2":
                    outb["type"]="hysteria2";outb["password"]=secret;
                    if(Q("obfs")=="salamander")outb["obfs"]=new JsonObject{["type"]="salamander",["password"]=Q("obfs-password")};
                    else if(Q("obfs")!="")return null;break;
                default:return null;
            }
            var security=Q("security",scheme is "trojan" or "hysteria2" or "hy2"?"tls":"none");
            if(RequestsInsecure(Q("allowInsecure"))||RequestsInsecure(Q("insecure")))return null;
            if(security is "tls" or "reality") {
                if(security=="reality"&&Q("pbk")=="")return null;
                outb["tls"]=Tls(Q("sni",u.IdnHost),Q("fp"),security=="reality"?Q("pbk"):"",Q("sid"),Q("alpn"));
            }else if(security!="none")return null;
            if(!Transport(outb,Q("type","tcp"),Q("host"),Q("path",Q("serviceName")),Q("headerType")))return null;
            return new(name==""?scheme.ToUpperInvariant():name,raw,outb);
        }catch{return null;}
    }
    static JsonObject Tls(string server,string fp,string key,string sid,string alpn){
        var t=new JsonObject{["enabled"]=true,["server_name"]=server,["insecure"]=false};
        if(fp!=""||key!="")t["utls"]=new JsonObject{["enabled"]=true,["fingerprint"]=fp==""?"chrome":fp};
        if(key!="")t["reality"]=new JsonObject{["enabled"]=true,["public_key"]=key,["short_id"]=sid};
        if(alpn!="")t["alpn"]=new JsonArray(alpn.Split(',').Select(x=>(JsonNode?)JsonValue.Create(x)).ToArray());
        return t;
    }
    static bool Transport(JsonObject o,string type,string host,string path,string header){
        if(type is "" or "tcp" or "raw")return header is "" or "none";
        if(type=="ws"){var t=new JsonObject{["type"]="ws",["path"]=path==""?"/":path};if(host!="")t["headers"]=new JsonObject{["Host"]=host};o["transport"]=t;return true;}
        if(type=="grpc"){o["transport"]=new JsonObject{["type"]="grpc",["service_name"]=path};return true;}
        if(type=="httpupgrade"){var t=new JsonObject{["type"]="httpupgrade",["path"]=path==""?"/":path};if(host!="")t["host"]=host;o["transport"]=t;return true;}
        return false;
    }
    internal static IEnumerable<string> BootstrapHosts(Profile p)=>RemoteHosts(p).Append(new Uri(Api.Endpoint).Host);
    internal static IEnumerable<string> RemoteHosts(Profile p){
        if(p.Xray==null){if(p.Outbound["server"] is JsonValue v&&v.TryGetValue<string>(out var s))yield return s;yield break;}
        if(p.Xray["settings"] is JsonObject settings)foreach(var k in new[]{"vnext","servers"})
            if(settings[k] is JsonArray array)foreach(var entry in array)
                if(entry?["address"] is JsonValue address&&address.TryGetValue<string>(out var host))yield return host;
    }
    internal static IEnumerable<Profile> Alternatives(Profile p){
        yield return p;
        if(p.Xray==null){
            var native=XrayProfiles.Parse(p.Raw,true);
            if(native!=null)yield return native;
        }
    }
    public static JsonObject Build(Profile profile,bool tun,int port,string secret,int xrayPort=0,string xrayPassword="",string stack="mixed",int mixedPort=0,JsonObject? bootstrap=null,string? uplink=null,string? loopback=null) {
        var inbound=tun?new JsonObject{["type"]="tun",["tag"]="tun-in",["interface_name"]="DeltaVPN",["address"]=new JsonArray("172.19.0.1/30","fdfe:dcba:9876::1/126"),["auto_route"]=true,["strict_route"]=true,["mtu"]=1400,["dns_mode"]="hijack",["dns_address"]=new JsonArray("172.19.0.2","fdfe:dcba:9876::2"),["stack"]=stack}:new JsonObject{["type"]="mixed",["tag"]="test-in",["listen"]="127.0.0.1",["listen_port"]=0};
        var rules=new JsonArray(new JsonObject{["action"]="sniff"},new JsonObject{["protocol"]="dns",["action"]="hijack-dns"},new JsonObject{["domain"]=new JsonArray(new Uri(Api.Endpoint).Host),["process_path"]=new JsonArray(Environment.ProcessPath??""),["outbound"]="direct"});
        if(tun){
            rules.Insert(0,new JsonObject{["inbound"]=new JsonArray("tun-in"),["port"]=new JsonArray(53),["action"]="hijack-dns"});
            // Keep the IPv6 TUN route installed: unsupported IPv6 must not escape to the physical NIC.
            // Reject before sniffing to make cached IPv6 connections fail promptly, rather than after ClientHello.
            rules.Insert(1,new JsonObject{["inbound"]=new JsonArray("tun-in"),["ip_version"]=6,["action"]="reject",["method"]="default",["no_drop"]=true});
            // Browser compatibility: reject HTTP/3 UDP so browsers retry HTTPS over TCP.
            rules.Insert(2,new JsonObject{["inbound"]=new JsonArray("tun-in"),["network"]="udp",["port"]=new JsonArray(443),["action"]="reject"});
        }
        if(xrayPort>0)rules.Insert(0,new JsonObject{["process_path"]=new JsonArray(System.IO.Path.Combine(AppContext.BaseDirectory,"core","xray","xray.exe")),["outbound"]="direct"});
        var proxy=xrayPort>0?new JsonObject{["type"]="socks",["tag"]="proxy",["server"]="127.0.0.1",["server_port"]=xrayPort,["version"]="5",["username"]="delta",["password"]=xrayPassword}:profile.Outbound.DeepClone();
        if(xrayPort>0){
            // Loopback SOCKS transport must not be bound to the physical default adapter.
            proxy["inet4_bind_address"]="127.0.0.1";
            if(!string.IsNullOrEmpty(loopback))proxy["bind_interface"]=loopback;
        }
        else if(!string.IsNullOrEmpty(uplink))proxy["bind_interface"]=uplink;
        // Both resolvers are reached inside the authenticated proxy; no plaintext fallback.
        bool alternate=stack=="system";
        var dnsServers=new JsonArray(new JsonObject{["type"]="local",["tag"]="local"},new JsonObject{["type"]="https",["tag"]="remote",["server"]=alternate?"8.8.8.8":"1.1.1.1",["path"]="/dns-query",["tls"]=new JsonObject{["enabled"]=true,["server_name"]=alternate?"dns.google":"cloudflare-dns.com"},["detour"]="proxy"});
        var dnsRules=new JsonArray(new JsonObject{["domain"]=new JsonArray(new Uri(Api.Endpoint).Host),["server"]="local"});
        string resolver="local";
        if(bootstrap!=null&&bootstrap.Count>0){
            dnsServers.Add(new JsonObject{["type"]="hosts",["tag"]="bootstrap",["predefined"]=bootstrap.DeepClone()});
            dnsRules.Insert(0,new JsonObject{["domain"]=new JsonArray(bootstrap.Select(x=>(JsonNode?)JsonValue.Create(x.Key)).ToArray()),["server"]="bootstrap"});
            if(xrayPort==0&&profile.Outbound["server"] is JsonValue address&&address.TryGetValue<string>(out var host)&&bootstrap.ContainsKey(host))proxy["domain_resolver"]="bootstrap";
        }
        // Explicit empty NOERROR for AAAA, not NXDOMAIN or timeout: Windows/Chromium can use the A record.
        // Apply only to the TUN; outer bootstrap IPs and preflight remain unchanged.
        if(tun)dnsRules.Insert(0,new JsonObject{["query_type"]=new JsonArray("AAAA"),["action"]="predefined",["rcode"]="NOERROR",["answer"]=new JsonArray()});
        var inbounds=tun?new JsonArray(inbound):new JsonArray();
        if(mixedPort>0)inbounds.Add(new JsonObject{["type"]="mixed",["tag"]="health-in",["listen"]="127.0.0.1",["listen_port"]=mixedPort,["users"]=new JsonArray(new JsonObject{["username"]="delta",["password"]=secret})});
        var direct=new JsonObject{["type"]="direct",["tag"]="direct",["domain_resolver"]=bootstrap!=null&&bootstrap.ContainsKey(new Uri(Api.Endpoint).Host)?"bootstrap":resolver};
        if(!string.IsNullOrEmpty(uplink))direct["bind_interface"]=uplink;
        // No automatic default-interface rebinding once the TUN changes the routing table.
        // Every network outbound has an explicit interface; the SOCKS hop is loopback only.
        return new JsonObject {
            ["log"]=new JsonObject{["level"]="error",["timestamp"]=true},
            ["dns"]=new JsonObject{["servers"]=dnsServers,["rules"]=dnsRules,["final"]="remote",["strategy"]=tun?"ipv4_only":"prefer_ipv4",["reverse_mapping"]=true},
            ["inbounds"]=inbounds,
            ["outbounds"]=new JsonArray(proxy,direct),
            ["route"]=new JsonObject{["auto_detect_interface"]=string.IsNullOrEmpty(uplink),["default_domain_resolver"]="local",["rules"]=rules,["final"]="proxy"},
            ["experimental"]=new JsonObject{["clash_api"]=new JsonObject{["external_controller"]="127.0.0.1:"+port,["secret"]=secret}}
        };
    }
}