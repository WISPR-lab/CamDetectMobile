# Local APK inspection only. No device commands or runtime mutations.
function Resolve-NfcAapt {
    param([string]$Aapt, [string]$Adb)
    if ($Aapt) { return (Get-Command $Aapt -ErrorAction Stop).Source }
    $command = Get-Command aapt -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    $adbCommand = Get-Command $Adb -ErrorAction Stop
    $sdk = Split-Path -Parent (Split-Path -Parent $adbCommand.Source)
    $candidates = @(Get-ChildItem -LiteralPath (Join-Path $sdk 'build-tools') -Filter aapt.exe -Recurse -ErrorAction SilentlyContinue | Sort-Object FullName -Descending)
    if ($candidates.Count -eq 0) { throw 'Android aapt is required to inspect the local APK. Supply -AaptPath.' }
    return $candidates[0].FullName
}

function Invoke-NfcAapt {
    param([string]$Executable, [string]$Apk)
    $previousPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        $output = @(& $Executable dump badging $Apk 2>&1 | ForEach-Object { $_.ToString() })
        if ($LASTEXITCODE -ne 0) { throw 'Local APK metadata inspection failed.' }
        return ($output -join "`n")
    }
    finally { $ErrorActionPreference = $previousPreference }
}

function Assert-NfcLocalApk {
    param([string]$Apk, $Expected, [string]$Aapt)
    $badging = Invoke-NfcAapt -Executable $Aapt -Apk $Apk
    $package = [regex]::Match($badging, "(?m)^package: name='([^']+)' versionCode='([^']+)' versionName='([^']+)'")
    $activity = [regex]::Match($badging, "(?m)^launchable-activity: name='([^']+)'")
    if (!$package.Success -or $package.Groups[1].Value -cne $Expected.application_id -or
        $package.Groups[2].Value -cne [string]$Expected.version_code -or $package.Groups[3].Value -cne $Expected.version_name) {
        throw 'Local APK package/version metadata does not match the sidecar.'
    }
    if (!$activity.Success -or $activity.Groups[1].Value -cne 'com.unity3d.player.UnityPlayerActivity' -or
        $badging -notmatch '(?m)^application-debuggable\s*$') { throw 'Local APK must be the debuggable Unity Development launcher build.' }
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Apk))
    try {
        $entry = $zip.GetEntry('assets/bin/Data/level0')
        if (!$entry -or $entry.Length -gt 64MB) { throw 'Generated player build metadata is missing or oversized.' }
        $reader = New-Object IO.StreamReader($entry.Open(), [Text.Encoding]::UTF8)
        try { $scene = $reader.ReadToEnd() } finally { $reader.Dispose() }
        foreach ($field in @('build_id', 'git_commit', 'scene', 'mode', 'stage', 'version_name', 'built_utc')) {
            $value = [string]$Expected.$field
            # Unity serializes these generated strings with an exact byte-length prefix.
            # A commit that happens to be a substring of the build ID is not evidence.
            $prefix = [Text.Encoding]::UTF8.GetString([BitConverter]::GetBytes([Text.Encoding]::UTF8.GetByteCount($value)))
            if (!$scene.Contains($prefix + $value)) { throw "Generated player metadata does not match expected $field." }
        }
        if ($Expected.PSObject.Properties.Name -contains 'source_fingerprint' -and $Expected.source_fingerprint) {
            foreach ($field in @('source_fingerprint', 'source_manifest_sha256', 'compatible_server_head', 'compatible_server_fingerprint')) {
                $value = [string]$Expected.$field
                $prefix = [Text.Encoding]::UTF8.GetString([BitConverter]::GetBytes([Text.Encoding]::UTF8.GetByteCount($value)))
                if (!$scene.Contains($prefix + $value)) { throw "Generated player metadata does not match expected $field." }
            }
        }
        if ($Expected.PSObject.Properties.Name -contains 'checkpoints' -and $Expected.checkpoints) {
            $isAnalyzed = $Expected.PSObject.Properties.Name -contains 'analyzed_study' -and $Expected.analyzed_study -is [bool] -and $Expected.analyzed_study
            if ($isAnalyzed) {
                Assert-NfcAnalyzedBuildProfile -Expected $Expected
                foreach ($field in @('cooldown_timing_policy','incremental_selection_policy')) {
                    $value = [string]$Expected.$field
                    $prefix = [Text.Encoding]::UTF8.GetString([BitConverter]::GetBytes([Text.Encoding]::UTF8.GetByteCount($value)))
                    if (!$scene.Contains($prefix + $value)) { throw "Generated player metadata does not match expected $field." }
                }
            }
            $profile = if ($isAnalyzed) { Get-NfcAnalyzedBuildProfile } else { 'stage=NfcSessionCaptureValidation checkpoints=true actions_per_target=4' }
            $prefix = [Text.Encoding]::UTF8.GetString([BitConverter]::GetBytes([Text.Encoding]::UTF8.GetByteCount($profile)))
            if (!$scene.Contains($prefix + $profile)) { throw 'Generated player metadata does not attest the checkpoint production profile.' }
        }
    }
    finally { $zip.Dispose() }
    return [pscustomobject]@{ Launcher = $Expected.application_id + '/' + $activity.Groups[1].Value; Debuggable = $true }
}

