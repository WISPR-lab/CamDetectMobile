# Offline end-to-end installer behavior: every ADB operation below is a strict fixture.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Install-NfcAnalyzedStudy.ps1')
. (Join-Path $PSScriptRoot 'NfcAnalyzedArtifactTestFixture.ps1')

function Reset-InstallFixture {
    param([int]$CheckpointTimingVersion = 2)
    Reset-Scenario -CheckpointTimingVersion $CheckpointTimingVersion
    $script:calls = New-Object 'System.Collections.Generic.List[string]'
    $script:installedVersion = $script:metadata.version_name; $script:installedCode = [string]$script:metadata.version_code
    $script:pullMode = 'match'
    $script:bootLine = '[MultiRoomBoot] build_id=' + $script:metadata.build_id + ' commit=' + $script:metadata.git_commit +
        ' scene=MultiRoomStudy mode=Production stage=NfcAnalyzedStudy command_sink=MultiRoomStudyCoordinator' +
        ' connection_service=MultiRoomProductionConnectionService nfc_service=MultiRoomNfcServiceProvider input=AndroidNfcTagInput' +
        ' bridge_count=1 checkpoints=true session_service=MultiRoomProductionSessionService analyzed_study=True' +
        ' analysis_profile=adaptive_round_phase_v1 analysis_version=2 waiting_policy_version=2 interruption_policy_version=1 cooldown_timing_policy=per_roi_tail_boundary_nonblocking_v1 incremental_selection_policy=roi_tbd_only_v2 source_fingerprint=' + $script:metadata.source_fingerprint +
        ' compatible_server_fingerprint=' + $script:metadata.compatible_server_fingerprint + ' runtime_integrity=passed'
    if ($CheckpointTimingVersion -eq 2) { $script:bootLine += ' checkpoint_timing_version=2' }
}
function Invoke-NfcAdb {
    param([string]$Executable, [string[]]$Command)
    if ($Executable -cne 'OFFLINE_ADB') { throw 'Fixture rejects real device tooling.' }
    $joined = $Command -join ' '; $script:calls.Add($joined); $output=@(); $exitCode=0
    if ($joined -ceq 'devices') { $output=@('List of devices attached', 'FIXTURE_PHONE device') }
    elseif ($joined -match ' install ') { $output=@('Success') }
    elseif ($joined -match ' dumpsys package ') { $output=@('  Package [com.Rf.camdetectRpi] (fixture):', "    versionName=$script:installedVersion", "    versionCode=$script:installedCode minSdk=26", '    pkgFlags=[ DEBUGGABLE HAS_CODE ]') }
    elseif ($joined -match ' pm path ') { $output=@('package:/data/app/fixture/base.apk') }
    elseif ($joined -match ' pull ') {
        if ($Command -notcontains '-Z') { throw 'Expected explicit uncompressed pull.' }
        $target=$Command[$Command.Length-1]
        if ($script:pullMode -ceq 'mismatch') { [IO.File]::WriteAllBytes($target, [byte[]](1,2,3)) }
        elseif ($script:pullMode -ceq 'denied') { $exitCode=1; $output=@('Permission denied') }
        else { [IO.File]::WriteAllBytes($target, [IO.File]::ReadAllBytes($script:testApk)) }
    }
    elseif ($joined -match ' resolve-activity ') { $output=@('com.Rf.camdetectRpi/com.unity3d.player.UnityPlayerActivity') }
    elseif ($joined -match ' pidof ') { $output=@('4242') }
    elseif ($joined -match ' logcat -d ') {
        if ($Command -notcontains '--pid=4242' -or $Command -notcontains 'Unity:I' -or $Command -notcontains '*:S') { throw 'Boot attestation must use package PID-scoped Unity logs.' }
        if ($script:bootLine) { $output=@($script:bootLine) }
    }
    elseif ($joined -match ' logcat -c$| am force-stop | am start ') { }
    else { throw "Unrecognized fixture command: $joined" }
    return [pscustomobject]@{ExitCode=$exitCode;Output=$output}
}
function Install-Fixture {
    Invoke-NfcAnalyzedStudyInstall -Apk $script:testApk -Sidecar $script:testSidecar -Adb 'OFFLINE_ADB' -Aapt 'OFFLINE_AAPT' `
        -LogRoot (Join-Path $testRoot 'InstalledDevice') -BootTimeout 0
}
function Expect-NoDeviceFailure {
    param([scriptblock]$Action, [string]$Pattern)
    Expect-Failure $Action $Pattern
    if ($script:calls.Count -ne 0) { throw 'Invalid local artifact must fail before any fixture ADB operation.' }
}

Reset-InstallFixture
$result=Install-Fixture
if ($result.overall_attestation -cne 'PASS' -or !$result.accepted_build_receipt -or $result.analysis_version -ne 2 -or $result.interruption_policy_version -ne 1 -or
    $result.cooldown_timing_policy -cne 'per_roi_tail_boundary_nonblocking_v1' -or $result.incremental_selection_policy -cne 'roi_tbd_only_v2' -or
    $result.source_fingerprint -cne $script:metadata.source_fingerprint -or $result.compatible_server_fingerprint -cne $script:metadata.compatible_server_fingerprint -or
    $result.server_policy_negotiation_tested -or $result.physical_nfc_tested -or $result.real_rfcomm_response_tested) {
    throw 'Analyzed attestation must retain exact accepted identity and leave hardware/server negotiation tests unclaimed.'
}
if (@($script:calls | Where-Object { $_ -match ' install -r -d ' }).Count -ne 1 -or @($script:calls | Where-Object { $_ -match ' uninstall ' }).Count -ne 0) {
    throw 'Analyzed entry must reuse exactly one preserving replacement installation.'
}
$script:passed++

Reset-InstallFixture -CheckpointTimingVersion 1
$result=Install-Fixture
if ($result.checkpoint_timing_version -ne 1 -or $result.overall_attestation -cne 'PASS') { throw 'Preserved policy-1 rollback artifact must remain installable without a new boot field.' }
$script:passed++
Reset-InstallFixture; $script:bootLine=$script:bootLine.Replace(' checkpoint_timing_version=2','')
Expect-Failure { Install-Fixture } 'expected checkpoint_timing_version'
Reset-InstallFixture; $script:bootLine=$script:bootLine.Replace('checkpoint_timing_version=2','checkpoint_timing_version=1')
Expect-Failure { Install-Fixture } 'expected checkpoint_timing_version'
Reset-InstallFixture; $script:bootLine+=' checkpoint_timing_version=2'
Expect-Failure { Install-Fixture } 'Duplicate checkpoint_timing_version'

foreach ($state in @('REJECTED','CANDIDATE','')) {
    Reset-InstallFixture; $script:metadata.verification_result=$state; Save-Sidecar
    Expect-NoDeviceFailure { Install-Fixture } 'requires a ACCEPTED receipt'
}
Reset-InstallFixture; [IO.File]::WriteAllText((Join-Path $buildRoot 'REJECTED.json'), 'partial rejection')
Expect-NoDeviceFailure { Install-Fixture } 'rejected build record'
Reset-InstallFixture; Remove-Item -LiteralPath $script:testSidecar -Force
Expect-NoDeviceFailure { Install-Fixture } 'matching build receipt'
Reset-InstallFixture; [IO.File]::AppendAllText($script:testApk,'new APK bytes')
Expect-NoDeviceFailure { Install-Fixture } 'APK SHA-256'
Reset-InstallFixture; $script:metadata.source_fingerprint=('f'*64); Save-Sidecar
Expect-NoDeviceFailure { Install-Fixture } 'Source manifest identity'
Reset-InstallFixture; $script:metadata.analysis_version=1; Save-Sidecar
Expect-NoDeviceFailure { Install-Fixture } 'exact adaptive timing profile'
Reset-InstallFixture; $script:metadata.incremental_selection_policy='all_devices'; Save-Sidecar
Expect-NoDeviceFailure { Install-Fixture } 'exact adaptive timing profile'
Reset-InstallFixture; $script:metadata.incremental_selection_policy='roi_tbd_only_v1'; Save-Sidecar
Expect-NoDeviceFailure { Install-Fixture } 'exact adaptive timing profile'
Reset-InstallFixture; $script:metadata.PSObject.Properties.Remove('incremental_selection_policy'); Save-Sidecar
Expect-NoDeviceFailure { Install-Fixture } 'missing incremental_selection_policy'
Reset-InstallFixture; $script:metadata.interruption_policy_version=0; Save-Sidecar
Expect-NoDeviceFailure { Install-Fixture } 'exact adaptive timing profile'
Reset-InstallFixture; $script:metadata.cooldown_timing_policy='result_arrival_restart'; Save-Sidecar
Expect-NoDeviceFailure { Install-Fixture } 'exact adaptive timing profile'
Reset-InstallFixture; $script:metadata.PSObject.Properties.Remove('cooldown_timing_policy'); Save-Sidecar
Expect-NoDeviceFailure { Install-Fixture } 'missing cooldown_timing_policy'
Reset-InstallFixture
Expect-NoDeviceFailure { Invoke-NfcValidationInstall -Apk $script:testApk -Sidecar $script:testSidecar -Adb 'OFFLINE_ADB' -Aapt 'OFFLINE_AAPT' -LogRoot $testRoot } 'supported Production NFC validation'
Reset-InstallFixture
Expect-NoDeviceFailure { Invoke-NfcAnalyzedStudyInstall -Apk $script:testApk -Adb 'OFFLINE_ADB' } 'Supply both analyzed APK'

foreach ($replacement in @(
    @('stage=NfcAnalyzedStudy','stage=NfcDeviceValidation'),
    @('stage=NfcAnalyzedStudy','stage=NfcSessionCaptureValidation'),
    @('mode=Production','mode=Mock'),
    @('analyzed_study=True','analyzed_study=False'),
    @('analysis_profile=adaptive_round_phase_v1','analysis_profile=legacy'),
    @('analysis_version=2','analysis_version=1'),
    @('incremental_selection_policy=roi_tbd_only_v2','incremental_selection_policy=all_devices'),
    @('interruption_policy_version=1','interruption_policy_version=0'),
    @('cooldown_timing_policy=per_roi_tail_boundary_nonblocking_v1','cooldown_timing_policy=result_arrival_restart'),
    @(('source_fingerprint='+('1'*64)),('source_fingerprint='+('f'*64))),
    @(('compatible_server_fingerprint='+('2'*64)),('compatible_server_fingerprint='+('f'*64))),
    @('session_service=MultiRoomProductionSessionService','session_service=MockSessionService'),
    @('checkpoints=true','checkpoints=false')
)) {
    Reset-InstallFixture; $script:bootLine=$script:bootLine.Replace($replacement[0],$replacement[1])
    Expect-Failure { Install-Fixture } 'runtime boot evidence does not match'
    if (Test-Path -LiteralPath (Join-Path $testRoot ('InstalledDevice/'+$script:metadata.build_id+'/attestation.json'))) {
        throw 'Failed analyzed attestation must revoke earlier success evidence.'
    }
}
Reset-InstallFixture; $script:bootLine=$script:bootLine.Replace('analysis_version=2','')
Expect-Failure { Install-Fixture } 'expected analysis_version'
Reset-InstallFixture; $script:bootLine+=' analysis_version=2'
Expect-Failure { Install-Fixture } 'Duplicate analysis_version'
Reset-InstallFixture; $script:bootLine=$script:bootLine.Replace('interruption_policy_version=1','')
Expect-Failure { Install-Fixture } 'expected interruption_policy_version'
Reset-InstallFixture; $script:bootLine+=' interruption_policy_version=1'
Expect-Failure { Install-Fixture } 'Duplicate interruption_policy_version'
Reset-InstallFixture; $script:bootLine=$script:bootLine.Replace('cooldown_timing_policy=per_roi_tail_boundary_nonblocking_v1','')
Expect-Failure { Install-Fixture } 'expected cooldown_timing_policy'
Reset-InstallFixture; $script:bootLine+=' cooldown_timing_policy=per_roi_tail_boundary_nonblocking_v1'
Expect-Failure { Install-Fixture } 'Duplicate cooldown_timing_policy'
Reset-InstallFixture; $script:installedVersion='old-version'
Expect-Failure { Install-Fixture } 'versionName/versionCode'
Reset-InstallFixture; $script:pullMode='mismatch'
Expect-Failure { Install-Fixture } 'Installed base APK SHA-256'
Reset-InstallFixture; $script:pullMode='denied'
$result=Install-Fixture
if ($result.installed_apk_hash_status -cne 'unavailable' -or $result.boot_identity -cne 'verified') { throw 'Unavailable readback must leave exact boot identity mandatory and hash unclaimed.' }
$script:passed++
# The default wrapper delegates selection to the already-tested accepted-reference resolver.
Reset-InstallFixture
$script:selectionCalls=0
function Resolve-NfcAnalyzedAcceptedArtifact {
    param([string]$Directory)
    if ($Directory.Replace('\','/') -notmatch '/Builds/NfcAnalyzedStudy$') { throw 'Unexpected analyzed artifact root.' }
    $script:selectionCalls++
    return [pscustomobject]@{Apk=$script:testApk;Sidecar=$script:testSidecar}
}
$result=Invoke-NfcAnalyzedStudyInstall -Adb 'OFFLINE_ADB' -Aapt 'OFFLINE_AAPT' -LogRoot (Join-Path $testRoot 'InstalledDevice') -BootTimeout 0
if ($script:selectionCalls -ne 1 -or !$result.accepted_build_receipt) { throw 'Default entry must select and validate one accepted artifact.' }
$script:passed++
Write-Host "PASS: $script:passed offline analyzed install-and-attestation tests. All ADB calls were fixtures; no hardware was contacted."
