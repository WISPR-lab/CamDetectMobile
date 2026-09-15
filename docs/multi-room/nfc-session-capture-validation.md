# Historical NFC session and capture validation

This document records an earlier capture-validation stage. Its replay-first
recovery, one-repetition smoke schedule and old artifact paths are historical.
For current unexpected interruptions, use [local interruption policy 1](interruption-policy.md):
safe stop, preserved evidence, inactive archive and fresh experiment identity.
Do not resume synchronization or replay an interrupted experiment based on this report.

The procedure below was current for that device/capture increment. This bounded development stage stored capture and NFC timing while analysis and results remained unwired. It used the existing [protocol v2](protocol-v2-client.md), framing, UUID, and foreground NFC reader. It did not claim physical session validation.

## Build and ownership

Run **CamDetect > Multi-Room > Build NFC Capture Validation APK**, or batch execute `MultiRoomNfcValidationBuild.BuildCapture`. `ValidateCapture` runs the production validator independently. The builder transforms only the validation/player copy of MultiRoomStudy to Production / NfcSessionCaptureValidation, adds one concrete `MultiRoomProductionSessionService`, and embeds its identity. Authored MultiRoomStudy, MultiRoomPrototype (Mock-only), and RpiIntegration stay unchanged. The coordinator's Inspector `Capture Validation Repetitions` defaults to one, independently of the normal study constants. All configured target counts within v2's 20-space limit work.

The output is `Builds/NfcCaptureValidation/CamDetect-NfcCaptureValidation-Development.apk` with `.build.json` and `.build.txt` evidence. The sidecar records build ID, commit, UTC, application/version identity and APK SHA-256. `Tools/Install-NfcCaptureValidation.ps1` reuses the existing installer, installed-package identity verification, optional installed-APK hash comparison and mandatory boot attestation, additionally requiring the concrete session service for this stage. Installing does not prove capture worked.

## State and operation order

1. Current real RFCOMM preflight, NFC available/enabled, selected target tags registered, no active action, v2 supported, and capture stopped enable **Start capture session**. The server must also advertise `capture_only: true` and `sniffer_start_without_analysis: true`; an older v2 server or a legacy gateway invocation fails closed.
2. The coordinator freezes stable space IDs, display-name snapshots, roles, ordered target channel map and round/repetition schedule. Build identity goes into the existing manifest fields. The session service rechecks `server_info` and `sniffer.status`, persists the manifest, then sends `multiroom.session.create`.
3. Only after create acknowledgment does it send `sniffer.start` with `warmup_analysis: false`. The server acknowledges only after the owned capture backend and expected output pass bounded readiness checks. A valid ready/running response and positive `sniffer_t0_unix_ms` start zero-initialized local recording and structured events. Only then does the coordinator enter Baseline. The button stays disabled during **Creating session** / **Starting capture**. Create rejection remains at readiness with recovery; failed capture startup stops and aborts the created session.
4. NFC entry/exit drives actions. A low-frequency capture-health check (five seconds) and terminal checks verify that the owned backend has not died; a failed check stops progression and forces zero with abort/recovery intent. The coordinator alone advances counters. Wrong/unknown/transit tags and mistakes force zero and do not advance. Registrations survive resets. Display names never determine channel identity, and transit/safe spaces never become channels.
5. Completed actions queue `multiroom.session.upload_action` and `multiroom.session.append_events`. The live header reads **CAPTURING · NFC**; pending work shows syncing. Acknowledged chunk counts are distinct from completed local actions.
6. Completion or Stop forces a final zero and lifecycle event, stops sampling, prioritizes `sniffer.stop` after any already-sent request, verifies reconciled `sniffer.status` is stopped with `ownership_verified: true`, drains payloads, verifies `multiroom.session.status`, then sends `multiroom.session.finalize` with completed/stopped outcome. Local failures use `multiroom.session.abort`. Data is deleted locally only after verified storage and terminal acknowledgment. Completion says **Action data stored successfully / Analysis has not been run**.

