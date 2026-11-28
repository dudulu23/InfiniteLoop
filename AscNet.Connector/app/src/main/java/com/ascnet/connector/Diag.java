package com.ascnet.connector;

import android.os.Handler;
import android.os.Looper;
import android.util.Log;

import java.util.function.Consumer;

/** logcat + 界面日志双写。 */
public final class Diag {
    private static final String TAG = "AscNetConnector";
    private static final Handler MAIN = new Handler(Looper.getMainLooper());

    private static volatile Consumer<String> sink;

    private Diag() {
    }

    public static void attach(Consumer<String> consumer) {
        sink = consumer;
    }

    public static void detach() {
        sink = null;
    }

    public static void log(String message) {
        Log.i(TAG, message);
        emit(message);
    }

    public static void warn(String message) {
        Log.w(TAG, message);
        emit("! " + message);
    }

    private static void emit(String message) {
        Consumer<String> s = sink;
        if (s != null) {
            MAIN.post(() -> s.accept(message));
        }
    }
}
