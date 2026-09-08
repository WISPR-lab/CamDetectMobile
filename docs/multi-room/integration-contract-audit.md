# Multi-room integration contract audit

This document records the production boundary discovered by auditing the current
one-room Unity application and the Raspberry Pi backend. It is intentionally an
architecture and protocol audit, not a claim that the multi-room runtime is
complete. This integration increment wires only the real, read-only connection
preflight in `MultiRoomStudy.unity`. It does not start capture, create a detection
session, schedule actions, send an NFC signal, run analysis, or modify
`detection-server`.

Audit snapshot:

- `CamDetectMobile`: branch `Android+RPi&localServer`, audited from commit
  `310e2fb8aa606b21ac6526caf32620c072180c4a`, with the accepted dynamic Version A
  UI in `Assets/Scenes/MultiRoomPrototype.unity`.
- `detection-server`: branch `sniffing-on-rpi-ble`, commit
  `3a21b99fca764222b0e362a13d03243895a8d5a0`, clean during the audit.
- RFCOMM UUID: `8f2f6a20-4b7a-4f7a-9f5b-2f8f3d9f4c21`.
- Wire frame: `uint32_be_json_len + uint32_be_binary_len + UTF-8 JSON + binary`.

Primary source anchors (line numbers are from the audited commits/worktree):

- one-room source wiring: `Assets/Scripts/ServerRelated/ActionCountingMethodSetupUI.cs:21,68-125,323`;
- timer/action/upload flow: `Assets/Scripts/timer/TimerManager.cs:20-31,213-293,325-380,556-618,884-1038`;
- request construction and correlation:
  `Assets/Scripts/BluetoothDebug/RfcommDebugProtocol.cs:10-106,201-212` and
  `Assets/Scripts/BluetoothDebug/BluetoothRfcommClient.cs:208-352,431-444,561-678`;
- Android socket, framing, flush, and read loop:
  `Assets/Plugins/Android/CamDetectRfcommClient.java:182-209,271-305,349-406,407-488`;
- production multi-room preflight:
  `Assets/Scripts/MultiRoomStudy/MultiRoomProductionConnectionService.cs:22-24,80-125,197-228,269-392,450-499,535-588`;
- active Pi entry/dispatch:
  `detection-server/app/rfcomm_gateway.py:3-7`,
  `detection-server/app/rfcomm_debug_gateway.py:13-17,307-417`, and
  `detection-server/app/rfcomm_detection_dispatcher.py:22-185`;
- frame and response envelope:
  `detection-server/app/rfcomm_protocol.py:11,70-114,117-149`;
- session upload storage semantics:
  `detection-server/app/services/camdetect_service.py:190-296`; and
- sniffer state semantics: `detection-server/app/sniffer.py:20-43,52-164`.

## 1. Current one-room architecture

`Assets/Scenes/RpiIntegration.unity` remains the frozen one-room production
scene. Its `Managers` GameObject has serialized instances of:

- `TimerManager` (`Assets/Scripts/timer/TimerManager.cs`, script GUID
  `0c6ce90bc8721413ea4f0800119fb3af`);
- `BluetoothRfcommClient`
  (`Assets/Scripts/BluetoothDebug/BluetoothRfcommClient.cs`, GUID
  `3fcad5182770432fafb4b0c82853becb`);
- `BluetoothMonitorServerClient`
  (`Assets/Scripts/ServerRelated/BluetoothMonitorServerClient.cs`, GUID
  `d8e74fe74a464e5d9c3c6e2e447ced51`);
- the legacy `MonitorServerClient` HTTP client; and
- `ActionCountingMethodSetupUI`
  (`Assets/Scripts/ServerRelated/ActionCountingMethodSetupUI.cs`, GUID
  `68d32eb0b18d46e6b899a43256ca61e4`).

The scene serializes the AR `ActionSignalRecorder` into
`TimerManager.actionSignalSource`, selects `BluetoothRfcomm` transport, and
references the Bluetooth and HTTP clients. `ActionCountingMethodSetupUI` has
`DefaultExecutionOrder(-1000)` and is the authoritative runtime wiring step: in
`ResolveAndWireSources()` it resolves the serialized AR recorder, creates or
finds one `NfcBridge`, one `NfcDoorScanActionSignalSource`, and one
`ActionSignalSourceSelector`, configures the selector with AR and NFC, then calls
`TimerManager.ConfigureActionSignalSource(selector)`. Thus the serialized AR
reference is a bootstrapping reference; the running timer talks to the selector.

