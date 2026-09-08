package com.wispr.camdetect.bluetooth;

import android.Manifest;
import android.app.Activity;
import android.bluetooth.BluetoothAdapter;
import android.bluetooth.BluetoothDevice;
import android.bluetooth.BluetoothSocket;
import android.content.pm.PackageManager;
import android.os.Build;
import android.util.Base64;
import android.util.Log;

import com.unity3d.player.UnityPlayer;

import java.io.EOFException;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.nio.charset.StandardCharsets;
import java.util.UUID;

public final class CamDetectRfcommClient {
    private static final String TAG = "CamDetectRfcomm";
    private static final int REQUEST_BT_PERMISSIONS = 8421;
    private static final int HEADER_LENGTH = 8;
    private static final int MAX_REQUEST_JSON_BYTES = 64 * 1024;
    private static final int MAX_RESPONSE_JSON_BYTES = 4 * 1024 * 1024;
    private static final int MAX_BINARY_BYTES = 4 * 1024 * 1024;

    private static final Object socketLock = new Object();
    private static final Object writeLock = new Object();

    private static volatile String unityGameObjectName;
    private static volatile BluetoothSocket socket;
    private static volatile InputStream inputStream;
    private static volatile OutputStream outputStream;
    private static volatile boolean running;

    private CamDetectRfcommClient() {
    }

    public static void initialize(String unityGameObjectNameValue) {
        unityGameObjectName = unityGameObjectNameValue;
        logStatus("RFCOMM client initialized. unityGameObjectName=" + unityGameObjectNameValue);
    }

    public static boolean hasBluetoothSupport() {
        boolean supported = BluetoothAdapter.getDefaultAdapter() != null;
        logInfo("hasBluetoothSupport=" + supported);
        return supported;
    }

    public static boolean hasRequiredPermissions() {
        Activity activity = UnityPlayer.currentActivity;
        if (activity == null) {
            logInfo("hasRequiredPermissions=false activity=null");
            return false;
        }

        boolean granted = true;
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            granted = activity.checkSelfPermission(Manifest.permission.BLUETOOTH_CONNECT)
                    == PackageManager.PERMISSION_GRANTED;
        }

