#include <jni.h>
#include <pthread.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>
#include <time.h>

#include "ZeroTierSockets.h"

/*
 * libzt 桥接层。
 *
 * 约束：
 *  - zts_init_* 必须在 zts_node_start() 之前调用，且全进程只做一次；
 *  - zts fd 是虚拟 fd，关闭必须用 zts_close，不能交给内核 close；
 *  - 9993 走物理网卡，由 zts_init_blacklist_if 排除 tun，避免被 sing-box 吞掉。
 */

static pthread_mutex_t g_lock = PTHREAD_MUTEX_INITIALIZER;
static int g_started = 0;
static uint64_t g_net = 0;
static int g_last_rc = 0;

static void sleep_ms(long ms) {
    struct timespec ts;
    ts.tv_sec = ms / 1000;
    ts.tv_nsec = (ms % 1000) * 1000000L;
    nanosleep(&ts, NULL);
}

JNIEXPORT jint JNICALL
Java_com_ascnet_connector_Zt_nativeNodeStart(JNIEnv *env, jclass clazz,
                                             jstring storage_dir, jstring network_hex) {
    (void) clazz;
    pthread_mutex_lock(&g_lock);
    if (g_started) {
        pthread_mutex_unlock(&g_lock);
        return 0;
    }

    const char *path = (*env)->GetStringUTFChars(env, storage_dir, NULL);
    const char *hex = (*env)->GetStringUTFChars(env, network_hex, NULL);
    if (path == NULL || hex == NULL) {
        if (path) (*env)->ReleaseStringUTFChars(env, storage_dir, path);
        if (hex) (*env)->ReleaseStringUTFChars(env, network_hex, hex);
        pthread_mutex_unlock(&g_lock);
        return -1;
    }

    mkdir(path, 0700);

    zts_init_from_storage(path);
    zts_init_set_port(9993);
    zts_init_allow_peer_cache(1);
    zts_init_allow_net_cache(1);
    zts_init_blacklist_if("tun", 3);

    (*env)->ReleaseStringUTFChars(env, storage_dir, path);

    int rc = zts_node_start();
    if (rc != ZTS_ERR_OK) {
        (*env)->ReleaseStringUTFChars(env, network_hex, hex);
        pthread_mutex_unlock(&g_lock);
        return -1;
    }

    g_net = strtoull(hex, NULL, 16);
    (*env)->ReleaseStringUTFChars(env, network_hex, hex);

    /* node_start 是异步的：service 线程未就绪时 join 会返回 ZTS_ERR_SERVICE */
    for (int i = 0; i < 75 && !zts_node_is_online(); i++) {
        sleep_ms(200);
    }

    rc = ZTS_ERR_SERVICE;
    for (int i = 0; i < 25; i++) {
        rc = zts_net_join(g_net);
        if (rc == ZTS_ERR_OK) {
            break;
        }
        sleep_ms(200);
    }
    if (rc != ZTS_ERR_OK) {
        g_last_rc = rc;
        zts_node_stop();
        pthread_mutex_unlock(&g_lock);
        return -2;
    }

    g_started = 1;
    pthread_mutex_unlock(&g_lock);
    return 0;
}

JNIEXPORT void JNICALL
Java_com_ascnet_connector_Zt_nativeNodeStop(JNIEnv *env, jclass clazz) {
    (void) env;
    (void) clazz;
    pthread_mutex_lock(&g_lock);
    if (g_started) {
        zts_node_stop();
        g_started = 0;
        g_net = 0;
    }
    pthread_mutex_unlock(&g_lock);
}

JNIEXPORT jboolean JNICALL
Java_com_ascnet_connector_Zt_nativeIsOnline(JNIEnv *env, jclass clazz) {
    (void) env;
    (void) clazz;
    if (!g_started) {
        return JNI_FALSE;
    }
    return zts_node_is_online() ? JNI_TRUE : JNI_FALSE;
}

JNIEXPORT jboolean JNICALL
Java_com_ascnet_connector_Zt_nativeIsReady(JNIEnv *env, jclass clazz) {
    (void) env;
    (void) clazz;
    if (!g_started) {
        return JNI_FALSE;
    }
    if (!zts_net_transport_is_ready(g_net)) {
        return JNI_FALSE;
    }
    return zts_addr_is_assigned(g_net, ZTS_AF_INET) ? JNI_TRUE : JNI_FALSE;
}