The one-room layers are:

1. Unity UI and study timing: `ActionCountingMethodSetupUI` and `TimerManager`.
2. Source abstraction: `ActionSignalSourceBase`, optional capability interfaces,
   and `ActionSignalSourceSelector`.
3. AR/NFC sources: `ActionSignalRecorder` or
   `NfcDoorScanActionSignalSource`/`NfcBridge`.
4. Server facade: `BluetoothMonitorServerClient` for RFCOMM, with
   `MonitorServerClient` retained for HTTP/LAN.
5. Request model and correlation: `RfcommDebugProtocol`, `RfcommResponse`, and
   `BluetoothRfcommClient`.
6. Android transport: `Assets/Plugins/Android/CamDetectRfcommClient.java`.
7. Raspberry Pi gateway: `detection-server/app/rfcomm_gateway.py` delegates to
   `rfcomm_debug_gateway.py`, which uses `rfcomm_detection_dispatcher.py` and the
   shared `camdetect_service.py` service layer.

The multi-room UI is a separate architecture. `MultiRoomPrototype.unity` is the
accepted mock reference and is locked to `MultiRoomRuntimeMode.Mock`.
`MultiRoomStudy.unity` shares the Version A visual hierarchy and can explicitly
select Mock or Production in the Inspector. `MultiRoomStudyCoordinator` owns its
authoritative state and service interfaces; the UI presenter does not depend on
Bluetooth, Java, RFCOMM, `TimerManager`, NFC, QR, or AR types.

## 2. Exact one-room action call chain

The exact order matters: source completion is local and occurs before the later
upload/analysis request. A server response does not complete an NFC action.

1. `ActionCountingMethodSetupUI` builds the method dropdown and calls
   `ActionSignalSourceSelector.TrySelectSource()`. The selected source reports
   its actual `SourceId` and `MethodCondition`.
2. The Start UI button is bound in `TimerManager.Awake()` to `BeginTimer()`.
   `BeginTimerCoroutine()` validates `IActionSignalSourcePreflight`, validates or
   connects the selected server transport, then calls
   `ActionSignalSourceSelector.BeginTracking()`. The selector forwards to its
   selected source.
3. `TimerManager.Update()` reaches `nextEventTime` and calls `FireHint()`.
   `FireHint()` opens the source action window through
   `IActionWindowController.OnActionPrompted(actionIndex)` and displays the
   source-specific prompt.
4. For AR, `ActionSignalRecorder` continuously maps the AR camera displacement
   to the user icon and returns `1` while the icon is inside the one room and `0`
   outside. The participant presses Finish; the button calls
   `TimerManager.OnFinishAction()`.
5. For NFC, the first matching UID in the open window makes
   `NfcActionStateMachine.HandleScan()` return `ActionStarted` and changes the
   scalar signal to `1`. The second matching tap returns `ActionEnded`, changes
   it to `0`, and invokes
   `NfcDoorScanActionSignalSource.OnActionCompleted`.
6. The selector subscribes to the selected source, forwards that event through
   `ActionSignalSourceSelector.OnActionCompleted`, and `TimerManager` handles it
   through `HandleActionCompletedBySource()`.
7. Both the AR Finish path and NFC event path converge at
   `TimerManager.CompleteCurrentAction()`. It closes the source action window,
   increments `actionCountInPhase`, updates the hint UI, and schedules the next
   cooldown or remote check.
8. At a phase-end, or after a later-phase action following
   `postActionAlgoDelay`, `TimerManager.RunRemoteAnalysisCoroutine()` reads the
   selector's accumulated `GetActionSignalStrict1Hz()`, converts the CSV values
   to a flat float32 buffer, calls `health`, creates or reuses a session, and
   sends `session.upload_action`.
9. `BluetoothMonitorServerClient.UploadActionSignal()` enriches metadata and
   creates an `RfcommDebugProtocol.SessionUploadAction()` request.
   `BluetoothMonitorServerClient.SendRequest()` calls
   `BluetoothRfcommClient.SendRequest()` with the generated request ID and
   timeout.
10. On Android, the C# client calls Java `sendRequestJsonOnly()` or
    `sendRequestBase64()`. Java `sendFrameBlocking()` writes the two big-endian
    lengths, JSON, optional binary bytes, flushes the stream, and emits the
    frame-sent callback.
