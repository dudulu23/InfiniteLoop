package com.ascnet.connector;

import android.app.Activity;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;
import android.content.Intent;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.TextView;
import android.widget.Toast;

import java.io.IOException;
import java.net.InetSocketAddress;
import java.net.Socket;

public final class MainActivity extends Activity {
    private EditText hostField;
    private EditText portField;
    private EditText netIdField;
    private CheckBox ztToggle;
    private TextView statusView;
    private TextView ztStatusView;
    private TextView logView;
    private Config config;

    private final Handler ui = new Handler(Looper.getMainLooper());

    /** 每秒刷新一次节点状态：编号 / 是否入网 / 分配地址。 */
    private final Runnable ticker = new Runnable() {
        @Override
        public void run() {
            render();
            ui.postDelayed(this, 1000);
        }
    };

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_main);

        hostField = findViewById(R.id.upstreamHost);
        portField = findViewById(R.id.upstreamPort);
        netIdField = findViewById(R.id.ztNetworkId);
        ztToggle = findViewById(R.id.ztEnabled);
        statusView = findViewById(R.id.status);
        ztStatusView = findViewById(R.id.ztStatus);
        logView = findViewById(R.id.log);

        config = Config.load(this);
        hostField.setText(config.upstreamHost);
        portField.setText(String.valueOf(config.upstreamPort));
        netIdField.setText(config.ztNetworkId);
        ztToggle.setChecked(config.ztEnabled);

        Diag.attach(line -> logView.append(line + "\n"));
        Diag.log("libzt " + (Zt.available() ? "已加载" : "未加载") + "；模拟器访问宿主机用 10.0.2.2");

        findViewById(R.id.btnStart).setOnClickListener(v -> startConnector());
        findViewById(R.id.btnStop).setOnClickListener(v -> stopConnector());
        findViewById(R.id.btnSelfTest).setOnClickListener(v -> selfTest());
        findViewById(R.id.btnCopyZt).setOnClickListener(v -> copyZtProfile());
        findViewById(R.id.btnCopyLan).setOnClickListener(v -> copyLanProfile());

        if (Build.VERSION.SDK_INT >= 33) {
            requestPermissions(new String[]{android.Manifest.permission.POST_NOTIFICATIONS}, 1);
        }
        render();
    }

    @Override
    protected void onResume() {
        super.onResume();
        ui.removeCallbacks(ticker);
        ui.post(ticker);
    }

    @Override
    protected void onPause() {
        ui.removeCallbacks(ticker);
        super.onPause();
    }

    @Override
    protected void onDestroy() {
        Diag.detach();
        super.onDestroy();
    }

    private void collectConfig() {
        config.upstreamHost = hostField.getText().toString().trim();
        config.ztNetworkId = netIdField.getText().toString().trim();
        config.ztEnabled = ztToggle.isChecked();
        try {
            config.upstreamPort = Integer.parseInt(portField.getText().toString().trim());
        } catch (NumberFormatException e) {
            config.upstreamPort = 8081;
            portField.setText("8081");
        }
        config.save(this);
    }

    private void startConnector() {
        collectConfig();
        startForegroundService(new Intent(this, ConnectorService.class));
        Diag.log("请求启动，上游 " + config.upstreamHost + ":" + config.upstreamPort
                + (config.ztEnabled ? "（经 ZeroTier）" : "（直连）"));
        statusView.postDelayed(this::render, 500);
    }

    private void stopConnector() {
        stopService(new Intent(this, ConnectorService.class));
        statusView.postDelayed(this::render, 300);
    }

    private void copyZtProfile() {
        collectConfig();
        copy("ZT 配置", SingBoxProfiles.zeroTier());
    }

    private void copyLanProfile() {
        collectConfig();
        copy("LAN 配置", SingBoxProfiles.lan(config.upstreamHost, config.upstreamPort));
    }

    private void copy(String label, String json) {
        ClipboardManager manager = (ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
        manager.setPrimaryClip(ClipData.newPlainText("sing-box profile", json));
        Toast.makeText(this, label + " 已复制，粘贴到 sing-box 即可", Toast.LENGTH_SHORT).show();
        Diag.log(label + " 已复制到剪贴板（" + json.length() + " 字符）");
    }

    private void selfTest() {
        collectConfig();
        final String upstreamHost = config.upstreamHost;
        final int upstreamPort = config.upstreamPort;
        final int portMitm = config.portMitm;
        final int portSocks = config.portSocks;
        final boolean viaZt = config.ztEnabled;

        Diag.log("---- 自检 ----");
        new Thread(() -> {
            probe("127.0.0.1", portMitm, "本地 mitm 转发");
            probe("127.0.0.1", portSocks, "本地 SOCKS5");

            if (viaZt) {
                Diag.log("ZeroTier 编号=" + or(Zt.nodeId())
                        + " 已启动=" + Zt.isStarted()
                        + " 在线=" + Zt.isOnline()
                        + " 就绪=" + Zt.isReady()
                        + " IP=" + or(Zt.assignedIp()));
                probeViaZt(upstreamHost, upstreamPort);
            } else {
                probe(upstreamHost, upstreamPort, "上游 " + upstreamHost + ":" + upstreamPort);
            }
        }, "selftest").start();
    }

    private static String or(String value) {
        return value == null || value.isEmpty() ? "-" : value;
    }

    private static void probe(String host, int port, String label) {
        long started = System.currentTimeMillis();
        try (Socket socket = new Socket()) {
            socket.connect(new InetSocketAddress(host, port), 1500);
            Diag.log("OK   " + label + "  " + (System.currentTimeMillis() - started) + "ms");
        } catch (IOException e) {
            Diag.warn("FAIL " + label + "  " + e.getClass().getSimpleName() + ": " + e.getMessage());
        }
    }

    /** ZT 地址在内核路由里不存在，只能用 libzt 拨号探测。 */
    private static void probeViaZt(String host, int port) {
        long started = System.currentTimeMillis();
        DuplexStream stream = null;
        try {
            stream = new ZtUpstream().connect(host, port, 4000);
            Diag.log("OK   经 ZeroTier 到 " + host + ":" + port
                    + "  " + (System.currentTimeMillis() - started) + "ms");
        } catch (IOException e) {
            Diag.warn("FAIL 经 ZeroTier 到 " + host + ":" + port + "  " + e.getMessage());
        } finally {
            Forwarder.closeQuietly(stream);
        }
    }

    private void render() {
        statusView.setText(ConnectorService.state());
        ztStatusView.setText(ztSummary());
    }

    private static String ztSummary() {
        if (!Zt.available()) {
            return "ZeroTier：libzt 未加载";
        }
        if (!Zt.isStarted()) {
            return "ZeroTier：未启动";
        }
        StringBuilder sb = new StringBuilder("ZeroTier 编号 ");
        String id = Zt.nodeId();
        sb.append(id.isEmpty() ? "…" : id);
        // ready 以"传输就绪 + 已分配地址"为准：zts_node_is_online() 在部分
        // 网络下会滞后返回 false，用它判断会误报"离线"
        if (Zt.isReady()) {
            sb.append("  · 已入网  IP ").append(Zt.assignedIp());
        } else {
            sb.append(Zt.isOnline() ? "  · 在线" : "  · 离线");
            sb.append("  · 等待授权");
        }
        return sb.toString();
    }
}
