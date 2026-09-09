[CmdletBinding()]
param(
    [string]$AdbPath = 'adb',
    [string]$AaptPath,
    [string]$LogRoot,
    [switch]$CleanInstall,
    [ValidateRange(1, 120)][int]$BootTimeoutSeconds = 45
)
$repository = Split-Path -Parent $PSScriptRoot
& (Join-Path $PSScriptRoot 'Install-NfcValidation.ps1') `
    -ApkPath (Join-Path $repository 'Builds/NfcCaptureValidation/CamDetect-NfcCaptureValidation-Development.apk') `
    -SidecarPath (Join-Path $repository 'Builds/NfcCaptureValidation/CamDetect-NfcCaptureValidation-Development.build.json') `
    -AdbPath $AdbPath -AaptPath $AaptPath -LogRoot $LogRoot -RequiredStage NfcSessionCaptureValidation -CleanInstall:$CleanInstall -BootTimeoutSeconds $BootTimeoutSeconds
