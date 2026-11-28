using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
namespace DeltaVPN;
internal static class XrayProfiles {
    static readonly HashSet<string> Protocols=new(StringComparer.OrdinalIgnoreCase){"vless","vmess","trojan","shadowsocks","socks","http"};
    static bool Unsafe(JsonNode? n){
        if(n is JsonObject o)foreach(var kv in o){
            if(kv.Key.Equals("allowInsecure",StringComparison.OrdinalIgnoreCase)||kv.Key.Equals("insecure",StringComparison.OrdinalIgnoreCase)){
                if(kv.Value!=null&&!new[]{"false","0","no","off",""}.Contains(kv.Value.ToString().Trim(),StringComparer.OrdinalIgnoreCase))return true;
            }
            if(kv.Key is "proxySettings" or "dialerProxy" or "downloadSettings")return true;
            if(kv.Key=="sockopt"&&(kv.Value is not JsonObject opt||opt.Any(x=>!new[]{"tcpFastOpen","tcpKeepAliveIdle","tcpKeepAliveInterval","tcpNoDelay","domainStrategy","tcpUserTimeout","tcpMptcp","tcpWindowClamp","tcpMaxSeg"}.Contains(x.Key))))return true;
            if(Unsafe(kv.Value))return true;
        }else if(n is JsonArray arr)foreach(var item in arr)if(Unsafe(item))return true;
        return false;
    }
    static string D(string s)=>Uri.UnescapeDataString(s);
    public static string Kind(string raw){
        if(raw.TrimStart().StartsWith("{"))return "Xray JSON";
        if(raw.StartsWith("[Interface]"))return "WireGuard";
        if(!Uri.TryCreate(raw,UriKind.Absolute,out var u))return "Other";
        var s=u.Scheme.ToLowerInvariant();
        return new[]{"vless","vmess","trojan","ss","socks","socks4","socks5","hysteria2","hy2","wireguard","v2rayn"}.Contains(s)?s:"Other";
    }
    public static Profile? Parse(string raw,bool preferNative=false){
        try{
            if(raw.Length>262144)return null;
            if(raw.TrimStart().StartsWith("{")){
                var obj=JsonNode.Parse(raw)!.AsObject();
                if(obj["outbounds"] is not JsonArray arr||obj["inbounds"] is not JsonArray||obj["routing"] is not JsonObject)return null;
                // Only import a standalone remote proxy; do not execute server-supplied local listeners,
                // routing overrides, chained proxies, reverse services or arbitrary process configuration.
                var candidates=arr.OfType<JsonObject>().Where(x=>Protocols.Contains(x["protocol"]?.ToString()??"")).ToArray();
                if(candidates.Length!=1)return null;
                var source=candidates[0];
                if(Unsafe(source)||source["settings"] is not JsonObject jsonSettings)return null;
                var proxy=new JsonObject{["protocol"]=source["protocol"]!.DeepClone(),["tag"]="proxy",["settings"]=jsonSettings.DeepClone()};
                if(source["streamSettings"] is JsonObject stream)proxy["streamSettings"]=stream.DeepClone();
                if(source["mux"] is JsonObject mux)proxy["mux"]=mux.DeepClone();
                var jsonName=obj["remarks"]?.ToString()??obj["remark"]?.ToString()??obj["name"]?.ToString()??source["tag"]?.ToString()??"Xray";
                return new(jsonName,raw,new JsonObject(),proxy);
            }
            if(raw.Length>16384||!Uri.TryCreate(raw,UriKind.Absolute,out var u)||u.Port is <1 or >65535||string.IsNullOrWhiteSpace(u.Host))return null;
            var q=u.Query.TrimStart('?').Split('&',StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Split('=',2)).ToDictionary(x=>D(x[0]),x=>x.Length>1?D(x[1]):"",StringComparer.OrdinalIgnoreCase);
            string Q(string k,string fallback="")=>q.TryGetValue(k,out var v)?v:fallback;
            string scheme=u.Scheme.ToLowerInvariant(),network=Q("type","tcp"),security=Q("security",scheme=="trojan"?"tls":"none");
            // sing-box handles ordinary URI types; Xray handles its own XHTTP/splitHTTP and other Xray-only transports.
            if(scheme is not ("vless" or "trojan"))return null;
            if(network is not ("xhttp" or "splithttp" or "http" or "h2" or "kcp" or "quic" or "tcp" or "raw" or "ws" or "grpc" or "httpupgrade"))return null;
            if(network is "tcp" or "raw" or "ws" or "grpc" or "httpupgrade"){
                if(!preferNative&&Profiles.ParseSing(raw)!=null)return null;
            }
            if(!new[]{"","0","false","no","off"}.Contains(Q("allowInsecure"),StringComparer.OrdinalIgnoreCase)||!new[]{"","0","false","no","off"}.Contains(Q("insecure"),StringComparer.OrdinalIgnoreCase))return null;
            if(security is not ("none" or "tls" or "reality"))return null;
            string secret=D(u.UserInfo);if(secret.Length==0||secret.Length>256)return null;
            var host=u.IdnHost;
            var server=new JsonObject{["address"]=host,["port"]=u.Port};
            JsonObject settings;
            if(scheme=="vless"){
                var user=new JsonObject{["id"]=secret,["encryption"]=Q("encryption","none")};
                if(Q("flow")!="")user["flow"]=Q("flow");
                server["users"]=new JsonArray(user);settings=new JsonObject{["vnext"]=new JsonArray(server)};
            }else{server["password"]=secret;settings=new JsonObject{["servers"]=new JsonArray(server)};}
            var streamSettings=new JsonObject{["network"]=network=="splithttp"?"xhttp":network,["security"]=security};
            if(security=="tls"){
                var tls=new JsonObject{["serverName"]=Q("sni",host),["allowInsecure"]=false};
                if(Q("fp")!="")tls["fingerprint"]=Q("fp");
                if(Q("alpn")!="")tls["alpn"]=new JsonArray(Q("alpn").Split(',').Select(s=>(JsonNode?)JsonValue.Create(s)).ToArray());
                streamSettings["tlsSettings"]=tls;
            }else if(security=="reality"){
                if(Q("pbk")=="")return null;
                streamSettings["realitySettings"]=new JsonObject{["serverName"]=Q("sni",host),["fingerprint"]=Q("fp","chrome"),["publicKey"]=Q("pbk"),["shortId"]=Q("sid"),["spiderX"]=Q("spx")};
            }
            if(network is "xhttp" or "splithttp"){
                var x=new JsonObject{["host"]=Q("host"),["path"]=Q("path","/"),["mode"]=Q("mode","auto")};
                if(Q("extra")!=""){if(JsonNode.Parse(Q("extra")) is not JsonObject extra||Unsafe(extra))return null;x["extra"]=extra;}
                streamSettings["xhttpSettings"]=x;
            }else if(network=="ws")streamSettings["wsSettings"]=new JsonObject{["path"]=Q("path","/"),["headers"]=new JsonObject{["Host"]=Q("host",host)}};
            else if(network=="grpc")streamSettings["grpcSettings"]=new JsonObject{["serviceName"]=Q("serviceName"),["multiMode"]=Q("mode")=="multi"};
            else if(network=="httpupgrade")streamSettings["httpupgradeSettings"]=new JsonObject{["host"]=Q("host"),["path"]=Q("path","/")};
            else if(network is "tcp" or "raw"){
                if(Q("headerType","none")!="none")return null;
            }else return null;
            var outbound=new JsonObject{["protocol"]=scheme,["tag"]="proxy",["settings"]=settings,["streamSettings"]=streamSettings};
            return new(D(u.Fragment.TrimStart('#')) is {Length:>0} name?name:scheme,raw,new JsonObject(),outbound);
        }catch{return null;}
    }
    static JsonObject BootstrappedOutbound(Profile profile,JsonObject? bootstrap,string? uplink){
        var o=profile.Xray!.DeepClone().AsObject();
        if(!string.IsNullOrEmpty(uplink)){
            if(o["streamSettings"] is not JsonObject)o["streamSettings"]=new JsonObject();
            var stream=o["streamSettings"]!.AsObject();
            if(stream["sockopt"] is not JsonObject)stream["sockopt"]=new JsonObject();
            stream["sockopt"]!["interface"]=uplink;
        }
        if(bootstrap==null||o["settings"] is not JsonObject settings)return o;
        // The original domain remains the TLS/Reality identity. Pin only the actual server dial address.
        foreach(var key in new[]{"vnext","servers"})if(settings[key] is JsonArray arr)
            foreach(var n in arr.OfType<JsonObject>()){
                var host=n["address"]?.ToString();
                if(host==null||bootstrap[host] is not JsonArray ips||ips.Count==0)continue;
                var ip=ips.Select(i=>i?.ToString()).FirstOrDefault(i=>i!=null&&System.Net.IPAddress.TryParse(i,out var addr)&&addr.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork)??ips[0]?.ToString();
                if(ip==null)continue;
                if(o["streamSettings"] is JsonObject stream){
                    string? security=stream["security"]?.ToString();
                    string? tlsKey=security=="tls"?"tlsSettings":security=="reality"?"realitySettings":null;
                    if(tlsKey!=null){
                        if(stream[tlsKey] is not JsonObject)stream[tlsKey]=new JsonObject();
                        var tls=stream[tlsKey]!.AsObject();
                        if(string.IsNullOrWhiteSpace(tls["serverName"]?.ToString()))tls["serverName"]=host;
                    }
                    if(stream["network"]?.ToString() is "ws" && stream["wsSettings"] is JsonObject ws){
                        if(ws["headers"] is not JsonObject)ws["headers"]=new JsonObject();
                        if(ws["headers"]!.AsObject().All(h=>!h.Key.Equals("Host",StringComparison.OrdinalIgnoreCase)))ws["headers"]!["Host"]=host;
                    }
                }
                n["address"]=ip;
            }
        return o;
    }
    public static JsonObject Build(Profile profile,int port,string password,JsonObject? bootstrap=null,string? uplink=null)=>new(){
        ["log"]=new JsonObject{["loglevel"]="warning"},
        ["dns"]=new JsonObject{["hosts"]=bootstrap?.DeepClone()??new JsonObject(),["servers"]=new JsonArray("localhost")},
        ["inbounds"]=new JsonArray(new JsonObject{["listen"]="127.0.0.1",["port"]=port,["protocol"]="socks",["settings"]=new JsonObject{["auth"]="password",["accounts"]=new JsonArray(new JsonObject{["user"]="delta",["pass"]=password}),["udp"]=true}}),
        ["outbounds"]=new JsonArray(BootstrappedOutbound(profile,bootstrap,uplink))
    };
}