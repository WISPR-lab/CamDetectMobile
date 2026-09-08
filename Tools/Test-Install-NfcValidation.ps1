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
    $script:bootLine = '[MultiRoomBoot] build_id=20260907T010203Z-abcdef01 commit=310e2fb scene=MultiRoomStudy mode=Production stage=NfcDeviceValidation command_sink=MultiRoomStudyCoordinator connection_service=MultiRoomProductionConnectionService nfc_service=MultiRoomNfcServiceProvider input=AndroidNfcTagInput bridge_count=1 runtime_integrity=passed'
    [IO.File]::WriteAllText($script:testSidecar, ($script:metadata | ConvertTo-Json))
}

function Invoke-NfcAdb {
    param([string]$Executable, [string[]]$Command)
    $joined = $Command -join ' '
    $script:calls.Add($joined)
    $output = @()
    $code = 0
    if ($joined -eq 'devices') { $output = $script:deviceLines }
    elseif ($joined -match ' install ') { $output = @('Success') }
    elseif ($joined -match ' uninstall ') { $output = @('Success') }
    elseif ($joined -match ' dumpsys package ') { $output = @("    versionName=$script:installedVersion", "    versionCode=$script:installedCode minSdk=26 targetSdk=34") }
    elseif ($joined -match ' pm path ') { $output = @('package:/data/app/test/base.apk') }
    elseif ($joined -match ' pull ') {
        if ($Command -notcontains '-Z') { throw 'Installed APK verification must use an explicit uncompressed adb pull.' }
        if (Test-Path -LiteralPath $Command[$Command.Length - 1]) { throw 'The owned temporary destination must be absent before every adb pull attempt, including retries.' }
        $script:pullAttempts++
        if ($script:pullMode -eq 'permission') { $code = 1; $output = @('adb: error: Permission denied') }
        elseif ($script:pullMode -eq 'transient' -and $script:pullAttempts -eq 1) { $code = 1; [IO.File]::WriteAllBytes($Command[$Command.Length - 1], [byte[]](1, 2)); $output = @('24% partial transfer') }
        elseif ($script:pullMode -eq 'disconnect') { $code = 1; $output = @('adb: error: device offline') }
        elseif ($script:pullMode -eq 'mismatch') { [IO.File]::WriteAllBytes($Command[$Command.Length - 1], [byte[]](9, 9)) }
        else { [IO.File]::WriteAllBytes($Command[$Command.Length - 1], [IO.File]::ReadAllBytes($script:testApk)) }
    }
    elseif ($joined -match ' resolve-activity ') { $output = @('com.Rf.camdetectRpi/com.unity3d.player.UnityPlayerActivity') }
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
    param([switch]$Clean)
    return Invoke-NfcValidationInstall -Apk $script:testApk -Sidecar $script:testSidecar -Adb 'OFFLINE_TEST_ONLY' -LogRoot (Join-Path $testRoot 'InstalledDevice') -BootTimeout 0 -Clean:$Clean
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
Expect-Failure { Run-Install } 'Pulling the installed APK failed'
Assert-Test ($script:pullAttempts -eq 3) 'Repeated transfer failure must stop after exactly three attempts.'
Reset-Scenario; $script:pullMode = 'transient'
$result = Run-Install
Assert-Test ($script:pullAttempts -eq 2 -and $result.installed_apk_hash_status -eq 'verified') 'A transient partial transfer must retry and require the complete exact APK hash.'
$script:passed++
Reset-Scenario; $script:pullMode = 'permission'
$result = Run-Install
Assert-Test ($result.installed_apk_hash_status -eq 'unavailable_device_permission' -and $null -eq $result.installed_apk_sha256) 'Permission-restricted pull must be explicitly reported.'
Assert-Test ($script:pullAttempts -eq 1) 'Permission denial must retain its explicit handling without retries.'
$script:passed++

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

Write-Host "PASS: $script:passed offline install-and-attestation behavior tests. No real adb calls were made."
