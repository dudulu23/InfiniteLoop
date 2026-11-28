package com.ascnet.connector;

/**
 * libzt（ZeroTier SDK）的 JNI 门面。
 *
 * <p>native 库缺失时 {@link #available()} 返回 false，调用方必须降级到
 * {@link Forwarder.DirectUpstream}，不能假设它一定存在。</p>
 *
 * <p>约束：一个进程只能有一个节点，{@link #start} 是幂等的；{@link #stop()} 之后
 * 重新 start 需要完整走 init 流程，这里通过清空 {@code started} 保证这一点。</p>
 */
public final class Zt {

    private static final boolean LOADED;

    private static volatile boolean started;
    private static volatile String assignedIp = "";

    static {
        boolean ok;
        try {
            // connector.so 依赖 libzt.so，必须先加载前者所依赖的库
            System.loadLibrary("zt");
            System.loadLibrary("connector");
            ok = true;
        } catch (Throwable t) {
            ok = false;
            Diag.warn("libzt 未加载：" + t.getClass().getSimpleName());
        }
        LOADED = ok;
    }

    private Zt() {
    }

    public static boolean available() {
        return LOADED;
    }

    /** 启动节点并加入网络，返回 0 成功。-1 节点启动失败，-2 加入网络失败。 */
    public static synchronized int start(String storageDir, String networkIdHex) {
        if (!LOADED) {
            return -3;
        }
        if (started) {
            return 0;
        }
        int rc = nativeNodeStart(storageDir, networkIdHex);
        if (rc == 0) {
            started = true;
        }
        return rc;
    }

    public static synchronized void stop() {
        if (!LOADED || !started) {
            return;
        }
        nativeNodeStop();
        started = false;
        assignedIp = "";
    }

    public static boolean isStarted() {
        return started;
    }

    public static boolean isOnline() {
        return LOADED && started && nativeIsOnline();
    }

    /** 传输就绪且已分配 IPv4，才可以开始拨号。 */
    public static boolean isReady() {
        if (!LOADED || !started) {
            return false;
        }
        if (nativeIsReady()) {
            String ip = nativeAssignedIp();
            if (ip != null && !ip.isEmpty()) {
                assignedIp = ip;
            }
            return true;
        }
        return false;
    }

    public static String assignedIp() {
        return assignedIp;
    }

    static int connect(String host, int port, int timeoutMs) {
        return nativeConnect(host, port, timeoutMs);
    }

    static int read(int handle, byte[] buffer) {
        return nativeRead(handle, buffer);
    }

    static int write(int handle, byte[] buffer, int offset, int length) {
        return nativeWrite(handle, buffer, offset, length);
    }

    static void close(int handle) {
        nativeClose(handle);
    }

    static int lastError() {
        return nativeLastError();
    }

    /** 上一次 {@link #start} 失败时 zts_net_join 的返回码，用于诊断。 */
    static int startError() {
        return LOADED ? nativeStartError() : -3;
    }

    /** ZeroTier 节点编号（10 位十六进制），Central 的 Members 列表里靠它认设备。 */
    static String nodeId() {
        if (!LOADED || !started) {
            return "";
        }
        String id = nativeNodeId();
        return id == null ? "" : id;
    }

    private static native int nativeStartError();

    private static native String nativeNodeId();

    private static native int nativeNodeStart(String storageDir, String networkIdHex);

    private static native void nativeNodeStop();

    private static native boolean nativeIsOnline();

    private static native boolean nativeIsReady();

    private static native String nativeAssignedIp();

    private static native int nativeConnect(String host, int port, int timeoutMs);

    private static native int nativeRead(int handle, byte[] buffer);

    private static native int nativeWrite(int handle, byte[] buffer, int offset, int length);

    private static native void nativeClose(int handle);

    private static native int nativeLastError();
}
