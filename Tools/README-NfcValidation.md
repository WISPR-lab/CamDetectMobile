# NFC Validation build and device attestation

Use Unity **2022.3.37f1** and the menu **CamDetect > Multi-Room > Build NFC Validation Development APK**. Do not use ordinary Unity **Build And Run** for this validation: its Build Settings may launch the mock prototype.

The dedicated command validates Production/NfcDeviceValidation and builds only `Assets/Scenes/MultiRoomStudy.unity`. It generates a timestamp plus random build ID, reads the current Git commit, temporarily sets product name `CamDetect NFC Validation`, version name `nfc-validation-<build-id>`, and a verifiable Android version code. Product/version/code and the APK/AAB setting are restored in `finally`, including when the build fails. Ordinary Build Settings are untouched.

The generated player scene contains a `MultiRoomBuildIdentity` object. The source scene is not given a persistent generated identity. Runtime metadata includes build ID, commit, scene, mode, stage, application ID, version name/code, output path, and UTC build time. The final APK hash is added to the sidecar after the APK exists.

Artifacts:

- `Builds/NfcValidation/CamDetect-NfcValidation-Development.apk`
- `Builds/NfcValidation/CamDetect-NfcValidation-Development.build.json`

Unlock the phone and accept its USB debugging authorization prompt. Connect exactly one authorized device, then run from the repository:

For NFC scanning, fully dismiss Keyguard using the phone's normal PIN/fingerprint when required. CamDetect can be visible above a lock screen that remains logically present; foreground UI or successful boot attestation alone does not prove the phone is unlocked. If the app requests a full unlock, return Home, complete it, reopen CamDetect and press Register again. The UID reader now returns `device_locked` before enable in that condition. This prerequisite was confirmed on the attested phone: scanning succeeded after its state changed from `ON_LOCKED` to `ON_UNLOCKED`.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Tools/Install-NfcValidation.ps1
```

If adb is not on `PATH`, supply `-AdbPath 'C:\path\to\adb.exe'`. `-ApkPath` and `-SidecarPath` can select copies of these exact artifacts; their hashes and embedded runtime identity must still match. Default installation uses `adb install -r -d`, preserving saved Bluetooth configuration. Add **`-CleanInstall` only when intentionally deleting all app data** through an uninstall/reinstall.

The script rejects mismatched local hashes before contacting adb, ambiguous or unauthorized devices, installation failure, incorrect installed versions, missing/split APK paths, installed APK hash mismatch, incorrect runtime types, incorrect build identity, and boot timeout. It clears logcat, force-stops the package, resolves and launches that package's launcher Activity, and reads Unity boot logs restricted to that package's current process ID. It never accepts an older build on the strength of an APK filename or a matching app label.

Installed-file verification uses `adb pull -Z` with at most three attempts. A controlled comparison using the same installed APK and temporary directory reproduced partial-transfer failure when the local destination file already existed; removing that file before `adb pull -Z` produced a complete matching APK. Each attempt therefore removes only the script's owned temporary file, leaving the same destination path absent before pulling. This is not treated as a proven compression or transport defect. A completed transfer must still match the full expected SHA-256; three failed attempts or a different APK hash fail attestation. Some devices deny reading `/data/app/.../base.apk`. Only an explicit permission denial follows the existing unavailable-hash path without retries: the script warns, records `installed_apk_hash_status=unavailable_device_permission`, and still requires exact installed version and boot identity. The evidence records that limitation rather than treating a partial transfer as verified.

With the absent-destination handling, the actual script completed on build `20260908T003841Z-b746791a`: the installed APK hash matched `be63a547e690c910243c2e5a4ea495070463f273ea12ccc156175fa0415ada98`, and package-specific boot identity passed. Evidence is in `Logs/InstalledDevice/20260908T003841Z-b746791a/attestation.json`. This confirms the installation procedure; physical scan and post-scan Android dispatch behavior require separate tests on each subsequent build.

Required boot evidence resembles:

```text
[MultiRoomBoot] build_id=20260907T010203Z-abcdef01 commit=310e2fb scene=MultiRoomStudy mode=Production stage=NfcDeviceValidation command_sink=MultiRoomStudyCoordinator connection_service=MultiRoomProductionConnectionService nfc_service=MultiRoomNfcServiceProvider input=AndroidNfcTagInput bridge_count=1 runtime_integrity=passed
```

This is an example, not a claimed device observation. The exact ID must be visible on the running phone. The script saves `boot-log.txt` and `attestation.json` under `Logs/InstalledDevice/<build-id>/`. An unsuccessful repeat removes any previous success record before collecting new boot evidence. Successful attestation proves installed-build and startup-object identity; it does not prove a physical NFC scan or Raspberry Pi response. Those tests remain explicit subsequent steps.

Offline script regression tests replace every adb command and contact no device:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Tools/Test-Install-NfcValidation.ps1
```

The subsequent final build `20260908T005844Z-eb41d500` also passed installed hash and runtime attestation, then passed real Raspberry Pi responses and physical tag registration while the tag remained held for five seconds without an external tag page. Final hardware evidence is `Logs/InstalledDevice/20260908T005844Z-eb41d500/phone-retest.json`; see the full [completion report](../docs/multi-room/production-launch-and-nfc-wiring.md).
