package com.ascnet.connector;

import android.content.Context;
import android.content.SharedPreferences;

/** 运行参数。 */
public final class Config {
    private static final String PREFS = "connector";
    private static final String K_HOST = "upstream_host";
    private static final String K_PORT = "upstream_port";
    private static final String K_NET_ID = "zt_network_id";
    private static final String K_ZT = "zt_enabled";

    /** PC 的 proxy.py 地址：模拟器用 10.0.2.2，局域网用 192.168.200.x，外网用 ZT IP。 */
    public String upstreamHost = "10.0.2.2";
    public int upstreamPort = 8081;

    /** 是否经 ZeroTier 拨号；关闭时走上游直连（局域网 / adb reverse）。 */
    public boolean ztEnabled = false;
    /** ZeroTier network id，16 进制字符串，例如 8056c2e21c000001。 */
    public String ztNetworkId = "";

    /** sing-box 的 http 出站指向这里。 */
    public final int portMitm = 8082;
    /** sing-box 的 socks 出站指向这里。 */
    public final int portSocks = 8083;
    /** 游戏服端口：客户端连 127.0.0.1:2335，由本 App 经 libzt 转到 PC。 */
    public final int portGame = 2335;

    public static Config load(Context ctx) {
        SharedPreferences p = ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE);
        Config c = new Config();
        c.upstreamHost = p.getString(K_HOST, c.upstreamHost);
        c.upstreamPort = p.getInt(K_PORT, c.upstreamPort);
        c.ztNetworkId = p.getString(K_NET_ID, c.ztNetworkId);
        c.ztEnabled = p.getBoolean(K_ZT, c.ztEnabled);
        return c;
    }

    public void save(Context ctx) {
        ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit()
                .putString(K_HOST, upstreamHost)
                .putInt(K_PORT, upstreamPort)
                .putString(K_NET_ID, ztNetworkId)
                .putBoolean(K_ZT, ztEnabled)
                .apply();
    }
}
