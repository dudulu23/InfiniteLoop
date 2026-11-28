package com.ascnet.connector;

import java.io.IOException;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.ServerSocket;
import java.net.Socket;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/**
 * 固定上游的裸 TCP 转发。
 *
 * <p>sing-box 以为 8082 是 HTTP 代理，实际上这里只搬字节，CONNECT 由 PC 的 proxy.py 解析。
 * 拨号通过 {@link Upstream} 抽象，Step 2 换成 libzt 实现时本类不变。</p>
 */
public final class Forwarder {

    /** 拨号抽象。Step 2 提供 ZtUpstream（zts_socket + zts_connect）。 */
    public interface Upstream {
        DuplexStream connect(String host, int port, int timeoutMs) throws IOException;
    }

    /** 内核 socket 拨号，用于局域网 / adb reverse 场景。 */
    public static final class DirectUpstream implements Upstream {
        @Override
        public DuplexStream connect(String host, int port, int timeoutMs) throws IOException {
            Socket socket = new Socket();
            socket.connect(new InetSocketAddress(host, port), timeoutMs);
            socket.setTcpNoDelay(true);
            return new TcpStream(socket);
        }
    }

    private static final ExecutorService POOL = Executors.newCachedThreadPool();

    private final ServerSocket server;
    private final Upstream upstream;
    private final String upstreamHost;
    private final int upstreamPort;

    public Forwarder(String listenHost, int listenPort, Upstream upstream,
                     String upstreamHost, int upstreamPort) throws IOException {
        this.upstream = upstream;
        this.upstreamHost = upstreamHost;
        this.upstreamPort = upstreamPort;
        this.server = new ServerSocket();
        this.server.setReuseAddress(true);
        this.server.bind(new InetSocketAddress(InetAddress.getByName(listenHost), listenPort));
        POOL.execute(this::acceptLoop);
        Diag.log("forward " + listenHost + ":" + listenPort
                + " -> " + upstreamHost + ":" + upstreamPort);
    }

    private void acceptLoop() {
        while (!server.isClosed()) {
            Socket client;
            try {
                client = server.accept();
            } catch (IOException e) {
                if (!server.isClosed()) {
                    Diag.warn("forward accept: " + e.getMessage());
                }
                return;
            }
            POOL.execute(() -> handle(client));
        }
    }

    private void handle(Socket client) {
        DuplexStream target = null;
        try {
            target = upstream.connect(upstreamHost, upstreamPort, 8000);
            pipe(new TcpStream(client), target);
        } catch (IOException e) {
            Diag.warn("forward dial " + upstreamHost + ":" + upstreamPort
                    + " failed: " + e);
        } finally {
            closeQuietly(target);
            closeQuietly(client);
        }
    }

    public void close() {
        closeQuietly(server);
    }

    /** 双向拷贝，任一方向 EOF 就两头一起收尾。 */
    public static void pipe(DuplexStream a, DuplexStream b) {
        Thread up = new Thread(() -> copy(a, b), "pipe-up");
        Thread down = new Thread(() -> copy(b, a), "pipe-down");
        up.start();
        down.start();
        try {
            up.join();
            down.join();
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
        }
    }

    private static void copy(DuplexStream from, DuplexStream to) {
        byte[] buffer = new byte[16 * 1024];
        try {
            int n;
            while ((n = from.read(buffer)) > 0) {
                to.write(buffer, 0, n);
            }
        } catch (IOException ignored) {
            // 对端关闭是常态
        } finally {
            closeQuietly(from);
            closeQuietly(to);
        }
    }

    public static void closeQuietly(AutoCloseable closeable) {
        if (closeable == null) {
            return;
        }
        try {
            closeable.close();
        } catch (Exception ignored) {
            // ignore
        }
    }
}
