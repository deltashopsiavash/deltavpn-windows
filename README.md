# Delta VPN Desktop — Windows preview 0.1.1

Windows 10/11 x64, native C# / WPF, same Delta account API as Android. This is a development preview; do not distribute to customers before device acceptance, security review and Authenticode signing.

## Features in the source

- Persian/English dashboard, animated blue power button, connection duration, real traffic samples from local engine.
- Account login using the existing server contract; per-installation random device ID, DPAPI-protected token, server device limits, device removal, quota/expiry, announcement list, purchase and support links.
- sing-box TUN engine, local authenticated controller, no system proxy modification. VLESS, VMess, Trojan, supported Shadowsocks URI and Hysteria2 variants; unsupported formats/transports are rejected, not silently converted. Standalone Xray JSON outbound and XHTTP are supported via a supervised authenticated loopback Xray bridge. Chained/multiple proxy JSON, WireGuard, insecure TLS and unsupported transport options remain rejected. Actual subscription protocol acceptance still requires device testing. Engine config is validated before starting; no automatic insecure TLS.
- Real latency checks, quick connect, account refresh, explicit reconnect revision, disconnect on revoked or expired subscription, bounded offline freshness, tray.
- GitHub Actions Windows x64 compile, parser checks, engine configuration checks, unsigned portable ZIP and Inno Setup EXE artifacts. No automatic public releases for this preview. The update button opens the repository Releases page; controlled per-platform update delivery is not yet implemented.

## Build

Use .NET 10 SDK on Windows. The workflow pins the upstream engine archive digest; it is not stored in git. Run `dotnet publish src/DeltaVPN/DeltaVPN.csproj -c Release -r win-x64 --self-contained true` for the app, and place the verified engine distribution under `core/` beside DeltaVPN.exe. Administrator permission is required for TUN.

## Acceptance before production

Install on a Windows test VM/PC. Verify genuine login (a separate device slot), all configured panel protocol variants, DNS/IPv4/IPv6 route handling and cleanup after disconnect/crash, reconnect after edits, actual throughput, wake/resume, session revoke, tray exit, reinstall and update. Check that API direct routing still works under TUN and that no unintended traffic escapes. No kill-switch guarantee. UI is implemented in code from the approved concept, not a screenshot. Current build is unsigned. Do not disable Windows protections; obtain an appropriate signing certificate for public distribution. Review upstream license/source obligations before public release.

No new server is required for this preview. Android and bot repositories remain untouched. No credentials, signing secrets or customer configurations are included.


0.1.1: installer elevation fix (ShellExecute runas), original Android vector logo embedded in installer and executable, safe catalog format counts, Xray bridge. No backend changes.


## 0.1.2 preview
Reference-style native dashboard, vector menu icons, country flags inferred from profile labels (unknown stays a globe), real latency bars, cancellable TUN startup with mixed/system fallback, multiple health endpoints and stage-specific error codes. A TUN existing without a successful proxy probe is explicitly marked unverified. Optional persistent Windows Filtering Platform ALE kill switch is enabled only while a TUN is established and is disabled explicitly by the user; it survives app exit and is not silently removed on reconnect. It permits the Delta executables, loopback and the Delta TUN, and blocks other outbound ALE IPv4/IPv6 connections in its own sublayer. No global firewall policy modification. The installation helper's `off` command removes only Delta filters. If internet remains blocked, run `"C:\\Program Files\\Delta VPN\\core\\DeltaGuard.exe" off` as administrator. DNS resolution can be blocked after disconnect; disable the guard explicitly if reconnect cannot resolve the account/server. Requires a Windows VM/device leak test (existing connections, UDP, IPv6, DNS, adapter changes, crash and reboot) before production; filter presence is not proof of leak freedom. WFP build validation uses a transaction that is aborted without installing the filters. Unsigned preview, no public automatic release.


## 0.1.3 preview
Proxy preflight before TUN; bootstrap DNS for outer endpoints, alternative native Xray for compatible VLESS/Trojan URI profiles; mixed/system TUN retry and separate TUN-source-bound HTTPS traffic probe. Connected label/timer require both proxy and TUN verification. Failure code is saved without credentials in `%LOCALAPPDATA%\DeltaVPN\connection-diagnostic.txt`. No production endpoint or credentials in CI. Real Windows/device and provider tests still required; guard remains opt-in and existing filters are not removed automatically. No certificate validation relaxation.


## 0.1.4 preview
Determine the actual upstream adapter using the OS route to the server before TUN startup. Bind sing-box and Xray remote transport explicitly to this interface; keep the internal SOCKS hop on the loopback interface. Do not auto-reselect the default interface after adding TUN routes. No global route exclusions or DNS leak bypasses are introduced; strict routing remains enabled. Record per-engine and per-stack failure codes without server addresses or credentials. Network handover requires reconnection. Real device testing still required.


## 0.1.5 preview
Connected power face and rings are green, failed red, pending blue. Display uses three actual one-second traffic samples, not fabricated traffic. Explicit native TUN DNS addresses and port-53 interception, encrypted in-tunnel Cloudflare/Google DNS per stack, MTU 1400, TCP fallback for browser QUIC (UDP/443 in TUN rejected; other UDP remains supported). Native DNS plus real HTTPS page body test after the interface-bound test. Existing Windows proxy configuration is reported, not overwritten. Browser-specific proxy or DNS settings can still affect browsing. Live tests on user's Windows required; no claim of complete leak testing.


## 0.1.6 preview — IPv4 compatibility
Chrome NetLog showed repeated EOF during TLS on IPv6, while the existing interface-bound health probe used IPv4. For TUN sessions only, use IPv4 DNS strategy and explicitly answer AAAA with empty NOERROR; preserve the IPv6 TUN address and strict routing, reject unsupported IPv6 before sniffing (DNS interception comes first), and flush Windows DNS cache after TUN readiness. Web verification requires an IPv4 DNS answer and rejects residual IPv6 answers for the probe site. Outer transport/preflight stays unchanged. IPv6-only sites are not supported in this preview. No OS-wide IPv6 disable, TLS weakening or direct IPv6 fallback. Static fixture tests verify configuration, not real-device traffic/leak behavior. Restart Chrome completely after upgrade to discard its own cache.
