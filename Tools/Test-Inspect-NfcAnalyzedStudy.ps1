# Offline profile/receipt/metadata tests; no device commands.
. (Join-Path $PSScriptRoot 'NfcAnalyzedArtifactTestFixture.ps1')

Reset-Scenario
$result = Inspect
if ($result.local_apk_identity -cne 'verified' -or $result.stage -cne 'NfcAnalyzedStudy' -or $result.interruption_policy_version -ne 1 -or !$result.accepted_receipt -or
    $result.cooldown_timing_policy -cne 'per_roi_tail_boundary_nonblocking_v1' -or $result.incremental_selection_policy -cne 'roi_tbd_only_v2' -or
    $result.installed -or $result.runtime_boot_attested -or $result.physical_validation) {
    throw 'Local inspection must attest only accepted local metadata and never claim deployment or physical validation.'
}
$script:passed++

# Both the new negotiated holdover build and preserved policy-1 rollback artifacts
# must remain inspectable, with matching policy in every bound manifest.
foreach ($timingVersion in @(1, 2)) {
    Reset-Scenario -CheckpointTimingVersion $timingVersion
    $result = Inspect
    if ($result.checkpoint_timing_version -ne $timingVersion) { throw 'Inspection lost the artifact timing policy.' }
    $script:passed++
}
foreach ($invalidTimingVersion in @($true, '2', 0, 3, @(1, 2))) {
    Reset-Scenario; $script:metadata.checkpoint_timing_version=$invalidTimingVersion; Save-Sidecar
    Expect-Failure { Inspect } 'exact adaptive timing profile'
}
Reset-Scenario; $script:recipe.checkpoint_timing_version=1; Save-Bound 'build_recipe' $script:recipe; Save-Sidecar
Expect-Failure { Inspect } 'recipe effective checkpoint_timing_version'
Reset-Scenario; $script:identity.checkpoint_timing_version=1; Save-Identity; Save-Sidecar
Expect-Failure { Inspect } 'Build identity does not match receipt checkpoint_timing_version'

$invalid = [ordered]@{
    mode = 'Mock'; stage = 'NfcSessionCaptureValidation'; checkpoints = $false; analyzed_study = $false
    analysis_profile = 'legacy'; analysis_version = 1; checkpoint_timing_version = 0; waiting_policy_version = 1; schedule_profile = 'fixed-smoke'
    phase_intervals_seconds = @(30,60,120,240,300); cooldown_seconds = 30; valid_actions_per_roi = 1
    cooldown_timing_policy = 'result_arrival_restart'; incremental_selection_policy = 'all_devices'
    end_padding_seconds = 0; post_action_delay_seconds = 20; build_profile = 'stage=NfcDeviceValidation'
    network_metric = 'packet_count'; network_units = 'packets_per_bin'; network_length_definition = 'unknown'
    checkpoint_retry_version = 0; interruption_policy_version = 0; snapshot_grace_seconds = 0; checkpoint_retry_budget_seconds = 0
}
foreach ($field in $invalid.Keys) {
    Reset-Scenario; $script:metadata.$field = $invalid[$field]; Save-Sidecar
    Expect-Failure { Inspect } 'exact adaptive timing profile'
    if ($script:aaptCalls -ne 0) { throw 'Invalid profile must fail before APK tool invocation.' }
}

