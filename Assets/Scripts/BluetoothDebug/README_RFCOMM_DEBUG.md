# Bluetooth Classic RFCOMM Debug Scene

This debug path is isolated from the existing HTTP/localServer flow. It uses Bluetooth Classic RFCOMM with a binary-safe length-prefixed frame protocol.

Real detection sessions can produce large `session.results` responses. The Android RFCOMM plugin keeps outgoing request JSON capped at 64 KB, but accepts incoming response JSON up to 4 MB. The debug UI displays a compact `session.results` summary instead of appending the full JSON to on-screen text.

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
7. Confirm the app log shows `sendFrameJsonOnly` and `sendFrameBlocking flush completed`.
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
Request queued op=ping id=...
Request handed to Java writer op=ping id=...
FRAME SENT CALLBACK: id=... op=ping ...
```

## Detection Smoke Test Over Bluetooth

Run the Raspberry Pi gateway with the real RFCOMM smoke-test operations:

```bash
python3 -m app.rfcomm_gateway --log-level DEBUG --token dev123 --auto-agent --allowed-device <PHONE_MAC>
```

For a minimal token-protected test:

```bash
python3 -m app.rfcomm_gateway --log-level DEBUG --token dev123
```

For the current lab setup with the Pixel phone:

```bash
python3 -m app.rfcomm_gateway --log-level DEBUG --token dev123 --auto-agent --allowed-device 58:CB:52:8F:9A:92
```

Do not pass `--fd-mode`; that flag is obsolete documentation and is not implemented by the current Raspberry Pi gateway. After the Android app connects, the Raspberry Pi should log `Waiting for RFCOMM frame header...` and stay connected. If it immediately logs `stream closed with 8 bytes remaining`, the RFCOMM connection died before Unity wrote a request frame.

Unity Android flow:

1. Build and run the Android app with `BluetoothRfcommDebug`.
2. Grant Bluetooth permission.
3. Enter the Raspberry Pi Bluetooth MAC, or assign a `CamDetectBluetoothConfig` asset with `DefaultRpiBluetoothMac`.
4. Enter UUID `8f2f6a20-4b7a-4f7a-9f5b-2f8f3d9f4c21`.
5. Enter `dev123` in the token field if the Raspberry Pi uses `--token dev123`.
6. Press `Connect`.
7. Press `Server Info` or `Ping`.
8. Press `Create Session`.
9. Press `Start Sniffer`.
10. Press `Run Scheduled Smoke Test`.
11. Verify uploads create pair files on the Raspberry Pi.
12. Press `Analyze Session`.
13. Press `Get Results`.
14. Press `Stop Sniffer`.

Expected Raspberry Pi log for Create Session:

```text
RFCOMM request id=<id> op=session.create ...
RFCOMM response id=<id> op=session.create status=200
```

Token behavior:

- `Server Info` may work without a token.
- `Health` may work without a token.
- `Ping`, `Echo`, `Binary SHA256 Test`, `session.create`, sniffer commands, uploads, analyze, results, and debug files should include the token when the Raspberry Pi gateway was started with `--token dev123`.
- If the token field says `dev123`, Unity sends top-level JSON like `"token":"dev123"`. The app log reports token presence and length, but does not print the token value.

Expected failed token log:

```text
RFCOMM request id=<id> op=session.create ...
RFCOMM response id=<id> op=session.create status=401
```

If Unity shows `AUTH ERROR 401`, enter `dev123` in the token field or restart the Raspberry Pi gateway without `--token` for lab testing.

Android Logcat:

```bash
adb logcat -s CamDetectRfcomm Unity
```

Unity request lifecycle:

- `Request queued ...` means Unity created a correlated RFCOMM request.
- `FRAME SENT CALLBACK: id=<id> op=<op> ...` means Android flushed the frame to the Bluetooth `OutputStream`.
- `RESPONSE: ...` means Android read a length-prefixed response frame and delivered it to Unity.

The smoke-test uploads are cumulative. With schedule `60,120,180` and sample rate `1.0`, the first upload sends 60 float32 samples, the second sends 120 samples including the earlier action windows, and the third sends 180 samples.

Expected Raspberry Pi session files:

```text
data/sessions/<session_id>/meta.json
data/sessions/<session_id>/results.json
data/sessions/<session_id>/signals/pair_0001_action.bin
data/sessions/<session_id>/signals/pair_0001_network.bin
data/sessions/<session_id>/signals/pair_0001_network_snapshot.pcapng
data/sessions/<session_id>/signals/pair_0002_action.bin
data/sessions/<session_id>/signals/pair_0002_network.bin
data/sessions/<session_id>/signals/pair_0002_network_snapshot.pcapng
```

Expected logs:

- `sniffer.start` response includes `sniffer_t0_unix_ms`.
- `session.upload_action` response includes `pair_id`.
- Pair ids increment across uploads.
- `meta.json` `upload_pairs` length equals the number of uploads.

Create Session troubleshooting:

- If Create Session times out and the Raspberry Pi has no `op=session.create` log, Unity did not send it over RFCOMM. Check the app log for the timeout request id.
- If there is no `FRAME SENT CALLBACK` for the timed-out id, Android never confirmed the write.
- If there is a `FRAME SENT CALLBACK` but the Raspberry Pi has no `RFCOMM request id=<id>` log, the issue is between Android `OutputStream` and the Raspberry Pi read loop.
- If the Raspberry Pi has request and response logs but Unity has no response, inspect Java `readLoop` logs in Logcat.
- If the Raspberry Pi shows `session.create status=401`, the token is missing or wrong.
- If the Raspberry Pi shows unsupported `op=session.create`, the wrong or old Raspberry Pi gateway is running.
- If Unity uses `UnityWebRequest`, it is still the HTTP path and will timeout without LAN. The Bluetooth debug scene should use `BluetoothRfcommClient.SendRequest`.

To make a per-device black-box config:

1. In Unity Project view, create `CamDetect > Bluetooth Config`.
2. Set `DefaultRpiBluetoothMac`.
3. Optionally set `DefaultToken` and `AutoConnectOnStart`.
4. Assign the asset to the `BluetoothRfcommDebugController` in the generated scene.