11. The Pi gateway reads the frame and
    `rfcomm_detection_dispatcher.dispatch_request()` dispatches
    `session.upload_action` to `upload_action_binary_service()`. That service
    stores the action array, snapshots the capture, builds the network signal,
    and returns a generated `pair_id` in the normal one-room run.
12. Java `readLoop()` reads the framed response and sends it to Unity through
    `OnBtMessage`. `BluetoothRfcommClient.DispatchResponse()` parses the
    envelope, removes the matching pending request by `id`, and schedules its
    callback on Unity's main-thread queue.
13. `TimerManager` then requests `session.analyze`, polls `session.results`, and
    passes the response to
    `BluetoothMonitorServerClient.TryUpdateSharedMacStateFromResultsJson()`.
    `MonitoringSharedState.OnChanged` refreshes monitoring/TBD UI. Depending on
    timing mode, analysis may run in the background while the next prompt uses
    the most recent completed state.

This call chain proves that `source_id = "nfc_tag"` identifies the counting
mechanism, not a configured room. No stable multi-room identity is carried by
the current chain.

## 3. Exact connection call chain and production preflight boundary

The existing one-room connection path is:

1. `BluetoothMonitorServerClient.EnsureConnected()` resolves saved MAC, UUID,
   token, and interface values, checks `BluetoothRfcommClient.IsConnected()`,
   `HasBluetoothSupport()`, and `HasRequiredPermissions()`, requests
   `BLUETOOTH_CONNECT` when required, then calls `BluetoothRfcommClient.Connect()`.
2. On Android, `BluetoothRfcommClient` loads
   `com.wispr.camdetect.bluetooth.CamDetectRfcommClient` and calls Java
   `connect(mac, uuid)`.
3. Java starts `CamDetectRfcommConnect`, resolves the remote Bluetooth device,
   creates `createRfcommSocketToServiceRecord(uuid)`, calls
   `BluetoothSocket.connect()`, opens input/output streams, and starts
   `CamDetectRfcommRead`.
4. Java emits `OnBtConnected`; the C# component sets
   `LastKnownConnected = true`, queues the event, and
   `EnsureConnected()` observes `IsConnected()` before its bounded deadline.
5. EOF, read error, send error, or explicit disconnect closes the Java socket
   and emits `OnBtDisconnected`. `BluetoothRfcommClient.OnBtDisconnected()`
   clears every pending request with an error. The server facade forwards its
   `OnDisconnected` UnityEvent.

Request IDs are generated in `RfcommDebugProtocol.Build()` as GUIDs. The JSON
contains `id`, `op`, `sent_unix_ms`, optional top-level `token`, and `body`.
`BluetoothRfcommClient` stores callbacks in `pendingRequests` with a deadline,
correlates responses by `id`, reports unmatched/late responses, and expires
requests in `Update()`. `BluetoothMonitorServerClient.SendRequest()` adds a
bounded coroutine wait around that request callback.

The new multi-room boundary is defined in
`Assets/Scripts/MultiRoomPrototype/MultiRoomStudyServices.cs`:

- `IMultiRoomConnectionService` exposes structured preflight state,
  cancellation, timeout participation, and connection-loss notification.
- `IMultiRoomSessionService` defines session/capture lifecycle only; no
  production implementation is invoked in this task.
- `IMultiRoomActionMethodService` defines method identity, registration, action
  validation, and mistake reset only; no production NFC/QR/AR method is invoked
  in this task.
- `IStudyEventLogger` accepts structured local events; the current
  implementation is in-memory and collects no real participant dataset.

`MultiRoomStudyCoordinator` selects Mock or Production explicitly, owns one
`MultiRoomPrototypeState`, prevents concurrent preflights, invalidates a request
generation when the Connection screen is left, ignores late generations,
enforces a coordinator deadline, marshals callbacks to Unity's main thread,
and disables progression on connection loss.

The production adapter is
`Assets/Scripts/MultiRoomStudy/MultiRoomProductionConnectionService.cs`. Its
authorized read-only sequence is:

```text
EnsureConnected
  -> server_info
  -> validate service UUID/protocol response
  -> sniffer.status
  -> require server-reported status == "stopped"
```

It must not call `session.create`, `sniffer.start`, `sniffer.stop`, any upload,
action, detection, or analysis operation. `server_info` and `sniffer.status` are
existing operations; no preflight operation was invented.

