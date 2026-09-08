# Production command ownership, NFC acknowledgement, and attested installation

> Historical snapshot: this report records the earlier `NfcDeviceValidation`
> repair and builds through `20260908T005844Z-eb41d500`. Its source-preservation,
> test-count, local-only and artifact claims describe that increment, not the
> current capture implementation. The sole recommended procedure for current
> device testing and recovery is the
> [NFC session and capture validation guide](nfc-session-capture-validation.md).
> Do not use the older APK, menu or installation command below for capture testing.

## Physical failure and demonstrated root cause

The physical test reported by the user **failed**. The phone displayed Bluetooth Connected, Detection server Ready, Wi-Fi sniffer Attached, and Network capture Starts with Detection. Run connection test appeared to succeed without a demonstrated Raspberry Pi response. Registration displayed **WAITING FOR MOCK TAG**. Scanning a real tag opened Android's **New tag collected / Empty tag** page and did not register it in CamDetect. These observations remain failures; earlier source checks, isolated tests, and APK inspection did not establish the installed button path.

The [pre-edit ownership audit](production-command-ownership-audit.md) records actual serialized buttons, component fileIDs, script GUIDs, bindings and lifecycle order. It demonstrated:

- **Deployment ambiguity:** ordinary Build Settings launch MultiRoomPrototype; the previous dedicated command built MultiRoomStudy. The previous APK had no unique build ID/version/product label or installation attestation. Before replacement, adb pulled the currently installed base APK. Its SHA-256 is `0b0c6bb8d1235051a17fe58ebc47bb2e1621e8e6123f04baff868f472f475974`, with label `camdetectRpi`, version `0.1`/`1`. Unity WebExtract inspection found **only Assets/Scenes/MultiRoomPrototype.unity**. It differs from the previous dedicated validation APK SHA-256 `f57fa274d56b07040c2c227b7e704982d5e3eea2606b32e46d3e6d8089b5fbeb`. Thus a **wrong APK is demonstrated on the connected phone before replacement**, consistent with the reported mock UI. This identifies the pulled installation, without inventing a historical boot log for the original failed scan. Evidence: `Logs/CommandOwnership/preinstall-inspection.json`, `preinstall-badging.txt`, and `preinstall-base.apk`.
- **Mixed responsibilities:** the shared presenter owned navigation, setup mutation, mock registration and footer commands, and delegated selected operations to the coordinator. It could create a fallback coordinator and replaced footer listeners while rendering. The coordinator also constructed a mock session service in Production.
- **Premature NFC waiting:** the service entered waiting before native `enableReaderMode` acknowledgement. The bridge's acknowledgement did not reach the input/service/UI, and there was no acknowledgement timeout.

The audited Connection and Registration buttons each had **one effective runtime listener and zero persistent listeners before editing**. The coordinator did not attach a second Button listener. A duplicate-listener/listener-order race was therefore **not demonstrated**. This report preserves that distinction. The pre-replacement installed-APK inspection resolves the present deployment ambiguity: the phone had the Prototype build. The repair additionally removes mixed ownership and premature NFC waiting, and adds exact installed-runtime attestation for the replacement.

Completion status: **Ready for attested production-path phone retest**. Installation attestation and physical NFC/RFCOMM tests are separate evidence; their final results are recorded below.

## Repository and preservation boundary

Only `CamDetectMobile` is changed. Required branch: `Android+RPi&localServer`. HEAD: `310e2fb8aa606b21ac6526caf32620c072180c4a` (`Multi-room UI created`). Work remains uncommitted, with preexisting UI/NFC/protocol-v2 changes preserved. Final working-tree check: branch and HEAD unchanged; 52 task-created/modified files, no removals; preexisting changes preserved and no commit created.

`detection-server` remains on `sniffing-on-rpi-ble`, HEAD `3a21b99fca764222b0e362a13d03243895a8d5a0`, retaining its previous uncommitted protocol-v2 work. This task makes no server edits. Initial status and byte baselines are in `Logs/CommandOwnership/`.

Protected files/behavior include `RpiIntegration.unity`, the one-room TimerManager/ActionSignalSourceSelector/NfcDoorScanActionSignalSource/NfcActionStateMachine, `CamDetectRfcommClient.java`, existing RFCOMM framing and operation names, protocol-v2 contracts/fixtures, and capture/analysis code. Final comparisons appear below.

## Presenter and active command owners

The shared presenter retains its original name/GUID for scene-reference compatibility, with responsibilities equivalent to the requested `MultiRoomUiPresenter`.

