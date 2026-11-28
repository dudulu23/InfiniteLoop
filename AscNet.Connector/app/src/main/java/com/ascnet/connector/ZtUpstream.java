package com.ascnet.connector;

import java.io.IOException;

/** 经 ZeroTier 虚拟网络的拨号。 */
public final class ZtUpstream implements Forwarder.Upstream {

    @Override
    public DuplexStream connect(String host, int port, int timeoutMs) throws IOException {
        if (!Zt.isReady()) {
            throw new IOException("zerotier 未就绪（未加入网络或未被授权）");
        }
        int handle = Zt.connect(host, port, timeoutMs);
        if (handle < 0) {
            throw new IOException("zerotier connect " + host + ":" + port
                    + " failed: " + Zt.lastError());
        }
        return new ZtStream(handle);
    }
}
