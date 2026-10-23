# Checkpoint build installation and attestation

## Separate adaptive analyzed study build

Current analyzed artifacts attest local `interruption_policy_version=1` in the
receipt, build recipe, embedded profile and fresh runtime boot log. Unexpectedly
interrupted experiments stop safely and become inactive preserved archives;
their data queues never automatically synchronize or resume. See
[terminal interruption policy](../docs/multi-room/interruption-policy.md).
Older replay-first recovery instructions are historical and do not authorize
replaying an archived experiment. This local policy adds no server capability or
wire-schema requirement.

The checkpoint APK described below remains the fixed smoke-test profile. The adaptive study has its own **CamDetect > Multi-Room > Build NFC Analyzed Study APK** command (`MultiRoomNfcValidationBuild.BuildAnalyzedStudy`) and validator (`ValidateAnalyzedStudy`). They select `Production / NfcAnalyzedStudy` only in a temporary validation/build scene; the authored scene, ordinary Build Settings and existing checkpoint APK remain unchanged.

Each new artifact has its own `Builds/NfcAnalyzedStudy/<build-id>/` directory containing the APK, matching accepted `.build.json`, `source.sources.json`, `recipe.json`, `prepared.json`, and `identity.json`. `latest-accepted.json` selects only a fully verified build. A `REJECTED.json` record blocks inspection and installation, even if an adjacent sidecar claims acceptance. Older rejected APKs are never implicitly selected. Its generated identity attests `adaptive_round_phase_v1`, analysis policy version 2, preferred checkpoint timing policy 2, intervals 30/60/120/240, 300-second initial/inter-phase cooldown, four valid actions per ROI per phase, and both observation delays of 10 seconds. The detector advertises analysis version 2 and `multiroom_checkpoint_timing_versions: [1, 2]` under `--analyzed-study`. New experiments negotiate timing policy 2 for a maximum 120-second clock-observation lifetime; an older detector advertising only policy 1 retains its 15-second lifetime. Both keep the 500 ms uncertainty cap and clock-jump checks. The receipt records the preferred policy; the checkpoint records the negotiated policy. The installer still accepts an explicitly selected, previously accepted policy-1 artifact for rollback without relabeling it. Historical analysis-policy-1 records remain readable; server replay compatibility does not authorize phone replay of interrupted runs, and those records never supply corrected-policy cached decisions.

`MultiRoomSourceProvenance` records each relevant tracked/non-ignored untracked mobile input (Assets, Packages, ProjectSettings, Tools) and compatible server input (app, scripts, dependency manifests): relative path, SHA-256, Git status, full HEAD and branch. Source fingerprints are deterministic; timestamps/absolute paths are excluded. Secrets/signing keys, runtime data/captures, logs, generated validation scenes, APKs and the output manifest are excluded. The manifest hash and both source fingerprints are embedded beside the build ID and verified against the sidecar during local inspection. Relevant content/status changes between the pre-build snapshot and post-build verification reject attestation. Intentional temporary PlayerSettings overrides are restored before that verification; the APK identity records those overrides separately.

Inspect locally with `Tools/Inspect-NfcAnalyzedStudy.ps1 -AaptPath <aapt.exe>`. It verifies the accepted receipt, bound provenance files, APK SHA-256, package/version, Development launcher and exact embedded profile. It never installs, starts the Pi or claims runtime/physical attestation. `-Candidate` is only for the build's internal inspection before publication and cannot approve installation.

At the lab, use the dedicated entry to the existing attested installer:

```powershell
Tools/Install-NfcAnalyzedStudy.ps1 -AdbPath <adb.exe> -AaptPath <aapt.exe>
```

The default is the latest accepted build. To pin a recorded artifact, pass both `-ApkPath <build-id-directory/APK>` and `-SidecarPath <matching.build.json>`; partial paths are rejected. This entry reuses the same preserving replacement installation, package/version verification, optional APK readback, and fresh PID-scoped boot evidence as the capture installer. For analyzed study it additionally requires `stage=NfcAnalyzedStudy analyzed_study=True analysis_profile=adaptive_round_phase_v1 analysis_version=2`, checkpoints, the concrete production session service, and both exact source fingerprints. Timing-policy-2 builds also require `checkpoint_timing_version=2` in the fresh boot record. A mismatch blocks attestation. The captured `attestation.json` records the accepted receipt hash and does not claim NFC, real RFCOMM, server policy negotiation, or physical traffic validation. Those checks remain supervised lab steps. The capture/checkpoint installer continues to reject this separate profile.

