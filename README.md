# CamDetectMobile

## Overview

CamDetectMobile is a Unity 2022 Android app for camera/device detection experiments. In the one-room `RpiIntegration` workflow, the app records an action signal using either AR+Button room-presence tracking or a registered NFC entrance tag, controls packet capture on a Raspberry Pi over Bluetooth Classic RFCOMM, uploads `action.bin`, and polls server-side analysis results. The older HTTP/LAN server client is retained as a legacy fallback.

The current architecture is server-owned capture: the Unity Android app does not collect packet rows directly from a phone-attached sniffer. The RPi/local server owns packet capture and rowData collection, then pairs that capture with the action signal uploaded by Unity.

Verified project facts:

- Unity editor version: `2022.3.37f1`, from `ProjectSettings/ProjectVersion.txt`.
- Android product name: `camdetectRpi`, from `ProjectSettings/ProjectSettings.asset`.
- Android application identifier: `com.Rf.camdetectRpi`.
- Android minimum SDK: `26`.
- Android target SDK: `34`.
- Android scripting backend: IL2CPP (`scriptingBackend.Android: 1`).
- Android target architectures: `AndroidTargetArchitectures: 3`, which corresponds to ARMv7 + ARM64 in Unity's Android bitmask.
- Default build entry scene: `Assets/Scenes/MultiRoomPrototype.unity` (UI-only, mock-backed).
- Frozen one-room workflow scene retained in Build Settings: `Assets/Scenes/RpiIntegration.unity`.
- Production-integration study scene: `Assets/Scenes/MultiRoomStudy.unity` (appended disabled; not build index 0).

## Multi-Room Version A UI Prototype

`Assets/Scenes/MultiRoomPrototype.unity` is a separate portrait prototype for the multi-room study. It follows the checked-in Version A visual reference and covers disclosure, AR/QR/NFC method selection, mock detector readiness, participant-defined space count, method-specific space registration and roles, space review, connection relationships, dynamic ROI/Safe Zone selection, automatic target grouping, session readiness, baseline/action states, wrong-tag recovery, transit-only disambiguation, and a bounded completion summary.

The prototype uses `Assets/Scripts/MultiRoomPrototype/` and a dedicated assembly. Its adapters are intentionally inert: they do not call `TimerManager`, action-signal sources, AR, NFC, QR, Bluetooth RFCOMM, HTTP, capture, analysis, or Android plugins, and they do not persist participant data. `RpiIntegration.unity` and the one-room production scripts remain the real hardware/server workflow.

### Multi-Room Study Integration Scene

`Assets/Scenes/MultiRoomStudy.unity` uses the accepted Version A UI and starts in **Production / NfcDeviceValidation**. `MultiRoomPrototype.unity` remains permanently Mock-only. Ordinary Build Settings still select the visual prototype; use the dedicated command below for physical tests.

1. Use Unity **2022.3.37f1**.
2. Run **CamDetect > Multi-Room > Validate Production Device Build**. It reports all blocking scene/service/text errors.
3. Run **CamDetect > Multi-Room > Build NFC Validation Development APK**.
4. Install `Builds/NfcValidation/CamDetect-NfcValidation-Development.apk`.

The build supplies **only MultiRoomStudy** to `BuildPipeline.BuildPlayer` and does not change ordinary EditorBuildSettings. It requires serialized Production/NfcDeviceValidation and exactly one coordinator, production connection provider, production NFC provider and NfcBridge. Do not use ordinary Build And Run for this device-validation test.

The Connection button uses the existing real RFCOMM path: `EnsureConnected` ? `server_info` ? exact service/UUID/protocol validation ? `sniffer.status` ? require `stopped`. There is no mock fallback. Hardware attachment is not exposed by this preflight. Connection loss, cancellation and timeout disable readiness.

Register NFC tag explicitly arms UID-only Android foreground reader mode through the existing NFC plugin. Empty NDEF tags are valid. Navigation, app pause and connection loss cancel the reader. Completed mappings remain local; participant text masks tag identity.

Session creation/finalization, capture start/stop, action/event uploads, analysis and results remain unwired. QR/AR production registration is not included. Physical Android NFC and real Raspberry Pi preflight must still be verified on devices. See [production launch and NFC wiring](docs/multi-room/production-launch-and-nfc-wiring.md) for expected behavior, diagnostics and the verification report.

## System Architecture

Major components:

- Unity Android app: scenes, UI, experiment timer, AR camera tracking, and debug screens.
- Selectable one-room action signal: AR+Button maps AR camera X/Z movement into a 2D room UI; NFC Tag records `1` between matching entrance/exit taps. Both produce the same strict 1 Hz `0/1` upload.
- RPi detection-server capture: Unity starts and stops capture through Bluetooth RFCOMM operations. Packet rowData/capture files are collected on the server side.
- Remote analysis flow: Unity uploads `action.bin` and action metadata, requests analysis, polls results, and updates Monitoring/TBD device lists.
- Local Android algorithm bridge: retained for fake/offline testing through `AlgorithumTwoService.jar`. Real phone-side rowData capture is no longer supported unless an explicit offline rowData input path is added.

```mermaid
flowchart TD
    User[User with Android phone] --> Unity[Unity app / main scene]
    Unity --> Method[AR+Button or one-room NFC Tag]
    Method --> Action[1 Hz action signal]
    Unity --> Server[RPi detection server / Bluetooth RFCOMM]
    Server --> Capture[Server-side packet capture]
    Capture --> RowData[rowData on server]
    Action --> Upload[action.bin upload]
    Upload --> Server
    Server --> Analysis[Server-side analysis]
    Analysis --> Results[results.devices / ClfSpike statuses]
    Results --> Shared[MonitoringSharedState]
    Shared --> UI[Monitoring/TBD UI]
    Unity --> AlgoJar[Android Java algorithm JAR]
    FakeData[Fake/offline test data] --> AlgoJar
```

