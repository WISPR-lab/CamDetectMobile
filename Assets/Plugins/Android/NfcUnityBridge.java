package com.wispr.nfc;

import android.app.Activity;
import android.app.Application;
import android.app.KeyguardManager;
import android.content.Context;
import android.nfc.NdefMessage;
import android.nfc.NdefRecord;
import android.nfc.NfcAdapter;
import android.nfc.Tag;
import android.nfc.tech.Ndef;
import android.nfc.tech.NdefFormatable;
import android.os.Bundle;
import android.util.Log;

import com.unity3d.player.UnityPlayer;

import org.json.JSONArray;
import org.json.JSONObject;

import java.nio.charset.Charset;
import java.nio.charset.StandardCharsets;
import java.util.Arrays;
import java.util.Locale;

public class NfcUnityBridge implements NfcAdapter.ReaderCallback {
    private static final String UNITY_TAG_SCANNED_METHOD = "OnNativeTagScanned";
    private static final String UNITY_ERROR_METHOD = "OnNativeNfcError";
    private static final String UID_LOG_TAG = "CamDetectNfc";

    private Activity activity;
    private NfcAdapter adapter;
    private String unityGameObjectName;
    private volatile boolean readerActive;
    private volatile String uidOperation = "";
    private Tag lastUidTag;
    private String lastUidTagOperation = "";
    private static final int UID_REMOVAL_DEBOUNCE_MS = 1000;
    private Application.ActivityLifecycleCallbacks uidLifecycle;

    // Opt-in UID-only path. The existing one-room startReader/NDEF path stays intact.
    public boolean startUidReader(final String operation) {
        boolean validOperation = operation != null && operation.matches("[A-Za-z0-9_-]{1,64}");
        Log.i(UID_LOG_TAG, "startUidReader requested operation=" + (validOperation ? operation.substring(0, Math.min(8, operation.length())) : "invalid"));
        if (activity == null || activity != UnityPlayer.currentActivity || adapter == null || !adapter.isEnabled()
            || !validOperation || !"NfcBridgeReceiver".equals(unityGameObjectName)) {
            Log.w(UID_LOG_TAG, "reader disabled reason=start_rejected");
            return false;
        }
        synchronized (this) {
            uidOperation = operation;
            readerActive = false;
            lastUidTag = null;
            lastUidTagOperation = "";
        }
        activity.runOnUiThread(() -> {
            if (!operation.equals(uidOperation)) return;
            try {
                KeyguardManager keyguard = (KeyguardManager) activity.getSystemService(Context.KEYGUARD_SERVICE);
                // Unity can occlude the lockscreen while NFC still reports ON_LOCKED.
                // enableReaderMode returning then does not establish an active polling reader.
                if (keyguard != null && keyguard.isKeyguardLocked()) {
                    synchronized (this) {
                        if (!operation.equals(uidOperation)) return;
                        uidOperation = "";
                        readerActive = false;
                    }
                    try { adapter.disableReaderMode(activity); } catch (Exception ignored) { }
                    Log.w(UID_LOG_TAG, "reader disabled reason=device_locked");
                    sendUidState(operation, false, "device_locked");
                    return;
                }
                if (uidLifecycle == null) {
                    uidLifecycle = new Application.ActivityLifecycleCallbacks() {
                        public void onActivityPaused(Activity a) { if (a == activity) stopUidReader("activity_paused"); }
                        public void onActivityDestroyed(Activity a) { if (a == activity) disposeUidReader(); }
                        public void onActivityCreated(Activity a, Bundle b) { }
                        public void onActivityStarted(Activity a) { }
                        public void onActivityResumed(Activity a) { } // Explicit re-arm only.
                        public void onActivityStopped(Activity a) { }
                        public void onActivitySaveInstanceState(Activity a, Bundle b) { }
                    };
                    activity.getApplication().registerActivityLifecycleCallbacks(uidLifecycle);
                }
                int flags = NfcAdapter.FLAG_READER_NFC_A | NfcAdapter.FLAG_READER_NFC_B
                    | NfcAdapter.FLAG_READER_NFC_F | NfcAdapter.FLAG_READER_NFC_V
                    | NfcAdapter.FLAG_READER_SKIP_NDEF_CHECK;
                adapter.enableReaderMode(activity, tag -> {
                    if (!operation.equals(uidOperation) || !readerActive || tag == null) return;
                    try {
                        JSONObject json = new JSONObject();
                        byte[] id = tag.getId();
                        Log.i(UID_LOG_TAG, "onTagDiscovered idLength=" + (id == null ? 0 : id.length));
                        if (id == null || id.length == 0) {
                            sendUidState(operation, false, "empty_uid");
                            return;
                        }
                        json.put("uidHex", bytesToHex(id, true));
                        json.put("rawUidLength", id == null ? 0 : id.length);
                        json.put("scannedAtUnixMs", System.currentTimeMillis());
                        json.put("readerOperationId", operation);
                        json.put("callbackSource", "android_reader_mode");
                        // Retain the real Tag before Unity can accept it and request stop.
                        synchronized (NfcUnityBridge.this) {
                            if (!operation.equals(uidOperation) || !readerActive) return;
                            lastUidTag = tag;
                            lastUidTagOperation = operation;
                        }
                        if (operation.equals(uidOperation)) {
                            UnityPlayer.UnitySendMessage(unityGameObjectName, UNITY_TAG_SCANNED_METHOD, json.toString());
                            Log.i(UID_LOG_TAG, "Unity callback dispatched");
                        }
                    } catch (Exception ignored) { sendUidState(operation, false, "tag_callback_failed"); }
                }, flags, new Bundle());
                synchronized (this) {
                    if (!operation.equals(uidOperation)) return;
                    Log.i(UID_LOG_TAG, "enableReaderMode success");
                    sendUidState(operation, true, "");
                    readerActive = true;
                }
            } catch (Exception ignored) {
                synchronized (this) {
                    if (!operation.equals(uidOperation)) return;
                    readerActive = false;
                    uidOperation = "";
                }
                Log.w(UID_LOG_TAG, "reader disabled reason=reader_enable_failed");
                sendUidState(operation, false, "reader_enable_failed");
            }
        });
        return true;
    }

