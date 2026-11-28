package com.ascnet.connector;

import java.io.IOException;

/**
 * libzt 虚拟 fd 的 {@link DuplexStream} 实现。
 *
 * <p>虚拟 fd 不是内核 fd，不能包装成 {@link java.net.Socket}，读写全部走 JNI。</p>
 */
public final class ZtStream implements DuplexStream {
    private final int handle;
    private volatile boolean closed;

    ZtStream(int handle) {
        this.handle = handle;
    }

    @Override
    public int read(byte[] buffer) throws IOException {
        if (closed) {
            return 0;
        }
        int n = Zt.read(handle, buffer);
        if (n < 0) {
            throw new IOException("libzt read failed: " + Zt.lastError());
        }
        return n; // 0 表示对端关闭
    }

    @Override
    public void write(byte[] buffer, int offset, int length) throws IOException {
        int written = 0;
        while (written < length) {
            int n = Zt.write(handle, buffer, offset + written, length - written);
            if (n <= 0) {
                throw new IOException("libzt write failed: " + Zt.lastError());
            }
            written += n;
        }
    }

    @Override
    public void close() {
        if (closed) {
            return;
        }
        closed = true;
        Zt.close(handle);
    }
}
