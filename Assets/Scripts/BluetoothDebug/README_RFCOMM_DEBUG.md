# Bluetooth Classic RFCOMM Debug Scene

This debug path is isolated from the existing HTTP/localServer flow. It uses Bluetooth Classic RFCOMM with a binary-safe length-prefixed frame protocol.

## Pair the Android Phone First

Pair the Android phone with the Raspberry Pi in Android Bluetooth settings before opening the Unity debug scene. This first version connects by manual MAC address and does not scan.

Find the Raspberry Pi Bluetooth MAC address:

```bash
bluetoothctl show
```

Service UUID:

```text
8f2f6a20-4b7a-4f7a-9f5b-2f8f3d9f4c21
```

Start the Raspberry Pi gateway:

```bash
python3 -m app.rfcomm_debug_gateway --log-level DEBUG
```

## Unity Steps

1. In Unity, run `Tools > CamDetect > Create Bluetooth RFCOMM Debug Scene`.
2. Save the scene as `Assets/Scenes/BluetoothRfcommDebug.unity` if desired.
3. Build and run on an Android phone.
4. Press `Request Permissions`.
5. Enter the paired Raspberry Pi Bluetooth MAC address.
6. Press `Connect`.
7. Test `Server Info`, `Ping`, `Echo`, and `Binary SHA256 Test`.
8. Press `Disconnect` when done.

## Troubleshooting

- `Permission denied`: press `Request Permissions`; Android 12+ requires `BLUETOOTH_CONNECT`.
- `Not connected`: pair the phone with the Raspberry Pi first.
- `Connect failed`: check MAC address, UUID, and that the gateway is running.
- `Service discovery failed`: the Raspberry Pi service may not be advertising the UUID or its channel is already in use.
- `Connection blocks or fails`: Android may be waiting on a pairing dialog.
- No location permission is requested because this debug scene does not scan.

## Debugging Checklist

1. Start the Raspberry Pi gateway with DEBUG logs:

   ```bash
   python3 -m app.rfcomm_debug_gateway --log-level DEBUG
   ```

2. Pair and authorize the service in `bluetoothctl`.
3. Press `Connect` in the Android app.
4. Confirm the app log shows `CONNECTED CALLBACK`.
5. Confirm the Raspberry Pi gateway logs a new connection.
6. Press `Server Info`.
7. Confirm the app log shows `sendFrameJsonOnly` and `sendFrameBlocking complete`.
8. Confirm the Raspberry Pi logs received `op=server_info`.
9. Press `Ping`.
10. Confirm the Raspberry Pi logs received `op=ping`.
11. Watch Android Logcat while testing:

   ```bash
   adb logcat -s CamDetectRfcomm Unity
   ```

Expected app log after `Connect` includes:

```text
CONNECTED CALLBACK: CONNECTED mac=<MAC> uuid=8f2f6a20-4b7a-4f7a-9f5b-2f8f3d9f4c21
```

Expected app log after `Ping` includes:

```text
Button: Ping; state=...
Request op=ping id=...
SendFrame invoked for op=ping
```