| Role | Source and GUID | Scene/runtime ownership |
|---|---|---|
| Presentation shell | `Assets/Scripts/MultiRoomPrototype/MultiRoomPrototypeController.cs`; `e24d3d12525047d8a1bbce20219c6cc1`; authoredVersion 4 | One presenter per scene; serialized screens, controls, labels and forwarding table |
| Production command sink | `Assets/Scripts/MultiRoomPrototype/MultiRoomStudyCoordinator.cs`; `d8b1d830770c55042ad669ce582d3197` | MultiRoomStudy only; Production/NfcDeviceValidation |
| Mock command sink | `Assets/Scripts/MultiRoomPrototype/MultiRoomMockFlowController.cs`; `8c1a426614284df690d16e50e79d06f6` | MultiRoomPrototype only; accepted mock flow |
| Production preflight | `Assets/Scripts/MultiRoomStudy/MultiRoomProductionConnectionService.cs`; `5ad870e10971b684a8b679915cb4d791` | One service under `MultiRoomStudy/ProductionServices` |
| Production NFC provider | `Assets/Scripts/MultiRoomStudy/MultiRoomNfcServiceProvider.cs`; `b57af80efac95d60a4a37920a0b214b0` | One provider resolving one AndroidNfcTagInput |
| Existing NFC bridge | `Assets/Scripts/NFC/NfcBridge.cs`; `60ac11b8f2684511a66f2e4e3991b9de` | One receiver at `MultiRoomStudy/ProductionServices/NfcBridgeReceiver` |
| Generated identity | `Assets/Scripts/MultiRoomPrototype/MultiRoomBuildIdentity.cs`; `c77a5c93f7c64bdebbe02fde8f0acdf3` | Injected into the generated player scene only |

Both active Study presenter and command sink are attached at `MultiRoomStudy/Canvas`. The source Study Canvas retains presenter component fileID `1561503022` and production coordinator fileID `2000000001`; the production connection reference is component `1006991732`. The typed command interface and enum are in `MultiRoomUiCommands.cs`. `MultiRoomFlowControllerCore.cs` and `MultiRoomUiOwnership.cs` contain the owner implementation; its `MultiRoomFlowPresentation` helper builds view state and setup commands but owns no Unity listener.

