[CmdletBinding()]
param(
    [string]$PiHost,
    [string]$PiUser,
    [string]$PiPath,
    [string]$Revision,
    [string]$GatewayConfigPath,
    [switch]$StartGateway,
    [switch]$InspectOnly,
    [string]$SshPath = 'ssh',
    [string]$LogRoot
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-CapturePiTargets {
    param([string]$HostValue, [string]$UserValue, [string]$ConfigPath = (Join-Path $env:USERPROFILE '.ssh/config'))
    if ($HostValue) { return [pscustomobject]@{ Host = $HostValue; User = $UserValue } }
    if ($env:CAMDETECT_PI_HOST) {
        return [pscustomobject]@{ Host = $env:CAMDETECT_PI_HOST; User = $(if ($UserValue) { $UserValue } else { $env:CAMDETECT_PI_USER }) }
    }
    $projectConfig = Join-Path $PSScriptRoot 'CaptureDeployment.local.json'
    if (Test-Path -LiteralPath $projectConfig) {
        $config = Get-Content -LiteralPath $projectConfig -Raw | ConvertFrom-Json
        return [pscustomobject]@{ Host = $config.pi_host; User = $(if ($UserValue) { $UserValue } else { $config.pi_user }) }
    }
    $targets = New-Object 'System.Collections.Generic.List[object]'
    try {
        $alias = $null; $user = $null
        foreach ($line in @((Get-Content -LiteralPath $ConfigPath -ErrorAction Stop)) + @('Host __end__')) {
            if ($line -match '^\s*Host\s+(\S+)\s*$') {
                $nextAlias = $Matches[1]
                if ($alias -and $alias -notmatch '[*?!]' -and ($alias -match '(?i)oldxrf|raspberry|camdetect|rpi' -or $user -eq 'oldxrf')) {
                    $targets.Add([pscustomobject]@{ Host = $alias; User = $(if ($UserValue) { $UserValue } else { $user }) })
                }
                $alias = $nextAlias; $user = $null
            }
            elseif ($line -match '^\s*User\s+(\S+)') { $user = $Matches[1] }
        }
    }
    catch { Write-Host 'SSH config unavailable; using only the documented Pi hostname or supply -PiHost.' }
    if (!($targets | Where-Object Host -eq 'oldxrf.local')) { $targets.Add([pscustomobject]@{ Host = 'oldxrf.local'; User = $UserValue }) }
    return $targets.ToArray()
}

function Assert-CaptureSshTarget {
    param($Target)
    if ($Target.Host -cnotmatch '^[A-Za-z0-9][A-Za-z0-9._:-]*$' -or
        ($Target.User -and $Target.User -cnotmatch '^[A-Za-z_][A-Za-z0-9_-]*$')) {
        throw 'Invalid Pi host/user. Supply a hostname or address, not shell arguments or credentials.'
    }
}

function Invoke-CaptureSsh {
    param([string]$Executable, $Target, [hashtable]$Config)
    Assert-CaptureSshTarget $Target
    $encoded = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(($Config | ConvertTo-Json -Compress)))
    $arguments = @('-o','BatchMode=yes','-o','ConnectTimeout=5','-o','ConnectionAttempts=1','-o','StrictHostKeyChecking=yes')
    if ($Target.User) { $arguments += @('-l', $Target.User) }
    $arguments += @($Target.Host, 'python3', '-', $encoded)
    $source = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'CaptureServerRemote.py') -Raw -Encoding UTF8
    $previous = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        $output = @($source | & $Executable @arguments 2>&1 | ForEach-Object { $_.ToString() })
        return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = $output }
    }
    finally { $ErrorActionPreference = $previous }
}

function Resolve-CaptureRevision {
    param([string]$Value)
    if (!$Value -or $Value -cnotmatch '^[A-Za-z0-9][A-Za-z0-9._/-]*$') { throw 'Supply -Revision with the committed, reviewed server revision/tag. Use -InspectOnly for a read-only connection check.' }
    $repo = Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'detection-server'
    $resolved = & git -C $repo rev-parse --verify ($Value + '^{commit}') 2>$null
    if ($LASTEXITCODE -ne 0 -or $resolved -cnotmatch '^[0-9a-f]{40}$') { throw 'Reviewed server revision does not resolve to an exact local commit.' }
    & git -C $repo cat-file -e ($resolved + ':app/capture_ownership.py') 2>$null
    if ($LASTEXITCODE -ne 0) { throw 'Requested server commit lacks persistent capture ownership. Commit the reviewed safety fixes before deployment.' }
    return [string]$resolved
}

function Invoke-CaptureDeployment {
    param([string]$HostValue, [string]$UserValue, [string]$RemotePath, [string]$Commit, [string]$GatewayConfig,
          [bool]$Inspect, [bool]$Start, [string]$Ssh = 'ssh', [string]$EvidenceRoot)
    if (!$Inspect) { $Commit = Resolve-CaptureRevision $Commit }
    $targets = @(Get-CapturePiTargets -HostValue $HostValue -UserValue $UserValue)
    $null = New-Item -ItemType Directory -Path $EvidenceRoot -Force
    $config = @{ path = $RemotePath; revision = $Commit; inspect_only = $Inspect; start_gateway = $Start; gateway_config = $GatewayConfig }
    $attempt = 0
    foreach ($target in $targets) {
        $attempt++
        $result = Invoke-CaptureSsh -Executable $Ssh -Target $target -Config $config
        $safe = ($result.Output -join "`n") -replace '(?i)(?:[0-9a-f]{2}:){4}([0-9a-f]{2}:[0-9a-f]{2})', '**:**:**:**:$1'
        $safe = $safe -replace '(?i)dev_(?:[0-9a-f]{2}_){4}([0-9a-f]{2}_[0-9a-f]{2})', 'dev_XX_XX_XX_XX_$1'
        $safe = $safe -replace '(?i)(--token(?:=|\s+))\S+', '$1[redacted]'
        [IO.File]::WriteAllText((Join-Path $EvidenceRoot "pi-attempt-$attempt.log"), "host=$($target.Host) exit=$($result.ExitCode)`n$safe`n", (New-Object Text.UTF8Encoding $false))
        Write-Host "Pi host=$($target.Host) SSH exit=$($result.ExitCode)"
        Write-Host $safe
        if ($result.ExitCode -ne 255) {
            if ($result.ExitCode -ne 0) { throw 'Remote deployment/inspection blocked; no alternative host will be tried after reaching a Pi.' }
            return $result
        }
    }
    throw 'No configured Pi SSH target was reachable noninteractively. Supply -PiHost/-PiUser or complete SSH authentication outside this unattended test.'
}

if ($MyInvocation.InvocationName -ne '.') {
    if (!$LogRoot) { $LogRoot = Join-Path (Split-Path -Parent $PSScriptRoot) ('Logs/DeploymentAttestation/' + [datetime]::UtcNow.ToString('yyyyMMddTHHmmssZ')) }
    Invoke-CaptureDeployment -HostValue $PiHost -UserValue $PiUser -RemotePath $PiPath -Commit $Revision -GatewayConfig $GatewayConfigPath `
        -Inspect:$InspectOnly -Start:$StartGateway -Ssh $SshPath -EvidenceRoot $LogRoot
}
