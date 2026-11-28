package com.ascnet.connector;

import java.io.Closeable;
import java.io.IOException;

/**
 * 双向字节流抽象。
 *
 * <p>{@link TcpStream} 包装内核 socket；Step 2 的 libzt fd 是虚拟 fd，包不成
 * {@link java.net.Socket}，但可以实现本接口。转发层只依赖这个接口。</p>
 */
public interface DuplexStream extends Closeable {

    int read(byte[] buffer) throws IOException;

    void write(byte[] buffer, int offset, int length) throws IOException;

    @Override
    void close();
}