## Repository Structure

| Path | Purpose |
| --- | --- |
| `Assets/Scenes/MultiRoomPrototype.unity` | Default build entry for the UI-only, mock-backed multi-room Version A prototype. |
| `Assets/Scenes/MultiRoomStudy.unity` | Multi-room production-integration scene; defaults to Mock, permits explicit Production selection, and currently wires only read-only connection preflight. |
| `Assets/Scenes/RpiIntegration.unity` | Frozen one-room scene for the real RPi Bluetooth RFCOMM workflow. |
| `Assets/Scenes/NfcTagTest.unity` | Standalone Android NFC tag test scene for NTAG215 / NFC Forum Type 2 tags. |
| `Assets/Scenes/ActionSignalGenerator.unity` | AR room/action-signal prototype scene. |
| `Assets/Scenes/IndoorPos.unity` | AR meshing and room bounds prototype scene. |
| `Assets/Scenes/test.unity` | Legacy prototype scene, cleaned of direct phone capture bridge references. |
| `Assets/Scenes/testForARonAndroid.unity` | AR camera/health test scene. |
| `Assets/Scripts/timer/TimerManager.cs` | Main experiment timer and remote server analysis orchestration. |
| `Assets/Scripts/ServerRelated/MonitorServerClient.cs` | HTTP client for server/RPi health, capture control, sessions, upload, analyze, and results. |
| `Assets/Scripts/ServerRelated/BluetoothMonitorServerClient.cs` | Bluetooth RFCOMM client for the main RPi detection workflow. |
| `Assets/Scripts/ServerRelated/ServerDebugUI.cs` | Server API debug UI. |
| `Assets/Scripts/ServerRelated/ServerConnectionRowDataSmokeTest.cs` | Server API smoke test that uploads fake `action.bin` and `rowData.json`. |
| `Assets/Scripts/ServerRelated/ActionSignal*.cs` | Action-signal source abstractions and AR/NFC-style sources. |
| `Assets/Scripts/AlgorithmBridge/` | JNI algorithm bridge, fake data provider, smoke tester, phone tester, shared Monitoring/TBD state. |
| `Assets/Scripts/NFC/` | Android NFC bridge, tag data model, and standalone test-scene controller. |
| `Assets/Scripts/Room/` | 2D room drawing and AR mesh scanning. |
| `Assets/Scripts/Usermovement/` | AR camera movement/action-signal helpers and legacy movement tracker. |
| `Assets/Plugins/Android/AlgorithumTwoService.jar` | Android Java algorithm bridge artifact retained for local fake/offline algorithm tests. |
| `Assets/Plugins/Android/NfcUnityBridge.java` | Minimal Android reader-mode NFC bridge shared by the main one-room workflow and standalone test scene. |
| `Assets/Plugins/Android/NfcManifest.androidlib/AndroidManifest.xml` | NFC permission and optional NFC hardware feature declaration. |
| `Assets/XR/` | XR/AR Foundation/Lightship settings and loaders. |
| `data/` | Contains log output. Security note: committed logs include API-key-like entries. |
| `Built/` | Committed APKs and Burst debug output. Treat as generated build artifacts. |

## One-Room Scene and App Flow

The frozen one-room workflow scene is `Assets/Scenes/RpiIntegration.unity`.

### Main Bluetooth RFCOMM Setup

The main workflow now defaults to Bluetooth Classic RFCOMM instead of Wi-Fi/LAN HTTP. Start the Raspberry Pi detection gateway with:

```bash
python3 -m app.rfcomm_gateway --log-level DEBUG --token dev123 --auto-agent --allowed-device <PHONE_MAC> --fd-mode file
```

Android must be paired with the Raspberry Pi first. Configure the `Managers` GameObject in `RpiIntegration.unity`:

- `TimerManager.serverTransportMode`: `BluetoothRfcomm`
- `TimerManager.bluetoothClient`: the `BluetoothMonitorServerClient` on `Managers`
- `TimerManager.httpClient`: the legacy `MonitorServerClient` fallback on `Managers`
- `TimerManager.sniffingInterface`: `wlan1`
- `BluetoothMonitorServerClient.rpiBluetoothMac`: the Raspberry Pi Bluetooth MAC, not a Wi-Fi IP
- `BluetoothMonitorServerClient.serviceUuid`: `8f2f6a20-4b7a-4f7a-9f5b-2f8f3d9f4c21`
- `BluetoothMonitorServerClient.token`: `dev123`
- `BluetoothMonitorServerClient.snifferInterface`: `wlan1`

Runtime setup in Android `RpiIntegration`:

1. Open the debug canvas with the in-app Debug button.
2. Enter the Raspberry Pi Bluetooth MAC. This is not the Wi-Fi IP address.
3. Confirm the masked token field contains the configured token.
4. Confirm the current sniffer interface, usually `wlan1` or `wlx9cefd5f63add`.
5. Press Request Bluetooth Permission.
6. Press Save Config.
7. Press Connect.
8. Under `Sniffer Controls`, use `Sniffer Status`, `Start Sniffer`, or `Stop Sniffer` as needed for manual debugging.
9. Press Server Info, Health, or Ping and confirm the RPi gateway logs the request.
10. Press Back to Main in the Bluetooth RFCOMM panel.
11. Press Confirm and Start.

The Bluetooth RFCOMM config panel is built at runtime inside the debug canvas. It uses a centered safe-area-aware modal overlay with a dark opaque background and scrollable controls, so phone-sized screens can reach every field and button without old debug text/buttons showing through. Its `Sniffer Controls` section shows the configured interface, last-known running/stopped state, last operation status/error, and `sniffer_t0_unix_ms` when available. The token entry is masked, and logs show only whether a token is present and its length.

