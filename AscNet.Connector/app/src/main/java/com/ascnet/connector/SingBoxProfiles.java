package com.ascnet.connector;

/**
 * 生成两份 sing-box 配置。
 *
 * <p>分工：tun 由 sing-box 持有，只负责把 kurogame 域名送到 8082；游戏服走
 * 127.0.0.1:2335 由本 App 接管，不经过 tun，因此配置里不再需要网段路由。</p>
 */
public final class SingBoxProfiles {

    private static final String PACKAGE = "com.kurogame.haru.hero";

    private static final String DOMAINS = """
                  ".kurogame.com", ".kurogame.net", ".kurogame.xyz",
                  ".kurogame-service.com", ".kurogame-service.xyz",
                  ".kurogames.com", ".kurogames.net",
                  ".pgr-game.com", ".zspms-game.com", ".aliyuncs.com"
            """;

    private SingBoxProfiles() {
    }

    /**
     * ZeroTier 模式：只有域名流量进 tun，送到连接器 8082（再经 libzt 到 PC 的 8081）。
     *
     * <p>{@code socks} 出站保留但默认没有规则引用，需要临时把某条规则改指它时可用来调试
     * ZT 网段内的其它地址。</p>
     */
    public static String zeroTier() {
        return """
                {
                  "log": { "level": "info", "timestamp": true },
                  "dns": {
                    "servers": [{ "type": "local", "tag": "dns-local" }],
                    "final": "dns-local"
                  },
                  "inbounds": [{
                    "type": "tun", "tag": "tun-in",
                    "address": ["172.19.0.1/30"],
                    "mtu": 1400, "auto_route": true, "strict_route": false, "stack": "gvisor",
                    "include_package": ["%1$s"]
                  }],
                  "outbounds": [
                    { "type": "http",  "tag": "mitm", "server": "127.0.0.1", "server_port": 8082 },
                    { "type": "socks", "tag": "zt",   "server": "127.0.0.1", "server_port": 8083,
                      "domain_strategy": "ipv4_only" },
                    { "type": "direct", "tag": "direct" }
                  ],
                  "route": {
                    "auto_detect_interface": true,
                    "rules": [
                      { "action": "sniff" },
                      { "protocol": "dns", "action": "hijack-dns" },
                      { "network": "udp", "action": "route", "outbound": "direct" },
                      { "domain_suffix": [
                %2$s
                      ], "action": "route", "outbound": "mitm" }
                    ],
                    "final": "direct"
                  }
                }
                """.formatted(PACKAGE, DOMAINS);
    }

    /** 局域网模式：mitm 直接连 PC，连接器可以不启动。 */
    public static String lan(String upstreamHost, int upstreamPort) {
        return """
                {
                  "log": { "level": "info", "timestamp": true },
                  "dns": {
                    "servers": [{ "type": "local", "tag": "dns-local" }],
                    "final": "dns-local"
                  },
                  "inbounds": [{
                    "type": "tun", "tag": "tun-in",
                    "address": ["172.19.0.1/30"],
                    "mtu": 1400, "auto_route": true, "strict_route": false, "stack": "gvisor",
                    "include_package": ["%2$s"]
                  }],
                  "outbounds": [
                    { "type": "http", "tag": "mitm", "server": "%1$s", "server_port": %3$d },
                    { "type": "direct", "tag": "direct" }
                  ],
                  "route": {
                    "rules": [
                      { "action": "sniff" },
                      { "protocol": "dns", "action": "hijack-dns" },
                      { "network": "udp", "action": "route", "outbound": "direct" },
                      { "domain_suffix": [
                %4$s
                      ], "action": "route", "outbound": "mitm" }
                    ],
                    "final": "direct"
                  }
                }
                """.formatted(upstreamHost, PACKAGE, upstreamPort, DOMAINS);
    }
}
