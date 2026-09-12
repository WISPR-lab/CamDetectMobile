# Offline readiness record

Historical record for the build tested in the lab. The subsequent waiting-area
failure and its replacement software are documented in
[waiting-area-clock-fix.md](waiting-area-clock-fix.md); use that handoff for the next run.

Status: PASS — READY FOR SUPERVISED LAB VALIDATION. No unresolved offline software blocker remains.

This record covers offline software readiness only. No ADB discovery, SSH,
installation, deployment, live capture, remote restart or recovered-data change
was performed. NFC taps, unlock, RFCOMM negotiation, intended-camera traffic,
physical timing and real stop latency remain supervised lab checks.

## QualitySettings cause and correction

The original project selects `Ultra` in the Editor and explicitly defaults
Android to `Medium`. Its on-disk quality entries use serialization version 2.
Unity 2022.3.37f1 already loads their equivalent version-3 representation into
memory, including renamed skin/mipmap fields and new defaults.

An actual `BuildStreamedSceneAssetBundle(..., Android, ...)` reproduction
showed the same native QualitySettings object temporarily selecting Medium
and replacing its 15-entry platform-default map with an empty map during
scene export. Both direct SerializedObject reads and JSON observed this state.
The native operation restored Ultra and all 15 defaults afterward. No public
quality-change event was emitted. The disk file remained exactly 6,497 bytes.
The previous scene-boundary diagnostic called global `AssetDatabase.SaveAssets`
while that temporary native view was active, persisting it as an 8,872-byte file.
This separates native Android selection/export from serializer migration and
from the diagnostic write that caused the provenance failure.

Preparation now explicitly selects the authored Android default by its actual
name/settings and serializes while the complete Editor map is present. It
verifies every quality entry and render-pipeline reference, then freezes the
prepared bytes. Scene observation performs no save. Only the independently
reproduced native scene projection is accepted in that callback; prepared disk
bytes must remain intact, and all defaults must return in ordinary Editor
context. An empty Editor map or another field change fails with exact evidence.

Quality state, disk bytes and pre-existing dirty state restore automatically.
The earlier TMP preparation remains before input freeze. Callback failures are
latched before diagnostics so Unity catching an exception and restoring a
temporary state cannot turn a rejected build into an accepted one. Source,
recipe, prepared inputs and generated identity remain independently recorded;
the generated identity cannot enter its own source fingerprint.

Evidence: [native trace](../../../.offline-readiness-20260911/quality-trace/trace.md),
[direct native observations](../../../.offline-readiness-20260911/quality-scene-20260911T050857Z),
and the per-build lifecycle manifests linked below. Preparation and scene-bundle
reproductions compile no APK and are not presented as full player-build evidence.

## Final candidate

- Mobile branch: `Android+RPi&localServer`; HEAD `6c6c57650b23df722d80cf7a402de641f9bf29cf`.
- Build ID: 20260911T053012Z-d290f18b
- Source fingerprint: dc33fd0e34061cb3668d164f7543e35c62a4ff8ab24a6e71172b29d1710e5e06
- APK SHA-256: 63a7435d4f39271f1b150ae1c166550dfa3972fb3f4562ca7253a5bbacb4b3b8
- Configuration: `MultiRoomStudy / Production / NfcAnalyzedStudy / adaptive_round_phase_v1 / analysis policy 2 / checkpoint timing 1`.
- APK, accepted receipt, source manifest, recipe, prepared manifest and generated identity: [APK](../../Builds/NfcAnalyzedStudy/20260911T053012Z-d290f18b/CamDetect-NfcAnalyzedStudy-Development.apk); [accepted receipt](../../Builds/NfcAnalyzedStudy/20260911T053012Z-d290f18b/CamDetect-NfcAnalyzedStudy-Development.build.json); [source manifest](../../Builds/NfcAnalyzedStudy/20260911T053012Z-d290f18b/source.sources.json); [recipe](../../Builds/NfcAnalyzedStudy/20260911T053012Z-d290f18b/recipe.json); [prepared inputs](../../Builds/NfcAnalyzedStudy/20260911T053012Z-d290f18b/prepared.json); [identity](../../Builds/NfcAnalyzedStudy/20260911T053012Z-d290f18b/identity.json)
- Full APK builds this task: 1 (no diagnostic APK; preparation and real scene-bundle reproductions found the causes).
- Previous rejected builds, including `20260911T002207Z-611f0914`, remain rejected.

## Validation on this software snapshot

| Offline gate | Result actually executed |
| --- | --- |
| Focused Unity quality/provenance | 83/83 passed |
| Full Unity EditMode, once | 374/374 passed |
| Full Unity PlayMode, once | 202/203 initially; one test-fixture timer assertion failed |
| Affected PlayMode class after fixture correction | 9/9 passed, including the previously failing test |
| Full server Python, once | 385/385 passed, including four serialized cross-language round trips |
| APK inspector fixtures | 55/55 passed |
| Existing local/capture installer fixtures | 49/49 passed |
| Analyzed installer fixtures | 27/27 passed |
| Final dual-view server package fixtures | 11/11 passed |
| Independent final preservation/artifact checks | 93/93 passed |