`Start Sniffer` and `Stop Sniffer` are manual recovery/debugging controls that operate over the already-connected shared Bluetooth RFCOMM client; neither creates nor requires a session. Use `Stop Sniffer` if an interrupted experiment leaves capture running on the Raspberry Pi. The normal `TimerManager` experiment workflow still starts and stops the sniffer automatically, so these controls are not a replacement for the standard experiment path.

Real `session.results` responses can exceed 64 KB and may take about a minute to transfer over RFCOMM. The Android RFCOMM plugin accepts response JSON up to 4 MB while keeping outgoing request JSON capped at 64 KB. The main workflow requests compact `session.results` by default (`body.compact=true`), uses longer Bluetooth timeouts for real sessions (`session.analyze` 600 seconds, `session.results` 300 seconds), and Unity UI/log panels show compact result summaries, including status, JSON length, and device counts, rather than dumping the full results JSON into on-screen text. Full `session.results` remains available through the Bluetooth debug workflow.

Older shorthand sequence:

1. Open debug canvas.
2. RPi MAC, token `dev123`, interface `wlan1`.
3. Request Permission.
4. Connect.
5. Server Info or Ping.
6. Back to Main.
7. Confirm and Start.

The Android app uses the Raspberry Pi Bluetooth MAC. The RPi gateway allowlist uses the phone Bluetooth MAC.

To roll back to the old LAN path, set `TimerManager.serverTransportMode` to `HttpLan` and configure `MonitorServerClient.baseUrl` as `http://<server-ip>:8000`.

### One-Room Action Method Selection

`RpiIntegration` now supports two action-counting methods. The compact inline `Method` dropdown is on the main canvas beside `NFC Setup` and `Action Finished`, and must be used before `Confirm` and `Start`:

- `AR + Button`: preserves the existing AR room-presence signal and Finish-button action completion.
- `NFC Tag`: uses one registered room-entrance tag. The first matching tap starts the action (`signal=1`); the second matching tap ends it (`signal=0`) and automatically advances `TimerManager`. Finish remains disabled for normal NFC actions.

The runtime setup component on `Managers` creates one `ActionSignalSourceSelector`, configures the existing `ActionSignalRecorder` as source 0 and one `NfcDoorScanActionSignalSource` as source 1, and assigns that selector to the enabled `TimerManager`. The disabled legacy `TimerManager` on the `timer` GameObject remains inactive. The Bluetooth debug canvas and RFCOMM client are not changed by this setup.

NFC setup and use:

1. Open `RpiIntegration` and select `AR + Button` or `NFC Tag` in the inline dropdown before `Confirm` and `Start`.
2. For NFC, press `NFC Setup` beside the selector to open the detailed one-room setup modal.
3. Enter or keep the one-room label (default `Room`) and tap `Save Room Label`.
4. Tap `Register NFC Tag`, then tap the physical tag near the room entrance. The next valid UID is saved in `PlayerPrefs` and the registration reader stops.
5. Verify `Registered tag`, `NFC availability`, `NFC reader`, `Last tag`, and `Last scan status/error` in the setup panel.
6. Configure/connect Bluetooth to the Raspberry Pi as usual.
7. Press `Confirm` and `Start`. NFC preflight fails before server/sniffer start if no tag is registered, NFC hardware is absent, or Android NFC is disabled.
8. At each action prompt, the first valid same-tag tap starts the action signal, and the second valid same-tag tap ends it and advances `TimerManager`.
9. If a wrong tag is scanned, the signal does not change. If a tap sequence is mistaken or a tap was forgotten, tap `Report Mistake / Retry`; the current step resets to `signal=0` without advancing and can be repeated.

Method selection, registered UID, and room label use these stable keys:

- `CamDetect.RpiIntegration.ActionCountingMethod`
- `CamDetect.RpiIntegration.NfcRegisteredUid`
- `CamDetect.RpiIntegration.NfcRoomLabel`

The setup panel also includes `Clear Registered Tag`, `Start NFC Reader`, and `Stop NFC Reader`. `Simulate NFC Tap` is present only in the Unity Editor. Multi-room mapping and QR action signals are intentionally not implemented.

Current end-to-end flow:

1. Open the app and load the main scene.
2. Configure the 2D room and drag the `UserRepresent` icon to the starting location.
3. Press the configured start/confirm button.
4. `TimerManager.BeginTimer()` starts the selected action signal source.
5. Unity uses the selected server transport, Bluetooth RFCOMM by default, to start server-side sniffing.
6. The app waits `maxCooldown` seconds before the first action prompt.
7. In AR+Button mode the user performs an action and presses Finish. In NFC Tag mode a matching entrance tap starts the action and a matching exit tap completes it automatically.
8. Four actions form a phase.
9. At phase end, Unity snapshots the strict 1 Hz action CSV and converts it to float32 `action.bin`.
10. Unity uploads `action.bin` plus metadata to the current server session.
11. The server pairs the uploaded action data with its local packet capture/rowData.
12. Unity requests analysis and polls results.
13. Server results update `MonitoringSharedState` with Monitoring and TBD MAC lists.
14. The experiment ends when `MonitoringSharedState.HasExecutedClfSpikeOnce` is true and the TBD set becomes empty, or when the doubled interval would exceed `maxCooldown`.

`IsExperimentContinue(string resultJson)` in `TimerManager` currently always returns `true` and is marked TODO, so result content does not currently decide continuation except through the TBD-empty stop rule.

Scene wiring notes from the static audit:

