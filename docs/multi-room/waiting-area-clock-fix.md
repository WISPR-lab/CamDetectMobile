# Waiting-area timing failure: offline correction

The saved phone log for build `20260911T053012Z-d290f18b` shows session creation
and capture start succeeding. After waiting-area confirmation, the third active
`sniffer.status` response triggered `clock_alignment_drift`, stopped capture and
entered recovery. Recovery subsequently uploaded pending data and aborted.
The run did not reach a checkpoint.

The phone and server both added the original anchor's uncertainty to the current
offset bound. The original offset is a fixed numeric reference for the shared
network/action axis. Current evidence already bounds error from that reference
by its own uncertainty plus the distance between midpoint estimates.

Both implementations now use:

```text
initial_bound = ceil(initial_RTT / 2) + 50 ms
current_bound = ceil(current_RTT / 2) + 50 ms
              + abs(current_offset - initial_offset) + observation_age_allowance
alignment_bound = max(initial_bound, current_bound)
```

This preserves the immutable `clock_sync`, sample zero, checkpoint schema and
500 ms maximum. The 15-second freshness limit, 100 ppm age allowance, 900 ms RTT
ceiling, startup headroom and wall/monotonic continuity checks remain enforced.
Five-second capture health polling continues. Unsafe timing still stops capture
and preserves data for recovery. Logs now include the uncertainty components
when timing fails, plus one initial-anchor message; no repeated successful
alignment messages were added.

The six added session regression cases failed against the old calculation.
The corrected targeted Unity run passed all 120 tests, including an actual-scene
test that presses the start and waiting-area buttons, remains active through the
300-second cooldown and reaches the first action prompt. The tests use stable
clocks with asymmetric 366/55/325 ms exchanges based on the saved log's RTTs.
They do not claim exact replay: the log omitted raw server timestamps.
Signed 500/501 ms boundaries, clock jumps, stale observations, six-hour timing,
checkpoint replay and capture safety are also covered.

All full suites passed: 374 Unity EditMode, 210 Unity PlayMode, and 390 Python
tests. Each full suite ran once. The [test evidence](../../../.offline-clock-fix/test-results.json)
also records the six pre-fix failures and 120 passing targeted Unity cases.
The dedicated build validator and local APK inspector both passed.

## Replacement artifacts

- Build ID: `20260912T014633Z-bf8e22af`.
- [Accepted APK](../../Builds/NfcAnalyzedStudy/20260912T014633Z-bf8e22af/CamDetect-NfcAnalyzedStudy-Development.apk).
- [Accepted receipt](../../Builds/NfcAnalyzedStudy/20260912T014633Z-bf8e22af/CamDetect-NfcAnalyzedStudy-Development.build.json).
- APK SHA-256: `13c2d39d23b875767d5b053bfc879988726f7dd31511828469cb5b6a1e66ac92`.
- Mobile source fingerprint: `aca70d4b79c1b40e2166a81d50be4b86071b0e66b3f1033e37b6dafae4ed2cbf`.
- Runtime: `MultiRoomStudy / Production / NfcAnalyzedStudy / adaptive_round_phase_v1 / analysis policy 2 / checkpoint timing policy 1`.
- Compatible authored server fingerprint: `d2156f66db03827ffe0d4837a2b0c0b1a9aa4624dbfc415eb2768bfa58d5101d`.
- [Matching server package](../../../.offline-clock-fix/server/server-source-overlay-d2156f66db03827f-handoff-v2.zip).

The existing `Tools/Install-NfcAnalyzedStudy.ps1` now resolves this APK through
`Builds/NfcAnalyzedStudy/latest-accepted.json`; keep replacement installation
without `CleanInstall` to preserve the phone's outbox. The existing build
pipeline restored ordinary project settings after producing the accepted APK.
No scheduler, action counts, NFC reader, classification behavior, or one-room
code changed in this correction.

The matching [server handoff](../../../.offline-clock-fix/server/HANDOFF.md)
was prepared and verified offline. Update both mobile and server before the next
lab run: an old server can still reject checkpoints using the former bound.
This work makes no hardware-validation claim and does not deploy either device.
