[CmdletBinding()]
param(
    [string]$AdbPath = 'adb',
    [switch]$CleanInstall,
    [ValidateRange(1, 120)][int]$BootTimeoutSeconds = 45
)
$repository = Split-Path -Parent $PSScriptRoot
& (Join-Path $PSScriptRoot 'Install-NfcValidation.ps1') `
    -ApkPath (Join-Path $repository 'Builds/NfcCaptureValidation/CamDetect-NfcCaptureValidation-Development.apk') `
    -SidecarPath (Join-Path $repository 'Builds/NfcCaptureValidation/CamDetect-NfcCaptureValidation-Development.build.json') `
    -AdbPath $AdbPath -CleanInstall:$CleanInstall -BootTimeoutSeconds $BootTimeoutSeconds