These are the only ten runtime operations. No legacy session, scalar upload, analysis, results, QR or AR path is selected. The gateway must run with `--capture-only`, which blocks analysis routes and both startup and sniffer-start warmup. Legacy gateway invocation and existing HTTP/one-room defaults remain unchanged.

## Sampling, queue, and recovery

The existing codec writes float32 little-endian, sample-major, nominal 1 Hz matrices with a frozen map. Exact action edges remain separate events. An orderly finish emits the final all-zero sample once. A detected sampling gap stops recording without inventing a late final row. Sampling continuity is checked at action and terminal edges as well as regular ticks: a missed interval fails closed into abort/recovery rather than compressing elapsed time into contiguous indexes. Missing signal values are never guessed or backfilled. Local sampling is bounded to one hour / 3600 samples; matrix chunks contain at most 256 samples, event batches 32 events, and pending packets are bounded. Payloads are immutable. A single serialized queue has a 15-second acknowledgment deadline and ignores callbacks from old generations.

Upload IDs derive from client session ID, sample start/count and channel-map hash. Event IDs derive from client ID and sequence; batch IDs also include first sequence/count. Persisted retries reuse the exact request/payload. Events contain stable expected/detected IDs, round/repetition/action/retry indexes, and bounded lifecycle reasons; no raw tag UID enters v2 data.

`Application.persistentDataPath/multiroom-capture-v2/outbox.json` is an atomic UTF-8 replacement, capped at 8 MiB. Version 1 / schema 2 stores build/client/server identities, frozen manifest/map hash, capture uncertainty flags and timestamps, unsent samples/events, immutable pending JSON/base64 matrices, receipts, counters, and terminal intent. Authentication is added only at send time as the top-level token. No UID, token, Bluetooth MAC, packet capture, or participant identity is stored in this outbox.

On restart, an outbox blocks new sessions and inspects server_info, known session status, and sniffer.status. **Resume synchronization** or **Stop capture and abort** then performs explicit recovery. A create acknowledgment lost before its server ID was saved is recovered by replaying the same client ID and manifest. Recovery never starts capture: it stops any running sniffer, retries identical pending IDs, checks storage and completes the recorded terminal intent. Lost terminal acknowledgments are reconciled against the server terminal record. Once a terminal request is sent, its intent and event set stay frozen; use Resume synchronization to resolve an uncertain terminal acknowledgment. Unreadable/out-of-bounds files remain preserved byte-for-byte and block new sessions; never delete them to bypass recovery. **Stop capture safely** remains available without a session ID: real preflight and independent sniffer status/stop/status can establish shutdown while retaining the file. Success reports **Capture stopped; session recovery metadata is unreadable.** This path never invents finalize/abort for an unknown session.

Connection loss immediately zeros the vector, prevents progression, retains terminal intent/outbox and leaves capture stopped unconfirmed. Readiness invalidation during pause cannot cancel a healthy transport's pending stop. Resume never silently resumes the old action. If pause or failure races with a start still waiting in the native writer, cleanup waits for that exact start's native flush/send-error or real response before it can transmit. Coroutine cancellation and local timeouts never release this barrier; late native evidence still dispatches the queued emergency stop, with the outbox retained if cleanup acknowledgment already became uncertain. Persistence failure forces zero and starts independent emergency cleanup; ordinary session cancellation cannot cancel that cleanup, and no terminal cleanup deletes the failed outbox. Uncertain acknowledgments retain data. A local recoverable failure attempts stop/flush/abort; cleanup failure returns to explicit recovery. Diagnostics log phase, operation, request ID, queue count and capture uncertainty without payloads.

## Gateway ownership and deployment

Use the matching `sniffing-on-rpi-ble` server revision and start the gateway with
`--capture-only`. Verify `server_info` advertises v2 and `capture_only: true`; no
analysis warmup may occur. Before replacing or restarting a gateway, reconcile
persistent ownership against the OS and prove capture stopped. Ownership records
identify only this sniffer's backend using persisted process identity; a surviving
owned backend must remain visible and stoppable after gateway restart. Stale or
mismatched identities must never authorize killing an unrelated process.