- `Managers` has enabled `CanvasToggle`, `MonitorServerClient`, `BluetoothRfcommClient`, `BluetoothMonitorServerClient`, and `TimerManager` components.
- `Managers.ActionCountingMethodSetupUI` installs the one active selector path at runtime. `Managers.TimerManager` receives that selector, defaults to `BluetoothRfcomm`, and retains `MonitorServerClient` as the HTTP fallback.
- A second `TimerManager` exists on the `timer` GameObject, but it is disabled and has null server/action-source references. Needs verification: this appears to be old or inactive wiring.
- `UserRepresent` has an enabled `ActionSignalRecorder`; it also has a disabled legacy `MovementTracker`.
- `room` has `Draw2DRoom` with width `8.5`, height `4.6`, `100` UI units per meter, and a right-wall door.
- `ServerDebugging` has `ServerDebugUI` connected to the `MonitorServerClient`.
- The inactive `test` GameObject contains fake/offline algorithm test helpers and a disabled server API smoke test.

## Key Components

| File path | Class | Responsibility | Notes / platform dependency |
| --- | --- | --- | --- |
| `Assets/Scripts/timer/TimerManager.cs` | `TimerManager` | Experiment timing, phase/action flow, server capture start/stop, upload/analyze/results pipeline, Monitoring/TBD UI. | Requires configured `ActionSignalSourceBase`; server integration defaults to `BluetoothMonitorServerClient`; `MonitorServerClient` remains HTTP fallback. |
| `Assets/Scripts/ServerRelated/MonitorServerClient.cs` | `MonitorServerClient` | UnityWebRequest client for `/health`, sessions, capture start/stop, upload, analyze, and results endpoints. | Uses Inspector `baseUrl`; HTTP is allowed by `insecureHttpOption: 2`. |
| `Assets/Scripts/ServerRelated/ServerDebugUI.cs` | `ServerDebugUI` | Button/debug UI for health, session, server capture start/stop, analyze, results, and ClfSpike parsing. | Wired in main scene. |
| `Assets/Scripts/ServerRelated/ServerConnectionRowDataSmokeTest.cs` | `ServerConnectionRowDataSmokeTest` | Generates fake `action.bin` and `rowData.json`, uploads both to the server API, analyzes, gets results. | Present but disabled/inactive in main scene. |
| `Assets/Scripts/ServerRelated/ActionSignalRecorder.cs` | `ActionSignalRecorder` | Main AR-room-presence action source. Maps camera movement to UI icon and emits 1 Hz `0/1`. | Enabled on `UserRepresent` in main scene. |
| `Assets/Scripts/ServerRelated/SampledActionSignalSourceBase.cs` | `SampledActionSignalSourceBase` | Base sampler for strict 1 Hz action signal and timeline CSV. | Appends commas internally, trims final comma for strict output. |
| `Assets/Scripts/ServerRelated/NfcDoorScanActionSignalSource.cs` | `NfcDoorScanActionSignalSource` | Registered one-room NFC action source with reader lifecycle, matching/debounce, source-driven completion, mistake retry, and event logging. | Real scanning is Android-only; Editor simulation is supported. |
| `Assets/Scripts/NFC/NfcBridge.cs` | `NfcBridge` | Unity wrapper around the Android NFC reader-mode plugin. | Shared by production one-room NFC and the NFC test scene; Editor supports simulated tag data. |
| `Assets/Scripts/NFC/NfcTagTestController.cs` | `NfcTagTestController` | Runtime UI for the standalone NFC tag test scene. | Builds the Canvas at runtime and displays status, UID, technologies, NDEF data, and raw JSON. |
| `Assets/Scripts/NFC/NfcTagInfo.cs` | `NfcTagInfo` | Serializable tag scan DTO for UID, technologies, NDEF metadata, records, and raw JSON. | `uidHex` is normalized and used as the stable one-room tag ID. |
| `Assets/Scripts/ServerRelated/ActionSignalSourceSelector.cs` | `ActionSignalSourceSelector` | Delegates sampling, preflight, action windows, and optional source-driven completion to one selected action source. | Runtime-wired by `ActionCountingMethodSetupUI` in `RpiIntegration`. |
| `Assets/Scripts/ServerRelated/ActionCountingMethodSetupUI.cs` | `ActionCountingMethodSetupUI` | Persists AR+Button/NFC selection, wires the selector, builds the inline method control, and opens the touch-friendly one-room NFC setup modal. | Attached to `Managers`; uses `ActionMethodInlineContainer` and does not modify the Bluetooth debug canvas. |
| `Assets/Scripts/ActionSignals/NfcActionStateMachine.cs` | `NfcActionStateMachine` | Pure UID matching, action transition, debounce, and retry logic in the small `CamDetect.ActionSignals` assembly. | Covered by EditMode tests under `Assets/Tests/Editor`. |
| `Assets/Scripts/AlgorithmBridge/Algo2Bridge.cs` | `Algo2Bridge` | Calls `com.wispr.AlgorithumTwoService.runAlgorithmFromJson(...)` via JNI. | Android-only real call; Editor returns `{"status":"editor-mock"}`. |
| `Assets/Scripts/AlgorithmBridge/Algo2FakeDataProvider.cs` | `Algo2FakeDataProvider` | Builds strict fake action CSV and synthetic rowData JSON. | Used by fake/offline algorithm tests. |
| `Assets/Scripts/AlgorithmBridge/Algo2PhoneTester.cs` | `Algo2PhoneTester` | Button-driven Android phone tester for fake/offline algorithm runs. | The real phone-side rowData path now reports unsupported. |
| `Assets/Scripts/AlgorithmBridge/Algo2SmokeTestRunner.cs` | `Algo2SmokeTestRunner` | Context-menu smoke test for algorithm bridge with synthetic inputs. | Editor returns mock result through `Algo2Bridge`. |
| `Assets/Scripts/AlgorithmBridge/MonitoringSharedState.cs` | `MonitoringSharedState` | Static Monitoring/TBD MAC sets and experiment stop-state event. | Normalizes MACs to lowercase colonless form. |
| `Assets/Scripts/Usermovement/MovementTracker.cs` | `MovementTracker` | Legacy AR room movement recorder and fake/offline local algorithm helper. | Direct real rowData capture path now fails gracefully. |
| `Assets/Scripts/Room/Draw2DRoom.cs` | `Draw2DRoom` | Draws a rectangular room UI from real-world dimensions and door settings. | Uses Unity UI `Image` children. |
| `Assets/Scripts/Room/RoomMeshScanner.cs` | `RoomMeshScanner` | Accumulates AR mesh vertices and calculates room bounds/relative camera position. | Used in `IndoorPos.unity`. Requires `ARMeshManager`. |
| `Assets/Scripts/UIManager/CanvasToggle.cs` | `CanvasToggle` | Toggles default/debug canvases with CanvasGroup alpha/click behavior. | Wired on `Managers`. |