        logInfo("hasRequiredPermissions=" + granted + " sdk=" + Build.VERSION.SDK_INT);
        return granted;
    }

    public static void requestRequiredPermissions() {
        final Activity activity = UnityPlayer.currentActivity;
        if (activity == null) {
            logError("Cannot request Bluetooth permission: Unity activity is null.", null);
            return;
        }

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S && !hasRequiredPermissions()) {
            logStatus("Requesting BLUETOOTH_CONNECT runtime permission.");
            activity.runOnUiThread(new Runnable() {
                @Override
                public void run() {
                    activity.requestPermissions(
                            new String[] { Manifest.permission.BLUETOOTH_CONNECT },
                            REQUEST_BT_PERMISSIONS);
                }
            });
        } else {
            logStatus("Bluetooth runtime permission is already granted or not required on this Android version.");
        }
    }

    public static void connect(final String macAddress, final String uuidString) {
        logStatus("connect called: mac=" + macAddress + " uuid=" + uuidString);
        if (macAddress == null || macAddress.trim().isEmpty()) {
            logError("Bluetooth MAC address is empty.", null);
            return;
        }

        if (uuidString == null || uuidString.trim().isEmpty()) {
            logError("RFCOMM service UUID is empty.", null);
            return;
        }

        if (!hasRequiredPermissions()) {
            logError("Missing Bluetooth permission. Press Request Permissions first.", null);
            return;
        }

        Thread connectThread = new Thread(new Runnable() {
            @Override
            public void run() {
                connectBlocking(macAddress.trim(), uuidString.trim());
            }
        }, "CamDetectRfcommConnect");
        connectThread.start();
    }

    public static void disconnect() {
        logStatus("Disconnect requested.");
        closeConnection(true, "manual disconnect");
    }

    public static boolean isConnected() {
        try {
            BluetoothSocket localSocket = socket;
            return running && localSocket != null && outputStream != null;
        } catch (Throwable ex) {
            logError("isConnected failed.", ex);
            return false;
        }
    }

    public static String getDebugState() {
        BluetoothSocket localSocket = socket;
        boolean socketConnected = false;
        try {
            socketConnected = localSocket != null && localSocket.isConnected();
        } catch (Throwable ex) {
            logInfo("getDebugState socket.isConnected diagnostic failed: " + ex.getMessage());
        }

        return "connected=" + (running && localSocket != null && outputStream != null)
                + " running=" + running
                + " socketNull=" + (localSocket == null)
                + " socketIsConnected=" + socketConnected
                + " outNull=" + (outputStream == null)
                + " inNull=" + (inputStream == null);
    }

    public static void sendFrameJsonOnly(final String jsonUtf8) {
        logStatus("sendFrameJsonOnly called: jsonChars=" + safeLength(jsonUtf8)
                + " preview=" + shortJsonPreview(jsonUtf8));
        Thread writeThread = new Thread(new Runnable() {
            @Override
            public void run() {
                sendFrameBlocking("", "", jsonUtf8, new byte[0]);
            }
        }, "CamDetectRfcommWriteJson");
        writeThread.start();
    }

    public static void sendFrameBase64(final String jsonUtf8, final String binaryBase64) {
        logStatus("sendFrameBase64 called: jsonChars=" + safeLength(jsonUtf8)
                + " base64Chars=" + safeLength(binaryBase64)
                + " preview=" + shortJsonPreview(jsonUtf8));
        Thread writeThread = new Thread(new Runnable() {
            @Override
            public void run() {
                try {
                    byte[] decodedBytes = binaryBase64 == null || binaryBase64.length() == 0
                            ? new byte[0]
                            : Base64.decode(binaryBase64, Base64.DEFAULT);
                    sendFrameBlocking("", "", jsonUtf8, decodedBytes);
                } catch (Throwable ex) {
                    logError("Failed to decode Base64 binary payload.", ex);
                }
            }
        }, "CamDetectRfcommWriteBase64");
        writeThread.start();
    }

    public static void sendRequestJsonOnly(final String requestId, final String op, final String jsonUtf8) {
        logStatus("sendRequestJsonOnly called: id=" + requestId
                + " op=" + op
                + " jsonChars=" + safeLength(jsonUtf8)
                + " preview=" + shortJsonPreview(jsonUtf8));
        Thread writeThread = new Thread(new Runnable() {
            @Override
            public void run() {
                sendFrameBlocking(requestId, op, jsonUtf8, new byte[0]);
            }
        }, "CamDetectRfcommReqJson");
        writeThread.start();
    }

    public static void sendRequestBase64(final String requestId, final String op, final String jsonUtf8, final String binaryBase64) {
        logStatus("sendRequestBase64 called: id=" + requestId
                + " op=" + op
                + " jsonChars=" + safeLength(jsonUtf8)
                + " base64Chars=" + safeLength(binaryBase64)
                + " preview=" + shortJsonPreview(jsonUtf8));
        Thread writeThread = new Thread(new Runnable() {
            @Override
            public void run() {
                try {
                    byte[] decodedBytes = binaryBase64 == null || binaryBase64.length() == 0
                            ? new byte[0]
                            : Base64.decode(binaryBase64, Base64.DEFAULT);
                    sendFrameBlocking(requestId, op, jsonUtf8, decodedBytes);
                } catch (Throwable ex) {
                    String error = "Failed to decode Base64 binary payload. "
                            + ex.getClass().getSimpleName() + ": " + ex.getMessage();
                    logError(error, ex);
                    sendFrameSendError(requestId, op, error);
                }
            }
        }, "CamDetectRfcommReqBase64");
        writeThread.start();
    }

    // Legacy JNI byte[] entry point. Kept for compatibility; Unity C# debug wrapper no longer calls this.
    public static void sendFrame(final String jsonUtf8, final byte[] binary) {
        logStatus("LEGACY sendFrame(String, byte[]) called: jsonChars=" + safeLength(jsonUtf8)
                + " binaryBytes=" + (binary == null ? 0 : binary.length)
                + " preview=" + shortJsonPreview(jsonUtf8));
        if (jsonUtf8 == null) {
            logError("Cannot send RFCOMM frame: JSON is null.", null);
            return;
        }

        Thread writeThread = new Thread(new Runnable() {
            @Override
            public void run() {
                sendFrameBlocking("", "", jsonUtf8, binary);
            }
        }, "CamDetectRfcommWriteLegacy");
        writeThread.start();
    }

    private static void connectBlocking(String macAddress, String uuidString) {
        logStatus("connectBlocking start: mac=" + macAddress + " uuid=" + uuidString);
        closeConnection(false, "replacing existing connection before connect");

        BluetoothAdapter adapter = BluetoothAdapter.getDefaultAdapter();
        if (adapter == null) {
            logError("This Android device does not report Bluetooth Classic support.", null);
            return;
        }

        UUID uuid;
        try {
            uuid = UUID.fromString(uuidString);
        } catch (IllegalArgumentException ex) {
            logError("Invalid RFCOMM UUID: " + uuidString, ex);
            return;
        }

        BluetoothSocket newSocket = null;
        try {
            if (!hasRequiredPermissions()) {
                logError("Missing Bluetooth permission.", null);
                return;
            }

            cancelDiscoveryIfPermitted(adapter);

            logStatus("Before getRemoteDevice mac=" + macAddress);
            BluetoothDevice device = adapter.getRemoteDevice(macAddress);
            logStatus("Remote device bondState=" + bondStateToString(device.getBondState()));

            logStatus("Before createRfcommSocketToServiceRecord uuid=" + uuidString);
            newSocket = device.createRfcommSocketToServiceRecord(uuid);

            logStatus("Before BluetoothSocket.connect mac=" + macAddress + " uuid=" + uuidString);
            newSocket.connect();
            logStatus("BluetoothSocket.connect returned.");

            InputStream newInputStream = newSocket.getInputStream();
            OutputStream newOutputStream = newSocket.getOutputStream();
            logStatus("RFCOMM streams opened. inputNull=" + (newInputStream == null)
                    + " outputNull=" + (newOutputStream == null));

            synchronized (socketLock) {
                socket = newSocket;
                inputStream = newInputStream;
                outputStream = newOutputStream;
                running = true;
            }

            String connectedMessage = "CONNECTED mac=" + macAddress + " uuid=" + uuidString;
            logStatus(connectedMessage);
            sendConnected(connectedMessage);
            startReadLoop();
        } catch (Throwable ex) {
            closeQuietly(newSocket);
            logError("RFCOMM connect failed.", ex);
            closeConnection(false, "connect failed");
        }
    }

    private static void startReadLoop() {
        Thread thread = new Thread(new Runnable() {
            @Override
            public void run() {
                readLoop();
            }
        }, "CamDetectRfcommRead");
        thread.start();
    }

    private static void cancelDiscoveryIfPermitted(BluetoothAdapter adapter) {
        if (adapter == null) {
            return;
        }

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S && !hasBluetoothScanPermission()) {
            logStatus("BLUETOOTH_SCAN permission is not granted; skipping discovery cancellation before RFCOMM connect.");
            return;
        }

        try {
            if (adapter.isDiscovering()) {
                logStatus("Bluetooth discovery active; cancelling before RFCOMM connect.");
                adapter.cancelDiscovery();
            }
        } catch (SecurityException ex) {
            logStatus("Could not inspect or cancel Bluetooth discovery; continuing RFCOMM connect. "
                    + ex.getClass().getSimpleName() + ": " + ex.getMessage());
        }
    }

    private static boolean hasBluetoothScanPermission() {
        Activity activity = UnityPlayer.currentActivity;
        if (activity == null) {
            logInfo("hasBluetoothScanPermission=false activity=null");
            return false;
        }

        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.S) {
            return true;
        }

        boolean granted = activity.checkSelfPermission(Manifest.permission.BLUETOOTH_SCAN)
                == PackageManager.PERMISSION_GRANTED;
        logInfo("hasBluetoothScanPermission=" + granted + " sdk=" + Build.VERSION.SDK_INT);
        return granted;
    }

    private static void readLoop() {
        logStatus("readLoop start.");
        byte[] header = new byte[HEADER_LENGTH];

        while (running) {
            try {
                InputStream in = inputStream;
                if (in == null) {
                    throw new EOFException("Input stream is closed.");
                }

                logStatus("readLoop waiting for response header...");
                readFully(in, header, 0, HEADER_LENGTH);
                long jsonLength = readUint32(header, 0);
                long binaryLength = readUint32(header, 4);
                logStatus("readLoop response header: jsonLength=" + jsonLength + " binaryLength=" + binaryLength);

                if (jsonLength > MAX_RESPONSE_JSON_BYTES) {
                    throw new IOException("Response JSON length out of range: jsonLength=" + jsonLength
                            + " maxResponseJsonBytes=" + MAX_RESPONSE_JSON_BYTES
                            + " op/id unavailable because response JSON was not read.");
                }

                if (binaryLength > MAX_BINARY_BYTES) {
                    throw new IOException("Response binary length out of range: " + binaryLength);
                }

                byte[] jsonBytes = new byte[(int) jsonLength];
                readFully(in, jsonBytes, 0, jsonBytes.length);

                if (binaryLength > 0) {
                    skipFully(in, binaryLength);
                    logStatus("Received response binary payload length " + binaryLength + " bytes; binary ignored in debug UI.");
                }

                String json = new String(jsonBytes, StandardCharsets.UTF_8);
                logStatus("readLoop response JSON preview=" + shortJsonPreview(json));
                sendMessage(json);
            } catch (EOFException ex) {
                if (running) {
                    logError("readLoop EOF: RFCOMM connection closed by remote peer.", ex);
                } else {
                    logInfo("readLoop EOF after local close: " + ex.getMessage());
                }
                break;
            } catch (Throwable ex) {
                if (running) {
                    logError("RFCOMM read error.", ex);
                } else {
                    logInfo("readLoop stopped after local close: " + ex.getMessage());
                }
                break;
            }
        }

        closeConnection(false, "read loop ended");
    }

    private static boolean sendFrameBlocking(String requestId, String op, String jsonUtf8, byte[] binary) {
        byte[] jsonBytes = jsonUtf8 == null ? new byte[0] : jsonUtf8.getBytes(StandardCharsets.UTF_8);
        byte[] binaryBytes = binary == null ? new byte[0] : binary;

        BluetoothSocket localSocket = socket;
        OutputStream out = outputStream;
        boolean socketConnected = false;
        try {
            socketConnected = localSocket != null && localSocket.isConnected();
        } catch (Throwable ex) {
            logInfo("socket.isConnected diagnostic failed: " + ex.getMessage());
        }

        logStatus("sendFrameBlocking start id=" + safeString(requestId)
                + " op=" + safeString(op)
                + " jsonBytes=" + jsonBytes.length
                + " binaryBytes=" + binaryBytes.length
                + " running=" + running
                + " socketNull=" + (localSocket == null)
                + " outNull=" + (out == null)
                + " socketIsConnected=" + socketConnected);

        if (jsonUtf8 == null) {
            logError("Cannot send RFCOMM frame: JSON is null.", null);
            sendFrameSendError(requestId, op, "JSON is null.");
            return false;
        }

        if (jsonBytes.length > MAX_REQUEST_JSON_BYTES) {
            logError("Request JSON is too large: " + jsonBytes.length + " bytes.", null);
            sendFrameSendError(requestId, op, "Request JSON is too large: " + jsonBytes.length
                    + " bytes; maxRequestJsonBytes=" + MAX_REQUEST_JSON_BYTES + ".");
            return false;
        }

        if (binaryBytes.length > MAX_BINARY_BYTES) {
            logError("Request binary payload is too large: " + binaryBytes.length + " bytes.", null);
            sendFrameSendError(requestId, op, "Request binary payload is too large: " + binaryBytes.length + " bytes.");
            return false;
        }

        synchronized (writeLock) {
            try {
                out = outputStream;
                localSocket = socket;
                if (!running || out == null || localSocket == null) {
                    String error = "Cannot send RFCOMM frame: running=" + running
                            + " socketNull=" + (localSocket == null)
                            + " outNull=" + (out == null);
                    logError(error, null);
                    sendFrameSendError(requestId, op, error);
                    return false;
                }

                byte[] header = new byte[HEADER_LENGTH];
                writeUint32(header, 0, jsonBytes.length);
                writeUint32(header, 4, binaryBytes.length);
                logStatus("sendFrameBlocking header: jsonLength=" + jsonBytes.length
                        + " binaryLength=" + binaryBytes.length
                        + " jsonPreview=" + shortJsonPreview(jsonUtf8));

                logStatus("sendFrameBlocking header write started id=" + safeString(requestId)
                        + " op=" + safeString(op));
                out.write(header);
                logStatus("sendFrameBlocking header write completed id=" + safeString(requestId)
                        + " op=" + safeString(op));
                logStatus("sendFrameBlocking JSON write started id=" + safeString(requestId)
                        + " op=" + safeString(op)
                        + " jsonBytes=" + jsonBytes.length);
                out.write(jsonBytes);
                logStatus("sendFrameBlocking JSON write completed id=" + safeString(requestId)
                        + " op=" + safeString(op));
                if (binaryBytes.length > 0) {
                    logStatus("sendFrameBlocking binary write started id=" + safeString(requestId)
                            + " op=" + safeString(op)
                            + " binaryBytes=" + binaryBytes.length);
                    out.write(binaryBytes);
                    logStatus("sendFrameBlocking binary write completed id=" + safeString(requestId)
                            + " op=" + safeString(op));
                }
                out.flush();
                logStatus("sendFrameBlocking flush completed id=" + safeString(requestId)
                        + " op=" + safeString(op)
                        + " jsonBytes=" + jsonBytes.length
                        + " binaryBytes=" + binaryBytes.length);
                sendFrameSent(requestId, op, jsonBytes.length, binaryBytes.length);
                return true;
            } catch (Throwable ex) {
                String error = "RFCOMM send failed. " + ex.getClass().getSimpleName() + ": " + ex.getMessage();
                logError("RFCOMM send failed.", ex);
                sendFrameSendError(requestId, op, error);
                closeConnection(false, "send failed");
                return false;
            }
        }
    }

    private static void closeConnection(boolean manual, String reason) {
        BluetoothSocket oldSocket;
        InputStream oldInputStream;
        OutputStream oldOutputStream;
        boolean wasRunning;
        synchronized (socketLock) {
            wasRunning = running || socket != null || inputStream != null || outputStream != null;
            logStatus("closeConnection manual=" + manual + " reason=" + reason + " wasRunning=" + wasRunning);
            running = false;
            oldInputStream = inputStream;
            oldOutputStream = outputStream;
            oldSocket = socket;
            inputStream = null;
            outputStream = null;
            socket = null;
        }

        closeQuietly(oldInputStream);
        closeQuietly(oldOutputStream);
        closeQuietly(oldSocket);

        if (wasRunning || manual) {
            String message = "DISCONNECTED manual=" + manual + " reason=" + reason;
            logStatus(message);
            sendDisconnected(message);
        }
    }

    private static void readFully(InputStream in, byte[] buffer, int offset, int count) throws IOException {
        int total = 0;
        while (total < count) {
            int read = in.read(buffer, offset + total, count - total);
            if (read < 0) {
                throw new EOFException("Stream ended while reading frame.");
            }
            total += read;
        }
    }

    private static void skipFully(InputStream in, long count) throws IOException {
        byte[] scratch = new byte[8192];
        long remaining = count;
        while (remaining > 0) {
            int chunk = (int) Math.min(scratch.length, remaining);
            int read = in.read(scratch, 0, chunk);
            if (read < 0) {
                throw new EOFException("Stream ended while reading binary payload.");
            }
            remaining -= read;
        }
    }

    private static long readUint32(byte[] buffer, int offset) {
        return ((long) (buffer[offset] & 0xFF) << 24)
                | ((long) (buffer[offset + 1] & 0xFF) << 16)
                | ((long) (buffer[offset + 2] & 0xFF) << 8)
                | ((long) (buffer[offset + 3] & 0xFF));
    }

    private static void writeUint32(byte[] buffer, int offset, int value) {
        buffer[offset] = (byte) ((value >>> 24) & 0xFF);
        buffer[offset + 1] = (byte) ((value >>> 16) & 0xFF);
        buffer[offset + 2] = (byte) ((value >>> 8) & 0xFF);
        buffer[offset + 3] = (byte) (value & 0xFF);
    }

    private static void closeQuietly(Object closeable) {
        if (closeable == null) {
            return;
        }

        try {
            if (closeable instanceof InputStream) {
                ((InputStream) closeable).close();
            } else if (closeable instanceof OutputStream) {
                ((OutputStream) closeable).close();
            } else if (closeable instanceof BluetoothSocket) {
                ((BluetoothSocket) closeable).close();
            }
        } catch (Throwable ex) {
            logInfo("closeQuietly ignored exception: " + ex.getMessage());
        }
    }

    private static void logInfo(String message) {
        Log.i(TAG, sanitizeDiagnostic(message));
    }

    private static String sanitizeDiagnostic(String message) {
        if (message == null) {
            return "";
        }
        return message
                .replaceAll("(?i)(?:[0-9a-f]{2}:){4}([0-9a-f]{2}:[0-9a-f]{2})(?![0-9a-f])", "**:**:**:**:$1")
                .replaceAll("(?i)(?:[0-9a-f]{2}_){4}([0-9a-f]{2}_[0-9a-f]{2})(?![0-9a-f])", "**_**_**_**_$1");
    }

    private static void logStatus(String message) {
        logInfo(message);
        sendStatus(message);
    }

    private static void logError(String message, Throwable throwable) {
        String detail = message == null ? "Unknown RFCOMM error." : message;
        if (throwable != null) {
            detail += " " + throwable.getClass().getSimpleName() + ": " + throwable.getMessage();
        }
        // Do not pass Throwable to Android logging: nested messages/causes may contain device paths.
        Log.e(TAG, sanitizeDiagnostic(detail));
        sendError(detail);
    }

    private static String shortJsonPreview(String json) {
        // Correlation and frame sizes are logged separately; payload previews can expose tokens or UIDs.
        return json == null ? "null" : "<payload omitted>";
    }

    private static int safeLength(String value) {
        return value == null ? 0 : value.length();
    }

    private static String safeString(String value) {
        return value == null ? "" : value;
    }

    private static String bondStateToString(int bondState) {
        if (bondState == BluetoothDevice.BOND_BONDED) {
            return "BOND_BONDED";
        }

        if (bondState == BluetoothDevice.BOND_BONDING) {
            return "BOND_BONDING";
        }

        if (bondState == BluetoothDevice.BOND_NONE) {
            return "BOND_NONE";
        }

        return "UNKNOWN(" + bondState + ")";
    }

    private static void sendStatus(String message) {
        sendUnity("OnBtStatus", message);
    }

    private static void sendError(String message) {
        sendUnity("OnBtError", message);
    }

    private static void sendMessage(String message) {
        sendUnity("OnBtMessage", message);
    }

    private static void sendConnected(String message) {
        sendUnity("OnBtConnected", message);
    }

    private static void sendDisconnected(String message) {
        sendUnity("OnBtDisconnected", message);
    }

    private static void sendFrameSent(String requestId, String op, int jsonBytes, int binaryBytes) {
        if ((requestId == null || requestId.length() == 0) && (op == null || op.length() == 0)) {
            return;
        }

        sendUnity("OnBtFrameSent", "id=" + safeString(requestId)
                + " op=" + safeString(op)
                + " jsonBytes=" + jsonBytes
                + " binaryBytes=" + binaryBytes);
    }

    private static void sendFrameSendError(String requestId, String op, String error) {
        sendUnity("OnBtFrameSendError", "id=" + safeString(requestId)
                + " op=" + safeString(op)
                + " error=" + safeString(error));
    }

    private static void sendUnity(String methodName, String message) {
        String target = unityGameObjectName;
        if (target == null || target.isEmpty()) {
            logInfo("UnitySendMessage skipped. target empty method=" + methodName + " messageChars=" + safeLength(message));
            return;
        }

        logInfo("UnitySendMessage target=" + target
                + " method=" + methodName
                + " messageChars=" + safeLength(message));
        // Protocol responses must remain byte-for-byte intact for existing correlation/parsing.
        String deliveredMessage = "OnBtMessage".equals(methodName)
                ? safeString(message) : sanitizeDiagnostic(message);
        UnityPlayer.UnitySendMessage(target, methodName, deliveredMessage);
    }
}
