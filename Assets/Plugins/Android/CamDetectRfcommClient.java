package com.wispr.camdetect.bluetooth;

import android.Manifest;
import android.app.Activity;
import android.bluetooth.BluetoothAdapter;
import android.bluetooth.BluetoothDevice;
import android.bluetooth.BluetoothSocket;
import android.content.pm.PackageManager;
import android.os.Build;

import com.unity3d.player.UnityPlayer;

import java.io.EOFException;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.nio.charset.StandardCharsets;
import java.util.UUID;

public final class CamDetectRfcommClient {
    private static final int REQUEST_BT_PERMISSIONS = 8421;
    private static final int HEADER_LENGTH = 8;
    private static final int MAX_JSON_BYTES = 64 * 1024;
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
        sendStatus("RFCOMM client initialized.");
    }

    public static boolean hasBluetoothSupport() {
        return BluetoothAdapter.getDefaultAdapter() != null;
    }

    public static boolean hasRequiredPermissions() {
        Activity activity = UnityPlayer.currentActivity;
        if (activity == null) {
            return false;
        }

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            return activity.checkSelfPermission(Manifest.permission.BLUETOOTH_CONNECT)
                    == PackageManager.PERMISSION_GRANTED;
        }

        return true;
    }

    public static void requestRequiredPermissions() {
        final Activity activity = UnityPlayer.currentActivity;
        if (activity == null) {
            sendError("Cannot request Bluetooth permission: Unity activity is null.");
            return;
        }

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S && !hasRequiredPermissions()) {
            activity.runOnUiThread(new Runnable() {
                @Override
                public void run() {
                    activity.requestPermissions(
                            new String[] { Manifest.permission.BLUETOOTH_CONNECT },
                            REQUEST_BT_PERMISSIONS);
                }
            });
        } else {
            sendStatus("Bluetooth runtime permission is already granted or not required on this Android version.");
        }
    }

    public static void connect(final String macAddress, final String uuidString) {
        if (macAddress == null || macAddress.trim().isEmpty()) {
            sendError("Bluetooth MAC address is empty.");
            return;
        }

        if (uuidString == null || uuidString.trim().isEmpty()) {
            sendError("RFCOMM service UUID is empty.");
            return;
        }

        if (!hasRequiredPermissions()) {
            sendError("Missing Bluetooth permission. Press Request Permissions first.");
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
        sendStatus("Disconnect requested.");
        closeConnection(true);
    }

    public static boolean isConnected() {
        try {
            BluetoothSocket localSocket = socket;
            return localSocket != null && localSocket.isConnected();
        } catch (SecurityException ex) {
            return false;
        }
    }

    public static void sendFrame(final String jsonUtf8, final byte[] binary) {
        if (jsonUtf8 == null) {
            sendError("Cannot send RFCOMM frame: JSON is null.");
            return;
        }

        Thread writeThread = new Thread(new Runnable() {
            @Override
            public void run() {
                sendFrameBlocking(jsonUtf8, binary);
            }
        }, "CamDetectRfcommWrite");
        writeThread.start();
    }

    private static void connectBlocking(String macAddress, String uuidString) {
        closeConnection(false);

        BluetoothAdapter adapter = BluetoothAdapter.getDefaultAdapter();
        if (adapter == null) {
            sendError("This Android device does not report Bluetooth Classic support.");
            return;
        }

        UUID uuid;
        try {
            uuid = UUID.fromString(uuidString);
        } catch (IllegalArgumentException ex) {
            sendError("Invalid RFCOMM UUID: " + uuidString);
            return;
        }

        BluetoothSocket newSocket = null;
        try {
            if (!hasRequiredPermissions()) {
                sendError("Missing Bluetooth permission.");
                return;
            }

            try {
                if (adapter.isDiscovering()) {
                    adapter.cancelDiscovery();
                }
            } catch (SecurityException ex) {
                sendStatus("Could not cancel Bluetooth discovery: " + ex.getMessage());
            }

            sendStatus("Connecting to " + macAddress + "...");
            BluetoothDevice device = adapter.getRemoteDevice(macAddress);
            newSocket = device.createRfcommSocketToServiceRecord(uuid);
            newSocket.connect();

            synchronized (socketLock) {
                socket = newSocket;
                inputStream = newSocket.getInputStream();
                outputStream = newSocket.getOutputStream();
                running = true;
            }

            sendStatus("Connected to " + macAddress + ".");
            startReadLoop();
        } catch (Exception ex) {
            closeQuietly(newSocket);
            sendError("RFCOMM connect failed: " + ex.getMessage());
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

    private static void readLoop() {
        byte[] header = new byte[HEADER_LENGTH];

        while (running) {
            try {
                InputStream in = inputStream;
                if (in == null) {
                    throw new EOFException("Input stream is closed.");
                }

                readFully(in, header, 0, HEADER_LENGTH);
                long jsonLength = readUint32(header, 0);
                long binaryLength = readUint32(header, 4);

                if (jsonLength > MAX_JSON_BYTES) {
                    throw new IOException("Response JSON length out of range: " + jsonLength);
                }

                if (binaryLength > MAX_BINARY_BYTES) {
                    throw new IOException("Response binary length out of range: " + binaryLength);
                }

                byte[] jsonBytes = new byte[(int) jsonLength];
                readFully(in, jsonBytes, 0, jsonBytes.length);

                if (binaryLength > 0) {
                    skipFully(in, binaryLength);
                    sendStatus("Received response frame with binary payload length " + binaryLength + " bytes; binary ignored in debug UI.");
                }

                String json = new String(jsonBytes, StandardCharsets.UTF_8);
                sendMessage(json);
            } catch (EOFException ex) {
                if (running) {
                    sendStatus("RFCOMM connection closed by remote peer.");
                }
                break;
            } catch (Exception ex) {
                if (running) {
                    sendError("RFCOMM read error: " + ex.getMessage());
                }
                break;
            }
        }

        closeConnection(false);
    }

    private static void sendFrameBlocking(String jsonUtf8, byte[] binary) {
        byte[] jsonBytes = jsonUtf8.getBytes(StandardCharsets.UTF_8);
        byte[] binaryBytes = binary == null ? new byte[0] : binary;

        if (jsonBytes.length > MAX_JSON_BYTES) {
            sendError("Request JSON is too large: " + jsonBytes.length + " bytes.");
            return;
        }

        if (binaryBytes.length > MAX_BINARY_BYTES) {
            sendError("Request binary payload is too large: " + binaryBytes.length + " bytes.");
            return;
        }

        synchronized (writeLock) {
            try {
                OutputStream out = outputStream;
                BluetoothSocket localSocket = socket;
                if (out == null || localSocket == null || !localSocket.isConnected()) {
                    sendError("Cannot send RFCOMM frame: not connected.");
                    return;
                }

                byte[] header = new byte[HEADER_LENGTH];
                writeUint32(header, 0, jsonBytes.length);
                writeUint32(header, 4, binaryBytes.length);

                out.write(header);
                out.write(jsonBytes);
                if (binaryBytes.length > 0) {
                    out.write(binaryBytes);
                }
                out.flush();
                sendStatus("Sent RFCOMM frame: json=" + jsonBytes.length + " bytes, binary=" + binaryBytes.length + " bytes.");
            } catch (Exception ex) {
                sendError("RFCOMM send failed: " + ex.getMessage());
                closeConnection(false);
            }
        }
    }

    private static void closeConnection(boolean announce) {
        synchronized (socketLock) {
            running = false;
            closeQuietly(inputStream);
            closeQuietly(outputStream);
            closeQuietly(socket);
            inputStream = null;
            outputStream = null;
            socket = null;
        }

        if (announce) {
            sendStatus("Disconnected.");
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
        } catch (Exception ignored) {
        }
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

    private static void sendUnity(String methodName, String message) {
        String target = unityGameObjectName;
        if (target == null || target.isEmpty()) {
            return;
        }

        UnityPlayer.UnitySendMessage(target, methodName, message == null ? "" : message);
    }
}