Offline tooling tests: `Tools/Test-Inspect-NfcAnalyzedStudy.ps1`, `Tools/Test-Install-NfcValidation.ps1`, and `Tools/Test-Install-NfcAnalyzedStudy.ps1`. Installer tests replace every ADB operation with strict fixtures; they do not discover or contact hardware.

## Capture/checkpoint smoke test

Build with **CamDetect > Multi-Room > Build NFC Checkpoint Validation APK** (batch method `MultiRoomNfcValidationBuild.BuildCheckpoint`). Validate with `MultiRoomNfcValidationBuild.ValidateCheckpoint`. The authored Study scene and validator require Production / NfcSessionCaptureValidation, checkpoints enabled, four actions per target, and concrete production services. The build includes only `MultiRoomStudy.unity`.

The artifact is `Builds/NfcCheckpointValidation/CamDetect-NfcCheckpointValidation-Development.apk`, with a matching `.build.json`. Use the dedicated installer:

```powershell
Tools/Install-NfcCheckpointValidation.ps1 -AdbPath <adb.exe> -AaptPath <aapt.exe>
```

`-AaptPath` is optional when aapt is on PATH or discoverable in the SDK beside adb. `-LogRoot` selects the evidence directory. Installation replaces the APK and preserves app data. `-CleanInstall` explicitly uninstalls and deletes app data; it is not part of the capture test procedure.

Before contacting the phone, the installer verifies the local APK SHA-256, actual package/version/Development launcher metadata, and exact serialized generated build strings against the sidecar. `MultiRoomNfcValidationBuild` embeds `MultiRoomBuildIdentity` into the generated player scene through `ConfigureForBuild`; runtime identity comes from that object, not UI text. No rebuild is needed when only installer/deployment scripts change.

Installed checks require exactly one authorized device, the exact package/versionName/versionCode, the DEBUGGABLE package flag, a single base APK path, and the same Unity launcher activity as the local APK. Launch clears old logs and requires fresh package-PID-scoped `MultiRoomBoot` evidence matching build ID, commit, `scene=MultiRoomStudy mode=Production stage=NfcSessionCaptureValidation checkpoints=true`, command sink, and concrete connection/session/NFC services. Missing, stale, mismatched or mock identity fails attestation. An older capture APK without checkpoint identity and any NfcDeviceValidation APK are rejected. The embedded build profile also attests `actions_per_target=4`.

The older BuildCapture command and Install-NfcCaptureValidation script are compatibility aliases to this checkpoint build. The explicit **Build Local NFC Device Validation APK** command (legacy CLI `Build`) remains the local NfcDeviceValidation workflow; it configures a temporary build scene and leaves the authored capture scene unchanged. It cannot pass the dedicated checkpoint installer.

APK readback is optional. A completed `adb pull -Z` must match the complete local SHA-256 or attestation fails. A denied or incomplete transfer is recorded as `apk_pullback=unavailable`, with no claimed installed hash and no repeated polling. Local APK, installed package and runtime checks remain mandatory. A disconnected phone still fails subsequent required adb/boot checks. The report distinguishes `android_readback_denied` from `readback_transfer_unavailable`; neither is a hash match.

`attestation.json` and `boot-log.txt` default to `Logs/InstalledDevice/<build-id>/`. An unsuccessful repeat cannot retain a previous success record. Boot attestation proves the installed build and production service ownership; NFC, real RFCOMM, capture and clean finalization require separate evidence.

Targeted tooling checks, without a phone or Pi:

```powershell
Tools/Test-Install-NfcValidation.ps1
Tools/Test-Deploy-CaptureServer.ps1
python Tools/Test-CaptureServerDeploy.py
```

Historical local-NFC builds and their successful readbacks remain in `Logs/InstalledDevice/` and the historical production-launch report. They do not attest the current capture APK. Full Unity/Python runtime suites are unnecessary for tooling-only changes.
