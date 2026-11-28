package com.ascnet.connector;

import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.Socket;

/** 内核 socket 的 {@link DuplexStream} 实现。 */
public final class TcpStream implements DuplexStream {
    private final Socket socket;
    private final InputStream in;
    private final OutputStream out;

    public TcpStream(Socket socket) throws IOException {
        this.socket = socket;
        this.in = socket.getInputStream();
        this.out = socket.getOutputStream();
    }

    @Override
    public int read(byte[] buffer) throws IOException {
        return in.read(buffer);
    }

    @Override
    public void write(byte[] buffer, int offset, int length) throws IOException {
        out.write(buffer, offset, length);
        out.flush();
    }

    @Override
    public void close() {
        Forwarder.closeQuietly(socket);
    }
}
