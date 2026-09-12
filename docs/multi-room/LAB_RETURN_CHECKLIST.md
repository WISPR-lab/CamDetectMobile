# Supervised lab-return checklist

The pinned artifacts below are historical and contain the waiting-area timing
bug. Use the replacement artifacts in
[waiting-area-clock-fix.md](waiting-area-clock-fix.md) for the next run; the
device recovery and installation procedures below still apply.

**Accepted offline artifact; every hardware step below remains supervised and deferred.**

All hardware steps below are deferred. The offline task did not discover a phone, run ADB or SSH, deploy software, restart the Pi, or capture traffic. Complete the gates in A–H order and retain their evidence.

| Item | Pinned identity |
| --- | --- |
| Accepted mobile build | `20260911T053012Z-d290f18b` |
| APK SHA-256 | `63a7435d4f39271f1b150ae1c166550dfa3972fb3f4562ca7253a5bbacb4b3b8` |
| Mobile source fingerprint | `dc33fd0e34061cb3668d164f7543e35c62a4ff8ab24a6e71172b29d1710e5e06` |
| APK | [CamDetect-NfcAnalyzedStudy-Development.apk](../../Builds/NfcAnalyzedStudy/20260911T053012Z-d290f18b/CamDetect-NfcAnalyzedStudy-Development.apk) |
| Accepted receipt | [CamDetect-NfcAnalyzedStudy-Development.build.json](../../Builds/NfcAnalyzedStudy/20260911T053012Z-d290f18b/CamDetect-NfcAnalyzedStudy-Development.build.json) |
| Runtime identity | `MultiRoomStudy / Production / NfcAnalyzedStudy / adaptive_round_phase_v1 / analysis policy 2 / checkpoint timing policy 1` |
| Server branch / HEAD | `sniffing-on-rpi-ble` / `a0881c057098bac35e394eefbbdf375ce2aa0ada` |
| Reviewed authored server fingerprint | `0f57cbe9705e6f5a1f741a9eeac43a4bd7e43c3dfedf873547efce16a4711e3c` |
| Runnable Linux server fingerprint | `1f161b3e31a7c2569e6578903100a743a938d777a9264e33e90273a0ddfd3c96` |

Keep build `20260911T002207Z-611f0914` and all other rejected candidates rejected. Never substitute their APK or stale sidecar. The complete offline record is [OFFLINE_READINESS.md](OFFLINE_READINESS.md).

## A. Recover the previous session and confirm owned capture is stopped

Unlock the phone only when physically present. Save its previous session ID, recovery code, pending-upload count and outbox disposition before starting anything new. Use the existing recovery controls to replay durable requests unchanged and safely terminate interrupted capture. Recovery does not resume a continuous adaptive phase or generate fresh historical-policy analysis.

On the Pi, in `/home/PeterVanHouten/camdetection/detection-server`, inspect the actual saved session ID and capture owner:

```bash
python3 scripts/inspect_multiroom_session.py SESSION_ID
python3 -m app.sniffer status
python3 -m app.sniffer stop
python3 -m app.sniffer status
```

Replace `SESSION_ID` with the recorded ID; use the inspection utility's `--data-root PATH` only if this session's authoritative store is elsewhere. Save inspection and status JSON. Require stopped status, no backend PID or registered owned processes, `capture_ready=false`, `ownership_verified=true`, and no ownership-persistence error. Do not use a blanket process-name kill. Preserve the existing `.data`, `data`, loose `capture.pcapng`, SQLite stores, recovered checkpoints and phone outbox.

## B. Verify remote Git/data state before deploying the matching server snapshot

Record the Pi's current branch, HEAD and dirty/untracked paths before choosing any source transfer:

```bash
git branch --show-current
git rev-parse HEAD
git status --short --untracked-files=all
git diff --stat
python3 -m pip show numpy scipy statsmodels
```

Review local Pi changes against the [deployment manifest](../../../.offline-readiness-20260911/server/server-deployment-manifest.json). The [server archive](../../../.offline-readiness-20260911/server/server-source-overlay-0f57cbe9705e6f5a-handoff-v2.zip) contains 25 dirty/untracked payloads over the exact recorded HEAD; HEAD alone does not contain the reviewed fixes. It reconstructs and verifies 102 listed source/test/support files, including all 47 compatibility-fingerprint inputs.

The offline verifier produces two distinct views: exact authored bytes and a runnable Linux sibling. Only three named clean shell files receive the declared CRLF-to-LF transformation, and each result must equal its recorded baseline Git blob: `scripts/run_rfcomm_debug_gateway.sh`, `scripts/run_rfcomm_detection_gateway.sh`, and `wisc_setup.sh`. All other input bytes remain identical. `wisc_setup.sh` is required for capture and is independently hashed even though the compatibility fingerprint omits it. Deploy the verified Linux view; do not execute the authored Windows shell view or apply only the 25 payloads onto an unchecked baseline.

To independently reconstruct into new empty local staging directories, from the Windows workspace root:

```powershell
& 'D:/python3.11/python.exe' '.offline-readiness-20260911/server/prepare_server_handoff.py' --verify-only '.offline-readiness-20260911/server/server-source-overlay-0f57cbe9705e6f5a-handoff-v2.zip' --base-repository 'detection-server' --output '<NEW_EMPTY_LOCAL_STAGING_DIRECTORY>'
```

The verified runnable sibling ends in `-linux`. Preserve remote data and configuration, compare every manifest-listed destination file against that staged view, and select the reviewed, data-preserving transfer only after reconciling remote changes. The existing clean-commit capture deployment helper cannot represent this dirty analyzed-study snapshot; do not use it to substitute an older commit. No source transfer was performed offline.

Use the exact packaged `requirements.txt`; record actual Pi dependency versions. The tested Windows package versions are evidence, not an ARM dependency lock. Verify the existing BlueZ/system D-Bus, `python3-dbus`, `python3-gi`/GLib, `iw`, `iproute2`, `dumpcap`, `tcpdump`, and owned-capture sudo permissions before starting. Detailed package verification is in [HANDOFF_NOTES.md](../../../.offline-readiness-20260911/server/HANDOFF_NOTES.md).

## C. Install the accepted APK through the existing attested installer

From `E:\Researches\SP\hiddenCamera\camdect-work\CamDetectMobile`, inspect the pinned artifact locally first:

```powershell
& '.\Tools\Inspect-NfcAnalyzedStudy.ps1' -ApkPath '.\Builds\NfcAnalyzedStudy\20260911T053012Z-d290f18b\CamDetect-NfcAnalyzedStudy-Development.apk' -SidecarPath '.\Builds\NfcAnalyzedStudy\20260911T053012Z-d290f18b\CamDetect-NfcAnalyzedStudy-Development.build.json' -AaptPath 'E:\UnityVersions\2022.3.37f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\build-tools\32.0.0\aapt.exe'
```

With the one intended phone unlocked, connected and USB debugging authorized, run:

```powershell
& '.\Tools\Install-NfcAnalyzedStudy.ps1' -ApkPath '.\Builds\NfcAnalyzedStudy\20260911T053012Z-d290f18b\CamDetect-NfcAnalyzedStudy-Development.apk' -SidecarPath '.\Builds\NfcAnalyzedStudy\20260911T053012Z-d290f18b\CamDetect-NfcAnalyzedStudy-Development.build.json' -AdbPath 'E:\UnityVersions\2022.3.37f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe' -AaptPath 'E:\UnityVersions\2022.3.37f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\build-tools\32.0.0\aapt.exe'
```

The [analyzed entry](../../Tools/Install-NfcAnalyzedStudy.ps1) delegates to the existing preserving replacement installer; omit `-CleanInstall`. It rejects absent, stale, mismatched or rejected receipts before device operations. Save `Logs/InstalledDevice/20260911T053012Z-d290f18b/boot-log.txt` and `attestation.json`. A completed APK readback must hash-match; denied readback remains explicitly unverified and does not relax package/boot checks.

## D. Verify real phone boot identity and negotiated server stage/policy

The installer must attest fresh package-PID-scoped boot evidence for the pinned build ID, source fingerprint and compatible authored server fingerprint, plus:

```text
scene=MultiRoomStudy mode=Production stage=NfcAnalyzedStudy checkpoints=true
analyzed_study=True analysis_profile=adaptive_round_phase_v1 analysis_version=2
session_service=MultiRoomProductionSessionService runtime_integrity=passed
```

Concrete production connection/NFC services, one bridge and the Android NFC input are also mandatory. Missing or mismatched identity blocks the test. Local APK inspection alone cannot establish real phone boot identity.

After A–B pass, stop the existing foreground gateway cleanly with Ctrl-C and verify that its UUID registration is released before starting one analyzed gateway. Do not create a second gateway with the same UUID. From the Pi checkout, with the lab's existing protected configuration loaded into the shell placeholders below:

```bash
python3 -m app.rfcomm_gateway --log-level INFO --token "${CAMDETECT_TOKEN:?load the existing local token configuration}" --auto-agent --allowed-device "${CAMDETECT_PHONE_MAC:?load the approved phone address}" --fd-mode file --analyzed-study --stop-sniffer-on-exit
```

These variable names are shell placeholders, not new server configuration keys. Never put secret values in this checklist or evidence. The UUID remains `8f2f6a20-4b7a-4f7a-9f5b-2f8f3d9f4c21`. Analyzed mode and capture-only mode are mutually exclusive, and analyzed startup has no synthetic warmup.

Save the real phone preflight/server-info response. Require `analyzed_study=true`, `capture_only=false`, analysis support, profile `adaptive_round_phase_v1`, analysis versions `[2]`, checkpoint timing versions `[1]`, and v2 create/upload_action/append_events/checkpoint/status/finalize/abort/analyze/results capabilities. The response must disclose implemented `ClfSpike` and placeholder `ClfSeq` when analysis results arrive. Negotiation checks profile/capabilities/policy; it does **not** attest server-fingerprint equality. B's file comparison and declared authored-to-Linux mapping provide that separate source check.