## Deployment tooling

From CamDetectMobile, inspect an explicit, already configured Pi without changing it:

```powershell
Tools/Deploy-CaptureServer.ps1 -PiHost <host-or-ip> -PiUser <ssh-user> -PiPath <existing-checkout> -InspectOnly
```

`-PiUser` is optional when SSH config provides it. Without `-PiHost`, the tool checks only `CAMDETECT_PI_HOST`/`CAMDETECT_PI_USER`, optional `Tools/CaptureDeployment.local.json` (`pi_host`, `pi_user`), existing Pi entries in SSH config, and the previously documented `oldxrf.local`. It never scans subnets. Each configured target is tried once with BatchMode, a five-second connection timeout and existing host-key verification. Interactive authentication stops the unattended attempt.

Deployment requires an already committed reviewed server revision available from the Pi's existing Git origin. Uncommitted safety fixes cannot be deployed as an older HEAD. Supply the reviewed commit/tag explicitly:

```powershell
Tools/Deploy-CaptureServer.ps1 -PiHost <host-or-ip> -PiPath <existing-checkout> -Revision <reviewed-commit> -StartGateway
```

The tool records remote `pwd`, status, branch and commit first. A dirty checkout stops all deployment changes; no reset, stash, overwrite or pull is allowed. A clean `sniffing-on-rpi-ble` branch is fetched and advanced only by fast-forward to the exact resolved commit, then verified again. Capture ownership and independent OS process identity must prove shutdown before a gateway is replaced, and shutdown is rechecked after the old gateway exits. Unowned/legacy capture, unreadable ownership, unrelated gateways, or a service-managed gateway requires operator reconciliation; the tool refuses to kill arbitrary processes.

The exact remote commit is printed before gateway startup. The helper uses the existing gateway arguments where a verified gateway was running, or optional `-GatewayConfigPath <private-Pi-json>` containing an `arguments` array with the deployment's existing settings. It always enables `--capture-only`. Keep token/allowlist values in that private configuration, not pasted logs. Without previous/private settings it uses the gateway defaults. Service-managed installations must be stopped/reconfigured through their existing service before this standalone helper is used. Gateway readiness and absence of unexpected warmup messages are checked; actual `server_info` capabilities must still be verified through phone RFCOMM preflight.

Tool evidence defaults to `Logs/DeploymentAttestation/`; gateway logs on the Pi are outside its Git worktree under `~/.local/state/camdetect/capture-validation/`. SSH failure means remote capture/gateway state is unknown, not stopped.

## One bounded two-space test ? user present

Configuration: NFC; exactly **2 configured spaces**, both targets; **1 repetition per target**; reviewed capture-only gateway; attested dedicated capture APK. Use two distinct physical tags. Label the targets space1 and space2 and record their actual immutable IDs; channel order follows those IDs, not display names. Do not inject mappings, bypass registration, or enable analysis/results/QR/AR.

1. Verify independent Pi ownership/status and OS inspection show capture stopped. Install/attest the exact APK. Keep the phone unlocked and CamDetect foreground.
2. Run real preflight. Match phone and gateway request IDs for `server_info` and `sniffer.status`; require v2 capabilities, `capture_only=true`, verified stopped capture, and production services. Stop on any failure.
3. Configure only the two target spaces. Physically register tag A to space1 and tag B to space2. Verify both assignments through the normal NFC reader.
4. Press **Start capture session once**. Observe create acknowledgment before start, a verified ready backend before Baseline, and exactly one session/capture. Record the session ID and capture path.
5. Keep initial Baseline for at least two seconds. Scan A for entry, remove the tag, perform space1 action for at least three seconds, then scan A for exit. Keep the next Baseline for at least two seconds.
6. Scan B for entry, remove the tag, perform space2 action for at least three seconds, then scan B for exit. Do not pause, lock, deliberately stall, or run a second client during this first bounded test.
7. Wait for action completion ? final zero/frozen data ? `sniffer.stop` and reconciled stopped status ? pending upload/event flush ? v2 status verification ? finalize acknowledgment ? successful completion UI. Do not treat the last tag scan alone as stored completion.

