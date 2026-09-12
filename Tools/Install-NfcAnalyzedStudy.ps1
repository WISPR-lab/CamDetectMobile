[CmdletBinding()]
param(
    [string]$ApkPath,
    [string]$SidecarPath,
    [string]$AdbPath = 'adb',
    [string]$AaptPath,
    [string]$LogRoot,
    [switch]$CleanInstall,
    [ValidateRange(1, 120)][int]$BootTimeoutSeconds = 45
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Install-NfcValidation.ps1') -ApkPath $ApkPath -SidecarPath $SidecarPath `
    -AdbPath $AdbPath -AaptPath $AaptPath -LogRoot $LogRoot -CleanInstall:$CleanInstall -BootTimeoutSeconds $BootTimeoutSeconds

function Invoke-NfcAnalyzedStudyInstall {
    param([string]$Apk, [string]$Sidecar, [string]$Adb, [string]$Aapt, [string]$LogRoot, [switch]$Clean, [int]$BootTimeout = 45)
    $repository = Split-Path -Parent $PSScriptRoot
    if (!$Apk -and !$Sidecar) {
        $selected = Resolve-NfcAnalyzedAcceptedArtifact -Directory (Join-Path $repository 'Builds/NfcAnalyzedStudy')
        $Apk = $selected.Apk; $Sidecar = $selected.Sidecar
    }
    if (!$Apk -or !$Sidecar) { throw 'Supply both analyzed APK and accepted receipt paths, or neither to select latest accepted.' }
    if (!$LogRoot) { $LogRoot = Join-Path $repository 'Logs/InstalledDevice' }
    Invoke-NfcValidationInstall -Apk $Apk -Sidecar $Sidecar -Adb $Adb -Aapt $Aapt -LogRoot $LogRoot `
        -RequiredStage NfcAnalyzedStudy -RequireCheckpoints -Clean:$Clean -BootTimeout $BootTimeout
}

if ($MyInvocation.InvocationName -ne '.') {
    $adbCommand = Get-Command $AdbPath -ErrorAction Stop
    Invoke-NfcAnalyzedStudyInstall -Apk $ApkPath -Sidecar $SidecarPath -Adb $adbCommand.Source -Aapt $AaptPath `
        -LogRoot $LogRoot -Clean:$CleanInstall -BootTimeout $BootTimeoutSeconds
}
