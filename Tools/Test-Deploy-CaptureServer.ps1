# Offline SSH wrapper tests. Never contacts a remote machine.
. (Join-Path $PSScriptRoot 'Deploy-CaptureServer.ps1')
$root = Join-Path (Split-Path -Parent $PSScriptRoot) ('Logs/DeploymentToolTests/' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $root -Force
$config = Join-Path $root 'ssh-config'
[IO.File]::WriteAllText($config, "Host oldxrf.local`n User oldxrf`nHost 192.168.10.59`n User oldxrf`nHost unrelated`n User someone`nHost *`n User default`n")
$targets = @(Get-CapturePiTargets -ConfigPath $config)
if ($targets.Count -ne 2) { throw 'Only existing Pi targets may be selected.' }
$explicit = @(Get-CapturePiTargets -HostValue 'pi.example' -UserValue 'operator' -ConfigPath $config)
if ($explicit.Count -ne 1 -or $explicit[0].Host -ne 'pi.example' -or $explicit[0].User -ne 'operator') { throw 'Explicit host/user must take priority.' }
foreach ($bad in @('-oProxyCommand=bad','pi;bad','user@host','host bad')) {
    $rejected = $false
    try { Assert-CaptureSshTarget ([pscustomobject]@{Host=$bad;User='operator'}) } catch { $rejected=$true }
    if (!$rejected) { throw 'Unsafe host argument was accepted.' }
}
function Get-CapturePiTargets { param($HostValue,$UserValue); return @([pscustomobject]@{Host='first';User='pi'}, [pscustomobject]@{Host='second';User='pi'}) }
$script:attempts=0
function Invoke-CaptureSsh { param($Executable,$Target,$Config); $script:attempts++; return [pscustomobject]@{ExitCode=2;Output=@('{"blocked":"dirty worktree"}')} }
try { Invoke-CaptureDeployment -Inspect $true -Start $false -EvidenceRoot $root | Out-Null } catch { }
if ($script:attempts -ne 1) { throw 'A reached but dirty/blocked Pi must stop deployment, not fall through to another host.' }
$script:attempts=0
function Invoke-CaptureSsh { param($Executable,$Target,$Config); $script:attempts++; return [pscustomobject]@{ExitCode=255;Output=@('connect timeout')} }
try { Invoke-CaptureDeployment -Inspect $true -Start $false -EvidenceRoot $root | Out-Null } catch { }
if ($script:attempts -ne 2) { throw 'Configured hosts must be tried once each without polling.' }
Write-Host 'PASS: 8 offline SSH target/deployment wrapper checks.'
