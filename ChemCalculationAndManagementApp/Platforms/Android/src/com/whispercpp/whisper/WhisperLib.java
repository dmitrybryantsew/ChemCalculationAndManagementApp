package com.whispercpp.whisper;

import android.content.res.AssetManager;
import android.os.Build;
import android.util.Log;

import java.io.BufferedReader;
import java.io.FileReader;
import java.io.InputStream;

/**
 * Managed-side entry point for the prebuilt {@code libwhisper.so} shipped in
 * {@code Platforms/Android/jniLibs/arm64-v8a/}.
 *
 * <h2>Why the native methods live in a nested class called "Companion"</h2>
 *
 * JNI resolves a native method by mangling the <em>binary</em> name of its declaring class:
 * {@code .} becomes {@code _} and {@code $} becomes {@code _00024}. The shipped
 * {@code libwhisper.so} exports exactly these symbols:
 *
 * <pre>
 *   Java_com_whispercpp_whisper_WhisperLib_00024Companion_initContext
 *   Java_com_whispercpp_whisper_WhisperLib_00024Companion_freeContext
 *   Java_com_whispercpp_whisper_WhisperLib_00024Companion_fullTranscribe
 *   Java_com_whispercpp_whisper_WhisperLib_00024Companion_getTextSegmentCount
 *   Java_com_whispercpp_whisper_WhisperLib_00024Companion_getTextSegment
 *   Java_com_whispercpp_whisper_WhisperLib_00024Companion_initContextFromAsset
 *   Java_com_whispercpp_whisper_WhisperLib_00024Companion_getTextSegmentT0
 *   Java_com_whispercpp_whisper_WhisperLib_00024Companion_getTextSegmentT1
 *   Java_com_whispercpp_whisper_WhisperLib_00024Companion_getSystemInfo
 *   Java_com_whispercpp_whisper_WhisperLib_00024Companion_benchMemcpy
 *   Java_com_whispercpp_whisper_WhisperLib_00024Companion_benchGgmlMulMat
 * </pre>
 *
 * That is the shape produced by whisper.cpp's <em>Kotlin</em> example — {@code class WhisperLib}
 * with a {@code companion object} in package {@code com.whispercpp.whisper}. This file therefore
 * reproduces it in Java: the package is {@code com.whispercpp.whisper} and the natives are declared
 * on a static nested class literally named {@code Companion}.
 *
 * <p>This is not cosmetic. An earlier revision of this file declared the same methods on a plain
 * class in package {@code com.whispercpp.java.whisper}, which mangles to
 * {@code Java_com_whispercpp_java_whisper_WhisperLib_initContext} — a symbol this {@code .so} does
 * not define. {@code System.loadLibrary("whisper")} still succeeded, class lookup still succeeded,
 * and every call then failed at invocation with {@code UnsatisfiedLinkError}. There is no
 * {@code JNI_OnLoad} or {@code RegisterNatives} in the binary, so there is no dynamic-registration
 * path to fall back on: the name must match exactly.
 *
 * <p><strong>Renaming the package, or flattening {@code Companion}, breaks the bridge.</strong> The
 * C# side ({@code Services/Transcription/AndroidWhisperCppService.cs}) looks the class up as
 * {@code com/whispercpp/whisper/WhisperLib$Companion} and must be changed in the same commit.
 * {@code AsrLabTests} pins both sides against each other.
 */
public final class WhisperLib {

    private WhisperLib() {
    }

    /**
     * Holder for the native methods, named to match the symbol mangling in the prebuilt library.
     */
    public static final class Companion {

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
                // Deliberately not wrapped in try/catch. If the library cannot be loaded we want
                // the real dlopen error in logcat, not an ExceptionInInitializerError that hides it.
                Log.d(LOG_TAG, "Loading libwhisper.so");
                System.loadLibrary("whisper");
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

        // The declarations below are the subset this app calls. The library also exports
        // initContextFromAsset, getTextSegmentT0, getTextSegmentT1, getSystemInfo, benchMemcpy and
        // benchGgmlMulMat; add them here if they are ever needed. Note that
        // initContextFromInputStream is NOT available — its symbol lives under a different package
        // (com.whispercppdemo.whisper) and would fail to link.

        public static native long initContext(String modelPath);

        public static native void freeContext(long contextPtr);

        public static native void fullTranscribe(long contextPtr, int numThreads, float[] audioData);

        public static native int getTextSegmentCount(long contextPtr);

        public static native String getTextSegment(long contextPtr, int index);
    }
}
