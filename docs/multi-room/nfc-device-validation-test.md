# Android preflight and two-tag NFC device validation

This increment validates physical NFC registration and local action timing. It does
not create a backend session, start or stop capture, upload signals, or run analysis.
Fake-input tests do not establish that Android NFC or a Raspberry Pi preflight works.

## Prepare Unity and Android

1. Use Unity 2022.3.37f1 and branch `Android+RPi&localServer`.
2. Open `Assets/Scenes/MultiRoomStudy.unity`. Do not rebuild the accepted prototype.
3. Select the object with `MultiRoomStudyCoordinator`. Set Runtime Mode to
   **Production**, leave Lock Runtime Mode To Mock unchecked, select Production
   Stage **NfcDeviceValidation**, and use Device Test Repetitions **1** (range 1–4).
   The scene's checked-in default remains Mock until explicitly selected.
4. Confirm Production Connection Service and Production NFC Service are assigned.
   `ProductionServices/NfcBridgeReceiver` contains the only `NfcBridge` and the only
   `MultiRoomNfcServiceProvider`. ProductionServices starts inactive; the coordinator
   activates it for Production. Do not add a second bridge.
5. Development diagnostics are collapsed by default. A Development Build exposes
   the small top-left “Development: NFC validation · diagnostics” button. Tap to
   show/hide the panel. The explicit Enable Development Diagnostics Inspector flag
   also permits this control. Leave it off for ordinary participant builds.
6. Record the current Build Settings (table below). Temporarily enable
   MultiRoomStudy and move it to enabled build index 0. Disable other scenes for
   this test APK. Do not change the one-room scene, manifests, Gradle or permissions.
7. Select Android, enable **Development Build**, and Build an APK. Install with
   `adb install -r <development-apk-path>`. Enable phone NFC, pair the phone with
   the Pi, and configure the existing Bluetooth endpoint using the existing setup.
8. Save logcat externally to the app with `adb logcat -c`, then
   `adb logcat -v threadtime Unity:I AndroidRuntime:E '*:S' > nfc-device-logcat.txt`.
   Keep logs private; existing transport settings may contain device identifiers.
9. After testing restore the Build Settings order/flags below and restore the study
   scene's Runtime Mode to Mock. Do not make MultiRoomStudy the default release scene.

An explicit build shortcut is also available under **Tools → CamDetect → Build
NFC Device Validation APK**. It builds only MultiRoomStudy, selects Production,
NfcDeviceValidation and one repetition in the build's scene copy, and writes
`Temp/NfcDeviceValidation.apk`. It leaves the saved source scene and Build Settings
list unchanged. The steps above document the equivalent manual setup.

Existing Build Settings, in serialized order:

| Position | Scene | Enabled | Enabled build index |
|---|---|---|---|
| 0 | MultiRoomPrototype | yes | 0 |
| 1 | NfcTagTest | no | — |
| 2 | RpiIntegration | yes | 1 |
| 3 | BluetoothRfcommDebug | no | — |
| 4 | MultiRoomStudy | no | — |

## Prepare the Raspberry Pi

Use the existing `detection-server` checkout on `sniffing-on-rpi-ble`; this task
does not modify it. In its normal Python environment, from the repository root:

```sh
python3 -m app.rfcomm_gateway --log-level DEBUG --auto-agent --allowed-device '<paired-phone-address>' --fd-mode file
```

Use the existing token configuration if enabled, matching the phone. Do not copy
tokens or real device addresses into this document. The gateway must advertise
Bluetooth **Classic RFCOMM** UUID `8f2f6a20-4b7a-4f7a-9f5b-2f8f3d9f4c21`.
This is not BLE/GATT. Keep the gateway log visible.

Before the test, ensure capture is stopped using the existing operational setup.
The phone's preflight checks `server_info` and `sniffer.status`; it must report
capture stopped. The NFC test will not stop an existing capture for you. Wi-Fi
sniffer attachment remains “not exposed”, not a hardware-readiness claim.

Record `find data/sessions -mindepth 1 -maxdepth 1 -type d | sort` before and after
the test (if the directory does not yet exist, record that fact). There must be no
new session directory. Review gateway operation logs: only the existing read-only
preflight activity is permitted. No `session.create`, `sniffer.start`,
`sniffer.stop`, `session.upload_action`, `session.analyze`, `session.results`,
`session.debug_files`, or `analysis.warmup` may appear from this workflow.

## Two-tag acceptance run

Use two different physical NFC tags. Remove the phone from a tag between scans;
wait at least 0.75 seconds before tapping the same tag again.

1. Begin setup, choose NFC Tag, and run connection preflight. Continue must remain
   disabled on failure. AR and QR are unavailable in this stage.
2. Configure two regular target-capable spaces. Names are editable; identities
   are `space_01` and `space_02`.
3. On space 1, press **Register NFC tag**, then physically scan tag A. Entering the
   screen alone must not arm registration. Expect **Space registered**, then an
   enabled **Save & next**.
