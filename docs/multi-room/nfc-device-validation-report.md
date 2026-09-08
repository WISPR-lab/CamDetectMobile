# NFC device-validation implementation report

## Source-of-truth audit

The initial audit used `git status`, `git branch --show-current`, `git rev-parse
HEAD`, and the requested `git grep` patterns. Because the study coordinator,
services and scene were already **untracked**, filesystem searches and scene YAML
inspection supplemented Git's tracked-file results. Existing mobile work was
preserved; no commit or branch change was made.

| Item | Verified source |
|---|---|
| CamDetectMobile branch | `Android+RPi&localServer` |
| CamDetectMobile HEAD | `310e2fb8aa606b21ac6526caf32620c072180c4a` |
| detection-server branch | `sniffing-on-rpi-ble` |
| detection-server HEAD | `3a21b99fca764222b0e362a13d03243895a8d5a0` |
| Active presenter | `Assets/Scripts/MultiRoomPrototype/MultiRoomPrototypeController.cs` |
| Presenter GUID / version | `e24d3d12525047d8a1bbce20219c6cc1` / authoredVersion **4** |
| Active coordinator | `Assets/Scripts/MultiRoomPrototype/MultiRoomStudyCoordinator.cs` |
| Coordinator GUID | `d8b1d830770c55042ad669ce582d3197` |
| Study mode | Mock by default; unlocked explicit Production selection |
| Study stage | `NfcDeviceValidation`, one repetition per target |
| Production connection reference | fileID `1006991732`, existing read-only service |
| Production NFC reference | fileID `2100000004`, `MultiRoomNfcServiceProvider` |
| NfcBridge source | `Assets/Scripts/NFC/NfcBridge.cs` |
| NfcBridge GUID | `60ac11b8f2684511a66f2e4e3991b9de` |
| Scene bridge count | Initially 0; now exactly **1**, under `ProductionServices/NfcBridgeReceiver` |
| Production NFC count | One provider; one pure action-method service owned by coordinator |
| Stale version-2 controller / BuildShell | None found in active source or scene references |
| Fixed Bedroom/Kitchen/Office IDs / area_01 | None in functional multi-room code; fixed-room strings occur only in rejection tests/audits |
| Dynamic spaces | `ConfigureSpaces`, `PrototypeScreen.SpaceCount`, stable `space_XX` IDs |

The frozen prototype remains locked to Mock. Production services remain inactive
in Mock; only the study scene integrates production inputs. Its accepted UI
hierarchy remains authored; NFC-specific labels and recovery controls are applied
only in the explicit validation stage.

## Architecture and behavior

`AndroidNfcTagInput` wraps the existing NfcBridge, without Java/manifest changes.
`INfcTagInput` carries normalized UID, operation generation and delivery identity.
The pure `MultiRoomNfcActionMethodService` owns registration and scan validation;
it implements the existing action-method interface and has no view, transport,
session or persistence dependency. `MultiRoomNfcServiceProvider` is the scene
adapter bridging Unity's predefined assembly to the isolated multi-room assembly.

`MultiRoomNfcTagRegistry` maintains private forward/reverse maps with read-only
snapshots. `MultiRoomNfcActionStateMachine` owns matching, entry/exit state and
debounce. The coordinator alone owns the local schedule, action progression and
retry decisions. The normal four-repetition constant and Mock transitions are
unchanged. The coordinator drives `MultiRoomActionVectorRecorder`; UI never
constructs a vector.

Normalization semantics, registration/action transition tables, atomic replacement,
wrong/unknown recovery, debounce differences from one-room reset, frozen channel
ordering, example vectors, one-Hz sampling, mistake, connection loss and app-pause
behavior are documented in [the device guide](nfc-device-validation-test.md).

Structured events retain unique numeric IDs, UTC and monotonic timestamps,
runtime/stage/method, expected/detected stable IDs and name snapshots, round,
repetition, action index, retry count, NFC state, result and copied vector where
applicable. Event fields and samples are read-only copies. All remain in memory.
The development diagnostic panel is collapsed by default and gated by
`Debug.isDebugBuild` or the explicit development flag. It displays runtime/stage,
preflight, NFC availability/enabled state, screen, expected/active ID, mapping
count, channel order, vector, sample count, last event, masked fingerprint and
retry count. It does not show a token, full UID, participant names or stack traces.

Reader failures abort the current operation and zero the vector. Hardware/enabled
state is rechecked at one-second intervals while armed. Back navigation cancels
registration immediately. Generation and coordinator-context checks reject stale
callbacks even before the next frame. Disable/destroy unsubscribes and zeros the
vector. An active action always restarts from entry after pause or disconnection.