## Requirements

- Unity `2022.3.37f1`.
- Android build support for Unity.
- Android SDK compatible with min SDK `26` and target SDK `34`.
- Android device with AR support for AR Foundation/ARCore/Lightship workflows.
- Android device with NFC hardware for the standalone NFC tag test scene.
- A configured Lightship API key. Do not commit real keys.
- A reachable RPi/local server endpoint, for example `http://<server-ip>:8000`.
- A configured server-side capture interface if the server requires one, for example `<sniffing-interface>`.

Packages verified from `Packages/manifest.json` and `Packages/packages-lock.json` include Niantic Lightship, AR Foundation `5.2.0`, ARCore `5.2.0`, ARKit `5.2.0`, OpenXR, TextMesh Pro, UGUI, Android JNI, Newtonsoft JSON, and Burst.

## Setup

1. Clone the repository:

   ```bash
   git clone https://github.com/WISPR-lab/CamDetectMobile.git
   cd CamDetectMobile
   git checkout "Android+RPi&localServer"
   ```

2. Open the project with Unity `2022.3.37f1`.

3. Let Unity restore packages from `Packages/manifest.json`. Lightship is referenced from `https://github.com/niantic-lightship/ardk-upm.git`, so package restore needs network access.

4. Configure credentials securely:

   - Set the Lightship API key in Unity/XR settings using a lab-approved secure workflow.
   - Use placeholders in documentation and scripts, such as `<lightship-api-key>`.
   - Do not commit API keys, tokens, client secrets, or logs containing them.

5. Configure Android:

   - Switch Build Target to Android.
   - Confirm package/application identifier: `com.Rf.camdetectRpi`.
   - Confirm min SDK `26`, target SDK `34`.
   - Confirm IL2CPP scripting backend.
   - Confirm ARMv7 + ARM64 if the build target architecture bitmask remains `3`.

6. Configure the local server base URL:

   - In the main scene, select `Managers`.
   - Set `MonitorServerClient.baseUrl` to `http://<server-ip>:8000`.
   - The scene currently contains a concrete lab IP in this field. Replace it locally as needed; do not document or commit production/lab private values as canonical setup.

7. Configure the server-side capture interface if needed:

   - Set `TimerManager.sniffingInterface` to `<sniffing-interface>`.
   - Leave blank only if the server accepts a null/empty interface.

8. Open `Assets/Scenes/RpiIntegration.unity`.

9. Build and deploy to an Android device.

## Running in Unity Editor

Some workflows can be inspected or partially tested in Editor:

- UI layout, scene wiring, and serialized fields can be inspected.
- `Algo2Bridge` returns an Editor mock string instead of calling the Android JAR.
- Server HTTP calls may work from Editor if `baseUrl` is reachable from the workstation.
- Fake/offline algorithm test data can be generated by `Algo2FakeDataProvider` and `Algo2SmokeTestRunner`.

Workflows that generally require a physical Android device:

- ARCore/Lightship device tracking and camera motion.
- Android JNI call into `AlgorithumTwoService.jar`.
- Android Downloads copy behavior from `MovementTracker`.

## Building for Android

Build settings verified from project settings:

- Product name: `camdetectRpi`.
- Application identifier: `com.Rf.camdetectRpi`.
- Min SDK: `26`.
- Target SDK: `34`.
- Scripting backend: IL2CPP.
- Target architectures: ARMv7 + ARM64 bitmask (`AndroidTargetArchitectures: 3`).
- Default build entry scene: `Assets/Scenes/MultiRoomPrototype.unity`.
- Real one-room workflow scene retained in Build Settings: `Assets/Scenes/RpiIntegration.unity`.
- `Assets/Scenes/MultiRoomStudy.unity` stays disabled in ordinary Build Settings; the dedicated NFC validation build supplies it as the only scene.
- Camera usage string: `Augmented Reality requires the camera`.
- Location usage string: `Lightship VPS needs access to your location.`
- Cleartext HTTP appears allowed (`insecureHttpOption: 2`), which matches the local `http://<server-ip>:8000` server workflow.

Android plugin files retained:

- `Assets/Plugins/Android/AlgorithumTwoService.jar`
- `Assets/Plugins/Android/NfcUnityBridge.java`
- `Assets/Plugins/Android/NfcManifest.androidlib/AndroidManifest.xml`

`ProjectSettings/ProjectSettings.asset` has `useCustomMainManifest: 0`. The NFC manifest lives under `Assets/Plugins/Android/NfcManifest.androidlib/AndroidManifest.xml` as a small Android library manifest so it contributes only `android.permission.NFC` and `android.hardware.nfc` with `android:required="false"` during manifest merge. It does not replace Unity's launcher activity and does not declare USB host support.