4. On space 2, press Register NFC tag and scan A first. Expect a duplicate-tag
   message and disabled Save & next. Scan tag B, then save.
5. To exercise replacement, press **Register again** twice (confirmation, then arm).
   Back cancels and preserves the old mapping. Invalid/duplicate scans preserve
   the old mapping. Successful replacement removes the old reverse lookup atomically.
6. Review spaces/connections, select both as ROIs, build groups, and continue to
   **Ready for NFC device validation**. Press **Start NFC device test**.
7. Baseline is local idle. Continue to the prompt. The header says **NFC DEVICE
   TEST**. There is no simulated tag button or NFC finish button.
8. Scan the prompted tag before entry, perform the action, leave, and scan the
   same tag again. Repeat for the second space.

| Observation | Expected vector |
|---|---|
| Idle/baseline/transit | `[0,0]` |
| First accepted tag A scan | `[1,0]` |
| Second accepted tag A scan | `[0,0]` |
| First accepted tag B scan | `[0,1]` |
| Second accepted tag B scan | `[0,0]` |
| Wrong/unknown tag | unchanged |
| Mistake, disconnect, pause, cancel, stop | `[0,0]` |

The completion page must say **NFC device validation completed** and explicitly
state no server session, capture, upload, analysis or detection result occurred.
Capture screenshots of registration, duplicate rejection, readiness, each vector,
recovery and completion. The diagnostic panel exposes stable channel IDs, current
vector, sample count, expected/active IDs, NFC status, registration count, last
event, masked tag fingerprint and retry count. Full tag UIDs are never UI labels.

## Recovery checks

- Scan B while waiting for A: expected/detected space names appear, counters and
  vector remain unchanged. Use **Try the expected tag again**.
- Scan an unregistered third tag if available: expect **This tag is not registered
  to any configured space**, with Retry and no invented detected space.
- During an active action, Report Mistake resets to zero and requires a fresh
  entry tap. It does not count a completed action.
- Lose Bluetooth while waiting and while active. Vector must become zero, mappings
  stay registered, and completion counters must not advance. Reconnect, repeat
  preflight, then Continue; the affected action starts again from entry.
- Background the app while armed/active. Resume, repeat preflight and explicitly
  retry. It must never resume halfway through an action.
- Back away from armed registration, then open another space. An old scan must
  not register that space. Reload the scene and confirm one receiver/listener.
- Stop the device test from a live or recovery screen. Vector must be zero.

## Local data and timing contract

Mappings are bidirectional, keyed by stable space ID, and held only in memory.
Rename, reorder and group rebuilding preserve them; removal drops the mapping;
AddArea preserves existing mappings. Confirmed ConfigureSpaces reset clears all
dependent mappings, including IDs reused by the new list. No PlayerPrefs keys are used.

Normalization mirrors one-room `TryNormalizeUid`: strip colons, hyphens and
`char.IsWhiteSpace`, reject non-hex characters, uppercase, and require a positive
even number of hex digits. NfcBridge/NfcTagInfo themselves pass through `uidHex`.
The normalizer rejects odd strings that one-room `NormalizeUid` alone returns;
this matches the one-room input acceptance method `TryNormalizeUid`.

Debounce uses monotonic arrival time and the one-room 0.75-second interval.
Unlike the one-room reset, multi-room retains debounce history across attempts
to reject stale duplicate entry scans. Native timestamps identify repeated
deliveries and reject captures predating the current operation; they do not drive
debounce. Operation generations invalidate fake/queued callbacks after cancellation.

At test start, target-only channels freeze in ordinal stable-ID order. The action
schedule orders by group then stable ID. Names and visual row order cannot change
the map. At most one channel is active. One-Hz samples own immutable vector copies;
long frames record actual observation time and skip missed ticks instead of
inventing historical samples. Exact start/finish events retain edge timing separately.
Samples, mappings and structured events are memory-only and vanish on app restart.

| Registration state/input | Result |
|---|---|
| Idle + explicit Register | RegistrationArmed |
| Armed + valid unassigned tag | Registered |
| Armed + invalid/duplicate tag | remain armed; preserve old mapping |
| Registered + Register again | confirmation; old mapping retained |
| Confirmed replacement + valid tag | atomically replace |
| Back/space change/pause/loss | cancel arm; retain completed mappings |

| Action state/input | Result |
|---|---|
| Waiting for entry + expected tag | active; one target channel 1 |
| Active + expected tag after debounce | finished; zero; coordinator advances once |
| Open window + wrong/unknown tag | recovery; no vector/counter change |
| Duplicate delivery | ignored; diagnostic event |
| Outside window/stale generation | ignored; diagnostic event |
| Mistake | zero; reopen entry; no completed-action increment |
| Pause/loss | zero; close; require preflight and fresh entry |
| Stop/disable/destroy | zero; close; unsubscribe |