Reset-Scenario; $script:metadata.PSObject.Properties.Remove('analysis_version'); Save-Sidecar
Expect-Failure { Inspect } 'missing analysis_version'
Reset-Scenario; $script:metadata.PSObject.Properties.Remove('incremental_selection_policy'); Save-Sidecar
Expect-Failure { Inspect } 'missing incremental_selection_policy'
foreach ($invalidSelection in @($true, 1, @('roi_tbd_only_v2'), 'roi_tbd_only_v1')) {
    Reset-Scenario; $script:metadata.incremental_selection_policy=$invalidSelection; Save-Sidecar
    Expect-Failure { Inspect } 'exact adaptive timing profile'
}
Reset-Scenario; $script:metadata.PSObject.Properties.Remove('interruption_policy_version'); Save-Sidecar
Expect-Failure { Inspect } 'missing interruption_policy_version'
Reset-Scenario; $script:metadata.PSObject.Properties.Remove('cooldown_timing_policy'); Save-Sidecar
$historicalHash = (Get-FileHash -LiteralPath $script:testSidecar).Hash
Expect-Failure { Inspect } 'missing cooldown_timing_policy'
if ((Get-FileHash -LiteralPath $script:testSidecar).Hash -cne $historicalHash) { throw 'Inspection must not relabel historical timing receipts.' }
foreach ($invalidTiming in @($true, 1, @('per_roi_tail_boundary_nonblocking_v1'))) {
    Reset-Scenario; $script:metadata.cooldown_timing_policy=$invalidTiming; Save-Sidecar
    Expect-Failure { Inspect } 'exact adaptive timing profile'
}
Reset-Scenario -EmbeddedCooldownTimingPolicy 'result_arrival_restart'
Expect-Failure { Inspect } 'Generated player metadata does not match expected cooldown_timing_policy'
foreach ($invalidPolicy in @($true, '1')) {
    Reset-Scenario; $script:metadata.interruption_policy_version=$invalidPolicy; Save-Sidecar
    Expect-Failure { Inspect } 'exact adaptive timing profile'
}
Reset-Scenario; $script:metadata.apk_sha256 = ('0' * 64); Save-Sidecar
Expect-Failure { Inspect } 'SHA-256'
Reset-Scenario; $script:metadata.git_commit = 'abcdef0'; $script:identity.git_commit='abcdef0'; Save-Identity; Save-Sidecar
Expect-Failure { Inspect } 'Generated player metadata'
Reset-Scenario; $script:metadata.version_name = 'nfc-checkpoint-validation-20260909T010203Z-abcdef01'; Save-Sidecar
Expect-Failure { Inspect } 'another profile'
Reset-Scenario; $script:localPackage = 'com.other.application'
Expect-Failure { Inspect } 'package/version metadata'
Reset-Scenario; [IO.File]::AppendAllText((Join-Path $buildRoot 'source.sources.json'), 'changed')
Expect-Failure { Inspect } 'Source manifest hash'
Reset-Scenario; $script:metadata.source_fingerprint = ('f' * 64); Save-Sidecar
Expect-Failure { Inspect } 'Source manifest identity'
Reset-Scenario; $script:metadata.source_manifest_path = '../source.sources.json'; Save-Sidecar
Expect-Failure { Inspect } 'Source manifest path'

# Candidate mode validates a build without creating an approval or latest reference.
Reset-Scenario; [IO.File]::WriteAllText((Join-Path $buildRoot 'REJECTED.json'), 'partial failure record')
Expect-Failure { Inspect } 'rejected build record'
Reset-Scenario; $script:metadata.verification_result='CANDIDATE'; Save-Sidecar
[IO.File]::WriteAllText((Join-Path $buildRoot 'REJECTED.json'), 'partial failure record')
Expect-Failure { Inspect-Candidate } 'rejected build record'
Reset-Scenario; $script:metadata.verification_result='CANDIDATE'; Save-Sidecar
$beforeCandidate = (Get-FileHash -LiteralPath $script:testSidecar).Hash
$result = Inspect-Candidate
if ($result.accepted_receipt -or (Get-FileHash -LiteralPath $script:testSidecar).Hash -cne $beforeCandidate -or
    (Test-Path -LiteralPath (Join-Path $testRoot 'latest-accepted.json'))) { throw 'Candidate inspection must not publish approval.' }
$script:passed++
Expect-Failure { Inspect } 'requires a ACCEPTED receipt'
Reset-Scenario
Expect-Failure { Inspect-Candidate } 'requires a CANDIDATE receipt'
foreach ($state in @('REJECTED', 'FAILED', '')) {
    Reset-Scenario; $script:metadata.verification_result=$state; Save-Sidecar
    Expect-Failure { Inspect } 'requires a ACCEPTED receipt'
}
Reset-Scenario; $script:metadata.PSObject.Properties.Remove('verification_result'); Save-Sidecar
Expect-Failure { Inspect } 'missing verification_result'
Reset-Scenario; Remove-Item -LiteralPath $script:testSidecar -Force
Expect-Failure { Inspect } 'matching build receipt'
Reset-Scenario; $script:metadata.settings_restored=$false; Save-Sidecar
Expect-Failure { Inspect } 'settings restoration'
Reset-Scenario; $script:metadata.local_apk_identity='unverified'; Save-Sidecar
Expect-Failure { Inspect } 'local APK identity'

