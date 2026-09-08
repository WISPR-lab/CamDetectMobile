# Production command ownership audit

## Physical failure preserved

The user observed a successful Connection screen with Bluetooth Connected, Detection server Ready, Wi-Fi sniffer Attached and Network capture Starts with Detection; Registration showed WAITING FOR MOCK TAG, and scanning a tag opened Android New tag collected / Empty tag without registering in CamDetect. Those observations remain a failed physical test. The installed APK hash, version and boot identity have not yet been attested, so the exact installed binary cannot be identified from source inspection.

## Pre-edit workspace

CamDetectMobile branch `Android+RPi&localServer`, HEAD `310e2fb8aa606b21ac6526caf32620c072180c4a`. Both repositories already have uncommitted work. Status and hash baselines are recorded in `Logs/CommandOwnership/`. detection-server is preserved without edits.

Ordinary EditorBuildSettings enables MultiRoomPrototype at index zero and leaves MultiRoomStudy disabled. The dedicated APK from the preceding task uses Study only, but has no unique build ID/version/product label and no installation attestation. This leaves deployment ambiguity.

## Demonstrated button-to-method chains before editing

Study contains one enabled presenter `Assets/Scripts/MultiRoomPrototype/MultiRoomPrototypeController.cs`, GUID `e24d3d12525047d8a1bbce20219c6cc1`, authoredVersion 4, component fileID 1561503022, and one enabled coordinator `Assets/Scripts/MultiRoomPrototype/MultiRoomStudyCoordinator.cs`, GUID `d8b1d830770c55042ad669ce582d3197`, fileID 2000000001. Serialized mode is Production (1), unlocked, stage NfcDeviceValidation (1).

| Button | Persistent listeners | Dynamic binding and actual call chain |
|---|---:|---|
| `MultiRoomStudy/Canvas/SafeArea/ScreenHost/ConnectionScreen/ScrollView/Viewport/Content/RunConnectionTestButton` (Button 874564102) | 0 | Controller Awake -> WireSerializedControls -> Wire removes runtime listeners and adds controller.RunConnectionTest -> coordinator.TryRunConnectionPreflight -> serialized MultiRoomProductionConnectionService (1006991732) -> existing RFCOMM clients |
| `MultiRoomStudy/Canvas/SafeArea/Footer/SecondaryButton` (FooterActionBar prefab dce7d97e21a6884469da90099645bbe2, Button 2758635326525617912) | 0 | Controller BindFooter initially supplies a disabled production noop; BindNfcDeviceView then replaces it using Secondary/SetButtonAction -> controller.RegisterCurrentArea -> validation-stage branch -> coordinator.ArmCurrentNfcRegistration -> MultiRoomNfcActionMethodService.ArmRegistration -> AndroidNfcTagInput -> NfcBridge.StartUidReader -> Java startUidReader |

The coordinator executes at order -900; the presenter uses default order 0. The coordinator binds no Button.onClick listeners. MultiRoomNfcPresenter and MultiRoomStudyNfcCoordinator are partial-class files, not separate MonoBehaviours. The NFC provider and production connection service use ordinary component lifecycle callbacks; ProductionServices are initially inactive and activated by coordinator resolution.

The current source therefore does **not** demonstrate the proposed dual-listener race or a mock callback overwriting production success. Each audited button has one effective runtime listener. It does demonstrate mixed command ownership: the presenter owns navigation, setup mutation, mock registration and footer commands while delegating some operations to the coordinator. It rebinds footer listeners on render, can create a default coordinator if missing, and the coordinator still constructs a mock session service even in Production. Those architectural issues will be removed rather than relying on execution order.

## Demonstrated NFC defect

ArmRegistration sets RegistrationArmed before Android acknowledges enableReaderMode. NfcBridge receives a native acknowledgement and updates its own IsReaderActive, but the input/service/presenter cannot observe that acknowledgement. The UI consequently says Waiting before reader activation, with no acknowledgement timeout. This is a concrete failure in the current source. The native UID-only path already uses Tag.getId, UI-thread enableReaderMode, operation IDs and FLAG_READER_SKIP_NDEF_CHECK; the repair will retain that mechanism and connect its acknowledgement through the service.

## Root-cause limit

A wrong/stale installed APK remains a plausible explanation for the exact mock labels, but is not demonstrated without device attestation. The code audit found mixed command ownership and premature NFC Waiting, not a demonstrated duplicate-listener race. Actual-scene button tests and an exact install/boot attestation will provide the missing evidence. No physical NFC or RFCOMM success is claimed by this audit.

## Authored active-component inventory

At the pre-edit authored load, Canvas contains the single controller and coordinator. SafeArea contains one MultiRoomResponsiveLayout. The active Welcome screen contains one screen view, five adaptive sections, five map-node aspect components, one adaptive-section layout, one viewport-fill component, one responsive-width limiter, and 19 directly serialized responsive-typography components. The Header prefab adds its stateless header view and six responsive-typography components. Footer adds its stateless footer view, responsive-footer layout, and two responsive-typography components. Other active components are standard Unity UI/TMP, layout, EventSystem, StandaloneInputModule, CanvasScaler, and GraphicRaycaster components. No other active custom component owns participant commands.