The Pi does **not** expose a harmless hardware-readiness check. `sniffer.status`
reports only the process tracked in the gateway's in-memory `_SnifferState`.
It does not verify `wisc_setup.sh`, Wi-Fi hardware, monitor-mode support, or an
independently running/orphaned capture process. Accordingly, the structured
`SnifferReadiness` component is `NotExposed` and non-required; the UI may say
that the server was reached and that it reports capture stopped, but must not
claim that sniffer hardware readiness passed. `server_info.fastapi_present` is
also a constant and does not prove that a separate HTTP listener is running.

## 4. Existing RFCOMM request operations

The active gateway is `detection-server/app/rfcomm_gateway.py`, which delegates
to `rfcomm_debug_gateway.py`. That gateway imports
`rfcomm_detection_dispatcher.py`, not the older standalone
`rfcomm_debug_dispatcher.py`.

| Operation | Exact request body | Response body / behavior |
| --- | --- | --- |
| `health` | `{}` | `ok`, `server_unix_ms`; read-only |
| `server_info` | `{}` | `service`, `uuid`, `protocol`, `server_time`, `fastapi_present`; read-only |
| `ping` | `{}` | `message: "pong"`, `server_unix_ms`, `received_binary_len`; read-only |
| `echo` | Arbitrary object | `echo`, `received_binary_len`; read-only |
| `binary_sha256` | Current app sends `byte_count`, `sha256`, plus binary; the dispatcher computes from the binary and does not validate those body hints | `binary_len`, computed `sha256`, `first_16_bytes_hex` |
| `sniffer.status` | `{}` | `status`, `message`, `interface`, `capture_path`, `pid`, `started_at`, `stopped_at`, `server_unix_ms`; read-only |
| `sniffer.start` | Optional `interface` | Same state fields, plus `sniffer_t0_unix_ms`; starts capture and background analysis warm-up |
| `sniffer.stop` | `{}` | Same state fields plus `server_unix_ms`; stops the tracked capture process |
| `analysis.warmup` | `{}` | `status`, `warmed_up`, `synthetic_call_done`, `elapsed_seconds`, and `message` on handled failure |
| `session.create` | `schema_version`, optional `client_session_id`, optional `notes` | Creates storage and returns `session_id`, `schema_version` |
| `session.upload_action` | `session_id`, `filename`, `metadata`, plus binary | `session_id`, `stored_files`, `ignored_files`, generated `pair_id`, `action_file`, `network_file`, `capture_snapshot_file`, `message` |
| `session.analyze` | `session_id`, optional `incremental`, optional `analyze_new_devices` | Completion/failure payload headed by `session_id`, `status`, `message`; success also reports mode, active pair, counts/profile, elapsed time |
| `session.results` | `session_id`, optional `compact` | Full: `session_id`, `status`, `results`; compact: session/status, `compact`, device/count/MAC summaries, devices, mode/pair/count/profile fields |
| `session.debug_files` | `session_id` | `session_id`, `meta_exists`, `results_exists`, `signal_files`, `upload_pair_count`, `latest_pair_id` |
| `close` | `{}` | Acknowledges and closes the RFCOMM connection |

When the gateway is configured with a token, the active dispatcher exempts only
`health` and `server_info`; every other operation requires the matching
top-level `token`. The debug-gateway document that exempts only `server_info`
describes the older debug dispatcher and is stale relative to the active
detection dispatcher.

## 5. Existing request and response schemas

The shared frame JSON request is:

```json
{
  "id": "client-generated-string",
  "op": "operation.name",
  "sent_unix_ms": 1710000000000,
  "token": "optional-top-level-token",
  "body": {}
}
```

The response envelope is:

```json
{
  "id": "matching-id-or-null",
  "op": "matching-operation",
  "ok": true,
  "status": 200,
  "error": null,
  "body": {}
}
```

Error responses retain the same envelope with `ok: false`, a status such as
400, 401, 404, 413, or 500, and an `error` string. The token is never nested in
`body`.

Dispatcher validation is exact and intentionally small:

- the decoded JSON must be an object; `op` must be a nonempty string;
- `body` may be absent or `null` (both become `{}`), but any present non-object
  value is a 400 error;
- `id` is used for response correlation when it is a string, but the server can
  return `id: null` for malformed or uncorrelatable requests;
- when a gateway token is configured, every operation except `health` and
  `server_info` must carry the exact token at the request top level;
- unknown operations and invalid/coercion failures return 400, a missing
  session returns 404, a token mismatch returns 401, an uncaught handler error
  returns 500, and a frame over the configured limit returns 413;