# A receipt for the previous APK cannot approve newly overwritten bytes.
Reset-Scenario; [IO.File]::AppendAllText($script:testApk, 'new-build-bytes')
Expect-Failure { Inspect } 'APK SHA-256'
Reset-Scenario; $script:metadata.apk_path = Join-Path $testRoot 'other.apk'; Save-Sidecar
Expect-Failure { Inspect } 'build-ID-specific'
Reset-Scenario
$wrongDirectory = Join-Path $testRoot 'not-a-build-id'
$null = New-Item -ItemType Directory -Path $wrongDirectory -Force
Copy-Item -LiteralPath $script:testSidecar -Destination (Join-Path $wrongDirectory 'study.build.json')
Expect-Failure { Read-NfcAnalyzedArtifact -Apk $script:testApk -Sidecar (Join-Path $wrongDirectory 'study.build.json') } 'build-ID-specific'
foreach ($prefix in @('prepared_manifest','build_recipe','build_identity')) {
    Reset-Scenario; [IO.File]::AppendAllText((Join-Path $buildRoot $script:metadata.($prefix + '_path')), 'changed')
    Expect-Failure { Inspect } 'hash mismatch'
}
Reset-Scenario; $script:prepared.source_fingerprint=('3'*64); Save-Bound 'prepared_manifest' $script:prepared; Save-Sidecar
Expect-Failure { Inspect } 'Prepared manifest identity'
Reset-Scenario; $script:recipe.source_fingerprint=('3'*64); Save-Bound 'build_recipe' $script:recipe; Save-Sidecar
Expect-Failure { Inspect } 'Build recipe identity'
Reset-Scenario; $script:recipe.stage='NfcDeviceValidation'; Save-Bound 'build_recipe' $script:recipe; Save-Sidecar
Expect-Failure { Inspect } 'recipe effective stage'
Reset-Scenario; $script:recipe.interruption_policy_version=0; Save-Bound 'build_recipe' $script:recipe; Save-Sidecar
Expect-Failure { Inspect } 'recipe effective interruption_policy_version'
Reset-Scenario; $script:recipe.cooldown_timing_policy='result_arrival_restart'; Save-Bound 'build_recipe' $script:recipe; Save-Sidecar
Expect-Failure { Inspect } 'recipe effective cooldown_timing_policy'
Reset-Scenario; $script:identity.cooldown_timing_policy='result_arrival_restart'; Save-Identity; Save-Sidecar
Expect-Failure { Inspect } 'exact adaptive timing profile'
Reset-Scenario; $script:identity.interruption_policy_version=0; Save-Identity; Save-Sidecar
Expect-Failure { Inspect } 'exact adaptive timing profile'
Reset-Scenario; $script:prepared.generated_inputs[0].sha256=('3'*64); Save-Bound 'prepared_manifest' $script:prepared; Save-Sidecar
Expect-Failure { Inspect } 'generated identity hash'
Reset-Scenario; $script:identity.source_fingerprint=('3'*64); Save-Identity; Save-Sidecar
Expect-Failure { Inspect } 'Build identity does not match receipt source_fingerprint'
# Fully matching receipt/manifests still cannot approve an APK embedding the earlier source fingerprint.
Reset-Scenario
$script:metadata.source_fingerprint=('3'*64); $script:source.mobile.fingerprint=$script:metadata.source_fingerprint
Save-Bound 'source_manifest' $script:source
$script:identity.source_fingerprint=$script:metadata.source_fingerprint
$script:identity.source_manifest_sha256=$script:metadata.source_manifest_sha256
$script:prepared.source_fingerprint=$script:metadata.source_fingerprint; Save-Identity
$script:recipe.source_fingerprint=$script:metadata.source_fingerprint; Save-Bound 'build_recipe' $script:recipe; Save-Sidecar
Expect-Failure { Inspect } 'Generated player metadata does not match expected source_fingerprint'

Reset-Scenario; Save-Latest
$selected = Resolve-NfcAnalyzedAcceptedArtifact $testRoot
if ($selected.Apk -cne $script:testApk -or $selected.Sidecar -cne $script:testSidecar) { throw 'Latest must select the exact per-build artifact.' }
$script:passed++
$script:latest.receipt_sha256=('0'*64); Save-Json (Join-Path $testRoot 'latest-accepted.json') $script:latest
Expect-Failure { Resolve-NfcAnalyzedAcceptedArtifact $testRoot } 'receipt hash mismatch'
Reset-Scenario; Save-Latest; $script:latest.receipt_path='../study.build.json'; Save-Json (Join-Path $testRoot 'latest-accepted.json') $script:latest
Expect-Failure { Resolve-NfcAnalyzedAcceptedArtifact $testRoot } 'Invalid latest'
Reset-Scenario; $script:metadata.verification_result='REJECTED'; Save-Sidecar; Save-Latest
Expect-Failure { Resolve-NfcAnalyzedAcceptedArtifact $testRoot } 'accepted matching receipt'
Reset-Scenario; Save-Latest; $script:latest.apk_sha256=('0'*64); Save-Json (Join-Path $testRoot 'latest-accepted.json') $script:latest
Expect-Failure { Resolve-NfcAnalyzedAcceptedArtifact $testRoot } 'accepted matching receipt'
Reset-Scenario; Save-Latest; [IO.File]::WriteAllText((Join-Path $buildRoot 'REJECTED.json'), 'partial failure record')
Expect-Failure { Resolve-NfcAnalyzedAcceptedArtifact $testRoot } 'rejected build record'
Remove-Item -LiteralPath (Join-Path $testRoot 'latest-accepted.json') -Force
Expect-Failure { Resolve-NfcAnalyzedAcceptedArtifact $testRoot } 'No latest accepted'

# The capture-only installer remains a separate profile and must reject this APK.
. (Join-Path $PSScriptRoot 'Install-NfcValidation.ps1')
Reset-Scenario
Expect-Failure { Read-NfcArtifact -Apk $script:testApk -Sidecar $script:testSidecar } 'supported Production NFC validation'
Write-Host "Analyzed APK inspection tests: $script:passed passed. No phone, Pi or installation used."