Dormant screens use the same view/layout roles, plus keyboard-aware layout, grids, space-chip preview, adaptive regions and preferred-size helpers. The initially inactive ProductionServices hierarchy contains one production connection service, one BluetoothMonitorServerClient, and one BluetoothRfcommClient. Its NfcBridgeReceiver child contains one NfcBridge and one NFC service provider. The coordinator activates this hierarchy during initialization. AndroidNfcTagInput is created once by the provider as a managed object.

All 21 direct scene buttons, two footer-prefab buttons and one header-prefab button have zero persistent listeners. The repair preserves their authored references and layout, replacing command ownership with one presenter forwarding listener and one scene-specific sink. MultiRoomPrototype replaces only the serialized coordinator script reference with MultiRoomMockFlowController; MultiRoomStudy retains the production coordinator GUID. The final implementation, tests and installed-build evidence are recorded in [the completion report](production-launch-and-nfc-wiring.md).

## Later pre-replacement device evidence

After the pre-edit source audit and during the dedicated Android build, the phone became adb-authorized. The installed base APK was pulled before replacement. Its SHA-256 is `0b0c6bb8d1235051a17fe58ebc47bb2e1621e8e6123f04baff868f472f475974`; label/version are `camdetectRpi`, `0.1`/`1`. Unity WebExtract inspection of its packed player data found **MultiRoomPrototype.unity as the only scene**. It does not match the previous dedicated validation APK (`f57fa274d56b07040c2c227b7e704982d5e3eea2606b32e46d3e6d8089b5fbeb`). This demonstrates a wrong APK on the connected phone before replacement and is consistent with the reported mock UI. It does not fabricate a historical boot attestation for the original failed scan. The earlier pre-edit uncertainty is retained above as the evidence available at that point. Files: `Logs/CommandOwnership/preinstall-inspection.json`, `preinstall-badging.txt`, `preinstall-base.apk`.

## Later attested-phone Keyguard finding

On exact attested build `20260908T002435Z-ba7a00eb`, the first physical scan retest initially produced no response. Unity was foreground, but system NFC showed `ON_LOCKED` and `mEnableReader:false`; Keyguard reported `showing=true`, `occluded=true`, `inputRestricted=true`. Visible Unity UI therefore did not establish that the lock screen was dismissed. Android explicitly includes an Activity covering the lock screen in the true cases for `isKeyguardLocked()`. [Android KeyguardManager reference](https://developer.android.com/reference/android/app/KeyguardManager#isKeyguardLocked()).

After returning Home and the user completing PIN/fingerprint unlock, NFC became `ON_UNLOCKED` and `mEnableReader:true`. A subsequent physical scan logged `idLength=7`, Unity callback dispatch, registration success and reader disable `managed_end`. The masked display was `Tag ...2A81`, and the user confirmed **Space registered**. Evidence is stored under `Logs/InstalledDevice/20260908T002435Z-ba7a00eb/`, including system state, command logs, the registered-screen image and `phone-retest.json`. This pass applies to ba7a00eb; the original mock/prototype installation failure remains recorded above.

A minimal UID-only correction now checks Keyguard before reader enable and returns bounded `device_locked` through the existing bridge/input/service path, with an instruction to unlock fully and press Register again. It leaves the one-room native reader path unchanged. Two added regression cases cover the new behavior; final suite/build/attestation and physical rescan of the guard-containing artifact are recorded in the completion report. The earlier unlocked pass is not substituted for that later artifact's verification.

## Later physical evidence: registration succeeded, then Android redispatched the held tag

On installed and hash/boot-attested build `20260908T003841Z-b746791a`, the user reported **both space registered and an external android tag page**. Native logs confirm a real UID callback and local registration success. System Activity logs then show `stopUidReader`/`disableReaderMode` followed roughly 100 ms later by Android NFC dispatch and external `com.google.android.tag/com.android.apps.tag.TagViewer`. The phone was fully unlocked with NFC reader activation confirmed. This is a separate post-registration native lifecycle defect, not a mock callback or empty-UID failure. The external page paused CamDetect and correctly invalidated its preflight.

The evidence is preserved in `Logs/InstalledDevice/20260908T003841Z-b746791a/phone-postscan-system-log.txt` and `phone-retest.json`. That artifact's NFC outcome is failed end-to-end even though UID registration succeeded. A minimal UID-only native correction must suppress immediate default redispatch of the just-read tag before disabling reader mode, followed by a newly attested physical retest. One-room NFC behavior remains outside the correction.

The subsequent build `20260908T005844Z-eb41d500` was rebuilt, installed with matching SHA-256/boot identity, and physically retested. Its matching real Pi preflight passed. A tag registered, native `ignore` was accepted before reader disable, and the user confirmed CamDetect stayed visible while holding the tag for five seconds. No external NFC Activity launch appeared in the captured log; Save & next advanced to unregistered space2. This later pass is separately preserved in that build's `phone-retest.json` and the completion report; the b746791a failure remains unchanged.