- the gateway defaults are 65,536 JSON bytes and 4 MiB binary bytes; and
- `session.upload_action` requires nonempty string `session_id` and `filename`,
  an object `metadata`, a basename-only filename, and nonempty binary whose
  length is divisible by four. The bytes are decoded as NumPy `<f4`.

The one-room action upload currently has this effective shape:

```json
{
  "id": "...",
  "op": "session.upload_action",
  "token": "...",
  "body": {
    "session_id": "...",
    "filename": "action.bin",
    "metadata": {
      "schema_version": 1,
      "action_file": "action.bin",
      "filename": "action.bin",
      "tag": "phase-end or post-action",
      "t0_unix_ms": 1710000000000,
      "dt_ms": 1000,
      "sample_rate_hz": 1.0,
      "ReachMaxInterval": false,
      "method_condition": "AR+Button or NFC",
      "source_id": "ar_room_presence or nfc_tag"
    }
  }
}
```

The attached binary is nonempty, little-endian float32, and its byte length must
be divisible by four. The current server parses it as one flat vector.

## 6. Session lifecycle

The one-room lifecycle is:

1. No session is created during the source/connection checks.
2. `TimerManager.StartSniffingCoroutine()` calls `EnsureSessionReadyCoroutine()`
   before `sniffer.start`; `session.create` creates `data/sessions/<session_id>`
   and its initial `meta.json`.
3. The same `currentSessionId` is reused for cumulative action uploads.
4. Each `session.upload_action` creates the next server-generated `pair_####`,
   stores an action file, snapshots the live capture, builds a network file, and
   updates `meta.json`.
5. `session.analyze` and `session.results` operate on that session; compact
   results are requested by default over Bluetooth.
6. `TimerManager.EndExperiment()` clears its local `currentSessionId`, but the
   backend has no session stop, finalize, or abort operation. Clearing the local
   ID is not server-side finalization.

## 7. Sniffer lifecycle

`sniffer.status` is read-only. `sniffer.start` invokes
`sudo -n bash wisc_setup.sh [interface]`, stores the resulting `Popen` in the
server process, and returns `status: "running"`, timestamps, path, PID, and
`sniffer_t0_unix_ms`. That timestamp is reused as upload `t0_unix_ms` so action
and network windows align.

`TimerManager` starts the source locally, then asynchronously creates the
session and starts the server sniffer. It sets `snifferRunning` only after a
successful response. `EndExperiment()` and application quit request
`sniffer.stop` only when that flag is true. The server stop implementation
signals the tracked process group and related capture processes and returns a
stopped status.

The multi-room production preflight only calls `sniffer.status`; it never starts
or stops capture. A stale `capture_path` can be present while status is stopped,
so path presence is not treated as readiness or as active capture.

## 8. TimerManager lifecycle and timing

`TimerManager` owns one-room timing and is deliberately not reused by the new
multi-room UI coordinator.

- Start: parse the requested interval (fallback 34 seconds), reset phase/action
  and analysis state, validate the selected source, validate/connect transport,
  begin local sampling, and start session/sniffer setup.
- Initial cooldown: `nextEventTime = startTime + maxCooldown` (serialized as 300
  seconds in `RpiIntegration`).
- Prompt: `FireHint()` opens an action window. Four actions are scheduled per
  phase.
- Between actions: wait `currentHintInterval`.
- Post-action analysis: for phase index 1 and later, wait
  `postActionAlgoDelay` before uploading the cumulative signal.
- Phase end: after the fourth action, wait `endPadding`, upload/analyze, double
  the hint interval, and begin the next phase after another `maxCooldown`.
- Stop: the run ends when the doubled interval exceeds `maxCooldown`, the
  monitoring stop condition fires, a fatal remote error occurs, or the current
  logic calls `EndExperiment()`.

Analysis can be nonblocking for RFCOMM: uploads queue a background
analyze/results cycle, coalesce a dirty latest upload, and let the timer proceed
using the latest completed result. HTTP remains blocking, and RFCOMM can also be
configured to block.

## 9. Existing action-source interface

`ActionSignalSourceBase` defines:

- `SourceId` and `MethodCondition`;
- `UsesSourceDrivenCompletion`, preparation text, and action prompt text;
- `BeginTracking()` and `EndTracking()`;
- `GetActionSignalStrict1Hz()`; and
- optional diagnostic `GetSignalTimelineCsv()`.

