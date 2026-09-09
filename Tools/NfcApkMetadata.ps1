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
    $result = Invoke-NfcAdb -Executable $Executable -Command @('dump', 'badging', $Apk)
    if ($result.ExitCode -ne 0) { throw 'Local APK metadata inspection failed.' }
    return ($result.Output -join "`n")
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
    }
    finally { $zip.Dispose() }
    return [pscustomobject]@{ Launcher = $Expected.application_id + '/' + $activity.Groups[1].Value; Debuggable = $true }
}