    public void stopUidReader() {
        stopUidReader("managed_end");
    }

    private void stopUidReader(final String reason) {
        final String previous;
        final Tag releasedTag;
        synchronized (this) {
            previous = uidOperation;
            releasedTag = previous.equals(lastUidTagOperation) ? lastUidTag : null;
            uidOperation = ""; // Invalidates native and queued callbacks immediately.
            readerActive = false;
            lastUidTag = null;
            lastUidTagOperation = "";
        }
        if (previous.isEmpty()) return;
        if (activity == null || adapter == null) return;
        activity.runOnUiThread(() -> {
            if (!uidOperation.isEmpty()) return; // A newer explicit arm owns the reader.
            // Otherwise normal Android dispatch can rediscover the still-held tag
            // as soon as reader mode is disabled and launch the external tag viewer.
            if (releasedTag != null) {
                try {
                    boolean ignored = adapter.ignore(releasedTag, UID_REMOVAL_DEBOUNCE_MS, null, null);
                    Log.i(UID_LOG_TAG, "held tag ignore accepted=" + ignored);
                } catch (Exception ignored) {
                    Log.w(UID_LOG_TAG, "held tag ignore failed reason=reader_release_failed");
                }
            }
            try { adapter.disableReaderMode(activity); }
            catch (Exception ignored) { }
            if (!previous.isEmpty()) {
                Log.i(UID_LOG_TAG, "reader disabled reason=" + reason);
                sendUidState(previous, false, "reader_disabled");
            }
        });
    }

    public void disposeUidReader() {
        stopUidReader("disposed");
        if (activity == null) return;
        activity.runOnUiThread(() -> {
            if (uidLifecycle != null) activity.getApplication().unregisterActivityLifecycleCallbacks(uidLifecycle);
            uidLifecycle = null;
        });
    }