`SampledActionSignalSourceBase` implements a scalar sampler. It samples the
current 0/1 value at `recordInterval` for diagnostics and appends the current
scalar once per second to the upload stream.

Optional capabilities are separated into:

- `IActionSignalSourcePreflight.TryValidateReady()`;
- `IActionCompletionNotifier.OnActionCompleted`; and
- `IActionWindowController.OnActionPrompted()` / `OnActionWindowClosed()`.

`ActionSignalSourceSelector` itself implements the base and all three
capabilities, forwards identity/prompts/sampling to one selected source, and
forwards source-driven completion. It prevents switching or reconfiguration
while tracking.

## 10. Current AR source

`ActionSignalRecorder` is the AR source:

- `SourceId`: `ar_room_presence`
- `MethodCondition`: `AR+Button`
- completion: participant Finish button (`UsesSourceDrivenCompletion` remains
  false)
- signal: `1` when the AR-derived user icon is inside the one serialized room
  rectangle; `0` outside

It maps camera X/Z displacement from the tracking start position into UI space,
updates the icon, and tests it against the one `Draw2DRoom` rectangle. It has no
arbitrary-space collection and emits no stable room ID.

## 11. Current NFC source

`NfcDoorScanActionSignalSource` is the one-room NFC source:

- `SourceId`: `nfc_tag`
- `MethodCondition`: `NFC`
- completion: source-driven after the second valid tag tap
- signal: `0` before entry, `1` between the matching entry/exit taps, `0` after
  exit

It stores one normalized UID and one participant-facing room label in
`PlayerPrefs`. Its preflight requires a registered UID, a configured
`NfcBridge`, and, on an Android device, available/enabled NFC hardware. The
bridge wraps `com.wispr.nfc.NfcUnityBridge` and delivers parsed `NfcTagInfo`
through `OnTagScanned`.

The pure `NfcActionStateMachine` rejects invalid or debounced duplicates,
distinguishes wrong tags and scans outside the current window, and toggles the
one scalar action state on two valid scans. `NfcDoorScanActionSignalSource`
keeps a capped in-memory list of `NfcActionEventRecord` and debug-logs event
JSON. These local records contain registered/scanned UID, action index, success,
and retry count, but are neither durable study storage nor uploaded through the
server contract.

## 12. Source completion behavior

AR and NFC intentionally complete differently:

- AR leaves Finish enabled. Finish calls `OnFinishAction()` and then
  `CompleteCurrentAction("finish_button")`.
- NFC sets `UsesSourceDrivenCompletion = true`, so `FireHint()` disables Finish.
  The first valid tap starts signal `1`; only the second valid tap ends signal
  `0` and emits `OnActionCompleted`. The selector forwards the event and the
  timer calls `CompleteCurrentAction("source")`.

On either path, completion closes `IActionWindowController`, increments the
one-room action counter, updates participant text, and schedules the next local
or remote step. RFCOMM callbacks are not part of the source-completion event.
They occur later during cumulative upload/analyze/result processing.

## 13. Multi-room field-support matrix

“Existing generic metadata” means the value can be placed inside
`session.upload_action.body.metadata` without a server code change. The server
accepts arbitrary keys, but does not interpret or validate these study fields.
It merges them into top-level `meta.json`; changing values are not retained in
each `upload_pairs` record. “Local-only” means the new app boundary can retain
the state/event without changing current server behavior, not that durable
participant data collection has been implemented.