Expected outputs are APK/AAB artifacts from Unity's Android build pipeline. This repo currently has committed APKs under `Built/`, but these should be treated as generated artifacts rather than authoritative build instructions.

## NFC Tag Test Scene

`Assets/Scenes/NfcTagTest.unity` is a standalone Android test harness for physical NFC tags. It is intended for SummerBrite NTAG215 tags, treated as standard NTAG215 / NFC Forum Type 2 / ISO-14443 Type A tags.

This scene remains a standalone diagnostic harness and is not wired to `TimerManager`. It is a safe place to verify phone hardware, Android NFC settings, tag UID reads, Android technology lists, and NDEF text/URI records independently of the production action workflow.

How to run:

1. Open `Assets/Scenes/NfcTagTest.unity`.
2. Switch the Unity build target to Android.
3. Build and run on an NFC-capable Android phone.
4. Tap `Start NFC Reader`.
5. Hold the NTAG215 tag near the phone's NFC antenna.
6. Verify that UID, raw UID length, technologies, NDEF metadata, decoded text/URI records, and raw JSON appear.
7. Tap `Stop NFC Reader` when finished.

Expected output:

- Platform, bridge initialization, NFC hardware, NFC enabled, reader mode, and last error status.
- UID as uppercase colon-separated hex.
- Android technologies such as `android.nfc.tech.NfcA`, `android.nfc.tech.Ndef`, `android.nfc.tech.NdefFormatable`, or `android.nfc.tech.MifareUltralight` when reported by the phone.
- NDEF support/formatting/writability/max-size metadata when Android exposes it.
- NDEF record TNF, type, ID, payload hex, decoded text, and decoded URI when records are present.
- A compact JSON payload suitable for later use by a real action-source integration.

Editor behavior:

- The scene does not crash in Editor.
- The status panel reports: `NFC is Android-only. Build and run this scene on an NFC-capable Android phone.`
- `Simulate Tag` generates fake NTAG-style data for UI testing.

Troubleshooting:

- Phone has no NFC: the scene should show NFC hardware unavailable.
- NFC disabled: enable NFC in Android settings and tap `Start NFC Reader` again.
- Tag not detected: move the tag slowly around the phone's NFC antenna area and remove thick cases or metal surfaces.
- Blank or unformatted tag: UID and technologies should still appear; NDEF may show unsupported or formatable with no records.
- No NDEF text/URI appears: confirm the tag actually contains NDEF records.
- App lacks NFC permission: confirm `Assets/Plugins/Android/NfcManifest.androidlib/AndroidManifest.xml` is included in the Android build merge.
- Reader mode not active: tap `Start NFC Reader` and watch the status panel for the last error.

Production note: the same `NfcBridge`/`NfcTagInfo` pair now feeds `NfcDoorScanActionSignalSource` in `RpiIntegration`; this standalone scene still does not start experiments or upload an action signal.

## Running with Local Server / Raspberry Pi

Server/RPi implementation source was not found in this repository. The Unity client expects an HTTP service matching the API contract below.

Configure `MonitorServerClient.baseUrl` in the Inspector:

```text
http://<server-ip>:8000
```

Expected lifecycle from `TimerManager` and `MonitorServerClient`:

1. `GET /health`
2. `POST /v1/sniffer/start`
3. `POST /v1/sessions`
4. `POST /v1/sessions/{sessionId}/upload`
5. `POST /v1/sessions/{sessionId}/analyze`
6. `GET /v1/sessions/{sessionId}/results` until terminal status
7. `POST /v1/sniffer/stop` when ending

### Client-Side API Contract

`GET /health`

- Request body: none.
- Success body is not strongly typed by Unity; it is displayed/logged as raw text.

`POST /v1/sessions`

Request JSON:

```json
{
  "schema_version": 1,
  "client_session_id": null,
  "notes": null
}
```

Expected response JSON:

```json
{
  "session_id": "<session-id>",
  "schema_version": 1
}
```

`POST /v1/sniffer/start`

Request JSON:

```json
{
  "interface": "<sniffing-interface-or-null>"
}
```

Unity defines a response DTO with:

- `status`
- `message`
- `interface`
- `capture_path`
- `pid`
- `started_at`
- `stopped_at`

The current client does not require these fields beyond request success.

`POST /v1/sniffer/stop`

- Request body: empty raw upload.
- Success body is displayed/logged as raw text.

`POST /v1/sessions/{sessionId}/upload`

Main timer flow uploads multipart form data:

- Field `metadata_json`: JSON string.
- File field `files`: `action.bin` with content type `application/octet-stream`.

`TimerManager` metadata JSON:

```json
{
  "schema_version": 1,
  "action_file": "action.bin",
  "tag": "phase-end",
  "t0_unix_ms": 0,
  "dt_ms": 1000
}
```

`tag` can also be `post-action`.

`ServerConnectionRowDataSmokeTest` uploads both `action.bin` and `rowData.json` as repeated `files` parts and uses metadata containing:

```json
{
  "schema_version": 1,
  "format": "rowdata_json_v1",
  "action_file": "action.bin",
  "row_file": "rowData.json"
}
```

`POST /v1/sessions/{sessionId}/analyze`

- Request body: none.
- Unity defines response fields `session_id`, `status`, and `message`, but main flow treats success body as raw text.

`GET /v1/sessions/{sessionId}/results`

Expected response shape parsed by Unity:

```json
{
  "session_id": "<session-id>",
  "status": "done",
  "results": {
    "devices": [
      {
        "device_id": "<mac-address>",
        "algorithms": {
          "ClfSpike": {
            "monitoring": "Monitoring"
          }
        }
      }
    ]
  }
}
```

