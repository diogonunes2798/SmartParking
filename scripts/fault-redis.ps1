#Requires -Version 5.1
<#
.SYNOPSIS
    H1 in the compose: total loss of Redis (both nodes and their volumes) and the time to rebuild.
.DESCRIPTION
    1. Requires the variant H stack up, with state:ready set and no traffic.
    2. Takes the availability state (scripts/dump-state.lua).
    3. Removes redis-primary and redis-replica with their volumes (not FLUSHALL).
    4. Starts them again and waits for the rebuild of workers-1 to set state:ready.
    5. Compares the state with the one before and writes a new file in results/raw/h1/.
    Values measured here are formative: they come from whatever data the stack holds.
.EXAMPLE
    powershell -File scripts/fault-redis.ps1
#>
[CmdletBinding()]
param(
    [ValidateRange(10, 600)]
    [int] $TimeoutSeconds = 120
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$composeFile = Join-Path $root 'deploy\compose.h.yml'
$envFile = Join-Path $root 'deploy\.env'

function Invoke-Docker([string[]] $Arguments) {
    # docker reports progress on stderr; the exit code is the failure signal.
    $ErrorActionPreference = 'Continue'
    $output = & docker @Arguments 2>$null
    if ($LASTEXITCODE -ne 0) { throw "docker $($Arguments -join ' ') failed with exit code $LASTEXITCODE." }
    return $output
}

function Invoke-Compose([string[]] $Arguments) {
    return Invoke-Docker (@('compose', '-f', $composeFile, '--env-file', $envFile) + $Arguments)
}

function Invoke-Redis([string[]] $Arguments) {
    return Invoke-Compose (@('exec', '-T', 'redis-primary', 'redis-cli', '--tls', '--cacert', '/etc/redis/tls/ca.crt') + $Arguments)
}

function Get-State {
    Invoke-Compose @('cp', (Join-Path $PSScriptRoot 'dump-state.lua'), 'redis-primary:/tmp/dump-state.lua') | Out-Null
    return @(Invoke-Redis @('--eval', '/tmp/dump-state.lua'))
}

function Test-Ready {
    # While Redis is down or loading the command fails: not ready yet.
    try { return (Invoke-Redis @('EXISTS', 'state:ready')) -eq '1' } catch { return $false }
}

if (-not (Test-Ready)) { throw 'state:ready is not set: bring the stack up and wait for the first rebuild.' }
$before = Get-State
if ($before.Count -eq 0) { throw 'The availability state is empty: there is nothing to compare (run scripts/smoke-h.ps1 first).' }

$volumes = foreach ($name in 'redis-primary-data', 'redis-replica-data') {
    $project = ((Invoke-Compose @('config', '--format', 'json')) -join "`n" | ConvertFrom-Json).name
    $volume = Invoke-Docker @('volume', 'ls', '-q', '--filter', "label=com.docker.compose.project=$project", '--filter', "label=com.docker.compose.volume=$name")
    if (-not $volume) { throw "Volume $name of project $project not found." }
    $volume
}

$started = [DateTimeOffset]::UtcNow
$clock = [System.Diagnostics.Stopwatch]::StartNew()
Invoke-Compose @('rm', '--stop', '--force', 'redis-replica', 'redis-primary') | Out-Null
Invoke-Docker (@('volume', 'rm') + $volumes) | Out-Null
$removedAfter = $clock.Elapsed.TotalSeconds
Invoke-Compose @('up', '-d', 'redis-primary', 'redis-replica') | Out-Null
$startedAfter = $clock.Elapsed.TotalSeconds

while (-not (Test-Ready)) {
    if ($clock.Elapsed.TotalSeconds -gt $TimeoutSeconds) { throw "state:ready was not set within $TimeoutSeconds s." }
    Start-Sleep -Milliseconds 200
}
$readyAfter = $clock.Elapsed.TotalSeconds

$after = Get-State
$identical = (($before -join "`n") -ceq ($after -join "`n"))
$rebuilt = @(Invoke-Compose @('logs', '--no-log-prefix', '--since', $started.ToString('o'), 'workers-1') |
    Where-Object { $_ -match 'Availability state rebuilt' } | ForEach-Object { $_.Trim() })

$result = [ordered]@{
    scenario                 = 'H1'
    kind                     = 'formative'
    startedAtUtc             = $started.ToString('o')
    commit                   = (& git -C $root rev-parse HEAD)
    uncommittedChanges       = [bool](& git -C $root status --porcelain)
    stateKeys                = $before.Count
    slotKeys                 = @($before | Where-Object { $_.StartsWith('slot:') }).Count
    secondsToRemoveRedis     = [Math]::Round($removedAfter, 2)
    secondsToStartContainers = [Math]::Round($startedAfter, 2)
    secondsLossToReady       = [Math]::Round($readyAfter, 2)
    identicalState           = $identical
    workerLog                = $rebuilt
}

$directory = Join-Path $root 'results\raw\h1'
New-Item -ItemType Directory -Force $directory | Out-Null
$path = Join-Path $directory "$($started.ToString('yyyyMMddTHHmmssfffZ')).json"
if (Test-Path $path) { throw "$path already exists: raw results are never overwritten." }
[IO.File]::WriteAllText($path, ($result | ConvertTo-Json) + "`n")
Write-Host "Written $path"
$result | ConvertTo-Json

if (-not $identical) { throw 'The availability state after the rebuild differs from the one before.' }
