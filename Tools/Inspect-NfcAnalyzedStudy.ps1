[CmdletBinding()]
param([string]$ApkPath, [string]$SidecarPath, [string]$AaptPath, [string]$AdbPath = 'adb', [switch]$Candidate)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
# Local inspection only. Candidate inspection never publishes or approves a build.
. (Join-Path $PSScriptRoot 'NfcApkMetadata.ps1')

function Assert-NfcAnalyzedFields {
    param($Value, [string[]]$Fields, [string]$Description)
    foreach ($field in $Fields) {
        if ($null -eq $Value -or $Value.PSObject.Properties.Name -notcontains $field) {
            throw "$Description is missing $field."
        }
    }
}

function Read-NfcAnalyzedBoundFile {
    param([string]$Directory, $Data, [string]$Prefix, [string]$Description)
    $pathField = $Prefix + '_path'; $hashField = $Prefix + '_sha256'
    Assert-NfcAnalyzedFields $Data @($pathField, $hashField) $Description
    $name = [string]$Data.$pathField
    if (!$name -or $name -eq '.' -or $name -eq '..' -or $name -match '[/\\:]' -or
        [IO.Path]::GetFileName($name) -cne $name -or $Data.$hashField -cnotmatch '^[0-9a-f]{64}$') {
        throw "Invalid $Description path or SHA-256."
    }
    $path = Join-Path $Directory $name
    if (!(Test-Path -LiteralPath $path -PathType Leaf) -or
        (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $Data.$hashField) {
        throw "$Description hash mismatch."
    }
    return (Get-Content -LiteralPath $path -Raw | ConvertFrom-Json)
}

function Read-NfcAnalyzedArtifact {
    param([string]$Apk, [string]$Sidecar, [switch]$Candidate)
    if (!(Test-Path -LiteralPath $Apk -PathType Leaf) -or !(Test-Path -LiteralPath $Sidecar -PathType Leaf)) {
        throw 'Dedicated analyzed study APK and matching build receipt are required. Run BuildAnalyzedStudy first.'
    }
    $directory = Split-Path -Parent ([IO.Path]::GetFullPath($Sidecar))
    if (Test-Path -LiteralPath (Join-Path $directory 'REJECTED.json')) {
        throw 'Analyzed artifact has a rejected build record; no adjacent receipt can approve it.'
    }
    $data = Get-Content -LiteralPath $Sidecar -Raw | ConvertFrom-Json
    Assert-NfcAnalyzedBuildProfile -Expected $data
    Assert-NfcAnalyzedFields $data @('build_id', 'git_commit', 'scene', 'application_id', 'version_name', 'version_code',
        'apk_path', 'apk_sha256', 'built_utc', 'source_fingerprint', 'compatible_server_head', 'compatible_server_fingerprint',
        'verification_result') 'Analyzed study receipt'
    $requiredResult = if ($Candidate) { 'CANDIDATE' } else { 'ACCEPTED' }
    if ($data.verification_result -cne $requiredResult) {
        throw "Analyzed study requires a $requiredResult receipt; absent, stale or rejected receipts cannot approve an APK."
    }
    if (!$Candidate) {
        Assert-NfcAnalyzedFields $data @('settings_restored', 'local_apk_identity') 'Accepted build receipt'
        if ($data.settings_restored -isnot [bool] -or !$data.settings_restored -or $data.local_apk_identity -cne 'verified') {
            throw 'Accepted build receipt must verify ordinary settings restoration and local APK identity.'
        }
    }
    if ($data.build_id -cnotmatch '^\d{8}T\d{6}Z-[0-9a-f]{8}$' -or $data.git_commit -cnotmatch '^[0-9a-f]{7,40}$' -or
        $data.scene -cne 'Assets/Scenes/MultiRoomStudy.unity' -or $data.application_id -cnotmatch '^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)+$' -or
        $data.version_name -cne ('nfc-analyzed-study-' + $data.build_id) -or $data.apk_sha256 -cnotmatch '^[0-9a-f]{64}$') {
        throw 'Analyzed study build identity is invalid or describes another profile.'
    }
    [int]$versionCode = 0
    [datetimeoffset]$builtUtc = [datetimeoffset]::MinValue
    if (![int]::TryParse([string]$data.version_code, [ref]$versionCode) -or $versionCode -lt 1 -or $versionCode -gt 2100000000 -or
        ![datetimeoffset]::TryParse([string]$data.built_utc, [ref]$builtUtc) -or $builtUtc.Offset -ne [timespan]::Zero) {
        throw 'Analyzed study build version or timestamp is invalid.'
    }
    $apkFull = [IO.Path]::GetFullPath($Apk)
    if ((Split-Path -Leaf $directory) -cne $data.build_id -or
        (Split-Path -Parent $apkFull) -ine $directory -or [IO.Path]::GetFullPath([string]$data.apk_path) -ine $apkFull) {
        throw 'Analyzed APK and receipt must share their declared build-ID-specific directory and APK path.'
    }
    if ((Get-FileHash -LiteralPath $Apk -Algorithm SHA256).Hash.ToLowerInvariant() -cne $data.apk_sha256) {
        throw 'Analyzed study APK SHA-256 does not match its receipt.'
    }
    foreach ($field in @('source_fingerprint', 'compatible_server_fingerprint')) {
        if ($data.$field -cnotmatch '^[0-9a-f]{64}$') { throw "Invalid source provenance $field." }
    }
    if ($data.compatible_server_head -cnotmatch '^[0-9a-f]{40}$') { throw 'Invalid compatible server HEAD.' }
    $source = Read-NfcAnalyzedBoundFile $directory $data 'source_manifest' 'Source manifest'
    Assert-NfcAnalyzedFields $source @('schema_version', 'selection_policy', 'mobile', 'compatible_server') 'Source manifest'
    if ($source.schema_version -ne 2 -or !$source.selection_policy -or $source.mobile.fingerprint -cne $data.source_fingerprint -or
        $source.compatible_server.head -cne $data.compatible_server_head -or
        $source.compatible_server.fingerprint -cne $data.compatible_server_fingerprint) { throw 'Source manifest identity mismatch.' }
    $prepared = Read-NfcAnalyzedBoundFile $directory $data 'prepared_manifest' 'Prepared manifest'
    $recipe = Read-NfcAnalyzedBoundFile $directory $data 'build_recipe' 'Build recipe'
    $identity = Read-NfcAnalyzedBoundFile $directory $data 'build_identity' 'Build identity'
    foreach ($binding in @(@{Value=$prepared; Name='Prepared manifest'}, @{Value=$recipe; Name='Build recipe'})) {
        Assert-NfcAnalyzedFields $binding.Value @('schema_version', 'build_id', 'source_fingerprint') $binding.Name
        if ($binding.Value.schema_version -ne 1 -or $binding.Value.build_id -cne $data.build_id -or
            $binding.Value.source_fingerprint -cne $data.source_fingerprint) { throw ($binding.Name + ' identity mismatch.') }
    }
    Assert-NfcAnalyzedFields $prepared @('inputs', 'generated_inputs') 'Prepared manifest'
    $generatedIdentity = @($prepared.generated_inputs | Where-Object { $_.path -ceq 'Assets/MultiRoomStudy.BuildIdentity.json' })
    if ($generatedIdentity.Count -ne 1 -or $generatedIdentity[0].sha256 -cne $data.build_identity_sha256) {
        throw 'Prepared generated identity hash does not match the separately recorded build identity.'
    }
    foreach ($field in @('scene', 'mode', 'stage', 'analysis_profile', 'analysis_version', 'checkpoint_timing_version', 'waiting_policy_version', 'interruption_policy_version', 'cooldown_timing_policy', 'incremental_selection_policy', 'application_id', 'version_name', 'version_code')) {
        Assert-NfcAnalyzedFields $recipe @($field) 'Build recipe'
        if ([string]$recipe.$field -cne [string]$data.$field) { throw "Build recipe effective $field does not match the candidate identity." }
    }
    Assert-NfcAnalyzedBuildProfile -Expected $identity
    foreach ($field in @('build_id', 'git_commit', 'scene', 'mode', 'stage', 'version_name', 'version_code', 'built_utc',
        'source_fingerprint', 'source_manifest_sha256', 'compatible_server_head', 'compatible_server_fingerprint', 'application_id', 'checkpoint_timing_version')) {
        Assert-NfcAnalyzedFields $identity @($field) 'Build identity'
        if ([string]$identity.$field -cne [string]$data.$field) { throw "Build identity does not match receipt $field." }
    }
    return $data
}

function Resolve-NfcAnalyzedAcceptedArtifact {
    param([string]$Directory)
    $latestPath = Join-Path $Directory 'latest-accepted.json'
    if (!(Test-Path -LiteralPath $latestPath -PathType Leaf)) { throw 'No latest accepted analyzed build reference exists.' }
    $latest = Get-Content -LiteralPath $latestPath -Raw | ConvertFrom-Json
    Assert-NfcAnalyzedFields $latest @('build_id', 'receipt_path', 'receipt_sha256', 'apk_sha256') 'Latest accepted reference'
    if ($latest.build_id -cnotmatch '^\d{8}T\d{6}Z-[0-9a-f]{8}$' -or
        $latest.receipt_path -cnotmatch ('^' + [regex]::Escape($latest.build_id) + '/[^/\\:]+\.build\.json$') -or
        $latest.receipt_sha256 -cnotmatch '^[0-9a-f]{64}$' -or $latest.apk_sha256 -cnotmatch '^[0-9a-f]{64}$') {
        throw 'Invalid latest accepted analyzed build reference.'
    }
    $receiptPath = Join-Path $Directory $latest.receipt_path
    if (Test-Path -LiteralPath (Join-Path (Split-Path -Parent $receiptPath) 'REJECTED.json')) {
        throw 'Latest analyzed artifact has a rejected build record; its receipt cannot approve it.'
    }
    if (!(Test-Path -LiteralPath $receiptPath -PathType Leaf) -or
        (Get-FileHash -LiteralPath $receiptPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $latest.receipt_sha256) {
        throw 'Latest accepted receipt hash mismatch.'
    }
    $receipt = Get-Content -LiteralPath $receiptPath -Raw | ConvertFrom-Json
    Assert-NfcAnalyzedFields $receipt @('build_id', 'apk_path', 'apk_sha256', 'verification_result') 'Latest accepted receipt'
    if ($receipt.build_id -cne $latest.build_id -or $receipt.apk_sha256 -cne $latest.apk_sha256 -or $receipt.verification_result -cne 'ACCEPTED') {
        throw 'Latest accepted reference does not identify an accepted matching receipt.'
    }
    return [pscustomobject]@{ Apk = [string]$receipt.apk_path; Sidecar = $receiptPath }
}

function Invoke-NfcAnalyzedStudyInspection {
    param([string]$Apk, [string]$Sidecar, [string]$Aapt, [string]$Adb = 'adb', [switch]$Candidate)
    $expected = Read-NfcAnalyzedArtifact -Apk $Apk -Sidecar $Sidecar -Candidate:$Candidate
    $local = Assert-NfcLocalApk -Apk $Apk -Expected $expected -Aapt (Resolve-NfcAapt -Aapt $Aapt -Adb $Adb)
    return [pscustomobject]@{
        build_id = $expected.build_id; apk_path = [IO.Path]::GetFullPath($Apk); apk_sha256 = $expected.apk_sha256
        stage = $expected.stage; mode = $expected.mode; build_profile = $expected.build_profile
        interruption_policy_version = $expected.interruption_policy_version
        checkpoint_timing_version = $expected.checkpoint_timing_version
        cooldown_timing_policy = $expected.cooldown_timing_policy
        incremental_selection_policy = $expected.incremental_selection_policy
        source_fingerprint = $expected.source_fingerprint; compatible_server_fingerprint = $expected.compatible_server_fingerprint
        local_apk_identity = 'verified'; debuggable = $local.Debuggable; accepted_receipt = !$Candidate
        installed = $false; runtime_boot_attested = $false; physical_validation = $false
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    if (!$ApkPath -and !$SidecarPath -and !$Candidate) {
        $selected = Resolve-NfcAnalyzedAcceptedArtifact -Directory (Join-Path (Split-Path -Parent $PSScriptRoot) 'Builds/NfcAnalyzedStudy')
        $ApkPath = $selected.Apk; $SidecarPath = $selected.Sidecar
    }
    if (!$ApkPath -or !$SidecarPath) { throw 'Supply both -ApkPath and -SidecarPath; candidate inspection requires explicit paths.' }
    Invoke-NfcAnalyzedStudyInspection -Apk $ApkPath -Sidecar $SidecarPath -Aapt $AaptPath -Adb $AdbPath -Candidate:$Candidate | ConvertTo-Json
}