Terminal statuses recognized by the Unity client: `done`, `ok`, `complete`, `completed`, `success`.

Pending statuses recognized by the Unity client: missing/empty, `pending`, `running`, `processing`, `queued`, `started`.

Only `results.devices[*].device_id` and `results.devices[*].algorithms.ClfSpike.monitoring` are currently parsed for Monitoring/TBD updates.

## Data Formats

### Action Signal CSV

The strict action signal is a one-line comma-separated sequence sampled at 1 Hz:

```text
0,0,0,1,1,0,0
```

Rules:

- One value per second.
- Values are `0` or `1`.
- Strict format has no trailing comma.
- `ActionSignalRecorder` emits `1` when the UI user icon is inside the room rectangle and `0` when outside.
- In NFC mode, idle/pre-action samples are `0`, the first matching tag tap changes the signal to `1`, and the second matching tag tap changes it to `0`. Wrong tags, out-of-window taps, and debounced duplicates do not change the signal.

### action.bin

`TimerManager.ActionCsvToBin(...)` converts the strict CSV to float32 binary values using `Buffer.BlockCopy`. The remote server is expected to read it as float32 samples at `dt_ms = 1000`.

### rowData.json

`rowData.json` is a JSON array of packet sniff objects owned by the RPi/local server in the real workflow. It is also used by fake/offline tests and `ServerConnectionRowDataSmokeTest`.

Shape verified from `Algo2FakeDataProvider`, `Algo2SmokeTestRunner`, and `ServerConnectionRowDataSmokeTest`:

```json
[
  {
    "event": "sniff",
    "meta": {
      "timestamp_utc_ms": 0
    },
    "frame": {
      "len": 1200,
      "sa": "aa:bb:cc:dd:ee:ff",
      "da": "ff:ff:ff:ff:ff:ff"
    }
  }
]
```

The client accepts colon-separated or colonless MACs in generated smoke-test data; `MonitoringSharedState` normalizes to lowercase colonless MACs.

### Result JSON

The result JSON is parsed only far enough to extract device IDs and ClfSpike monitoring statuses. Status values recognized for device classification are:

- `Monitoring`
- `TBD`

## Local Android Algorithm Bridge

`Algo2Bridge.CallRunAlgorithmFromJson(...)` calls:

```text
com.wispr.AlgorithumTwoService.runAlgorithmFromJson(...)
```

The JNI arguments are:

- `actionSignalString`
- `rowDataJson`
- `binSizeSec`
- `preSec`
- `actSec`
- `postSec`
- `startPaddingSplitSec`
- `testTimeShiftSec`
- `endPaddingSec`
- `manualNoActPeriodSec`
- `maxLag`
- `minPThreshold`
- `minRequiredSpikes`
- `earlyStopPatience`
- `defaultIntervalSec`
- `defaultNumActions`

Default values in `Algo2Bridge`:

- `binSizeSec = 1`
- `preSec = 3`
- `actSec = 8`
- `postSec = 30`
- `startPaddingSplitSec = 0`
- `testTimeShiftSec = 0`
- `endPaddingSec = 0`
- `manualNoActPeriodSec = 0`
- `maxLag = 10`
- `minPThreshold = 0.05`
- `minRequiredSpikes = 3`
- `earlyStopPatience = 5`
- `defaultIntervalSec = 30`
- `defaultNumActions = 4`

Editor behavior:

- `Algo2Bridge` returns `{"status":"editor-mock"}`.

Current real-data behavior:

- Real server-side experiments should use `TimerManager` and `MonitorServerClient`.
- `MovementTracker.RunAlgoRealNow(...)` and `RunAlgoRealNowAsync(...)` now fail gracefully with a clear unsupported message because real rowData is not captured by the phone.
- Fake/offline tests remain available through `Algo2FakeDataProvider`, `Algo2SmokeTestRunner`, and the fake path in `Algo2PhoneTester`.

## Testing and Debugging

- `ServerDebugUI`: Button UI for `/health`, session creation, server capture start/stop, analyze, get results, poll results, and parse ClfSpike MACs.
- `ServerConnectionRowDataSmokeTest`: Generates fake `action.bin` and `rowData.json`, uploads both, analyzes, and fetches results. It is present but disabled/inactive in the main scene.
- `Algo2SmokeTestRunner`: Context-menu local algorithm smoke test. Editor returns the mock response.
- `Algo2PhoneTester`: Android phone UI for fake/offline algorithm runs. The real rowData path now reports unsupported.
- `Algo2FakeDataProvider`: Builds phased fake action and rowData inputs.
- `MovementTracker.SaveAlgoInputsToLocal(...)`: Saves the strict action signal under `Application.persistentDataPath/debug_dumps` and reports that real rowData is server-owned.
- `MovementTracker.SaveAlgoResultToLocal(...)`: Saves algorithm output under `Application.persistentDataPath/debug_dumps`.
- Android-only optional Downloads copy behavior exists via MediaStore/legacy external storage code in `MovementTracker`.

## Troubleshooting

Unity version mismatch:

- Open with Unity `2022.3.37f1`. Package or scene serialization may differ in other versions.

Package restore issues:

- Lightship is pulled from a Git URL. Confirm network access and Unity Package Manager permissions.

Lightship/API key missing:

- Configure the key securely in Unity settings. Do not commit keys or logs.

AR session not tracking:

- Test with `testForARonAndroid.unity`, `ARHealthCheck`, and `ARCamPositionToText`.
- Confirm camera permission, ARCore support, and Lightship/AR loader settings.

Server unreachable:

- Verify `MonitorServerClient.baseUrl` uses `http://<server-ip>:8000`.
- Confirm Android device and server/RPi are on the same reachable network.
- Use `ServerDebugUI.OnClickHealthCheck()`.

Server capture start/stop failure:

- Confirm `TimerManager.sniffingInterface` matches the server's expected interface name, or leave it null only if the server supports that.
- Use `ServerDebugUI` start/stop buttons to isolate server issues from the timer flow.

Upload/analyze/results timeout:

- `MonitorServerClient.timeoutSeconds` controls request timeout.
- `TimerManager` polls results for up to 300 seconds using `algoPollInterval`.
- Confirm server returns a recognized pending or terminal status.

Action signal empty:

- Confirm `TimerManager.actionSignalSource` points to an enabled source.
- In the main scene, the enabled source is `ActionSignalRecorder` on `UserRepresent`.
- Confirm tracking has started and enough seconds have elapsed to collect 1 Hz samples.

rowData empty or malformed:

- In the current real workflow, rowData is a server-side artifact. Check the RPi/local server capture logs and generated `rowData.json`.
- Use `ServerConnectionRowDataSmokeTest` to verify upload/analyze/results behavior with fake rowData.

JNI/AndroidJavaException from `Algo2Bridge`:

- Confirm `Assets/Plugins/Android/AlgorithumTwoService.jar` is included in the Android build.
- Confirm calls are running on Android, not Editor.
- Inspect Android logs for the Java stack trace and input preview lengths.

Duplicate or ambiguous scene wiring:

- Main scene has two `TimerManager` components, one enabled on `Managers` and one disabled on `timer`.
- Main scene has a disabled `MovementTracker` and enabled `ActionSignalRecorder` on `UserRepresent`.
- Treat this as Needs verification before changing runtime behavior.

## Security Notes

- Do not commit API keys, OAuth secrets, tokens, passwords, private credentials, or logs containing them.
- Use placeholders in docs and examples: `<lightship-api-key>`, `http://<server-ip>:8000`, and `<sniffing-interface>`.
- Rotate any key or credential that has previously been committed.
- Remove generated logs/build outputs from version control when practical.
- `Assets/XR/Settings/LightshipSettings.asset` contains a committed `_apiKey` setting. The value is intentionally not documented here.
- `data/log.txt` contains committed API-key-like log entries. The values are intentionally not documented here.
- `Assets/UnityGoogleDrive/Resources/GoogleDriveSettings.asset` contains Google Drive OAuth client identifier fields and token preference key names. Review whether these should be committed for the lab workflow.

## Known Gaps / Needs Verification

- Exact Raspberry Pi/local-server deployment steps: server source was not found in this repository.
- Exact server-side capture interface name.
- Exact server packet-capture implementation and rowData production path.
- The previous main scene name was `ESP32Integration`; the current main workflow scene is `RpiIntegration`.
- Which `TimerManager` is intended long term; the enabled one is on `Managers`, while a disabled duplicate exists on `timer`.
- Whether `MovementTracker` is still needed in the production workflow; it is disabled in the main scene, while `ActionSignalRecorder` is enabled.
- Expected production server IP/port.
- Expected result schema beyond the fields currently parsed by `MonitorServerClient`.
- Whether Google Drive settings are used by any current workflow; no script references were found in this audit.

## References

- `ProjectSettings/ProjectVersion.txt`
- `ProjectSettings/EditorBuildSettings.asset`
- `ProjectSettings/ProjectSettings.asset`
- `Packages/manifest.json`
- `Packages/packages-lock.json`
- `Assets/Scenes/RpiIntegration.unity`
- `Assets/Scripts/timer/TimerManager.cs`
- `Assets/Scripts/ServerRelated/MonitorServerClient.cs`
- `Assets/Scripts/ServerRelated/ActionSignalRecorder.cs`
- `Assets/Scripts/ServerRelated/SampledActionSignalSourceBase.cs`
- `Assets/Scripts/ServerRelated/NfcDoorScanActionSignalSource.cs`
- `Assets/Scripts/ServerRelated/ActionSignalSourceSelector.cs`
- `Assets/Scripts/ServerRelated/ActionCountingMethodSetupUI.cs`
- `Assets/Scripts/ServerRelated/ActionSignalSourceCapabilities.cs`
- `Assets/Scripts/ActionSignals/NfcActionStateMachine.cs`
- `Assets/Tests/Editor/NfcActionStateMachineTests.cs`
- `Assets/Scripts/NFC/NfcTagInfo.cs`
- `Assets/Scripts/NFC/NfcBridge.cs`
- `Assets/Scripts/NFC/NfcTagTestController.cs`
- `Assets/Scenes/NfcTagTest.unity`
- `Assets/Plugins/Android/NfcUnityBridge.java`
- `Assets/Plugins/Android/NfcManifest.androidlib/AndroidManifest.xml`
- `Assets/Scripts/ServerRelated/ServerDebugUI.cs`
- `Assets/Scripts/ServerRelated/ServerConnectionRowDataSmokeTest.cs`
- `Assets/Scripts/AlgorithmBridge/Algo2Bridge.cs`
- `Assets/Scripts/AlgorithmBridge/Algo2FakeDataProvider.cs`
- `Assets/Scripts/AlgorithmBridge/Algo2PhoneTester.cs`
- `Assets/Scripts/AlgorithmBridge/Algo2SmokeTestRunner.cs`
- `Assets/Scripts/AlgorithmBridge/MonitoringSharedState.cs`
- `Assets/Scripts/Room/Draw2DRoom.cs`
- `Assets/Scripts/Room/RoomMeshScanner.cs`
- `Assets/Scripts/Usermovement/MovementTracker.cs`
- `Assets/Plugins/Android/AlgorithumTwoService.jar`
