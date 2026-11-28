package com.ascnet.connector;

import java.io.DataInputStream;
import java.io.IOException;
import java.io.OutputStream;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.ServerSocket;
import java.net.Socket;
import java.nio.charset.StandardCharsets;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/**
 * 只支持 CONNECT 的 SOCKS5。
 *
 * <p>sing-box 的 socks 出站把目标地址顶过来，这里用 {@link Forwarder.Upstream} 拨号。
 * 不做 UDP ASSOCIATE：UDP 由 sing-box 侧的路由规则直接放行。</p>
 */
public final class Socks5Server {
    private static final ExecutorService POOL = Executors.newCachedThreadPool();

    private final ServerSocket server;
    private final Forwarder.Upstream upstream;

    public Socks5Server(String listenHost, int listenPort, Forwarder.Upstream upstream) throws IOException {
        this.upstream = upstream;
        this.server = new ServerSocket();
        this.server.setReuseAddress(true);
        this.server.bind(new InetSocketAddress(InetAddress.getByName(listenHost), listenPort));
        POOL.execute(this::acceptLoop);
        Diag.log("socks5 " + listenHost + ":" + listenPort);
    }

    private void acceptLoop() {
        while (!server.isClosed()) {
            Socket client;
            try {
                client = server.accept();
            } catch (IOException e) {
                if (!server.isClosed()) {
                    Diag.warn("socks accept: " + e.getMessage());
                }
                return;
            }
            POOL.execute(() -> handle(client));
        }
    }

    private void handle(Socket client) {
        DuplexStream target = null;
        try {
            DataInputStream in = new DataInputStream(client.getInputStream());
            OutputStream out = client.getOutputStream();

            int version = in.readUnsignedByte();
            int methodCount = in.readUnsignedByte();
            if (version != 0x05) {
                return;
            }
            byte[] methods = new byte[methodCount];
            in.readFully(methods);
            out.write(new byte[]{0x05, 0x00});
            out.flush();

            int requestVersion = in.readUnsignedByte();
            int command = in.readUnsignedByte();
            in.readUnsignedByte(); // RSV
            int addressType = in.readUnsignedByte();
            if (requestVersion != 0x05) {
                return;
            }
            if (command != 0x01) {
                reply(out, 0x07); // command not supported
                return;
            }

            String host;
            switch (addressType) {
                case 0x01: {
                    byte[] raw = new byte[4];
                    in.readFully(raw);
                    host = InetAddress.getByAddress(raw).getHostAddress();
                    break;
                }
                case 0x03: {
                    byte[] raw = new byte[in.readUnsignedByte()];
                    in.readFully(raw);
                    host = new String(raw, StandardCharsets.US_ASCII);
                    break;
                }
                case 0x04: {
                    byte[] raw = new byte[16];
                    in.readFully(raw);
                    host = InetAddress.getByAddress(raw).getHostAddress();
                    break;
                }
                default:
                    reply(out, 0x08); // address type not supported
                    return;
            }
            int port = in.readUnsignedShort();

            try {
                target = upstream.connect(host, port, 8000);
            } catch (IOException e) {
                Diag.warn("socks dial " + host + ":" + port + " failed: " + e);
                reply(out, 0x05); // connection refused
                return;
            }

            reply(out, 0x00);
            Forwarder.pipe(new TcpStream(client), target);
        } catch (java.io.EOFException ignored) {
            // 端口探测或客户端提前断开，属于正常情况
        } catch (IOException e) {
            Diag.warn("socks: " + e);
        } finally {
            Forwarder.closeQuietly(target);
            Forwarder.closeQuietly(client);
        }
    }

    private static void reply(OutputStream out, int code) throws IOException {
        out.write(new byte[]{0x05, (byte) code, 0x00, 0x01, 0, 0, 0, 0, 0, 0});
        out.flush();
    }

    public void close() {
        Forwarder.closeQuietly(server);
    }
}
