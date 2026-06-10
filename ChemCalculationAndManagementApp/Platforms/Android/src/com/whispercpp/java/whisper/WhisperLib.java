package com.whispercpp.java.whisper;

import android.content.res.AssetManager;
import android.os.Build;
import android.util.Log;

import java.io.BufferedReader;
import java.io.FileReader;
import java.io.InputStream;

public class WhisperLib {
    private static final String LOG_TAG = "WhisperLibBridge";

    static {
        Log.d(LOG_TAG, "Primary ABI: " + Build.SUPPORTED_ABIS[0]);

        boolean loadVfpv4 = false;
        boolean loadV8fp16 = false;

        String primaryAbi = Build.SUPPORTED_ABIS[0];
        if ("armeabi-v7a".equals(primaryAbi)) {
            String cpuInfo = cpuInfo();
            if (cpuInfo != null && cpuInfo.contains("vfpv4")) {
                loadVfpv4 = true;
            }
        } else if ("arm64-v8a".equals(primaryAbi)) {
            String cpuInfo = cpuInfo();
            if (cpuInfo != null && cpuInfo.contains("fphp")) {
                loadV8fp16 = true;
            }
        }

        boolean loaded = false;

        if (loadVfpv4) {
            try {
                Log.d(LOG_TAG, "Loading libwhisper_vfpv4.so");
                System.loadLibrary("whisper_vfpv4");
                loaded = true;
            } catch (UnsatisfiedLinkError ex) {
                Log.w(LOG_TAG, "libwhisper_vfpv4.so not available, falling back to libwhisper.so", ex);
            }
        } else if (loadV8fp16) {
            try {
                Log.d(LOG_TAG, "Loading libwhisper_v8fp16_va.so");
                System.loadLibrary("whisper_v8fp16_va");
                loaded = true;
            } catch (UnsatisfiedLinkError ex) {
                Log.w(LOG_TAG, "libwhisper_v8fp16_va.so not available, falling back to libwhisper.so", ex);
            }
        }

        if (!loaded) {
            try {
                Log.d(LOG_TAG, "Loading libwhisper.so");
                System.loadLibrary("whisper");
            } catch (Throwable ex) {
                Log.e(LOG_TAG, "Failed to load whisper native library", ex);
                throw ex;
            }
        }
    }

    private static String cpuInfo() {
        BufferedReader reader = null;
        try {
            reader = new BufferedReader(new FileReader("/proc/cpuinfo"));
            StringBuilder sb = new StringBuilder();
            String line;
            while ((line = reader.readLine()) != null) {
                sb.append(line).append('\n');
            }
            return sb.toString();
        } catch (Exception ex) {
            Log.w(LOG_TAG, "Could not read /proc/cpuinfo", ex);
            return null;
        } finally {
            if (reader != null) {
                try {
                    reader.close();
                } catch (Exception ignored) {
                }
            }
        }
    }

    public static native long initContextFromInputStream(InputStream inputStream);
    public static native long initContextFromAsset(AssetManager assetManager, String assetPath);
    public static native long initContext(String modelPath);
    public static native void freeContext(long contextPtr);
    public static native void fullTranscribe(long contextPtr, int numThreads, float[] audioData);
    public static native int getTextSegmentCount(long contextPtr);
    public static native String getTextSegment(long contextPtr, int index);
    public static native long getTextSegmentT0(long contextPtr, int index);
    public static native long getTextSegmentT1(long contextPtr, int index);
    public static native String getSystemInfo();
    public static native String benchMemcpy(int nthread);
    public static native String benchGgmlMulMat(int nthread);
}
