# Capture build installation and attestation

The current device procedure is [NFC session/capture validation](../docs/multi-room/nfc-session-capture-validation.md). Use the dedicated capture artifact and installer:

```powershell
Tools/Install-NfcCaptureValidation.ps1 -AdbPath <adb.exe> -AaptPath <aapt.exe>
```

`-AaptPath` is optional when aapt is on PATH or discoverable in the SDK beside adb. `-LogRoot` selects the evidence directory. Installation replaces the APK and preserves app data. `-CleanInstall` explicitly uninstalls and deletes app data; it is not part of the capture test procedure.

Before contacting the phone, the installer verifies the local APK SHA-256, actual package/version/Development launcher metadata, and exact serialized generated build strings against the sidecar. `MultiRoomNfcValidationBuild` embeds `MultiRoomBuildIdentity` into the generated player scene through `ConfigureForBuild`; runtime identity comes from that object, not UI text. No rebuild is needed when only installer/deployment scripts change.

Installed checks require exactly one authorized device, the exact package/versionName/versionCode, the DEBUGGABLE package flag, a single base APK path, and the same Unity launcher activity as the local APK. Launch clears old logs and requires fresh package-PID-scoped `MultiRoomBoot` evidence matching build ID, commit, Study scene, Production mode, capture-validation stage, command sink, and concrete connection/session/NFC services. Missing, stale, mismatched or mock identity fails attestation.

APK readback is optional. A completed `adb pull -Z` must match the complete local SHA-256 or attestation fails. A denied or incomplete transfer is recorded as `apk_pullback=unavailable`, with no claimed installed hash and no repeated polling. Local APK, installed package and runtime checks remain mandatory. A disconnected phone still fails subsequent required adb/boot checks. The report distinguishes `android_readback_denied` from `readback_transfer_unavailable`; neither is a hash match.

`attestation.json` and `boot-log.txt` default to `Logs/InstalledDevice/<build-id>/`. An unsuccessful repeat cannot retain a previous success record. Boot attestation proves the installed build and production service ownership; NFC, real RFCOMM, capture and clean finalization require separate evidence.

Targeted tooling checks, without a phone or Pi:

```powershell
Tools/Test-Install-NfcValidation.ps1
Tools/Test-Deploy-CaptureServer.ps1
python Tools/Test-CaptureServerDeploy.py
```

Historical local-NFC builds and their successful readbacks remain in `Logs/InstalledDevice/` and the historical production-launch report. They do not attest the current capture APK. Full Unity/Python runtime suites are unnecessary for tooling-only changes.