| Required value | Classification | Current exact carrier and limitation |
| --- | --- | --- |
| `session_id` | Already supported directly | Optional request `client_session_id`; returned `session_id`; required by later session operations |
| Method | Can be placed in an existing generic metadata/body field without changing the server | Current upload sends `method_condition`; no server semantic validation |
| App version | Can be placed in an existing generic metadata/body field without changing the server | Can be added to upload metadata; not sent today |
| Total space list | Can be placed in an existing generic metadata/body field without changing the server | Can carry a list, but no schema or validation exists |
| Stable `space_id` | Can be placed in an existing generic metadata/body field without changing the server | Can reach the latest `meta.json` if explicitly sent; not present today and not retained per pair, so this is not durable end-to-end support |
| Participant-facing space name | Can be placed in an existing generic metadata/body field without changing the server | One-room NFC label is local only today; no server field |
| Tag ID | Can be placed in an existing generic metadata/body field without changing the server | One-room UIDs are local today; no server registration/mapping field |
| Round index | Can be placed in an existing generic metadata/body field without changing the server | `phaseIndex` is local and not sent today |
| Repetition index | Can be placed in an existing generic metadata/body field without changing the server | No one-room repetition field; may be carried as uninterpreted metadata |
| Action index | Can be placed in an existing generic metadata/body field without changing the server | Local timer/NFC index is not sent; server `pair_id` is upload order, not the study action index |
| Action start | Can be stored locally in CamDetectMobile while preserving server behavior | NFC logs locally; backend sees only the later flat signal transition and optional future metadata timestamp |
| Action finish | Can be stored locally in CamDetectMobile while preserving server behavior | Same limitation |
| Mistake/retry | Can be stored locally in CamDetectMobile while preserving server behavior | NFC resets the scalar state and logs a capped record; no server event contract |
| Wrong-tag event | Can be stored locally in CamDetectMobile while preserving server behavior | NFC distinguishes and logs it; no server event contract |
| Expected space | Can be stored locally in CamDetectMobile while preserving server behavior | One-room state knows expected UID, not a stable multi-room space |
| Detected space | Can be stored locally in CamDetectMobile while preserving server behavior | One-room state knows scanned UID, not a stable multi-room space |
| Transit event | Can be stored locally in CamDetectMobile while preserving server behavior | No transit event exists in the app/server request chain today |
| Guard/transit space | Can be placed in an existing generic metadata/body field without changing the server | A role can be described, but the backend does not enforce guard semantics |
| Session start | Already supported directly | `session.create` |
| Session stop/finalize | Not representable without a protocol change | No session stop, finalize, or abort operation exists |
| Capture start | Already supported directly | `sniffer.start` |
| Capture stop | Already supported directly | `sniffer.stop` |

## 14. Stable space identity support

Stable multi-room identity is **not supported end to end by the current active
pipeline**.

The Version A mock state can own a stable `space_id`, and the existing server
would accept that value as an arbitrary upload metadata key. However:

- `TimerManager.ActionUploadMetadata` has no `space_id` or ordered space list;
- `ActionSignalSourceSelector.SourceId` identifies `ar_room_presence` or
  `nfc_tag`, not the selected room;
- the one-room NFC source stores only one UID/label mapping;
- the action binary is one flat scalar timeline;
- server `upload_pairs` records omit the arbitrary metadata snapshot, so later
  changing `space_id` values overwrite the top-level latest metadata; and
- the server analysis loads one active action/network pair rather than an
  ordered N-space action matrix.

Therefore a generic `source_id = "nfc_tag"` must never be treated as space
identity. Passing a `space_id` in future metadata can support an interim latest
upload, but cannot by itself satisfy durable multi-room history or
`A(t) = [a1(t), ..., aN(t)]` semantics.

## 15. Transit-event support

The current one-room app has no transit-space model, no guard-space action
state, and no transit event in the RFCOMM contract. The current binary describes
only one scalar source. A transit/guard role can be kept in the multi-room
state, and transit events can be represented by `IStudyEventLogger` locally,
without affecting server behavior. They cannot be sent as independent existing
server requests.

Production action logic should enforce that guard/pass-through spaces never
become target action channels and that all target action values are zero while
in transit. That logic is deliberately outside this connection-only task.

## 16. Wrong-tag-event support

The one-room NFC state machine already identifies `WrongTag`; the source logs a
local `NfcActionEventRecord` with `event_type = "wrong_tag"`, registered UID,
scanned UID, action index, success false, and retry count. This is capped
in-memory/debug state. It is not uploaded and has no expected/detected stable
space IDs.

The multi-room boundary can log expected `space_id`, detected `space_id`, and
observed tag locally through `IStudyEventLogger`, but the present backend has no
append-only wrong-tag request. No server operation is added in this task.

## 17. Mistake and retry support

The one-room NFC source supports `ReportMistakeAndRetry()`. It requires an open
action window, calls `NfcActionStateMachine.ReportMistake()`, forces the scalar
signal back to `0`, increments `RetryCount`, clears debounce state, and writes a
local `mistake_reported` event. This allows the same action window to restart.

That information is not part of `TimerManager.ActionUploadMetadata` and is not
persisted per pair on the server. `IMultiRoomActionMethodService.ResetAfterMistake()`
and `IStudyEventLogger` form the appropriate local multi-room boundary, but a
production NFC implementation is intentionally deferred.

