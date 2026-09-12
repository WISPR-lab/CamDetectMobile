[CmdletBinding()]
param(
    [string]$AdbPath = 'adb',
    [string]$AaptPath,
    [string]$LogRoot,
    [switch]$CleanInstall,
    [ValidateRange(1, 120)][int]$BootTimeoutSeconds = 45
)
& (Join-Path $PSScriptRoot 'Install-NfcCheckpointValidation.ps1') `
    -AdbPath $AdbPath -AaptPath $AaptPath -LogRoot $LogRoot -CleanInstall:$CleanInstall -BootTimeoutSeconds $BootTimeoutSeconds