The PlayMode fixture seeded a fractional fake clock from real Editor uptime.
Arithmetic reproduction demonstrated an artificial +1.14e-13-second mapping
offset capable of triggering the correct future-event rejection. The original
failure did not retain its exact epoch/rejection reason, so that specific cause
is an inference, documented in the linked fixture evidence. The fixture now uses
an exactly representable whole-second origin and stronger entry/vector
assertions. The strict 90 +/- .01 assertion and all runtime checks are unchanged.
Only that PlayMode test fixture changed after the full suites; its entire
nine-test class was rerun. The other 194 PlayMode cases and all EditMode/runtime
code are unchanged. No unresolved failed test remains and no second full suite
was run. Test source, logs and this correction are bound to the final snapshot
in the [readiness evidence](../../../.offline-readiness-20260911/final-readiness.json).

The existing four safety reproductions remain covered: invalid statistics cannot
resolve even a hidden-device ROI; accepted NFC timestamps preserve sample
boundaries; drift monitoring uses the immutable axis; and slow checkpoints do
not block emergency stop. Existing coverage exercises checkpoint/outbox replay,
finalization barriers, adaptive phases and independent ROI decisions, capture-only
analysis prohibition, negotiated policy 2, and protected one-room/mock paths.

The 385-test Python run includes four real serialized C# request → Python
worker/classifier → C# result/scheduler cases, with synthetic packet acquisition.
Valid classifier parity and empty/invalid unresolved outcomes passed. Long
timings use fake clocks. Hardware fixtures and synthetic data do not establish
scientific detector accuracy or real phone behavior.

Detailed XML/logs: [.offline-readiness-20260911](../../../.offline-readiness-20260911).
Protection/restoration and final-snapshot linkage: [93-check result](../../../.offline-readiness-20260911/preservation-final.json).

## Matching server handoff

- Branch `sniffing-on-rpi-ble`; HEAD `a0881c057098bac35e394eefbbdf375ce2aa0ada` plus all 25 intended dirty/untracked overlay files.
- Reviewed authored fingerprint: `0f57cbe9705e6f5a1f741a9eeac43a4bd7e43c3dfedf873547efce16a4711e3c`.
- Verified Linux deployment fingerprint: `1f161b3e31a7c2569e6578903100a743a938d777a9264e33e90273a0ddfd3c96`.
- [Package](../../../.offline-readiness-20260911/server/server-source-overlay-0f57cbe9705e6f5a-handoff-v2.zip), SHA-256 `3e2f3d330607ec9f4e9a5e6896b4719c63453d018206055f22aac38dc2fe602a`.
- [Deployment manifest](../../../.offline-readiness-20260911/server/server-deployment-manifest.json), SHA-256 `8ec4e8bcc33f16fae5829a4a35a01cc6ce22584877b29dabcda97ca2528218de`.
- [Verification/evidence](../../../.offline-readiness-20260911/server/server-readiness-evidence.json), [handoff procedure](../../../.offline-readiness-20260911/server/HANDOFF_NOTES.md).

The manifest reconstructs 102 specified files and verifies all 47 fingerprint
inputs. Only three named clean shell files change CRLF to LF for Linux; each
result equals its committed baseline blob. All non-shell bytes stay exact.
Two shell files participate in the fingerprint; required `wisc_setup.sh` is
independently hashed. The package excludes credentials, local environment files,
captures, experiment databases, recovered checkpoints and unrelated logs. A
baseline helper containing a development credential literal is referenced by
Git hash, not included in the archive or used to launch the gateway.

Do not deploy only the overlay onto an unchecked checkout. Verify the complete
Linux staging view against the manifest and preserve remote data and local
configuration. Current negotiation checks capabilities/profile/policy/timing,
not byte fingerprints; deployed file attestation is a separate mandatory step.
Exact dependency specification and tested versions are recorded. Existing
unpinned Python requirements are not an ARM lockfile; Pi dependency availability
must be checked on return without claiming it was tested offline.

## Supervised handoff

Use [LAB_RETURN_CHECKLIST.md](LAB_RETURN_CHECKLIST.md) in its A–H order and the
existing attested [Install-NfcAnalyzedStudy.ps1](../../Tools/Install-NfcAnalyzedStudy.ps1).
The wrapper reuses the established installer and accepts only a hash-bound
accepted receipt. Its offline tests mock every device operation. Installation
and fresh phone boot attestation have not occurred.

The recovered recording contained zero eligible Wi-Fi data frames. A separate
bounded traffic test must establish total frames, eligible data frames, parsed
series and observability of the intended camera before the long study. Do not
change filters or classifier thresholds merely to obtain nonempty output.

Unresolved offline software blockers: None. Only the supervised hardware/environment gates in the lab checklist remain.