## E. Run a separate short traffic-coverage check before the long study

Keep the study idle. Preserve the previous loose capture before starting this separate check. Use the existing confirmed capture interface from protected lab configuration; do not change channels, capture filters or classifier thresholds merely to obtain nonempty output. On the Pi, perform this operator-run 60-second capture through existing services, with stop in `finally`:

```bash
python3 - <<'PY'
import json, os, time
from app.services.camdetect_service import sniffer_start_service
from app.sniffer import stop_sniffer, get_sniffer_status
try:
    print(json.dumps(sniffer_start_service(os.environ['CAMDETECT_CAPTURE_INTERFACE'], warmup_analysis=False), sort_keys=True))
    time.sleep(60)
finally:
    print(json.dumps(stop_sniffer(), sort_keys=True))
    print(json.dumps(get_sniffer_status(), sort_keys=True))
PY
```

If the process crashes, use A's owned stop/status commands independently. Save the new capture under a separate recorded name, capture ID/timestamps and SHA-256 before a study capture can replace it. For that saved file:

```bash
sha256sum NEW_TRAFFIC_CAPTURE.pcapng
capinfos -c NEW_TRAFFIC_CAPTURE.pcapng
tshark -r NEW_TRAFFIC_CAPTURE.pcapng -Y 'wlan.fc.type == 2' -T fields -e frame.number | wc -l
python3 - NEW_TRAFFIC_CAPTURE.pcapng <<'PY'
import json, sys
from pathlib import Path
from app.pcap_processing import _collect_packets
packets, latest, details = _collect_packets(Path(sys.argv[1]))
print(json.dumps(dict(details, parser_accepted_packets=len(packets), parsed_device_series=len({mac for _, mac in packets}), latest_packet_timestamp=latest), sort_keys=True))
PY
```

Record four separate facts: total captured frames; Wi-Fi data-frame count and actual parser eligibility; parsed device-series count; and evidence that the intended test camera is among the observable sources using known lab device identity and controlled camera traffic. Nonzero aggregate traffic does not establish camera observability. The recovered recording had 16,339 management + 1,250 control + **zero data** frames. If eligible traffic, parsed series or intended-camera evidence is absent, keep the long study blocked and preserve the capture/logs.

## F. Run the first analyzed ROI phase only with usable intended-device traffic

Confirm readiness after all previous gates pass. Require real session-create and sniffer-start acknowledgements before baseline/actions. Preserve the configured 300-second cooldown, first-phase 30-second interval, four valid NFC repetitions per ROI, and configured 10-second observation delays; later interval tiers remain 60/120/240 seconds. Record actual NFC observations, timing/recovery errors and uploaded-event/sample acknowledgements. Transit/safe spaces have no action channel; during a valid ROI action, its scalar channel is active and other target channels retain their own independent history. NFC taps, entry/exit timing and long-duration physical timing are not covered by offline fixtures.

## G. Verify checkpoint → real analysis → correctly scoped scheduler decision

Inspect the session with `python3 scripts/inspect_multiroom_session.py SESSION_ID` and save the checkpoint/analysis identifiers. Confirm one immutable shared network artifact per checkpoint, a cumulative scalar action artifact for every target, exact matching time axes, and preserved N-channel storage. Verify acknowledged uploads precede checkpoint materialization and the final checkpoint acknowledgement precedes capture stop.

Require policy-2 analysis and result scope matching the session, checkpoint, round, phase and target space. Only the tested ROI with valid evidence can resolve; untested ROIs remain independent. Empty traffic, invalid statistics, missing timing evidence or unresolved classifier output must remain unresolved. Confirm the result disclosure separates implemented ClfSpike from placeholder ClfSeq. This supervised step verifies the actual connection and scheduling decision, not scientific detector accuracy.

## H. Stop safely and independently verify shutdown/outbox disposition

Use the phone's existing **Stop study safely** or recovery path and retain acknowledgements plus pending-outbox disposition. Confirm normal final checkpoint/stop/remaining-flush/status/finalize order when the session completes. If shutdown is uncertain, independently use:

```bash
python3 -m app.sniffer stop
python3 -m app.sniffer status
python3 scripts/inspect_multiroom_session.py SESSION_ID
```

Require A's stopped-owner conditions again. Clean Ctrl-C of the gateway invokes `--stop-sniffer-on-exit`; the independent status check still supplies the shutdown evidence. Do not erase pending requests, ownership evidence, session stores or rejected-build diagnostics to obtain a clean screen.

On any failure save: accepted APK receipt/identity; phone boot and recovery/outbox evidence; session/checkpoint/analysis IDs; compact request/response errors; server logs around the event; session inspection and ownership/status JSON; and the separately hashed traffic capture. Keep secret tokens and raw NFC UIDs out of reports. Phone unlock, physical NFC taps, real RFCOMM negotiation, intended-camera traffic, actual timing and stop latency remain supervised hardware checks.
