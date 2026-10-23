# Shared synthetic local artifact fixture for the offline inspector and installer tests.
# All APK metadata tooling is mocked; no phone, network or device commands are available.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Inspect-NfcAnalyzedStudy.ps1')
$testRoot = Join-Path (Split-Path -Parent $PSScriptRoot) ('Logs/AnalyzedInspectionTests/' + [guid]::NewGuid().ToString('N'))
$buildRoot = Join-Path $testRoot '20260909T010203Z-abcdef01'
$null = New-Item -ItemType Directory -Path $buildRoot -Force
$script:testApk = Join-Path $buildRoot 'study.apk'
$script:testSidecar = Join-Path $buildRoot 'study.build.json'
$script:passed = 0
$script:base = [ordered]@{
    build_id = '20260909T010203Z-abcdef01'; git_commit = '310e2fb'
    scene = 'Assets/Scenes/MultiRoomStudy.unity'; mode = 'Production'; stage = 'NfcAnalyzedStudy'
    checkpoints = $true; analyzed_study = $true; analysis_profile = 'adaptive_round_phase_v1'; analysis_version = 2; checkpoint_timing_version = 2; waiting_policy_version = 2
    schedule_profile = 'adaptive-30-60-120-240-v1'; phase_intervals_seconds = @(30,60,120,240)
    cooldown_seconds = 300; valid_actions_per_roi = 4; end_padding_seconds = 10; post_action_delay_seconds = 10
    cooldown_timing_policy = 'per_roi_tail_boundary_nonblocking_v1'
    incremental_selection_policy = 'roi_tbd_only_v2'
    network_metric = 'wifi_data_frame_bytes_v1'; network_units = 'bytes_per_bin'; network_length_definition = 'original_80211_frame_length_including_reported_fcs'
    checkpoint_retry_version = 1; interruption_policy_version = 1; snapshot_grace_seconds = 2; checkpoint_retry_budget_seconds = 30
    build_profile = (Get-NfcAnalyzedBuildProfile)
    application_id = 'com.Rf.camdetectRpi'; version_name = 'nfc-analyzed-study-20260909T010203Z-abcdef01'; version_code = 210000001
    apk_path = $script:testApk; apk_sha256 = ('0' * 64); built_utc = '2026-09-09T01:02:03.0000000Z'
    source_fingerprint = ('1' * 64); source_manifest_sha256 = ('0' * 64); source_manifest_path = 'source.sources.json'
    compatible_server_head = ('a' * 40); compatible_server_fingerprint = ('2' * 64)
    prepared_manifest_path = 'prepared.json'; prepared_manifest_sha256 = ('0' * 64)
    build_recipe_path = 'recipe.json'; build_recipe_sha256 = ('0' * 64)
    build_identity_path = 'identity.json'; build_identity_sha256 = ('0' * 64)
    verification_result = 'ACCEPTED'; settings_restored = $true; local_apk_identity = 'verified'
}
function Resolve-NfcAapt { param([string]$Aapt, [string]$Adb); return 'OFFLINE_AAPT' }
function Invoke-NfcAapt {
    param([string]$Executable, [string]$Apk)
    $script:aaptCalls++
    return "package: name='$script:localPackage' versionCode='210000001' versionName='nfc-analyzed-study-20260909T010203Z-abcdef01'"+[Environment]::NewLine+
        "launchable-activity: name='com.unity3d.player.UnityPlayerActivity'"+[Environment]::NewLine+'application-debuggable'
}
function Save-Json {
    param([string]$Path, $Value)
    [IO.File]::WriteAllText($Path, ($Value | ConvertTo-Json -Depth 12), (New-Object Text.UTF8Encoding($false)))
}
function Save-Bound {
    param([string]$Prefix, $Value)
    $path = Join-Path $buildRoot $script:metadata.($Prefix + '_path')
    Save-Json $path $Value
    $script:metadata.($Prefix + '_sha256') = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
}
function Save-Sidecar { Save-Json $script:testSidecar $script:metadata }
function Save-Identity {
    Save-Bound 'build_identity' $script:identity
    $script:prepared.generated_inputs[0].sha256 = $script:metadata.build_identity_sha256
    Save-Bound 'prepared_manifest' $script:prepared
}
function Reset-Scenario {
    param([string]$EmbeddedCooldownTimingPolicy, [int]$CheckpointTimingVersion = 2)
    $rejectedPath = Join-Path $buildRoot 'REJECTED.json'
    if (Test-Path -LiteralPath $rejectedPath) { Remove-Item -LiteralPath $rejectedPath -Force }
    $script:metadata = $script:base | ConvertTo-Json | ConvertFrom-Json
    $script:metadata.checkpoint_timing_version = $CheckpointTimingVersion
    $script:source = [ordered]@{
        schema_version = 2; selection_policy = 'authored-inputs-v2'
        mobile = [ordered]@{ fingerprint = $script:metadata.source_fingerprint }
        compatible_server = [ordered]@{ head = $script:metadata.compatible_server_head; fingerprint = $script:metadata.compatible_server_fingerprint }
    }
    Save-Bound 'source_manifest' $script:source
    $script:identity = $script:metadata | ConvertTo-Json | ConvertFrom-Json
    $script:prepared = [ordered]@{
        schema_version = 1; build_id = $script:metadata.build_id; source_fingerprint = $script:metadata.source_fingerprint
        inputs = @(); generated_inputs = @([ordered]@{path='Assets/MultiRoomStudy.BuildIdentity.json';sha256=('0' * 64)})
    }
    Save-Identity
    $script:recipe = [ordered]@{schema_version=1;build_id=$script:metadata.build_id;source_fingerprint=$script:metadata.source_fingerprint}
    foreach ($field in @('scene','mode','stage','analysis_profile','analysis_version','checkpoint_timing_version','waiting_policy_version','interruption_policy_version','cooldown_timing_policy','incremental_selection_policy','application_id','version_name','version_code')) {
        $script:recipe[$field] = $script:metadata.$field
    }
    Save-Bound 'build_recipe' $script:recipe
    $script:aaptCalls = 0; $script:localPackage = 'com.Rf.camdetectRpi'
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    if (Test-Path -LiteralPath $script:testApk) { Remove-Item -LiteralPath $script:testApk -Force }
    $zip = [IO.Compression.ZipFile]::Open($script:testApk, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $writer = New-Object IO.BinaryWriter($zip.CreateEntry('assets/bin/Data/level0').Open())
        try {
            foreach ($property in $script:metadata.PSObject.Properties) {
                $value = if ($property.Name -ceq 'cooldown_timing_policy' -and $EmbeddedCooldownTimingPolicy) { $EmbeddedCooldownTimingPolicy } else { [string]$property.Value }
                $bytes = [Text.Encoding]::UTF8.GetBytes($value)
                $writer.Write([int]$bytes.Length); $writer.Write($bytes)
            }
        } finally { $writer.Dispose() }
    } finally { $zip.Dispose() }
    $script:metadata.apk_sha256 = (Get-FileHash -LiteralPath $script:testApk -Algorithm SHA256).Hash.ToLowerInvariant()
    Save-Sidecar
}
function Inspect { Invoke-NfcAnalyzedStudyInspection -Apk $script:testApk -Sidecar $script:testSidecar -Aapt 'OFFLINE_AAPT' }
function Inspect-Candidate { Invoke-NfcAnalyzedStudyInspection -Apk $script:testApk -Sidecar $script:testSidecar -Aapt 'OFFLINE_AAPT' -Candidate }
function Save-Latest {
    $script:latest = [ordered]@{
        build_id = $script:metadata.build_id
        receipt_path = $script:metadata.build_id + '/study.build.json'
        receipt_sha256 = (Get-FileHash -LiteralPath $script:testSidecar -Algorithm SHA256).Hash.ToLowerInvariant()
        apk_sha256 = $script:metadata.apk_sha256
    }
    Save-Json (Join-Path $testRoot 'latest-accepted.json') $script:latest
}
function Expect-Failure {
    param([scriptblock]$Action, [string]$Pattern)
    $failed = $false
    try { & $Action | Out-Null } catch { $failed = $true; if ($_.Exception.Message -notmatch $Pattern) { throw } }
    if (!$failed) { throw "Expected a failure matching $Pattern" }
    $script:passed++
}