    private void sendUidState(String operation, boolean active, String error) {
        try {
            JSONObject json = new JSONObject();
            json.put("operation", operation); json.put("active", active); json.put("error", error);
            UnityPlayer.UnitySendMessage(unityGameObjectName, "OnNativeUidReaderState", json.toString());
        } catch (Exception ignored) { }
    }

    public void init(Activity activity, String unityGameObjectName) {
        this.activity = activity;
        this.unityGameObjectName = unityGameObjectName;
        this.adapter = activity == null ? null : NfcAdapter.getDefaultAdapter(activity);
        this.readerActive = false;
    }

    public boolean isNfcAvailable() {
        return adapter != null;
    }

    public boolean isNfcEnabled() {
        return adapter != null && adapter.isEnabled();
    }

    public boolean startReader() {
        if (activity == null) {
            sendError("NFC bridge has no Android Activity.");
            return false;
        }

        if (adapter == null) {
            sendError("This Android device does not report NFC hardware.");
            return false;
        }

        if (!adapter.isEnabled()) {
            sendError("NFC is disabled in Android settings.");
            return false;
        }

        activity.runOnUiThread(new Runnable() {
            @Override
            public void run() {
                int flags = NfcAdapter.FLAG_READER_NFC_A
                        | NfcAdapter.FLAG_READER_NFC_B
                        | NfcAdapter.FLAG_READER_NFC_F
                        | NfcAdapter.FLAG_READER_NFC_V;
                adapter.enableReaderMode(activity, NfcUnityBridge.this, flags, new Bundle());
                readerActive = true;
            }
        });

        return true;
    }

    public void stopReader() {
        if (activity == null || adapter == null) {
            readerActive = false;
            return;
        }

        activity.runOnUiThread(new Runnable() {
            @Override
            public void run() {
                adapter.disableReaderMode(activity);
                readerActive = false;
            }
        });
    }

    @Override
    public void onTagDiscovered(Tag tag) {
        try {
            JSONObject json = buildTagJson(tag);
            UnityPlayer.UnitySendMessage(unityGameObjectName, UNITY_TAG_SCANNED_METHOD, json.toString());
        } catch (Exception ex) {
            sendError("Failed to read NFC tag: " + ex.getMessage());
        }
    }

    private JSONObject buildTagJson(Tag tag) throws Exception {
        JSONObject json = new JSONObject();
        byte[] id = tag.getId();

        json.put("uidHex", bytesToHex(id, true));
        json.put("rawUidLength", id == null ? 0 : id.length);
        json.put("scannedAtUnixMs", System.currentTimeMillis());

        JSONArray techs = new JSONArray();
        String[] techList = tag.getTechList();
        if (techList != null) {
            for (String tech : techList) {
                techs.put(tech);
            }
        }
        json.put("technologies", techs);

        Ndef ndef = Ndef.get(tag);
        NdefFormatable formatable = NdefFormatable.get(tag);
        JSONArray recordsJson = new JSONArray();
        JSONArray textRecords = new JSONArray();
        JSONArray uriRecords = new JSONArray();

        json.put("hasNdef", ndef != null);
        json.put("isNdefFormatted", ndef != null);
        json.put("isNdefFormatable", formatable != null);
        json.put("isWritable", false);
        json.put("maxSize", 0);
        json.put("cachedMessageSize", 0);

        if (ndef != null) {
            json.put("isWritable", ndef.isWritable());
            json.put("maxSize", ndef.getMaxSize());
            NdefMessage message = ndef.getCachedNdefMessage();
            if (message != null) {
                json.put("cachedMessageSize", message.toByteArray().length);
                for (NdefRecord record : message.getRecords()) {
                    JSONObject recordJson = buildRecordJson(record);
                    recordsJson.put(recordJson);

                    String text = recordJson.optString("text", "");
                    if (!text.isEmpty()) {
                        textRecords.put(text);
                    }

                    String uri = recordJson.optString("uri", "");
                    if (!uri.isEmpty()) {
                        uriRecords.put(uri);
                    }
                }
            }
        }

        json.put("records", recordsJson);
        json.put("textRecords", textRecords);
        json.put("uriRecords", uriRecords);
        return json;
    }

