# Offline behavior tests. All adb calls are replaced; this script never contacts a phone.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Install-NfcValidation.ps1')

$testRoot = Join-Path (Split-Path -Parent $PSScriptRoot) ('Logs/InstallScriptTests/' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $testRoot -Force
$script:testApk = Join-Path $testRoot 'validation.apk'
$script:testSidecar = Join-Path $testRoot 'validation.build.json'
[IO.File]::WriteAllBytes($script:testApk, [byte[]](1, 2, 3, 4, 5, 6))
$script:metadata = [ordered]@{
    build_id = '20260907T010203Z-abcdef01'; git_commit = '310e2fb'
    scene = 'Assets/Scenes/MultiRoomStudy.unity'; mode = 'Production'; stage = 'NfcDeviceValidation'
    application_id = 'com.Rf.camdetectRpi'; version_name = 'nfc-validation-20260907T010203Z-abcdef01'; version_code = 210000001
    apk_path = $script:testApk; apk_sha256 = (Get-FileHash -LiteralPath $script:testApk -Algorithm SHA256).Hash.ToLowerInvariant()
    built_utc = '2026-09-07T01:02:03.0000000Z'
}
$script:passed = 0

function Reset-Scenario {
    $script:calls = New-Object 'System.Collections.Generic.List[string]'
    $script:deviceLines = @('List of devices attached', 'TEST_PHONE device')
    $script:installedVersion = $script:metadata.version_name
    $script:installedCode = [string]$script:metadata.version_code
    $script:pullMode = 'match'
    $script:pullAttempts = 0
    $script:deviceOffline = $false
    $script:installedPackage = 'com.Rf.camdetectRpi'; $script:debugFlag = 'DEBUGGABLE'
    $script:launcher = 'com.Rf.camdetectRpi/com.unity3d.player.UnityPlayerActivity'
    $script:localPackage = $script:metadata.application_id; $script:localVersion = $script:metadata.version_name
    $script:localCode = [string]$script:metadata.version_code; $script:localDebuggable = $true
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    Remove-Item -LiteralPath $script:testApk -Force
    $zip = [IO.Compression.ZipFile]::Open($script:testApk, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $entry = $zip.CreateEntry('assets/bin/Data/level0')
        $writer = New-Object IO.BinaryWriter($entry.Open())
        try {
            foreach ($value in $script:metadata.Values) {
                $bytes = [Text.Encoding]::UTF8.GetBytes([string]$value)
                $writer.Write([int]$bytes.Length); $writer.Write($bytes)
            }
        } finally { $writer.Dispose() }
    } finally { $zip.Dispose() }
    $script:metadata.apk_sha256 = (Get-FileHash -LiteralPath $script:testApk -Algorithm SHA256).Hash.ToLowerInvariant()
    $script:bootLine = '[MultiRoomBoot] build_id=20260907T010203Z-abcdef01 commit=310e2fb scene=MultiRoomStudy mode=Production stage=NfcDeviceValidation command_sink=MultiRoomStudyCoordinator connection_service=MultiRoomProductionConnectionService nfc_service=MultiRoomNfcServiceProvider input=AndroidNfcTagInput bridge_count=1 runtime_integrity=passed'
    [IO.File]::WriteAllText($script:testSidecar, ($script:metadata | ConvertTo-Json))
}

function Resolve-NfcAapt { param([string]$Aapt, [string]$Adb); return 'OFFLINE_AAPT' }
function Invoke-NfcAapt {
    param([string]$Executable, [string]$Apk)
    return "package: name='$script:localPackage' versionCode='$script:localCode' versionName='$script:localVersion'`nlaunchable-activity: name='com.unity3d.player.UnityPlayerActivity'`n" + $(if ($script:localDebuggable) { 'application-debuggable' } else { '' })
}

function Invoke-NfcAdb {
    param([string]$Executable, [string[]]$Command)
    $joined = $Command -join ' '
    $script:calls.Add($joined)
    $output = @()
    $code = 0
    if ($script:deviceOffline) { return [pscustomobject]@{ ExitCode = 1; Output = @('device offline') } }
    if ($joined -eq 'devices') { $output = $script:deviceLines }
    elseif ($joined -match ' install ') { $output = @('Success') }
    elseif ($joined -match ' uninstall ') { $output = @('Success') }
    elseif ($joined -match ' dumpsys package ') { $output = @("  Package [$script:installedPackage] (abc):", "    versionName=$script:installedVersion", "    versionCode=$script:installedCode minSdk=26 targetSdk=34", "    pkgFlags=[ $script:debugFlag HAS_CODE ]") }
    elseif ($joined -match ' pm path ') { $output = @('package:/data/app/test/base.apk') }
    elseif ($joined -match ' pull ') {
        if ($Command -notcontains '-Z') { throw 'Installed APK verification must use an explicit uncompressed adb pull.' }
        if (Test-Path -LiteralPath $Command[$Command.Length - 1]) { throw 'The owned temporary destination must be absent before every adb pull attempt, including retries.' }
        $script:pullAttempts++
        if ($script:pullMode -eq 'permission') { $code = 1; $output = @('adb: error: Permission denied') }
        elseif ($script:pullMode -eq 'transient' -and $script:pullAttempts -eq 1) { $code = 1; [IO.File]::WriteAllBytes($Command[$Command.Length - 1], [byte[]](1, 2)); $output = @('24% partial transfer') }
        elseif ($script:pullMode -eq 'disconnect') { $code = 1; $script:deviceOffline = $true; $output = @('adb: error: device offline') }
        elseif ($script:pullMode -eq 'android12') { $code = 1; $output = @('adb: error: failed to read copy response') }
        elseif ($script:pullMode -eq 'mismatch') { [IO.File]::WriteAllBytes($Command[$Command.Length - 1], [byte[]](9, 9)) }
        else { [IO.File]::WriteAllBytes($Command[$Command.Length - 1], [IO.File]::ReadAllBytes($script:testApk)) }
    }
    elseif ($joined -match ' resolve-activity ') { $output = @($script:launcher) }
    elseif ($joined -match ' pidof ') { $output = @('4242') }
    elseif ($joined -match ' logcat -d ') {
        if ($Command -notcontains '--pid=4242' -or $Command -notcontains 'Unity:I' -or $Command -notcontains '*:S') { throw 'Boot logs must be restricted to the package process and Unity tag using separate adb arguments.' }
        if ($script:bootLine) { $output = @($script:bootLine) }
    }
    elseif ($joined -match ' logcat -c$| am force-stop | am start ') { }
    else { throw "Test mock does not recognize adb call: $joined" }
    return [pscustomobject]@{ ExitCode = $code; Output = $output }
}

function Run-Install {
    param([switch]$Clean, [string]$RequiredStage, [switch]$RequireCheckpoints)
    return Invoke-NfcValidationInstall -Apk $script:testApk -Sidecar $script:testSidecar -Adb 'OFFLINE_TEST_ONLY' -LogRoot (Join-Path $testRoot 'InstalledDevice') -RequiredStage $RequiredStage -RequireCheckpoints:$RequireCheckpoints -BootTimeout 0 -Clean:$Clean
}

function Assert-Test {
    param([bool]$Condition, [string]$Message)
    if (!$Condition) { throw "ASSERTION FAILED: $Message" }
}

function Expect-Failure {
    param([scriptblock]$Action, [string]$Pattern)
    $failed = $false
    try { & $Action | Out-Null }
    catch { $failed = $true; if ($_.Exception.Message -notmatch $Pattern) { throw } }
    if (!$failed) { throw "Expected a failure matching: $Pattern" }
    $script:passed++
}

Reset-Scenario
$result = Run-Install
Assert-Test ($result.boot_identity -eq 'verified' -and $result.installed_apk_hash_status -eq 'verified') 'Exact installed APK and runtime must attest.'
Assert-Test (@($script:calls | Where-Object { $_ -match ' install -r -d ' }).Count -eq 1) 'Replacement installation must happen exactly once.'
Assert-Test (@($script:calls | Where-Object { $_ -match ' uninstall ' }).Count -eq 0) 'Default installation must preserve settings.'
Assert-Test (Test-Path -LiteralPath (Join-Path $testRoot ('InstalledDevice/' + $script:metadata.build_id + '/boot-log.txt'))) 'Boot evidence must be saved.'
$script:passed++

Reset-Scenario
$result = Run-Install -Clean
Assert-Test (@($script:calls | Where-Object { $_ -match ' uninstall ' }).Count -eq 1) 'Explicit clean installation must uninstall exactly once.'
$script:passed++

Reset-Scenario
$wrongHash = $script:metadata | ConvertTo-Json | ConvertFrom-Json; $wrongHash.apk_sha256 = ('0' * 64)
[IO.File]::WriteAllText($script:testSidecar, ($wrongHash | ConvertTo-Json))
Expect-Failure { Run-Install } 'SHA-256 does not match'
Assert-Test ($script:calls.Count -eq 0) 'Hash mismatch must be rejected before adb is called.'

foreach ($devices in @(@('TEST_PHONE unauthorized'), @('PHONE_A device', 'PHONE_B device'), @(), @('TEST_PHONE offline'), @('PHONE_A device', 'PHONE_B no permissions'))) {
    Reset-Scenario; $script:deviceLines = @('List of devices attached') + $devices
    Expect-Failure { Run-Install } 'Exactly one authorized Android device'
    Assert-Test (@($script:calls | Where-Object { $_ -match ' install ' }).Count -eq 0) 'Unavailable/ambiguous devices must not be installed.'
}

Reset-Scenario; $script:installedVersion = '0.1'
Expect-Failure { Run-Install } 'versionName/versionCode'
Reset-Scenario; $script:installedCode = '1'
Expect-Failure { Run-Install } 'versionName/versionCode'
Reset-Scenario; $script:pullMode = 'mismatch'
Expect-Failure { Run-Install } 'Installed base APK SHA-256'
Reset-Scenario; $script:pullMode = 'disconnect'
Expect-Failure { Run-Install } 'adb failed'
Assert-Test ($script:pullAttempts -eq 1) 'Optional readback must not repeatedly poll an unavailable device.'
Reset-Scenario; $script:pullMode = 'transient'
$result = Run-Install
Assert-Test ($script:pullAttempts -eq 1 -and $result.apk_pullback -eq 'unavailable' -and $null -eq $result.installed_apk_sha256) 'Partial transfer must not be treated as a verified hash.'
$script:passed++
Reset-Scenario; $script:pullMode = 'permission'
$result = Run-Install
Assert-Test ($result.apk_pullback -eq 'unavailable' -and $result.apk_pullback_reason -eq 'android_readback_denied' -and $null -eq $result.installed_apk_sha256) 'Permission-restricted pull must be explicitly reported.'
Assert-Test ($script:pullAttempts -eq 1) 'Permission denial must retain its explicit handling without retries.'
$script:passed++

Reset-Scenario; $script:pullMode = 'android12'
$result = Run-Install
Assert-Test ($result.apk_pullback -eq 'unavailable' -and $result.overall_attestation -eq 'PASS') 'Android 12 unavailable readback must still require and accept exact package plus boot identity.'
$script:passed++
foreach ($field in @('localPackage','localVersion','localCode')) {
    Reset-Scenario; Set-Variable -Scope Script -Name $field -Value 'wrong'
    Expect-Failure { Run-Install } 'Local APK package/version'
    Assert-Test ($script:calls.Count -eq 0) 'Local APK mismatch must fail before adb.'
}
Reset-Scenario; $script:localDebuggable = $false
Expect-Failure { Run-Install } 'debuggable Unity Development'
Reset-Scenario
Expect-Failure { Run-Install -RequiredStage NfcSessionCaptureValidation } 'required dedicated production stage'
Assert-Test ($script:calls.Count -eq 0) 'The dedicated capture installer must reject an otherwise valid local-NFC build before adb.'
Reset-Scenario
$wrongCommit = $script:metadata | ConvertTo-Json | ConvertFrom-Json; $wrongCommit.git_commit = 'abcdef0'
[IO.File]::WriteAllText($script:testSidecar, ($wrongCommit | ConvertTo-Json))
Expect-Failure { Run-Install } 'Generated player metadata'
Assert-Test ($script:calls.Count -eq 0) 'Generated metadata mismatch must fail before adb.'
Reset-Scenario; $script:installedPackage = 'com.other.app'
Expect-Failure { Run-Install } 'Installed package identity/debuggable'
Reset-Scenario; $script:debugFlag = 'HAS_CODE'
Expect-Failure { Run-Install } 'Installed package identity/debuggable'
Reset-Scenario; $script:launcher = 'com.Rf.camdetectRpi/com.other.Activity'
Expect-Failure { Run-Install } 'launcher Activity'
Reset-Scenario; $script:pullMode = 'android12'; $script:bootLine = $script:bootLine.Replace('commit=310e2fb','commit=1234567')
Expect-Failure { Run-Install } 'runtime boot evidence'

foreach ($replacement in @(
    @('build_id=20260907T010203Z-abcdef01', 'build_id=20260906T010203Z-abcdef01'),
    @('commit=310e2fb', 'commit=1234567'),
    @('scene=MultiRoomStudy', 'scene=MultiRoomPrototype'),
    @('mode=Production', 'mode=Mock'),
    @('stage=NfcDeviceValidation', 'stage=Unwired'),
    @('command_sink=MultiRoomStudyCoordinator', 'command_sink=MultiRoomMockFlowController'),
    @('connection_service=MultiRoomProductionConnectionService', 'connection_service=MultiRoomMockConnectionService'),
    @('nfc_service=MultiRoomNfcServiceProvider', 'nfc_service=MockNfcService'),
    @('input=AndroidNfcTagInput', 'input=MockNfcTagInput'),
    @('bridge_count=1', 'bridge_count=2'),
    @('runtime_integrity=passed', 'runtime_integrity=blocked')
)) {
    Reset-Scenario; $script:bootLine = $script:bootLine.Replace($replacement[0], $replacement[1])
    Expect-Failure { Run-Install } 'runtime boot evidence does not match'
    Assert-Test (!(Test-Path -LiteralPath (Join-Path $testRoot ('InstalledDevice/' + $script:metadata.build_id + '/attestation.json')))) 'Failed repeat attestation must not retain an earlier success file.'
}
Reset-Scenario; $script:bootLine += ' bridge_count=1'
Expect-Failure { Run-Install } 'Duplicate bridge_count'
Reset-Scenario; $script:bootLine = ''
Expect-Failure { Run-Install } 'Timed out'

$script:metadata.stage = 'NfcSessionCaptureValidation'
$script:metadata.version_name = 'nfc-capture-validation-' + $script:metadata.build_id
Reset-Scenario
$script:bootLine = $script:bootLine.Replace('stage=NfcDeviceValidation', 'stage=NfcSessionCaptureValidation') + ' session_service=MultiRoomProductionSessionService'
$result = Run-Install
Assert-Test ($result.boot_identity -eq 'verified') 'Capture stage must preserve the full installed identity verification.'
$script:passed++
$script:bootLine = $script:bootLine.Replace('session_service=MultiRoomProductionSessionService', 'session_service=MockSessionService')
Expect-Failure { Run-Install } 'expected session_service'
$script:bootLine = $script:bootLine.Replace('stage=NfcSessionCaptureValidation', 'stage=NfcDeviceValidation')
Expect-Failure { Run-Install } 'expected stage'

Reset-Scenario
Expect-Failure { Run-Install -RequireCheckpoints } 'requires checkpoints=true'
Assert-Test ($script:calls.Count -eq 0) 'Older capture APK without checkpoints must be rejected before adb.'

$script:metadata.checkpoints = $true
$script:metadata.build_profile = 'stage=NfcSessionCaptureValidation checkpoints=true actions_per_target=4'
$script:metadata.version_name = 'nfc-checkpoint-validation-' + $script:metadata.build_id
Reset-Scenario
$script:bootLine = $script:bootLine.Replace('stage=NfcDeviceValidation', 'stage=NfcSessionCaptureValidation') + ' session_service=MultiRoomProductionSessionService checkpoints=true'
$result = Run-Install -RequiredStage NfcSessionCaptureValidation -RequireCheckpoints
Assert-Test ($result.checkpoints -and $result.stage -ceq 'NfcSessionCaptureValidation' -and $result.boot_identity -eq 'verified') 'Checkpoint APK must attest the exact capture stage, checkpoint flag, and real services.'
$script:passed++
foreach ($replacement in @(
    @('stage=NfcSessionCaptureValidation', 'stage=NfcDeviceValidation'),
    @('checkpoints=true', 'checkpoints=false'),
    @('checkpoints=true', ''),
    @('mode=Production', 'mode=Mock'),
    @('scene=MultiRoomStudy', 'scene=MultiRoomPrototype')
)) {
    $savedLine = $script:bootLine
    $script:bootLine = $savedLine.Replace($replacement[0], $replacement[1])
    Expect-Failure { Run-Install -RequiredStage NfcSessionCaptureValidation -RequireCheckpoints } 'runtime boot evidence does not match'
    $script:bootLine = $savedLine
}
$invalidProfile = $script:metadata | ConvertTo-Json | ConvertFrom-Json
$invalidProfile.build_profile = 'stage=NfcDeviceValidation checkpoints=true actions_per_target=1'
[IO.File]::WriteAllText($script:testSidecar, ($invalidProfile | ConvertTo-Json))
Expect-Failure { Run-Install -RequireCheckpoints } 'Checkpoint build profile'

Write-Host "PASS: $script:passed offline install-and-attestation behavior tests. No real adb calls were made."
