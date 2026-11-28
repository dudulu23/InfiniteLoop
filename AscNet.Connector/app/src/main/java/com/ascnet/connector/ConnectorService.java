package com.ascnet.connector;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.Service;
import android.content.Context;
import android.content.Intent;
import android.content.pm.ServiceInfo;
import android.os.Build;
import android.os.IBinder;

import java.io.File;
import java.io.IOException;
import java.util.concurrent.atomic.AtomicBoolean;

/**
 * 前台服务：持有 8082（mitm 转发）、8083（SOCKS5），ZeroTier 模式下再持有 2335（游戏服）。
 *
 * <p>不需要 VpnService —— 连接器只做 loopback 上的转发，VPN 槽留给 sing-box。
 * 2335 走 loopback 的好处是游戏服流量完全不经过 tun，不依赖 sing-box 的路由规则。</p>
 */
public final class ConnectorService extends Service {
    private static final String CHANNEL_ID = "connector";
    private static final int NOTIFICATION_ID = 1001;

    private static volatile String state = "未启动";

    private final AtomicBoolean booting = new AtomicBoolean();

    private Forwarder forwarder;
    private Forwarder gameForwarder;
    private Socks5Server socks;
    private Forwarder.Upstream upstream;

    public static String state() {
        return state;
    }

    @Override
    public int onStartCommand(Intent intent, int flags, int startId) {
        Notification notification = buildNotification();
        if (Build.VERSION.SDK_INT >= 34) {
            startForeground(NOTIFICATION_ID, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE);
        } else {
            startForeground(NOTIFICATION_ID, notification);
        }

        // 等节点 online 会阻塞十几秒，不能占用主线程
        if (forwarder == null && booting.compareAndSet(false, true)) {
            new Thread(() -> {
                try {
                    start();
                } finally {
                    booting.set(false);
                }
            }, "connector-start").start();
        }
        return START_STICKY;
    }

    private void start() {
        Config config = Config.load(this);

        if (!prepareUpstream(config)) {
            stopSelf();
            return;
        }

        try {
            socks = new Socks5Server("127.0.0.1", config.portSocks, upstream);
            forwarder = new Forwarder("127.0.0.1", config.portMitm, upstream,
                    config.upstreamHost, config.upstreamPort);
            if (config.ztEnabled) {
                startGameForwarder(config);
            }
            state = "运行中 " + config.portMitm + " -> " + config.upstreamHost + ":" + config.upstreamPort
                    + (config.ztEnabled ? "（ZeroTier）" : "（直连）")
                    + "，SOCKS " + config.portSocks
                    + (gameForwarder != null ? "，游戏服 " + config.portGame : "");
            Diag.log(state);
        } catch (IOException e) {
            state = "启动失败：" + e.getMessage();
            Diag.warn(state);
            stopSelf();
        }
    }

    /**
     * 客户端拿到的 LoginGate 是 127.0.0.1:2335，由这里接管并转到 PC。
     * 端口被本地服务端占用时只告警，不影响其它端口。
     */
    private void startGameForwarder(Config config) {
        try {
            gameForwarder = new Forwarder("127.0.0.1", config.portGame, upstream,
                    config.upstreamHost, config.portGame);
        } catch (IOException e) {
            Diag.warn("游戏服端口 " + config.portGame + " 监听失败（本地服务端占用？）：" + e.getMessage());
        }
    }

    private boolean prepareUpstream(Config config) {
        if (!config.ztEnabled) {
            upstream = new Forwarder.DirectUpstream();
            return true;
        }

        if (!Zt.available()) {
            state = "启动失败：libzt 未打进 APK";
            Diag.warn(state);
            return false;
        }
        if (config.ztNetworkId.isEmpty()) {
            state = "启动失败：未填写 network id";
            Diag.warn(state);
            return false;
        }

        // libzt 要求存储路径以 "/" 结尾，否则会把末级目录当作文件名
        File storage = new File(getFilesDir(), "zerotier");
        String storagePath = storage.getAbsolutePath() + "/";
        int rc = Zt.start(storagePath, config.ztNetworkId);
        if (rc != 0) {
            state = "启动失败：ZeroTier 节点 rc=" + rc + " join=" + Zt.startError();
            Diag.warn(state);
            return false;
        }

        upstream = new ZtUpstream();
        Diag.log("ZeroTier 节点已启动，等待网络就绪…");
        awaitReady();
        return true;
    }

    /** 等待 transmit 就绪并分配 IPv4，不阻塞服务启动。 */
    private void awaitReady() {
        new Thread(() -> {
            boolean warned = false;
            while (Zt.isStarted()) {
                if (Zt.isReady()) {
                    Diag.log("ZeroTier 已就绪：" + Zt.assignedIp());
                    return;
                }
                if (!warned) {
                    Diag.log("等待网络分配地址；若一直如此，请在 Central 勾选授权该节点");
                    warned = true;
                }
                try {
                    Thread.sleep(2000);
                } catch (InterruptedException e) {
                    Thread.currentThread().interrupt();
                    return;
                }
            }
        }, "zt-ready").start();
    }

    private Notification buildNotification() {
        NotificationManager manager =
                (NotificationManager) getSystemService(Context.NOTIFICATION_SERVICE);
        if (manager.getNotificationChannel(CHANNEL_ID) == null) {
            manager.createNotificationChannel(new NotificationChannel(
                    CHANNEL_ID, getString(R.string.notif_channel), NotificationManager.IMPORTANCE_LOW));
        }
        return new Notification.Builder(this, CHANNEL_ID)
                .setContentTitle(getString(R.string.notif_title))
                .setContentText(Config.load(this).upstreamHost)
                .setSmallIcon(android.R.drawable.stat_sys_upload_done)
                .setOngoing(true)
                .build();
    }

    @Override
    public void onDestroy() {
        if (forwarder != null) {
            forwarder.close();
            forwarder = null;
        }
        if (gameForwarder != null) {
            gameForwarder.close();
            gameForwarder = null;
        }
        if (socks != null) {
            socks.close();
            socks = null;
        }
        Zt.stop();
        state = "已停止";
        Diag.log(state);
        super.onDestroy();
    }

    @Override
    public IBinder onBind(Intent intent) {
        return null;
    }
}