    private JSONObject buildRecordJson(NdefRecord record) throws Exception {
        JSONObject json = new JSONObject();
        byte[] type = record.getType();
        byte[] id = record.getId();
        byte[] payload = record.getPayload();

        json.put("tnf", record.getTnf());
        json.put("type", bytesToAscii(type));
        json.put("typeHex", bytesToHex(type, false));
        json.put("idHex", bytesToHex(id, false));
        json.put("payloadHex", bytesToHex(payload, false));

        String text = decodeTextRecord(record);
        String uri = decodeUriRecord(record);
        json.put("text", text);
        json.put("uri", uri);
        return json;
    }

    private String decodeTextRecord(NdefRecord record) {
        if (record.getTnf() != NdefRecord.TNF_WELL_KNOWN || !Arrays.equals(record.getType(), NdefRecord.RTD_TEXT)) {
            return "";
        }

        byte[] payload = record.getPayload();
        if (payload == null || payload.length < 1) {
            return "";
        }

        int status = payload[0] & 0xFF;
        boolean utf16 = (status & 0x80) != 0;
        int languageCodeLength = status & 0x3F;
        int textStart = 1 + languageCodeLength;
        if (textStart > payload.length) {
            return "";
        }

        Charset charset = utf16 ? StandardCharsets.UTF_16 : StandardCharsets.UTF_8;
        return new String(payload, textStart, payload.length - textStart, charset);
    }

    private String decodeUriRecord(NdefRecord record) {
        if (record.getTnf() != NdefRecord.TNF_WELL_KNOWN || !Arrays.equals(record.getType(), NdefRecord.RTD_URI)) {
            return "";
        }

        byte[] payload = record.getPayload();
        if (payload == null || payload.length < 1) {
            return "";
        }

        String[] prefixes = new String[] {
                "", "http://www.", "https://www.", "http://", "https://", "tel:",
                "mailto:", "ftp://anonymous:anonymous@", "ftp://ftp.", "ftps://",
                "sftp://", "smb://", "nfs://", "ftp://", "dav://", "news:",
                "telnet://", "imap:", "rtsp://", "urn:", "pop:", "sip:", "sips:",
                "tftp:", "btspp://", "btl2cap://", "btgoep://", "tcpobex://",
                "irdaobex://", "file://", "urn:epc:id:", "urn:epc:tag:",
                "urn:epc:pat:", "urn:epc:raw:", "urn:epc:", "urn:nfc:"
        };

        int prefixIndex = payload[0] & 0xFF;
        String prefix = prefixIndex < prefixes.length ? prefixes[prefixIndex] : "";
        return prefix + new String(payload, 1, payload.length - 1, StandardCharsets.UTF_8);
    }

    private String bytesToHex(byte[] bytes, boolean colonSeparated) {
        if (bytes == null || bytes.length == 0) {
            return "";
        }

        StringBuilder builder = new StringBuilder();
        for (int i = 0; i < bytes.length; i++) {
            if (colonSeparated && i > 0) {
                builder.append(':');
            }
            builder.append(String.format(Locale.US, "%02X", bytes[i] & 0xFF));
        }
        return builder.toString();
    }

    private String bytesToAscii(byte[] bytes) {
        if (bytes == null || bytes.length == 0) {
            return "";
        }

        for (byte b : bytes) {
            int value = b & 0xFF;
            if (value < 32 || value > 126) {
                return "";
            }
        }

        return new String(bytes, StandardCharsets.US_ASCII);
    }

    private void sendError(String message) {
        if (unityGameObjectName != null && !unityGameObjectName.isEmpty()) {
            UnityPlayer.UnitySendMessage(unityGameObjectName, UNITY_ERROR_METHOD, message == null ? "" : message);
        }
    }
}