function Get-NfcAnalyzedBuildProfile {
    return 'stage=NfcAnalyzedStudy checkpoints=true analyzed_study=true analysis_profile=adaptive_round_phase_v1 analysis_version=2 waiting_policy_version=2 schedule=30,60,120,240 cooldown=300 valid_actions_per_roi=4 end_padding=10 post_action_delay=10 network_metric=wifi_data_frame_bytes_v1 checkpoint_retry_version=1 snapshot_grace=2 retry_budget=30 interruption_policy_version=1 cooldown_timing_policy=per_roi_tail_boundary_nonblocking_v1 incremental_selection_policy=roi_tbd_only_v2'
}

function Assert-NfcAnalyzedBuildProfile {
    param($Expected)
    $fields = @('mode', 'stage', 'checkpoints', 'analyzed_study', 'analysis_profile', 'analysis_version', 'checkpoint_timing_version', 'waiting_policy_version', 'schedule_profile', 'phase_intervals_seconds', 'cooldown_seconds', 'cooldown_timing_policy', 'incremental_selection_policy', 'valid_actions_per_roi', 'end_padding_seconds', 'post_action_delay_seconds', 'build_profile', 'network_metric', 'network_units', 'network_length_definition', 'checkpoint_retry_version', 'interruption_policy_version', 'snapshot_grace_seconds', 'checkpoint_retry_budget_seconds')
    foreach ($field in $fields) {
        if ($Expected.PSObject.Properties.Name -notcontains $field) { throw "Analyzed study identity is missing $field." }
    }
    if ($Expected.mode -cne 'Production' -or $Expected.stage -cne 'NfcAnalyzedStudy' -or
        $Expected.checkpoints -isnot [bool] -or !$Expected.checkpoints -or
        $Expected.analyzed_study -isnot [bool] -or !$Expected.analyzed_study -or
        $Expected.analysis_profile -cne 'adaptive_round_phase_v1' -or $Expected.analysis_version -ne 2 -or
        ($Expected.checkpoint_timing_version -isnot [int] -and $Expected.checkpoint_timing_version -isnot [long]) -or
        $Expected.checkpoint_timing_version -notin @(1, 2) -or $Expected.waiting_policy_version -ne 2 -or
        $Expected.schedule_profile -cne 'adaptive-30-60-120-240-v1' -or
        ($Expected.phase_intervals_seconds -join ',') -cne '30,60,120,240' -or
        $Expected.cooldown_seconds -ne 300 -or $Expected.valid_actions_per_roi -ne 4 -or
        $Expected.cooldown_timing_policy -isnot [string] -or $Expected.cooldown_timing_policy -cne 'per_roi_tail_boundary_nonblocking_v1' -or
        $Expected.incremental_selection_policy -isnot [string] -or $Expected.incremental_selection_policy -cne 'roi_tbd_only_v2' -or
        $Expected.end_padding_seconds -ne 10 -or $Expected.post_action_delay_seconds -ne 10 -or
        $Expected.network_metric -cne 'wifi_data_frame_bytes_v1' -or $Expected.network_units -cne 'bytes_per_bin' -or
        $Expected.network_length_definition -cne 'original_80211_frame_length_including_reported_fcs' -or
        ($Expected.interruption_policy_version -isnot [int] -and $Expected.interruption_policy_version -isnot [long]) -or
        $Expected.interruption_policy_version -ne 1 -or $Expected.checkpoint_retry_version -ne 1 -or $Expected.snapshot_grace_seconds -ne 2 -or $Expected.checkpoint_retry_budget_seconds -ne 30 -or
        $Expected.build_profile -cne (Get-NfcAnalyzedBuildProfile)) {
        throw 'Analyzed study identity must attest Production, negotiated analysis and the exact adaptive timing profile.'
    }
}
