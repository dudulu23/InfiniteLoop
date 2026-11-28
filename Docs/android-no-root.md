# Android client without root

How to point the retail CN Android client (`com.kurogame.haru.hero`) at a local AscNet
instance on a device that is **not** rooted. Verified on MuMu 12 (Android 15) and on a
Xiaomi `23113RKC6C` (Android 16, no `su`), client 4.9.0 (`App 4.9.0 / Doc 4.9.11`).

The PC bridge does not apply here: `run_steam.py` starts the game as a child process with
`http_proxy`/`CURL_CA_BUNDLE` in its environment, which Android has no equivalent of.

## Why the client has to be repacked

AscNet serves its HTTP endpoints in clear and the PC bridge terminates TLS with mitmproxy.
On Android the client talks TLS to the retail hosts, so the bridge needs the client to
trust the mitmproxy CA. Two independent Android rules block that without root:

1. Apps targeting API 24+ ignore CA certificates the user installed under
   *Settings → Security → Encryption & credentials*.
2. Since Android 14 the effective system store lives in the Conscrypt APEX at
   `/apex/com.android.conscrypt/cacerts`, and that path is mounted **per process**. A
   bind mount performed from a root shell is visible at
   `/proc/<pid>/root/system/etc/security/cacerts` but not at
   `/proc/<pid>/root/apex/com.android.conscrypt/cacerts`; injecting it requires
   `nsenter -t <pid> -m -- mount --bind ...` for every new client process.

The client has no bundled CA trust store of its own (`libunity.so` carries no CA strings),
so it uses the platform TrustManager. That makes a one-file manifest-preserving repack
enough: the app opts into user CAs through its existing network security config.

The APK's manifest already declares both attributes:

```xml
<application ... android:networkSecurityConfig="@xml/network_security_config"
                 android:usesCleartextTraffic="true">
```

and the shipped `res/xml/network_security_config.xml` trusts user certificates only under
`debug-overrides`, which a release build never enters:

```xml
<network-security-config>
    <domain-config cleartextTrafficPermitted="true">
        <domain includeSubdomains="true">android.bugly.qq.com</domain>
    </domain-config>
    <debug-overrides>
        <trust-anchors>
            <certificates src="user" />
        </trust-anchors>
    </debug-overrides>
</network-security-config>
```

## Repack

Replace that file with the version below — no dex, manifest, resource or `il2cpp` change is
needed:

```xml
<?xml version="1.0" encoding="utf-8"?>
<network-security-config>
    <base-config cleartextTrafficPermitted="true">
        <trust-anchors>
            <certificates src="system" />
            <certificates src="user" />
        </trust-anchors>
    </base-config>
    <domain-config cleartextTrafficPermitted="true">
        <domain includeSubdomains="true">android.bugly.qq.com</domain>
    </domain-config>
    <debug-overrides>
        <trust-anchors>
            <certificates src="user" />
        </trust-anchors>
    </debug-overrides>
</network-security-config>
```

```bash
java -Xmx4g -jar apktool.jar d -f -s -o pgr-decoded PGR.apk      # -s keeps dex smali-free
# replace pgr-decoded/res/xml/network_security_config.xml
java -Xmx4g -jar apktool.jar b -f -o pgr-repacked.apk pgr-decoded
java -jar uber-apk-signer.jar --apks pgr-repacked.apk --out signed --allowResign
```

Tools used: apktool 2.9.3, uber-apk-signer 1.3.0, JDK 17. Sign with v1+v2+v3
(`uber-apk-signer` aligns and signs all three). The retail signature is replaced, so the
old install has to be removed first (`adb uninstall`), which drops the downloaded
resources; only `/sdcard/Android/data/<pkg>` can be preserved, and without root the
`/data/data` download index cannot, so the client re-verifies and offers the full resource
set again.

ACE (`libtersafe2.so`) does **not** reject a re-signed build: it fetched
`down.anticheatexpert.com/.../config2.xml` and the client played normally afterwards.

## Trust the mitmproxy CA

The repack only lets the app read user CAs; the CA itself still has to be installed:

1. `openssl x509 -inform PEM -subject_hash_old -in ~/.mitmproxy/mitmproxy-ca-cert.pem` →
   `c8750f0d`; copy the PEM to `c8750f0d.0`.
2. *Settings → Security → Encryption & credentials → Install a certificate → CA
   certificate*, pick the `.crt`/`.pem` copy. Android may hide files without a
   `.crt`/`.pem` suffix, so ship the same PEM under several names if the picker is empty.
3. The certificate must appear under *Trusted credentials → User*.

## Routing

Two workable shapes; **do not enable both at once.** With a tun and a system proxy active
together the client's connections are proxied twice and `CONNECT` targets arrive at
mitmproxy as the proxy itself, which `proxy.py` rejects with `502` — the client then shows
*网络异常*.

**A. Per-app tun (recommended).** sing-box SFA with a profile that only captures the game:

```json
{
  "inbounds": [{
    "type": "tun", "tag": "tun-in", "address": ["172.19.0.1/30", "fd00::1/126"],
    "mtu": 1400, "auto_route": true, "strict_route": false, "stack": "gvisor",
    "include_package": ["com.kurogame.haru.hero"]
  }],
  "outbounds": [
    { "type": "http", "tag": "mitm", "server": "<pc-lan-ip>", "server_port": 8081 },
    { "type": "direct", "tag": "direct" }
  ],
  "route": {
    "rules": [
      { "action": "sniff" },
      { "protocol": "dns", "action": "hijack-dns" },
      { "network": "udp", "action": "reject" },
      { "domain_suffix": [".kurogame.com", ".kurogame.net", ".kurogame.xyz",
                          ".kurogame-service.com", ".pgr-game.com", ".zspms-game.com",
                          ".aliyuncs.com"],
        "action": "route", "outbound": "mitm" }
    ],
    "final": "direct"
  }
}
```

The UDP rule matters: an HTTP proxy only carries TCP, so anything the game sends over UDP
(QUIC/HTTP3) cannot go through `mitm`. Leaving it as `direct` lets those packets reach the real
servers, which is one way the client ends up on the official service while the tun is up.
Rejecting them (DNS is hijacked first, so name resolution keeps working) makes the client fall
back to TCP, which the proxy can carry. Keep the tun's IPv6 address too, or IPv6 paths stay
outside the tunnel.

Other apps keep their normal trust chain. A VpnService app owns the single VPN slot, so
ZeroTier cannot run at the same time — reach the PC over the LAN or accept that the
ZeroTier address disappears while the tun is up.

**B. System HTTP proxy.** `adb shell settings put global http_proxy <pc-lan-ip>:8081`.
Simplest to automate, but it applies to every app: anything that does not trust the CA
(browsers, WeChat, Xiaomi cloud services, Play services) starts failing TLS. Clear it with
`settings put global http_proxy :0` when done.

Either way mitmproxy must accept LAN clients; `block_global` only rejects public addresses,
so a private LAN source works without extra flags.

The client caches the rewritten login gateway after the first successful bootstrap, so the
proxy is only needed while it re-fetches `config.tab`.

## Server side

- `Resources/Configs/config.json` `GameServer.Host` must be an address the phone can reach
  (it is handed to the client as `LoginGate.Ip`); the TCP listener itself binds
  `0.0.0.0:2335` regardless.
- Serve the SDK server on an address the phone can reach (`--urls http://0.0.0.0:8080`).
- `ASCNET_PROXY_TARGET` must point at that same origin.

Expected proxy evidence once the chain works:

```text
REQ https://sdkapi.kurogame.com/sdkcom/v2/sys/conf.lg            -> 200
REQ https://prod-zspns-txcdn.kurogame.com/.../android/config.tab  -> 200
CONFIG-REWRITE .../config.tab                                     -> 200
GET http://<pc>:8080/api/Login/Login-cn                           -> 200
```

then game-server traffic on 2335 (`ClientVersionRequest`, `SignInRequest`, `HeartbeatRequest`).

## Required SDK field: `pwdLife`

The CN Android SDK reads `/sdkcom/v2/sys/conf.lg` and dereferences `data.pwdLife` without a
null check when it decides whether a cached auto-token is still usable:

```java
// com.kr.android.channel.kuro.manager.KRLoginManager
public static boolean availableOrNot(long lastLoginTime) {
    String str = KRSdkManager.getInstance().getInitResult().data.pwdLife;   // NPE when absent
    if (!str.isEmpty()) { ... }
```

A missing field crashes the client right after `loadUserInfo` with
`NullPointerException ... String.isEmpty() on a null object reference`. AscNet therefore
always serves `pwdLife`; the value `30d` matches the local CN SDK config already shipped for
the PC path (`AscNet.Patch/krsdk/assets/conf.json`) and is AscNet compatibility metadata,
not a recovered retail value. The client parses it as `<n>d|h|m` and falls back to a 60-day
rule when it is empty.

## Resource mirror (keep an old build installable)

The client downloads its resource set from the CDN host in `config.tab`
(`PrimaryCdns`/`SecondaryCdns`) at the build the CDN still hosts. Kuro deletes old
builds, so a reinstall later cannot finish. `cdn_mirror.py` is a plain HTTP cache in
front of that CDN: the first run stores every requested path, later runs serve it from
disk, and `--offline` never contacts Kuro again.

```bash
# 1. fill the cache (leave it running while the client downloads)
python cdn_mirror.py --port 8090 --cache .runtime/cdn-mirror \
  --upstream http://prod-zspns-txcdn.kurogame.com \
  --upstream http://prod-zspnsalicdn.kurogame.com

# 2. make the client use it: the bridge rewrites both CDN rows of the pass-through config
ASCNET_CDN_MIRROR=http://<pc-lan-ip>:8090/prod <mitmdump invocation>
```

The mirror prints the URL to use on startup. With `ASCNET_CDN_MIRROR` set, `proxy.py`
replaces `PrimaryCdns`/`SecondaryCdns` with that value; leave it unset to keep Kuro's CDN
list. The mirror fails over between its `--upstream` hosts, so one value covers both rows.

Emulator check (MuMu 12 ships an adb in `MuMuPlayer-12.0\shell\adb.exe`; any VM reachable
over the LAN works). Observed on the CN Android client (`com.kurogame.haru.hero`): after the
rewritten `.../android/config.tab`, the client asks the mirror for
`.../android/Release/Client2Cdn.json`, `.../android/Release/LastBuildVersion.json` and then
`.../android/Release/<svn>/matrix/<name>.uab`, all under the CN PC package path
(`com.kurogame.haru.kuro`), which is why `proxy.py` matches both CN packages:

1. Start the mirror and the bridge, then launch the client. Its requests show up as
   `MISS /prod/client/... (<n> bytes)` and `<cache>/prod/client/...` grows to the full set
   (~15 GB). `adb shell ls /sdcard/Android/data/com.kurogame.haru.hero` shows the
   client-side tree growing at the same time.
2. Stop the mirror, restart it with `--offline` and no `--upstream`, clear the client's
   data (`adb shell pm clear com.kurogame.haru.hero`), and launch again: the download
   completes from the cache instead of Kuro. Every path the cache does not hold is
   appended to `<cache>/_missing.log`, so that file is the to-do list for the next
   online pass.
3. To prove the point fully, leave the device offline from Kuro (drop the CDN suffixes
   from the tun profile) and repeat step 2; only the mirror's host stays reachable.

The cache is the CDN tree itself, so budget disk for a second copy. The mirror serves the
bytes exactly as published; the client still verifies every file against the index its
`config.tab` gave it.

## Known limits

- First launch downloads the full resource set (about 15 GB) from the official CDN. AscNet
  does not host assets, and the launcher's download traffic bypasses an HTTP proxy, so it
  runs at full speed regardless.
- The repacked APK is debug-signed: anyone holding the file can modify and re-sign it, and
  Play Integrity / signature-based features will not recognise it.
- The system-proxy shape breaks TLS for unrelated apps while it is set.
- `com.kurogame.haru.hero` has no curated `Packages` entries in
  `Resources/Configs/version_config.json`; the CN fallback rows in `ConfigController`
  (`GetPackageConfig`) and `ClientRegions` cover it.
