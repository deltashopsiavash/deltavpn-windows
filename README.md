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