## Boundary evidence

The production device-start branch returns before `IMultiRoomSessionService` is
used. The preexisting session/capture calls remain guarded by Mock mode. There is
no production session implementation. The new NFC classes contain no RFCOMM
client or operation API. The only production transport provider remains the
existing preflight, whose source-boundary tests allow connection, `server_info`
and `sniffer.status` only.

Every new PlayMode scenario installs an `IMultiRoomSessionService` spy and asserts
zero calls in teardown, including completion, stop, reader failure, pause and
connection loss. A separate deterministic source-boundary test rejects all eight
forbidden operation names, transport clients and persistence from the local NFC
implementation. Existing one-room tests and source files remain intact.

## Files changed by this task

Modified existing working files (some were already untracked before this task):

- `Assets/Scenes/MultiRoomStudy.unity`
- `Assets/Editor/MultiRoomStudySceneBuilder.cs`
- `Assets/Scripts/MultiRoomPrototype/MultiRoomPrototypeController.cs`
- `Assets/Scripts/MultiRoomPrototype/MultiRoomPrototypeState.cs`
- `Assets/Scripts/MultiRoomPrototype/MultiRoomStudyCoordinator.cs`
- `Assets/Scripts/MultiRoomPrototype/MultiRoomStudyServices.cs`

Created (each C# file also has a new `.meta`):

- `Assets/Editor/MultiRoomNfcValidationBuild.cs`
- `Assets/Scripts/MultiRoomPrototype/MultiRoomNfcCore.cs`
- `Assets/Scripts/MultiRoomPrototype/MultiRoomNfcPresenter.cs`
- `Assets/Scripts/MultiRoomPrototype/MultiRoomStudyNfcCoordinator.cs`
- `Assets/Scripts/MultiRoomStudy/AndroidNfcTagInput.cs`
- `Assets/Scripts/MultiRoomStudy/MultiRoomNfcServiceProvider.cs`
- `Assets/Tests/MultiRoomPrototype/MultiRoomNfcTests.cs`
- `Assets/Tests/MultiRoomPrototype/PlayMode/MultiRoomNfcDeviceFlowTests.cs`
- `docs/multi-room/nfc-device-validation-test.md`
- `docs/multi-room/nfc-device-validation-report.md`

No task edits to MultiRoomPrototype.unity, RpiIntegration.unity, detection-server,
existing NFC/Java/transport files, manifests, Gradle, Bluetooth permissions, timer,
capture, analysis, packet processing, HTTP or one-room behavior. Existing user
modifications in MultiRoomPrototype, adapters, builders, tests, README and Build
Settings predate this task and are preserved.

## Validation

Final code verification on 2026-09-06:

| Check | Result |
|---|---|
| Complete EditMode suite | **142 passed, 0 failed**: 43 new NFC tests, 94 preserved multi-room tests, 5 preserved one-room NFC tests |
| Multi-room PlayMode suite | **39 passed, 0 failed**: 24 new NFC scenarios, 15 preserved prototype scenarios |
| Android Development APK | **Succeeded**, final source; `Builds/NfcDeviceValidation.apk` (101,946,589 bytes) |
| Real Android NFC | Not tested |
| Real Raspberry Pi preflight | Not tested |
| RpiIntegration SHA-256 | `76A8CB787906A102B70D32C2418446B290E5063AD1EE2784D8E4BE2DDB51EA09` (unchanged) |

Local XML results and logs are under `Logs/NfcValidation/` (ignored build evidence,
not application event persistence). The final Android build log is archived there.
APK SHA-256: `80A000AC6BD470F70DEB107E5D3C7B09262607A114735E5611A7EE8D70DACF08`.
Real Android NFC and a real Raspberry Pi preflight have **not** been performed in this workspace session.
The two physical tags, Android lifecycle/reader behavior, paired-device preflight,
UI readability, logs and absence of new server session directories still require
the combined physical-device acceptance run.

Build Settings remain exactly as recorded in the device guide: enabled prototype
index 0, disabled NFC test, enabled RpiIntegration index 1, disabled RFCOMM debug,
disabled MultiRoomStudy. The explicit development APK builder uses only the study
scene and selects Production in the build's scene copy without changing saved
scene defaults or the Build Settings list.

Final boundary check: `detection-server` has an empty `git status --porcelain`
and its branch/HEAD are unchanged. `git diff --check` passes in CamDetectMobile.
Unity-generated fallback-font/settings drift was restored; protected one-room
and transport files have no diff. No preexisting user edits were discarded.

Status: **Ready for combined Android preflight and two-tag NFC device test**.