`AndroidNfcTagInput` is a managed input instance, not a MonoBehaviour. Its unique production resolution is audited through the provider. `MultiRoomNfcPresenter.cs` and `MultiRoomStudyNfcCoordinator.cs` are implementation/partial files, not additional scene command owners. Responsive layout, screen views, row views and TMP/UI components remain presentation objects. Full active-component inventory: [authored component inventory](production-command-ownership-audit.md#authored-active-component-inventory).

The presenter has no mode selection, mock factory, Bluetooth/Android access, mock tag assignment or independent state advancement. It accepts one `IMultiRoomUiCommandSink` for its lifetime; a different second sink blocks and throws, and a missing sink blocks. Mock connection/session construction lives in the mock controller. Unsupported/unwired Production work resolves unavailable behavior, with no mock fallback.

Dynamic participant-defined spaces, stable IDs, Version A screens and responsive layout remain in use. MultiRoomPrototype contains its sole mock owner, no enabled production coordinator, and does not activate Android NFC input.

## Exact button ownership before and after

| Serialized participant button | Before repair | After repair |
|---|---|---|
| `MultiRoomStudy/Canvas/SafeArea/ScreenHost/ConnectionScreen/ScrollView/Viewport/Content/RunConnectionTestButton`, Button `874564102` | Presenter Awake/WireSerializedControls attached RunConnectionTest, delegating to coordinator preflight | One presenter listener forwards typed RunConnectionTest to MultiRoomStudyCoordinator, then the actual MultiRoomProductionConnectionService |
| `MultiRoomStudy/Canvas/SafeArea/Footer/SecondaryButton` while Registration is active; prefab `dce7d97e21a6884469da90099645bbe2`, Button `2758635326525617912` | Footer/NFC render replaced its listener with RegisterCurrentArea, which branched by stage and delegated | One presenter listener forwards BeginNfcRegistration to MultiRoomStudyCoordinator, then the real NFC service/input/bridge |

Both buttons have **zero persistent listeners and one effective forwarding listener**. Rendering updates intents/view state without adding or replacing listeners. Re-entry and scene reload are covered by actual-scene tests. Only the shared presenter calls the central runtime listener binder; other controllers do not compete through RemoveAllListeners/AddListener.

Before repair, coordinator source execution order was -900 and presenter order was 0. The current solution does not depend on relative Awake order: forwarding requires an audited sink. The owner initializes in Start after Awake, before accepting commands.

Development command-log examples:

```text
[MultiRoomCommand] scene=MultiRoomStudy mode=Production command=RunConnectionTest sink=MultiRoomStudyCoordinator space_id=<stable-id> generation=<n>
[MultiRoomCommand] scene=MultiRoomStudy mode=Production command=BeginNfcRegistration sink=MultiRoomStudyCoordinator space_id=<stable-id> generation=<n>
```

These are format examples, not device observations.

## Runtime fail-closed checks and visible identity

Production requires the active scene MultiRoomStudy; exactly one active presenter; one MultiRoomStudyCoordinator sink bound to it; selected Production mode without a mock lock; stage NfcDeviceValidation; one actual production connection service; one active production NFC provider; one resolved production AndroidNfcTagInput; and one valid NfcBridge. Mock owners/connections/inputs, duplicate or missing dependencies, incorrect references and persistent command listeners block the flow. The temporary validation-copy name is allowed only in Editor validation, which activates the copy then restores the prior active scene in finally.

Failure displays a blocking red configuration screen with a bounded code, disables Continue/Connection/Registration and other commands, cancels active work, and logs concrete types. Active Production TMP text is checked after render and during runtime. Prohibited mock/prototype text and unsupported sniffer/capture claims cause a production-integrity block. Logs are emitted for commands/state errors, not every frame.

The non-hideable Development banner derives from actual mode/stage and embedded identity: `PRODUCTION · NFC VALIDATION · <build-id>` or `MOCK PROTOTYPE · <build-id>`. Tapping toggles only the expanded panel. That panel shows build/commit/version, actual scene/sink/services, bridge/input state, NFC generation/source/masked fingerprint, preflight response evidence and forced-failure state. Source/Editor runs without an embedded identity report `unbuilt-editor`; the install script rejects that value.

## Connection service and negative paths

The actual button path is presenter forwarding listener -> `IMultiRoomUiCommandSink.RunConnectionTest` -> `MultiRoomStudyCoordinator` -> `MultiRoomProductionConnectionService` -> existing RFCOMM transport.

Read-only preflight remains `EnsureConnected -> server_info -> validate service/UUID/protocol -> sniffer.status -> require status=stopped`. Expected service is `CamDetectRfcommDebug`; UUID is `8f2f6a20-4b7a-4f7a-9f5b-2f8f3d9f4c21`. Bluetooth Classic framing, top-level token placement and existing operations are preserved. Optional request/response observers expose evidence at the existing client boundary; they do not replace wire builders or authentication.

Clicking immediately clears readiness, disables Continue, displays Checking, and starts a fresh generation/request identity. A cached connection is insufficient. Both matching responses are required. Failure, timeout, disconnect, cancellation and late callbacks cannot preserve old success; startup begins unverified. No MockConnectionStatus supplies Production readiness.

| Production status row | Supported text |
|---|---|
| Bluetooth RFCOMM | Checking / Connected / Failed |
| Detection server | Checking / Ready / Failed |
| Capture process | Checking / Stopped / Unexpected state / Failed |
| Sniffer hardware | Not checked by this preflight |
| Network capture | Not started |

This check cannot prove Wi-Fi hardware attachment; **Wi-Fi sniffer Attached** is prohibited. No capture starts. Diagnostics record service, generation, both request/response IDs, server service/UUID/protocol, round-trip duration and last verified UTC. Participants do not see tokens, full MAC addresses or raw JSON.

`ForcePreflightFailureForDevelopment` defaults false, exists only in Editor/Development behavior, is visible in diagnostics, and fails before sending any RFCOMM request. It cannot create success. Tests cover never-returning hardware, failures that remain failed, stale previous success and late generations through the real serialized button.

## Registration, native acknowledgement and empty tags

The actual Register path is presenter -> `IMultiRoomUiCommandSink.BeginNfcRegistration` -> `MultiRoomStudyCoordinator` -> `MultiRoomNfcActionMethodService.ArmRegistration` -> `AndroidNfcTagInput.Begin` -> existing `NfcBridge.StartUidReader` -> `com.wispr.nfc.NfcUnityBridge.startUidReader`.

Registration initially displays **Ready to register**. Pressing Register with valid preflight creates a fresh generation/native operation ID and displays **Starting NFC reader**. Waiting is not displayed until native activation acknowledgement.

Java enables reader mode on the UI thread for the current Unity Activity and sends its existing reader-state acknowledgement with that operation ID after successful activation. `NfcBridge.OnUidReaderEnabled` reaches `AndroidNfcTagInput`, which forwards the checked operation as `INfcTagInput.ReaderEnabled(generation)`. The service verifies generation, active window and deadline before showing **Waiting for NFC tag**. Activation failure or a **three-second acknowledgement timeout** fails and disables reading. Old or late acknowledgements cannot arm another operation, including a late acknowledgement arriving before the next health tick.

The existing native UID reader uses `Tag.getId()` and `FLAG_READER_SKIP_NDEF_CHECK`; NDEF content is unnecessary. It neither writes/formats tags nor launches another Activity. Existing one-room `startReader` behavior remains preserved. This repair propagates the acknowledgement and adds bounded reader diagnostics to the established native mechanism.

Accepted callbacks require the current operation ID, `callbackSource=android_reader_mode`, the validated Unity receiver, active reader and matching generation. They register the current stable space, display **Space registered**, show a masked fingerprint and enable Save. Success disables reading until another explicit Register press. No mock TagId is generated. Local duplicate/replacement rules remain intact.

Back, cancel, space change, pause, disconnect and teardown invalidate operations and stop reading. Resume does not automatically re-arm; queued callbacks cannot register a different space. Native Activity pause also disables reading. Logs include short operation ID, enable success, tag ID length, callback dispatch and disabled reason under `CamDetectNfc`; complete UIDs are not logged.

Android's external **New tag collected / Empty tag** page means CamDetect's intended foreground reader did not own that scan. Empty NDEF does not disqualify a tag from this UID reader. The correct retest checks installed identity, foreground Activity, explicit registration arm and acknowledgement, rather than treating the external page as NFC success or declaring empty tags unsupported.

### Keyguard prerequisite found on the attested phone

An additional physical retest on the attested build `20260908T002435Z-ba7a00eb` initially produced no tag response despite Unity being in the foreground and Java reporting reader-mode activation. Android's system state showed NFC `ON_LOCKED`, `mEnableReader:false`, and Keyguard `showing=true`, `occluded=true`, `inputRestricted=true`. The user believed the phone was unlocked because the app was visible; the system evidence showed its Activity covering the still-present lock screen. Android documents that `isKeyguardLocked()` remains true when an Activity obscures Keyguard. [Android KeyguardManager reference](https://developer.android.com/reference/android/app/KeyguardManager#isKeyguardLocked()).

After returning Home and the user completing the phone's PIN/fingerprint unlock, system NFC became `ON_UNLOCKED` with `mEnableReader:true`. The next physical scan emitted native `idLength=7`, dispatched the Unity callback, registered the space, and disabled reading with `reason=managed_end`. The UI showed only the masked identifier `Tag ...2A81`; the user confirmed **Space registered**. This is a demonstrated physical tag-registration pass on build **ba7a00eb**. Evidence is in that build's `nfc-system-state.txt`, `phone-command-log.txt`, `phone-tag-registered.png` and `phone-retest.json` under `Logs/InstalledDevice/20260908T002435Z-ba7a00eb/`. It does not change the original wrong-APK failure into a pass.

The UID-only native path now checks `KeyguardManager.isKeyguardLocked()` before enabling reader mode. If Keyguard is present, it clears the operation, keeps reading disabled, and returns the bounded `device_locked` state instead of acknowledging readiness. The existing bridge/input/service chain preserves that specific code and displays **Unlock the phone fully, return to CamDetect, then press Register NFC tag again.** Unknown native errors remain generic; no PIN, fingerprint or raw UID is requested or logged. The one-room `startReader` path is untouched.

The new guard has two added EditMode regression cases. Build b746791a included it and passed installation attestation and unlocked native activation; its later external-page failure is a separate post-registration defect, recorded below. The ba7a00eb result establishes only that earlier artifact's observed registration success.

### Preventing default dispatch of the just-read tag

The b746791a physical failure showed Android redispatching a held tag immediately after successful registration stopped reader mode. The UID-only native bridge now retains the actual `Tag` with its operation before dispatching to Unity. Stop atomically invalidates the operation and snapshots that matching tag. On the UI thread, it verifies that no newer arm owns the reader, calls `NfcAdapter.ignore(tag, 1000, null, null)`, and then disables reader mode. Repeated stop calls cannot clear the first stop's captured tag; stale callbacks cannot associate an old tag with a newer operation. Logs record ignore acceptance before reader disable, without the UID.

Android's ignore API suppresses the same tag while it remains in range; 1000 ms is the minimum removal interval before redispatch, not a delayed registration or a fixed period of continued reading. A false return means the tag is no longer available to ignore. Different tags or random UIDs have documented limits, so physical evidence is still required. The existing one-room reader/NDEF methods remain unchanged. [Android NfcAdapter.ignore reference](https://developer.android.com/reference/android/nfc/NfcAdapter#ignore(android.nfc.Tag,%20int,%20android.nfc.NfcAdapter.OnTagRemovedListener,%20android.os.Handler)).

## Historical build and installation attestation

This earlier stage used Unity **2022.3.37f1** and **CamDetect > Multi-Room > Build NFC Validation Development APK**. The archived command and paths below identify that artifact only. Current capture testing uses the dedicated **Build NFC Capture Validation APK** command and capture installer in the [current guide](nfc-session-capture-validation.md). Ordinary Unity Build And Run can launch the mock prototype and is unsuitable for either validation stage.

`Assets/Editor/MultiRoomNfcValidationBuild.cs` validates source mode/stage/ownership and supplies only MultiRoomStudy to a Development Android APK build. It generates a timestamp plus random build ID, requires the current Git short commit, temporarily sets label **CamDetect NFC Validation**, version `nfc-validation-<build-id>`, and a verifiable versionCode. Product/version/code and APK/AAB setting are restored in finally, including failure. Ordinary Build Settings are untouched. Serialized inactive ProductionServices are activated by the owner before the validator checks their runtime hierarchy readiness.

`OnProcessScene` injects `MultiRoomBuildIdentity` only into the generated player scene. Fields are `build_id`, `git_commit`, `scene`, `mode`, `stage`, `application_id`, `version_name`, `version_code`, `apk_path`, and `built_utc`. Duplicate identities cannot attest; diagnostic callers receive copies. The final APK SHA-256 is added after building to an atomic JSON sidecar.

Artifacts are `Builds/NfcValidation/CamDetect-NfcValidation-Development.apk`, matching `.build.json`, and supplemental `.build.txt`.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Tools/Install-NfcValidation.ps1
```

Supply `-AdbPath` if needed. Default `adb install -r -d` preserves saved Bluetooth settings. **`-CleanInstall` explicitly uninstalls and deletes app data**. Optional APK/sidecar paths permit copies only when hashes and embedded identity match.

The script pulls with `adb pull -Z` and retries transient transfer failures up to three times. Controlled checks found early adb exits when overwriting a pre-created temporary file, while the same exact APK pulled successfully to an absent destination. The verifier now removes only its own temporary file before each pull. Disabling compression alone was not a proven cure. A completed transfer must still match the full expected SHA-256. Hash or transfer failures remain blocking. The script validates the local hash, requires one authorized device, installs the exact APK, verifies installed versionName/versionCode, resolves `pm path`, pulls/hashes the installed base APK, clears logcat, force-stops the package, resolves/launches its launcher Activity, and waits for boot evidence restricted to that package's PID. Wrong versions/hash/build/type, split/missing packages, blocked runtime integrity and timeout fail. Only explicit device permission denial can make the installed-file hash unavailable; this produces a warning and evidence field while exact version/runtime checks remain mandatory. Other pull failures fail.

Required startup log format:

```text
[MultiRoomBoot] build_id=<generated-id> commit=<short-commit> scene=MultiRoomStudy mode=Production stage=NfcDeviceValidation command_sink=MultiRoomStudyCoordinator connection_service=MultiRoomProductionConnectionService nfc_service=MultiRoomNfcServiceProvider input=AndroidNfcTagInput bridge_count=1 runtime_integrity=passed
```

The same ID appears on the phone. `Logs/InstalledDevice/<build-id>/boot-log.txt` and `attestation.json` record identity and installed-hash verification availability. A new attempt removes stale success evidence. These files do not imply physical NFC or Raspberry Pi success. See [tool usage](../../Tools/README-NfcValidation.md).

## Final artifact and automated evidence

| Item | Result |
|---|---|
| Build ID | 20260908T005844Z-eb41d500 |
| Git short commit | `310e2fb` |
| APK path | `Builds/NfcValidation/CamDetect-NfcValidation-Development.apk` |
| APK SHA-256 | fd1063f6f592c5420cf3cb09ac501ae4fa1de596672547b0e904d44ffe5118ea |
| Application ID | com.Rf.camdetectRpi |
| Product label | `CamDetect NFC Validation` |
| Version name/code | nfc-validation-20260908T005844Z-eb41d500 / 210992324 |
| Build UTC | 2026-09-08T00:58:44.3744126Z |
| Full EditMode | 230/230 passed (0 failed, 0 skipped) |
| Full PlayMode | 59/59 passed (0 failed, 0 skipped) |
| Actual-scene button tests | 13/13 passed, included in PlayMode total; real serialized buttons and real production services, hardware-boundary fakes only |
| Production-integrity validator | Passed before dedicated build |
| Android Development build | Succeeded using Unity 2022.3.37f1; 83,163,600 bytes; ARM32 and ARM64 |
| APK content inspection | 19/19 checks passed, including sole Study scene, embedded identity/stage, product/version, NFC bridge/methods/permission, RFCOMM class, one UnityPlayerActivity and debuggable flag |
| Offline install-script tests | **27 passed; no real adb calls** |
| Native UID lifecycle harness | 8/8 passed against the actual Java source with Android boundary stubs; Android/Unity javac passed |
| Evidence paths | Logs/CommandOwnership/editmode-tag-release.xml; playmode-tag-release.xml; android-build-tag-release.log; apk-inspection/inspection.json |

`MultiRoomActualProductionButtonsTests.cs` adds 13 actual-scene scenarios. They load serialized Study through Awake/OnEnable/Start, dispatch actual UI button events, keep the real production coordinator/service/provider/input, and fake only RFCOMM/native hardware. They cover one production call, zero mock calls, Checking/failure/readiness invalidation, production labels, Starting versus acknowledged Waiting, UID registration, Back/pause and listener stability. Prototype scene tests retain its sole mock owner and no Android activation.

`MultiRoomProductionOwnershipIntegrityTests.cs` covers invalid/multiple owners, persistent command listeners, duplicate/misconfigured dependencies and prohibited active production text, including whitespace-normalized variants. Four identity tests cover Unity serialization, snapshot isolation, absent identity and duplicates. PowerShell tests cover artifact/device/version/hash/boot failures, replacement versus clean install, runtime integrity and permission-restricted pulls. Final suite counts above include existing one-room/prototype/protocol-v2 tests.

Final APK inspection checks only Study in the scene list, embedded identity and Production/NfcDeviceValidation, distinct product/version, existing RFCOMM Java client, one NFC bridge with startUidReader/stopUidReader, NFC permission, one UnityPlayerActivity and Development debuggable flag. Inspection does not prove physical button routing. The Gradle copy of `NfcUnityBridge.java` exactly matched final source SHA-256 `08845ab7eee0348edc97320960a3cc4507248c330087ab7f4b55b1a1722b0548`; evidence is in `Logs/CommandOwnership/native-compile/final-gradle-source.json`. Earlier **205 EditMode / 46 PlayMode** results and old APK hash belong to the preceding repair and are not substituted for current results.

## Physical evidence and remaining retest

The final build **20260908T005844Z-eb41d500** passed installed version, full APK SHA-256 and package-PID runtime attestation on the physical Pixel 3a at `2026-09-08T01:00:01.9269176Z`. Replacement installation preserved saved Bluetooth configuration. Actual boot observation:

```text
[MultiRoomBoot] build_id=20260908T005844Z-eb41d500 commit=310e2fb scene=MultiRoomStudy mode=Production stage=NfcDeviceValidation command_sink=MultiRoomStudyCoordinator connection_service=MultiRoomProductionConnectionService nfc_service=MultiRoomNfcServiceProvider input=AndroidNfcTagInput bridge_count=1 runtime_integrity=passed
```

**Real Raspberry Pi RFCOMM preflight: PASSED on this exact APK.** The actual Connection button emitted one RunConnectionTest and one production preflight. Matching `server_info` request/response ID was `b2556523ec524cc48ea504fa6c10e219`; matching `sniffer.status` ID was `783aae708b204d1f860fce54193276af`. Service `CamDetectRfcommDebug`, shared UUID and existing protocol were verified; capture status was stopped. Round trip was 3199.2 ms; last verified UTC `2026-09-08T01:00:37.2703460Z`. No capture operation was sent.

**Physical NFC registration and held-tag release: PASSED on this exact APK.** Android showed `ON_UNLOCKED` and `mEnableReader:true` after the actual Register button invoked one native start and acknowledged generation 2. The tag produced one native seven-byte UID callback, masked display and registration success. Logs show device-local `09:01:00.980 registration=success`, `.989 held tag ignore accepted=true`, and `09:01:01.014 reader disabled reason=managed_end`. The user held the tag in place for five seconds and confirmed **Space registered; CamDetect stays visible**. The captured system log contains no subsequent NFC root/TagViewer launch, and UnityPlayerActivity remained the resumed Activity. The actual Save & next button then advanced to space2, showing Ready to register and no assigned tag.

Final evidence is under `Logs/InstalledDevice/20260908T005844Z-eb41d500/`: `attestation.json`, `boot-log.txt`, `phone-retest.json`, `phone-command-log.txt`, `phone-postscan-system-log.txt`, `phone-postscan-activity.txt`, `nfc-system-state.txt`, `phone-connection-final.png`, `phone-nfc-waiting.png`, `phone-tag-registered.png` and `phone-save-next.png`. Installation-only attestation booleans remain historical; `phone-retest.json` records the subsequent hardware tests. The native lifecycle harness results and reproducible stub sources are under `Logs/CommandOwnership/native-compile/held-tag-harness/`; its eight cases cover immediate Unity stop, repeated stop, newer arm, no-tag cancellation, ignore false/exception, stale enable completion/failure and locked activation. These native boundary tests do not substitute for the physical result above.

### Preserved earlier failure on b746791a

Build `20260908T003841Z-b746791a` passed installed hash/version/boot attestation at `2026-09-08T00:46:28.4363650Z`. Its actual Connection button received matching `server_info` request/response `174505cd1a1c4bbb9512381f95919369` and `sniffer.status` request/response `5ddeabb6ebc24553ac8c0daba920b896`. Service, shared UUID, protocol and stopped status were verified. Round trip was 3065.4 ms; verified UTC `2026-09-08T00:50:26.6689710Z`. No capture operation was sent.

Its physical NFC result is **failed end-to-end, despite successful UID registration**. Android reported `ON_UNLOCKED`, native reader activation succeeded, and a physical scan delivered a seven-byte UID, masked display and `registration=success`. The user reported **both space registered and an external android tag page**. System logs establish the sequence: registration at device-local `08:50:54.813`, managed reader disable at `.847`, NFC root Activity at `.948`, and external TagViewer at `08:50:55.004`. The external page paused CamDetect and invalidated preflight. Returning the reader to Android while the just-read tag remained present exposed it to default dispatch. This is a demonstrated additional native lifecycle defect; this artifact is not an end-to-end physical NFC pass.

Evidence is preserved under `Logs/InstalledDevice/20260908T003841Z-b746791a/`: `attestation.json`, `boot-log.txt`, `phone-command-log.txt`, `phone-postscan-system-log.txt`, `nfc-system-state.txt`, `phone-retest.json` and screenshots. The postscan screenshot was taken after returning from the external page and is named `phone-after-external-page-return.png`; it does not show the transient registration success. 

The final eb41d500 retest above verifies the correction without rewriting this earlier failure as passed.

### Remaining physical-device matrix

The final artifact's installed identity, real Pi response, acknowledged native activation, tag registration, held-tag behavior and Save & next were tested physically. Broader device cases remain: gateway unavailable and connection loss; duplicate/replacement tags; Back and pause/resume during different operation stages; scene reload and repeated scans across tag/device models. Automated tests cover these command/state boundaries; they are not claimed as completed physical tests. For later builds, repeat exact installation attestation and compare the persistent banner ID before testing. Fully dismiss Keyguard, explicitly arm registration, and remove a previously read tag from range for at least one second before scanning it again.

## Final preservation checks and changed-file inventory

At the historical increment documented here, no session creation, protocol-v2, capture start/stop, upload or terminal runtime calls were introduced; its NFC action validation and registration stayed local. The later `NfcSessionCaptureValidation` stage now wires create/capture/matrix/event/terminal operations and durable recovery. Analysis and results remain unwired. Follow the [current guide](nfc-session-capture-validation.md), including capture-only gateway startup and independently verified capture shutdown.

Production participant commands resolve to the sole production owner with no mock fallback; Prototype keeps its separate mock owner. Final protected-source comparison: All 82 nonignored detection-server files and file inventory match task-start bytes. Protected one-room files, RpiIntegration scene, RFCOMM Java client and protocol source match task-start SHA-256. Study scene itself is byte-identical. Ordinary PlayerSettings, Build Settings, OpenXR settings and fallback font restored to their task-start copies.

Expected unchanged `RpiIntegration.unity` SHA-256: `76a8cb787906a102b70d32c2418446b290e5063ad1ee2784d8e4be2ddb51ea09`. Every nonignored detection-server file and its inventory must match the starting baseline. Generated settings/font drift is restored to task-start bytes, including preexisting user edits.

Every created/modified task file, including Unity metadata and excluding ignored artifacts, is supplied by the final workspace comparison:

| Change | File |
|---|---|
| Modified | `Assets/Editor/MultiRoomNfcValidationBuild.cs` |
| Modified | `Assets/Editor/MultiRoomStudySceneBuilder.cs` |
| Modified | `Assets/Plugins/Android/NfcUnityBridge.java` |
| Modified | `Assets/Scenes/MultiRoomPrototype.unity` |
| Modified | `Assets/Scripts/MultiRoomPrototype/Editor/MultiRoomPrototypeSceneBuilder.cs` |
| Created | `Assets/Scripts/MultiRoomPrototype/MultiRoomBuildIdentity.cs` |
| Created | `Assets/Scripts/MultiRoomPrototype/MultiRoomBuildIdentity.cs.meta` |
| Created | `Assets/Scripts/MultiRoomPrototype/MultiRoomFlowControllerCore.cs` |
| Created | `Assets/Scripts/MultiRoomPrototype/MultiRoomFlowControllerCore.cs.meta` |
| Created | `Assets/Scripts/MultiRoomPrototype/MultiRoomFlowPresentation.cs` |
| Created | `Assets/Scripts/MultiRoomPrototype/MultiRoomFlowPresentation.cs.meta` |
| Created | `Assets/Scripts/MultiRoomPrototype/MultiRoomMockFlowController.cs` |
| Created | `Assets/Scripts/MultiRoomPrototype/MultiRoomMockFlowController.cs.meta` |
| Modified | `Assets/Scripts/MultiRoomPrototype/MultiRoomNfcCore.cs` |
| Modified | `Assets/Scripts/MultiRoomPrototype/MultiRoomNfcPresenter.cs` |
| Created | `Assets/Scripts/MultiRoomPrototype/MultiRoomPreflightTransport.cs` |
| Created | `Assets/Scripts/MultiRoomPrototype/MultiRoomPreflightTransport.cs.meta` |
| Modified | `Assets/Scripts/MultiRoomPrototype/MultiRoomPrototypeController.cs` |
| Modified | `Assets/Scripts/MultiRoomPrototype/MultiRoomPrototypeMockAdapters.cs` |
| Modified | `Assets/Scripts/MultiRoomPrototype/MultiRoomPrototypeSpaceRowView.cs` |
| Modified | `Assets/Scripts/MultiRoomPrototype/MultiRoomStudyCoordinator.cs` |
| Modified | `Assets/Scripts/MultiRoomPrototype/MultiRoomStudyNfcCoordinator.cs` |
| Created | `Assets/Scripts/MultiRoomPrototype/MultiRoomUiCommands.cs` |
| Created | `Assets/Scripts/MultiRoomPrototype/MultiRoomUiCommands.cs.meta` |
| Created | `Assets/Scripts/MultiRoomPrototype/MultiRoomUiOwnership.cs` |
| Created | `Assets/Scripts/MultiRoomPrototype/MultiRoomUiOwnership.cs.meta` |
| Created | `Assets/Scripts/MultiRoomPrototype/MultiRoomUnavailableSessionService.cs` |
| Created | `Assets/Scripts/MultiRoomPrototype/MultiRoomUnavailableSessionService.cs.meta` |
| Modified | `Assets/Scripts/MultiRoomStudy/AndroidNfcTagInput.cs` |
| Modified | `Assets/Scripts/MultiRoomStudy/MultiRoomNfcServiceProvider.cs` |
| Modified | `Assets/Scripts/MultiRoomStudy/MultiRoomProductionConnectionService.cs` |
| Created | `Assets/Scripts/MultiRoomStudy/MultiRoomRfcommPreflightTransport.cs` |
| Created | `Assets/Scripts/MultiRoomStudy/MultiRoomRfcommPreflightTransport.cs.meta` |
| Modified | `Assets/Scripts/NFC/NfcBridge.cs` |
| Modified | `Assets/Scripts/ServerRelated/BluetoothMonitorServerClient.cs` |
| Created | `Assets/Tests/MultiRoomPrototype/MultiRoomBuildIdentityTests.cs` |
| Created | `Assets/Tests/MultiRoomPrototype/MultiRoomBuildIdentityTests.cs.meta` |
| Modified | `Assets/Tests/MultiRoomPrototype/MultiRoomNfcTests.cs` |
| Modified | `Assets/Tests/MultiRoomPrototype/MultiRoomProductionLaunchTests.cs` |
| Created | `Assets/Tests/MultiRoomPrototype/MultiRoomProductionOwnershipIntegrityTests.cs` |
| Created | `Assets/Tests/MultiRoomPrototype/MultiRoomProductionOwnershipIntegrityTests.cs.meta` |
| Modified | `Assets/Tests/MultiRoomPrototype/MultiRoomStudyCoordinatorTests.cs` |
| Modified | `Assets/Tests/MultiRoomPrototype/MultiRoomStudySceneBoundaryTests.cs` |
| Created | `Assets/Tests/MultiRoomPrototype/PlayMode/MultiRoomActualProductionButtonsTests.cs` |
| Created | `Assets/Tests/MultiRoomPrototype/PlayMode/MultiRoomActualProductionButtonsTests.cs.meta` |
| Modified | `Assets/Tests/MultiRoomPrototype/PlayMode/MultiRoomNfcDeviceFlowTests.cs` |
| Modified | `Assets/Tests/MultiRoomPrototype/PlayMode/MultiRoomPrototypeFlowTests.cs` |
| Created | `Tools/Install-NfcValidation.ps1` |
| Created | `Tools/README-NfcValidation.md` |
| Created | `Tools/Test-Install-NfcValidation.ps1` |
| Created | `docs/multi-room/production-command-ownership-audit.md` |
| Modified | `docs/multi-room/production-launch-and-nfc-wiring.md` |

Completion status: **Ready for attested production-path phone retest**.