Expected vector states:

| Interval | Channel vector |
| --- | --- |
| Initial idle | [0,0] |
| space1 action | [1,0] |
| Intermediate idle | [0,0] |
| space2 action | [0,1] |
| Final idle | [0,0] |

After completion, verify all of the following before declaring PASS:

- Phone: final vector zero; no pending matrix/event batches; outbox removed only after confirmed final acknowledgment; two completed actions.
- Server: exactly one new v2 session, finalized; channel 0 is the first stable target ID and channel 1 the second; acknowledged upload ranges match saved counts/hashes, never overlap, and have no unintended gaps; event sequences increase monotonically. A detected stall/gap must abort/recover and must not count as a successful completed run.
- OS/files: `python -m app.sniffer status` reports verified stopped; independent process inspection (`Deploy-CaptureServer.ps1 -InspectOnly`) has no capture backend/wrapper; the recorded capture file exists with nonzero data. Do not dump packet contents into evidence.
- Logs: matching real request IDs, zero analysis/warmup invocations, no mock results, full Bluetooth MAC, token or raw NFC UID. Record sanitized status/ownership evidence and counts, not raw packet data.

On any failure, retain the outbox and session evidence. Use verified independent `python -m app.sniffer stop`, then status and OS confirmation; do not delete recovery files or invent a terminal result. The first run is not successful unless the complete two-space NFC sequence, storage and cleanup checks all pass.

## Unattended checks

Use `adb devices` once to require exactly one authorized phone. Record model,
Android and installed build identity; inspect keyguard/screen state. If locked,
offline or unauthorized, defer phone UI testing without waiting for authentication.
Never try a PIN or deliberately lock the unattended phone. Install only the dedicated
attested capture APK through `Tools/Install-NfcCaptureValidation.ps1`; stop phone
testing on attestation failure. Verify real preflight request IDs on both ends.

Use only configured SSH access without prompting for credentials. Deploy/restart
only after checking remote Git state and independently verified capture shutdown.
Start capture only if legitimate saved registrations already enable Start; never
inject fake NFC mappings or bypass readiness. If registration is required, defer
capture start/stop until the user returns. Physical NFC scans and deliberate
lock/unlock are always deferred. Stop only the blocked test and continue independent
checks. After any attempted capture, verify owned backend absence through both
reconciled status and OS identity before ending the test.

Save only sanitized evidence in `Logs/SafetyFix/` and server `logs/safety_fix/`:
test summaries, attested build ID/hash, boot/preflight/gateway logs, ownership and
cleanup evidence, remote branch/commit. Full Bluetooth addresses (including BlueZ
paths), tokens and raw NFC UIDs must be absent. Native diagnostics omit JSON
payload previews and mask addresses; protocol payloads and API addresses are unchanged.

## Historical evidence before safety fixes

The following counts and APK identify the earlier increment, not the safety-fixed
artifact. Use the latest `Logs/SafetyFix/` test/build evidence and capture sidecar;
repeat installation attestation for that exact artifact before testing.

Full suites: 230 Unity EditMode, 86 Unity PlayMode and 185 Python tests passed; 30 offline installer checks passed. Targeted protocol/NFC/build and capture/recovery checks also passed. The capture production validator and 20 APK inspection checks passed. Fixture hashes and all three authored scene hashes match the task-start baseline.

Inspected Development APK: build `20260908T020840Z-2caf5a19`, version code `210996520`, SHA-256 `8df2ec2167f806aa1d55a29412c8e42ea000507c207a6a9685345a2e569bbc62`. Evidence is in `Logs/NfcCaptureValidation/validation-summary.json` and `apk-inspection/inspection.json`. No physical capture test or installation of this new stage occurred.