JNIEXPORT jstring JNICALL
Java_com_ascnet_connector_Zt_nativeAssignedIp(JNIEnv *env, jclass clazz) {
    (void) clazz;
    char ip[64];
    if (!g_started) {
        return NULL;
    }
    if (zts_addr_get_str(g_net, ZTS_AF_INET, ip, sizeof(ip)) != ZTS_ERR_OK) {
        return NULL;
    }
    return (*env)->NewStringUTF(env, ip);
}

JNIEXPORT jint JNICALL
Java_com_ascnet_connector_Zt_nativeConnect(JNIEnv *env, jclass clazz,
                                           jstring host, jint port, jint timeout_ms) {
    (void) clazz;
    const char *ip = (*env)->GetStringUTFChars(env, host, NULL);
    if (ip == NULL) {
        return -1;
    }

    int fd = zts_socket(ZTS_AF_INET, ZTS_SOCK_STREAM, 0);
    if (fd < 0) {
        (*env)->ReleaseStringUTFChars(env, host, ip);
        return -1;
    }

    int rc = zts_connect(fd, ip, (unsigned short) port, (int) timeout_ms);
    (*env)->ReleaseStringUTFChars(env, host, ip);

    if (rc != ZTS_ERR_OK) {
        zts_close(fd);
        return -2;
    }

    zts_set_no_delay(fd, 1);
    return fd;
}

JNIEXPORT jint JNICALL
Java_com_ascnet_connector_Zt_nativeRead(JNIEnv *env, jclass clazz, jint fd, jbyteArray buffer) {
    (void) clazz;
    jsize len = (*env)->GetArrayLength(env, buffer);
    if (len <= 0) {
        return 0;
    }
    jbyte *buf = (*env)->GetByteArrayElements(env, buffer, NULL);
    if (buf == NULL) {
        return -1;
    }
    int n = (int) zts_read(fd, buf, (size_t) len);
    (*env)->ReleaseByteArrayElements(env, buffer, buf, n > 0 ? 0 : JNI_ABORT);
    return n;
}

JNIEXPORT jint JNICALL
Java_com_ascnet_connector_Zt_nativeWrite(JNIEnv *env, jclass clazz, jint fd,
                                         jbyteArray buffer, jint offset, jint length) {
    (void) clazz;
    jbyte *buf = (*env)->GetByteArrayElements(env, buffer, NULL);
    if (buf == NULL) {
        return -1;
    }
    int n = (int) zts_write(fd, buf + offset, (size_t) length);
    (*env)->ReleaseByteArrayElements(env, buffer, buf, JNI_ABORT);
    return n;
}

JNIEXPORT void JNICALL
Java_com_ascnet_connector_Zt_nativeClose(JNIEnv *env, jclass clazz, jint fd) {
    (void) env;
    (void) clazz;
    zts_close(fd);
}

JNIEXPORT jint JNICALL
Java_com_ascnet_connector_Zt_nativeLastError(JNIEnv *env, jclass clazz) {
    (void) env;
    (void) clazz;
    return (jint) zts_errno;
}

JNIEXPORT jint JNICALL
Java_com_ascnet_connector_Zt_nativeStartError(JNIEnv *env, jclass clazz) {
    (void) env;
    (void) clazz;
    return (jint) g_last_rc;
}

/*
 * ZeroTier 节点编号固定 10 位十六进制，用来在 Central 的 Members 列表里
 * 认出这台设备。
 */
JNIEXPORT jstring JNICALL
Java_com_ascnet_connector_Zt_nativeNodeId(JNIEnv *env, jclass clazz) {
    (void) clazz;
    if (!g_started) {
        return NULL;
    }
    uint64_t id = zts_node_get_id();
    if (id == 0) {
        return NULL;
    }
    char buf[32];
    snprintf(buf, sizeof(buf), "%010llx", (unsigned long long) id);
    return (*env)->NewStringUTF(env, buf);
}