## 18. Required future server-contract change

No backend change is required for this task's connection preflight. Full
multi-room signal and event integration does require explicit review of a
versioned contract; arbitrary metadata alone is not sufficient.

The minimum reviewed change should provide:

1. A new schema version that declares float32 endianness, sample count, matrix
   layout, and an ordered channel-to-stable-`space_id` mapping for
   `A(t) = [a1(t), ..., aN(t)]`.
2. Server decoding and analysis that treats the binary as N named action
   channels rather than one flattened vector.
3. A per-upload metadata snapshot retained inside each `upload_pairs` record,
   rather than only merging changing fields into the latest top-level metadata.
4. Append-only, idempotent structured study events containing event ID,
   timestamp/sequence, session ID, stable space ID, method, round, repetition,
   action index, expected/detected spaces, and mistake/retry/transit semantics.
5. Explicit session finalization/abort semantics if the study requires a
   backend-recorded stop distinct from capture stop.
6. If harmless sniffer hardware readiness is required before capture, enriched
   read-only status fields for script/interface/monitor availability. Current
   `sniffer.status` cannot establish those facts.

Operation names for those future capabilities are intentionally not proposed
here. They require app/server review and must not be confused with the exact
existing operations in section 4.

## 19. Recommended NFC two-space integration boundary

The next vertical slice should keep the accepted controller and the new service
boundary, then add production behavior behind those interfaces:

1. Generate two stable `space_id` values independent of labels and UIDs. Keep
   participant-facing names editable without changing identity.
2. Implement an NFC `IMultiRoomActionMethodService` that owns two explicit
   `space_id <-> normalized UID` mappings, registration validation, entry/exit
   matching, wrong-tag reporting, and mistake reset. Do not infer space from the
   generic `nfc_tag` source ID.
3. Let `MultiRoomStudyCoordinator` remain the sole owner of current screen,
   expected/active space, round/repetition/action indexes, and the invariant
   that at most one target-space action is active.
4. Represent each sample as an ordered two-channel vector; both channels must
   be zero in transit/guard context. The UI and NFC view should not construct or
   upload wire frames.
5. Use `IStudyEventLogger` for deterministic local events during development.
   Do not enable real participant persistence until retention, consent, and the
   reviewed versioned server contract are approved.
6. Later implement `IMultiRoomSessionService` as the only owner of
   `session.create`, capture start/stop, uploads, analysis, and finalization.
   Preserve the existing `BluetoothMonitorServerClient`/`RfcommDebugProtocol`
   transport rather than duplicating Java or framing code.
7. Keep `MultiRoomProductionConnectionService` limited to connection and
   read-only preflight. A successful preflight is permission to continue setup,
   not permission to start capture or a session.

This separation permits fake connection/session/action services in ordinary
tests and isolates the future two-space NFC behavior from views and from the
frozen one-room scene.

## 20. Files and behavior that must remain untouched

The following are explicit preservation boundaries for this integration task:

- `CamDetectMobile/Assets/Scenes/RpiIntegration.unity` and all of its serialized
  references;
- `CamDetectMobile/Assets/Plugins/Android/CamDetectRfcommClient.java`;
- the rest of `CamDetectMobile/Assets/Plugins/Android/`, including manifests,
  permissions, and Gradle/plugin configuration;
- `CamDetectMobile/Assets/Scripts/BluetoothDebug/BluetoothRfcommClient.cs`;
- `CamDetectMobile/Assets/Scripts/BluetoothDebug/RfcommDebugProtocol.cs` and its
  existing framing/request builders;
- `CamDetectMobile/Assets/Scripts/timer/TimerManager.cs` timing and lifecycle
  behavior;
- the one-room `ActionSignalSourceSelector`, `ActionSignalRecorder`,
  `NfcDoorScanActionSignalSource`, `NfcBridge`, and `NfcActionStateMachine`
  behavior;
- existing `BluetoothMonitorServerClient` request/callback behavior;
- existing capture, packet processing, detection, and analysis logic;
- every file in the sibling `detection-server` repository; and
- the accepted visual composition and clickable Mock behavior of
  `Assets/Scenes/MultiRoomPrototype.unity`.

`Assets/Scenes/MultiRoomStudy.unity` and the multi-room coordinator/service
adapters are the integration surface. The production scene is not the default
build scene and real-device preflight is not claimed to have passed until it is
run manually on Android with the paired Raspberry Pi.
