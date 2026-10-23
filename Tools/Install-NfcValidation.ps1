[CmdletBinding()]
param(
    [string]$ApkPath,
    [string]$SidecarPath,
    [string]$AdbPath = 'adb',
    [string]$AaptPath,
    [string]$LogRoot,
    [string]$RequiredStage,
    [switch]$RequireCheckpoints,
    [switch]$CleanInstall,
    [ValidateRange(1, 120)][int]$BootTimeoutSeconds = 45
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
# Import local-file inspection helpers only; dot-sourcing does not inspect or contact a device.
. (Join-Path $PSScriptRoot 'Inspect-NfcAnalyzedStudy.ps1') -ApkPath $ApkPath -SidecarPath $SidecarPath -AdbPath $AdbPath -AaptPath $AaptPath

function Invoke-NfcAdb {
    param([string]$Executable, [string[]]$Command)
    $previousPreference = $ErrorActionPreference
    try {
        # adb writes daemon startup messages to stderr even when the command succeeds.
        $ErrorActionPreference = 'Continue'
        $output = @(& $Executable @Command 2>&1 | ForEach-Object { $_.ToString() })
        $code = $LASTEXITCODE
        return [pscustomobject]@{ ExitCode = $code; Output = $output }
    }
    finally { $ErrorActionPreference = $previousPreference }
}

function Invoke-NfcAdbChecked {
    param([string]$Executable, [string[]]$Command, [string]$Step)
    $result = Invoke-NfcAdb -Executable $Executable -Command $Command
    if ($result.ExitCode -ne 0) { throw "adb failed during $Step (exit $($result.ExitCode))." }
    return $result
}

function Read-NfcArtifact {
    param([string]$Apk, [string]$Sidecar)
    if (!(Test-Path -LiteralPath $Apk -PathType Leaf)) { throw 'Dedicated NFC Validation APK was not found. Run the dedicated Unity build command first.' }
    if (!(Test-Path -LiteralPath $Sidecar -PathType Leaf)) { throw 'Build JSON sidecar was not found. An older APK without a sidecar cannot be attested.' }
    $data = Get-Content -LiteralPath $Sidecar -Raw | ConvertFrom-Json
    foreach ($field in @('build_id', 'git_commit', 'scene', 'mode', 'stage', 'application_id', 'version_name', 'version_code', 'apk_path', 'apk_sha256', 'built_utc')) {
        if ($data.PSObject.Properties.Name -notcontains $field) { throw "Build sidecar is missing $field." }
    }
    if ($data.build_id -cnotmatch '^\d{8}T\d{6}Z-[0-9a-f]{8}$') { throw 'Build sidecar has an invalid build ID.' }
    if ($data.git_commit -cnotmatch '^[0-9a-f]{7,40}$') { throw 'Build sidecar has an invalid Git commit.' }
    if ($data.application_id -cnotmatch '^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)+$') { throw 'Build sidecar has an invalid application ID.' }
    if ($data.scene -cne 'Assets/Scenes/MultiRoomStudy.unity' -or $data.mode -cne 'Production' -or $data.stage -cnotin @('NfcDeviceValidation', 'NfcSessionCaptureValidation')) { throw 'Sidecar does not describe a supported Production NFC validation study build.' }
    $hasCheckpoints = $data.PSObject.Properties.Name -contains 'checkpoints' -and $data.checkpoints -is [bool] -and $data.checkpoints
    $versionPrefix = if ($hasCheckpoints) { 'nfc-checkpoint-validation-' } elseif ($data.stage -ceq 'NfcSessionCaptureValidation') { 'nfc-capture-validation-' } else { 'nfc-validation-' }
    if ($hasCheckpoints -and ($data.stage -cne 'NfcSessionCaptureValidation' -or $data.PSObject.Properties.Name -notcontains 'build_profile' -or $data.build_profile -cne 'stage=NfcSessionCaptureValidation checkpoints=true actions_per_target=4')) { throw 'Checkpoint build profile must require the production capture stage and four actions per target.' }
    if ($data.version_name -cne ($versionPrefix + $data.build_id)) { throw 'Version name must contain the exact validation build ID.' }
    [int]$versionCode = 0
    if (![int]::TryParse([string]$data.version_code, [ref]$versionCode) -or $versionCode -lt 1 -or $versionCode -gt 2100000000) { throw 'Build sidecar has an invalid Android versionCode.' }
    if ($data.apk_sha256 -cnotmatch '^[0-9a-f]{64}$') { throw 'Build sidecar has an invalid APK SHA-256.' }
    [datetimeoffset]$builtUtc = [datetimeoffset]::MinValue
    if (![datetimeoffset]::TryParse([string]$data.built_utc, [ref]$builtUtc) -or $builtUtc.Offset -ne [timespan]::Zero) { throw 'Build sidecar has an invalid UTC timestamp.' }
    $actualHash = (Get-FileHash -LiteralPath $Apk -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actualHash -cne $data.apk_sha256) { throw 'APK SHA-256 does not match the sidecar. Installation refused.' }
    return $data
}

function Assert-NfcBootIdentity {
    param([string]$Line, $Expected)
    if (!$Line.Contains('[MultiRoomBoot]')) { throw 'Missing MultiRoomBoot marker.' }
    $values = @{}
    foreach ($match in [regex]::Matches($Line.Substring($Line.IndexOf('[MultiRoomBoot]')), '(?<key>[A-Za-z_]+)=(?<value>[^\s]+)')) {
        $key = $match.Groups['key'].Value
        if ($values.ContainsKey($key)) { throw "Duplicate $key in runtime boot evidence." }
        $values[$key] = $match.Groups['value'].Value
    }
    $required = [ordered]@{
        build_id = $Expected.build_id
        commit = $Expected.git_commit
        scene = 'MultiRoomStudy'
        mode = 'Production'
        stage = $Expected.stage
        command_sink = 'MultiRoomStudyCoordinator'
        connection_service = 'MultiRoomProductionConnectionService'
        nfc_service = 'MultiRoomNfcServiceProvider'
        input = 'AndroidNfcTagInput'
        bridge_count = '1'
        runtime_integrity = 'passed'
    }
    if ($Expected.stage -cin @('NfcSessionCaptureValidation', 'NfcAnalyzedStudy')) { $required['session_service'] = 'MultiRoomProductionSessionService' }
    if ($Expected.PSObject.Properties.Name -contains 'checkpoints' -and $Expected.checkpoints) { $required['checkpoints'] = 'true' }
    if ($Expected.stage -ceq 'NfcAnalyzedStudy') {
        Assert-NfcAnalyzedBuildProfile -Expected $Expected
        $required['analyzed_study'] = 'True'
        $required['analysis_profile'] = $Expected.analysis_profile
        $required['analysis_version'] = [string]$Expected.analysis_version
        if ($Expected.checkpoint_timing_version -eq 2) { $required['checkpoint_timing_version'] = '2' }
        $required['waiting_policy_version'] = [string]$Expected.waiting_policy_version
        $required['interruption_policy_version'] = [string]$Expected.interruption_policy_version
        $required['cooldown_timing_policy'] = $Expected.cooldown_timing_policy
        $required['incremental_selection_policy'] = $Expected.incremental_selection_policy
        $required['source_fingerprint'] = $Expected.source_fingerprint
        $required['compatible_server_fingerprint'] = $Expected.compatible_server_fingerprint
    }
    foreach ($key in $required.Keys) {
        if (!$values.ContainsKey($key) -or $values[$key] -cne $required[$key]) { throw "Installed runtime boot evidence does not match expected $key. Phone retest is blocked." }
    }
}

function Invoke-NfcValidationInstall {
    param([string]$Apk, [string]$Sidecar, [string]$Adb, [string]$Aapt, [string]$LogRoot, [string]$RequiredStage, [switch]$RequireCheckpoints, [switch]$Clean, [int]$BootTimeout = 45)
    # Analyzed installation is explicit and always requires the accepted build receipt.
    $expected = if ($RequiredStage -ceq 'NfcAnalyzedStudy') {
        Read-NfcAnalyzedArtifact -Apk $Apk -Sidecar $Sidecar
    } else { Read-NfcArtifact -Apk $Apk -Sidecar $Sidecar }
    if ($RequiredStage -and $expected.stage -cne $RequiredStage) { throw 'Build sidecar does not match the required dedicated production stage.' }
    $checkpointStage = if ($RequiredStage -ceq 'NfcAnalyzedStudy') { 'NfcAnalyzedStudy' } else { 'NfcSessionCaptureValidation' }
    if ($RequireCheckpoints -and ($expected.stage -cne $checkpointStage -or $expected.PSObject.Properties.Name -notcontains 'checkpoints' -or $expected.checkpoints -isnot [bool] -or !$expected.checkpoints)) { throw "Dedicated checkpoint installer requires checkpoints=true and $checkpointStage." }
    $localApk = Assert-NfcLocalApk -Apk $Apk -Expected $expected -Aapt (Resolve-NfcAapt -Aapt $Aapt -Adb $Adb)
    $logDirectory = Join-Path ([IO.Path]::GetFullPath($LogRoot)) $expected.build_id
    $null = New-Item -ItemType Directory -Path $logDirectory -Force
    $bootLogPath = Join-Path $logDirectory 'boot-log.txt'
    $attestationPath = Join-Path $logDirectory 'attestation.json'
    # A new attempt must not leave earlier success evidence appearing current.
    if (Test-Path -LiteralPath $attestationPath) { Remove-Item -LiteralPath $attestationPath -Force }
    [IO.File]::WriteAllText($bootLogPath, '', (New-Object Text.UTF8Encoding $false))
    $devices = Invoke-NfcAdbChecked -Executable $Adb -Command @('devices') -Step 'device enumeration'
    $entries = @($devices.Output | Where-Object { $_ -match '^\S+\s+\S+' -and $_ -notmatch '^List of devices attached|^\*' })
    if ($entries.Count -ne 1 -or $entries[0] -notmatch '^\S+\s+device(\s|$)') {
        throw 'Exactly one authorized Android device is required. Unlock the phone, accept its USB debugging prompt, and disconnect other devices.'
    }
    $serial = ($entries[0] -split '\s+')[0]
    $prefix = @('-s', $serial)
    $applicationId = [string]$expected.application_id
    if ($Clean) {
        # This destructive option is explicit; replacement installation otherwise preserves Bluetooth settings.
        $existing = Invoke-NfcAdbChecked -Executable $Adb -Command ($prefix + @('shell', 'pm', 'path', $applicationId)) -Step 'existing package query'
        if (@($existing.Output | Where-Object { $_ -match '^package:' }).Count -gt 0) {
            $null = Invoke-NfcAdbChecked -Executable $Adb -Command ($prefix + @('uninstall', $applicationId)) -Step 'explicit clean uninstall'
        }
    }
    $install = Invoke-NfcAdbChecked -Executable $Adb -Command ($prefix + @('install', '-r', '-d', [IO.Path]::GetFullPath($Apk))) -Step 'exact APK replacement installation'
    if (!($install.Output -match '^Success\s*$')) { throw 'adb did not confirm successful APK installation.' }

    $package = Invoke-NfcAdbChecked -Executable $Adb -Command ($prefix + @('shell', 'dumpsys', 'package', $applicationId)) -Step 'installed version verification'
    $packageText = $package.Output -join "`n"
    $versionNames = @([regex]::Matches($packageText, '(?m)^\s*versionName=(\S+)\s*$') | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique)
    $versionCodes = @([regex]::Matches($packageText, '(?m)^\s*versionCode=(\d+)(?:\s|$)') | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique)
    if ($versionNames.Count -ne 1 -or $versionNames[0] -cne $expected.version_name -or $versionCodes.Count -ne 1 -or $versionCodes[0] -cne [string]$expected.version_code) {
        throw 'Installed versionName/versionCode does not match the exact build sidecar.'
    }
    if ($packageText -notmatch ('Package \[' + [regex]::Escape($applicationId) + '\]') -or
        $packageText -notmatch '(?m)^\s*(?:pkgFlags|flags)=\[[^\r\n]*\bDEBUGGABLE\b') {
        throw 'Installed package identity/debuggable Development flag does not match the expected APK.'
    }

    $pathResult = Invoke-NfcAdbChecked -Executable $Adb -Command ($prefix + @('shell', 'pm', 'path', $applicationId)) -Step 'installed APK path verification'
    $packagePaths = @($pathResult.Output | Where-Object { $_ -match '^package:/[^\r\n]+\.apk$' } | ForEach-Object { $_.Substring(8).Trim() })
    if ($packagePaths.Count -ne 1) { throw 'Expected one installed base APK from the dedicated APK build; missing or split packages are rejected.' }
    $installedHash = $null
    $installedHashStatus = 'unavailable'
    $pullback = 'unavailable'
    $pullbackReason = ''
    $temporaryApk = [IO.Path]::GetTempFileName()
    try {
        # Readback is an optional extra check. Failed/partial transfers never count as a hash match.
        Remove-Item -LiteralPath $temporaryApk -Force
        $pull = Invoke-NfcAdb -Executable $Adb -Command ($prefix + @('pull', '-Z', $packagePaths[0], $temporaryApk))
        if ($pull.ExitCode -ne 0) {
            $pullbackReason = if (($pull.Output -join ' ') -match '(?i)permission denied|operation not permitted|access denied') { 'android_readback_denied' } else { 'readback_transfer_unavailable' }
            Write-Host 'APK pullback unavailable; exact installed package and generated runtime identity remain mandatory.'
        }
        else {
            $installedHash = (Get-FileHash -LiteralPath $temporaryApk -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($installedHash -cne $expected.apk_sha256) { throw 'Installed base APK SHA-256 does not match the dedicated APK. Phone retest is blocked.' }
            $pullback = 'available'; $installedHashStatus = 'verified'
        }
    }
    finally { if (Test-Path -LiteralPath $temporaryApk) { Remove-Item -LiteralPath $temporaryApk -Force } }

    $null = Invoke-NfcAdbChecked -Executable $Adb -Command ($prefix + @('logcat', '-c')) -Step 'clearing old runtime logs'
    $null = Invoke-NfcAdbChecked -Executable $Adb -Command ($prefix + @('shell', 'am', 'force-stop', $applicationId)) -Step 'force stopping the installed package'
    $launcher = Invoke-NfcAdbChecked -Executable $Adb -Command ($prefix + @('shell', 'cmd', 'package', 'resolve-activity', '--brief', '-a', 'android.intent.action.MAIN', '-c', 'android.intent.category.LAUNCHER', $applicationId)) -Step 'launcher Activity resolution'
    $components = @($launcher.Output | Where-Object { $_ -cmatch ('^' + [regex]::Escape($applicationId) + '/[A-Za-z0-9_.$]+$') })
    if ($components.Count -ne 1 -or $components[0] -cne $localApk.Launcher) { throw 'Installed launcher Activity does not match the local APK.' }
    $null = Invoke-NfcAdbChecked -Executable $Adb -Command ($prefix + @('shell', 'am', 'start', '-W', '-n', $components[0])) -Step 'launching the exact installed package'
    $deadline = [datetime]::UtcNow.AddSeconds($BootTimeout)
    $bootLines = @()
    try {
        do {
            $processResult = Invoke-NfcAdb -Executable $Adb -Command ($prefix + @('shell', 'pidof', $applicationId))
            $processIds = @($processResult.Output | Where-Object { $_ -match '^\d+$' })
            if ($processResult.ExitCode -eq 0 -and $processIds.Count -eq 1) {
                $logs = Invoke-NfcAdbChecked -Executable $Adb -Command ($prefix + @('logcat', '-d', ('--pid=' + $processIds[0]), '-v', 'brief', 'Unity:I', '*:S')) -Step 'runtime boot attestation'
                $bootLines = @($logs.Output | Where-Object { $_.Contains('[MultiRoomBoot]') })
            }
            if ($bootLines.Count -gt 0) {
                foreach ($line in $bootLines) { Assert-NfcBootIdentity -Line $line -Expected $expected }
                break
            }
            if ([datetime]::UtcNow -ge $deadline) { throw 'Timed out waiting for the installed package to emit matching MultiRoomBoot evidence.' }
            Start-Sleep -Milliseconds 250
        } while ($true)
    }
    finally { [IO.File]::WriteAllLines($bootLogPath, [string[]]$bootLines, (New-Object Text.UTF8Encoding $false)) }

    $attestation = [ordered]@{
        build_id = $expected.build_id; git_commit = $expected.git_commit; application_id = $applicationId
        version_name = $expected.version_name; version_code = $expected.version_code
        apk_path = [IO.Path]::GetFullPath($Apk); apk_sha256 = $expected.apk_sha256
        installed_apk_path = $packagePaths[0]; installed_apk_sha256 = $installedHash
        installed_apk_hash_status = $installedHashStatus; boot_identity = 'verified'
        apk_pullback = $pullback; apk_pullback_reason = $pullbackReason
        local_apk_metadata = 'verified'; installed_package_identity = 'verified'; installed_debuggable = $true
        launcher_activity = $components[0]; scene = $expected.scene; mode = $expected.mode; stage = $expected.stage
        checkpoints = ($expected.PSObject.Properties.Name -contains 'checkpoints' -and [bool]$expected.checkpoints)
        runtime_build_identity = $bootLines; overall_attestation = 'PASS'
        attested_utc = [datetime]::UtcNow.ToString('O'); clean_install = [bool]$Clean
        physical_nfc_tested = $false; real_rfcomm_response_tested = $false
    }
    if ($expected.stage -ceq 'NfcAnalyzedStudy') {
        $attestation['analyzed_study'] = $true
        foreach ($field in @('analysis_profile','analysis_version','checkpoint_timing_version','waiting_policy_version','interruption_policy_version','cooldown_timing_policy','incremental_selection_policy','source_fingerprint','compatible_server_fingerprint')) {
            $attestation[$field] = $expected.$field
        }
        $attestation['build_receipt_path'] = [IO.Path]::GetFullPath($Sidecar)
        $attestation['build_receipt_sha256'] = (Get-FileHash -LiteralPath $Sidecar -Algorithm SHA256).Hash.ToLowerInvariant()
        $attestation['accepted_build_receipt'] = $true
        $attestation['server_policy_negotiation_tested'] = $false
    }
    [IO.File]::WriteAllText($attestationPath, ($attestation | ConvertTo-Json) + "`n", (New-Object Text.UTF8Encoding $false))
    Write-Host "Installed runtime attested. Exact build ID visible on phone: $($expected.build_id)"
    Write-Host "Boot evidence: $bootLogPath"
    Write-Host 'Physical NFC scanning and real Raspberry Pi response tests must now be performed on this running build.'
    return [pscustomobject]$attestation
}

if ($MyInvocation.InvocationName -ne '.') {
    $repository = Split-Path -Parent $PSScriptRoot
    if (!$ApkPath) { $ApkPath = Join-Path $repository 'Builds/NfcValidation/CamDetect-NfcValidation-Development.apk' }
    if (!$SidecarPath) { $SidecarPath = Join-Path $repository 'Builds/NfcValidation/CamDetect-NfcValidation-Development.build.json' }
    $adbCommand = Get-Command $AdbPath -ErrorAction Stop
    if (!$LogRoot) { $LogRoot = Join-Path $repository 'Logs/InstalledDevice' }
    Invoke-NfcValidationInstall -Apk $ApkPath -Sidecar $SidecarPath -Adb $adbCommand.Source -Aapt $AaptPath -LogRoot $LogRoot -RequiredStage $RequiredStage -RequireCheckpoints:$RequireCheckpoints -Clean:$CleanInstall -BootTimeout $BootTimeoutSeconds
}
