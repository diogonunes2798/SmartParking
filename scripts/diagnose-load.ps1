#Requires -Version 5.1
<#
.SYNOPSIS
    Diagnoses where the time of the availability reads goes in a load run of variant H (F5-E3-DIAG).
.DESCRIPTION
    Restores the dataset (which DELETES the data of variant H) and runs scripts/run-load.ps1 with, beside it:
    a sidecar that pings Redis about 100 times a second over its own connection (redis-cli --latency-history),
    a sidecar that reads Redis's event loop counters every second, the cgroup CPU counters of redis-primary
    and the API every second, and Redis's latency monitor at 2 ms (a run time setting, undone by the next
    restore). It writes results/raw/load/<run>-redis-probe.json. It changes nothing of the system under test;
    the probes add a little load of their own.
.EXAMPLE
    powershell -File scripts/diagnose-load.ps1 -Scenario E3 -DurationSeconds 120 -WarmUpSeconds 30 -Seed 20261208
#>
[CmdletBinding()]
param(
    [ValidateSet('E2', 'E3')] [string] $Scenario = 'E3',
    [string] $Dataset = 'day1',
    [ValidateRange(30, 3600)] [int] $DurationSeconds = 120,
    [ValidateRange(1, 3600)] [int] $WarmUpSeconds = 30,
    [int] $Seed = 20261208,
    # The API records the stages of every Redis command too (F5-E3-PROFILE, deploy/compose.profile-redis.yml).
    [switch] $ProfileRedis,
    # The API reads on a Redis connection of its own (F5-E3-READS, deploy/compose.read-connection.yml).
    [switch] $SeparateReads
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$compose = Join-Path $root 'deploy\compose.h.yml'
$results = Join-Path $root 'results\raw\load'
. (Join-Path $PSScriptRoot 'queue-sampler.ps1')

function Invoke-Redis {
    $env:REDISCLI_AUTH = Get-QueueSecret $root 'REDIS_PASSWORD'
    try {
        $reply = @(& docker compose -f $compose exec -T -e REDISCLI_AUTH redis-primary redis-cli --tls --cacert /etc/redis/tls/ca.crt @args)
        if ($LASTEXITCODE -ne 0) { throw "redis-cli $args failed." }
        return $reply
    }
    finally { Remove-Item Env:REDISCLI_AUTH -ErrorAction SilentlyContinue }
}

# LATENCY HISTORY prints pairs: unix time in seconds, milliseconds.
function Get-LatencyHistory([string] $Event) {
    $reply = @(Invoke-Redis LATENCY HISTORY $Event)
    $samples = @()
    for ($i = 0; $i + 1 -lt $reply.Count; $i += 2) { $samples += [pscustomobject]@{ atMs = [long]$reply[$i] * 1000; ms = [long]$reply[$i + 1] } }
    return , $samples
}

function Get-Share([object[]] $Items, [scriptblock] $Test) {
    if ($Items.Count -eq 0) { return $null }
    return [Math]::Round(@($Items | Where-Object $Test).Count / $Items.Count, 3)
}

& docker compose -f $compose stop api workers-1 workers-2 workers-3 workers-4 | Out-Null
& powershell -NoProfile -File (Join-Path $PSScriptRoot 'restore.ps1') -Dataset $Dataset | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Restoring $Dataset failed." }
$overrides = @()
if ($ProfileRedis) { $overrides += @('-f', (Join-Path $root 'deploy\compose.profile-redis.yml')) }
if ($SeparateReads) { $overrides += @('-f', (Join-Path $root 'deploy\compose.read-connection.yml')) }
if ($overrides) {
    # The API alone is recreated with the settings asked for; the next restore undoes them.
    & docker compose -f $compose @overrides up --detach --no-deps --force-recreate --wait api
    if ($LASTEXITCODE -ne 0) { throw 'Recreating the API with the settings asked for failed.' }
}

Invoke-Redis CONFIG SET latency-monitor-threshold 2 | Out-Null
Invoke-Redis LATENCY RESET | Out-Null

$config = (& docker compose -f $compose config --format json | Out-String) | ConvertFrom-Json
$network = $config.networks.parking.name
$authority = (Join-Path $root 'deploy\certs\ca.crt') + ':/ca.crt:ro'
$image = $config.services.'redis-primary'.image
$suffix = [Guid]::NewGuid().ToString('N').Substring(0, 8)
$ping = "parking-probe-ping-$suffix"
$loop = "parking-probe-loop-$suffix"

# No double quotes in these programs: Windows PowerShell drops them from a native argument.
# The ping probe prints a line per sample and closes each second with a line starting with --: only the last
# sample of each second is kept (min max avg count p95 p99, in milliseconds).
$pingProgram = @'
stdbuf -oL redis-cli -h redis-primary --tls --cacert /ca.crt --latency-history -i 1 --latency-percentiles 95,99 |
while read -r line; do
  case $line in
    --*) echo $(date +%s%3N) $last ;;
    *) last=$line ;;
  esac
done
'@
$loopProgram = @'
while true; do
  now=$(date +%s%3N)
  reply=$(redis-cli -h redis-primary --tls --cacert /ca.crt INFO stats | tr -d '\r')
  cycles=$(printf '%s\n' $reply | sed -n 's/^eventloop_cycles://p')
  busy=$(printf '%s\n' $reply | sed -n 's/^eventloop_duration_sum://p')
  echo $now $cycles $busy
  sleep 1
done
'@
$cpuProgram = 'for i in $(seq 900); do echo $(date +%s%3N) $(cat /sys/fs/cgroup/cpu.stat) retrans_segs $(grep ''^Tcp: [0-9]'' /proc/net/snmp | cut -d'' '' -f13); sleep 1; done > /tmp/probe-cpu.txt'
$measured = 'redis-primary', 'api'
$known = @(Get-ChildItem $results -Filter "$Scenario-*.json" | ForEach-Object { $_.Name })

try {
    $env:REDISCLI_AUTH = Get-QueueSecret $root 'REDIS_PASSWORD'
    try {
        & docker run --detach --name $ping --network $network -v $authority -e REDISCLI_AUTH $image sh -c ($pingProgram -replace "`r", '') | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Starting the ping probe failed.' }
        & docker run --detach --name $loop --network $network -v $authority -e REDISCLI_AUTH $image sh -c ($loopProgram -replace "`r", '') | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Starting the loop probe failed.' }
    }
    finally { Remove-Item Env:REDISCLI_AUTH -ErrorAction SilentlyContinue }
    foreach ($service in $measured) {
        & docker compose -f $compose exec -d -T $service sh -c $cpuProgram
        if ($LASTEXITCODE -ne 0) { throw "Starting the CPU probe in $service failed." }
    }

    & powershell -NoProfile -File (Join-Path $PSScriptRoot 'run-load.ps1') -Scenario $Scenario -Seed $Seed `
        -DurationSeconds $DurationSeconds -WarmUpSeconds $WarmUpSeconds -LatePerMille 0 | Out-Host
    $loadExit = $LASTEXITCODE

    $file = Get-ChildItem $results -Filter "$Scenario-*.json" |
        Where-Object { $known -notcontains $_.Name -and $_.Name -match "^$Scenario-\d{8}T\d{6}Z\.json`$" } | Select-Object -First 1
    if (-not $file) { throw 'The load run left no result.' }
    $run = Get-Content $file.FullName -Raw | ConvertFrom-Json
    # The measured phase on the Docker VM's clock, which the probes read too.
    $endMs = [DateTimeOffset]::Parse([string]$run.lastEventSentAtUtc, [Globalization.CultureInfo]::InvariantCulture).ToUnixTimeMilliseconds()
    $startMs = $endMs - 1000 * $DurationSeconds
    $inPhase = { $_.atMs -ge $startMs -and $_.atMs -le $endMs }

    $pings = @(@(& docker logs $ping) | Where-Object { $_ -match '^\d{13} ' } | ForEach-Object {
            $f = $_ -split ' '
            [pscustomobject]@{ atMs = [long]$f[0]; maxMs = [double]$f[2]; avgMs = [double]$f[3]; count = [int]$f[4]; p95Ms = [double]$f[5]; p99Ms = [double]$f[6] }
        } | Where-Object $inPhase)
    $loops = @(@(& docker logs $loop) | Where-Object { $_ -match '^\d{13} \d+ \d+$' } | ForEach-Object {
            $f = $_ -split ' '
            [pscustomobject]@{ atMs = [long]$f[0]; cycles = [long]$f[1]; busyUsec = [long]$f[2] }
        } | Where-Object $inPhase)

    $cpu = [ordered]@{}
    foreach ($service in $measured) {
        $readings = @(@(& docker compose -f $compose exec -T $service cat /tmp/probe-cpu.txt) | ForEach-Object {
                $f = $_ -split ' '
                $reading = @{ atMs = [long]$f[0] }
                for ($i = 1; $i + 1 -lt $f.Count; $i += 2) { $reading[$f[$i]] = [long]$f[$i + 1] }
                [pscustomobject]$reading
            } | Where-Object $inPhase)
        if ($readings.Count -lt 2) { throw "No CPU readings of $service in the measured phase." }
        $a = $readings[0]; $b = $readings[-1]
        $cpu[$service] = [ordered]@{
            usedCores        = [Math]::Round(($b.usage_usec - $a.usage_usec) / 1000 / ($b.atMs - $a.atMs), 3)
            throttledPeriods = [Math]::Round(($b.nr_throttled - $a.nr_throttled) / [Math]::Max(1, $b.nr_periods - $a.nr_periods), 3)
            throttledSeconds = [Math]::Round(($b.throttled_usec - $a.throttled_usec) / 1e6, 1)
            # TCP segments sent again by the container's stack in the measured phase.
            retransSegs      = $b.retrans_segs - $a.retrans_segs
        }
    }

    $latency = [ordered]@{}
    foreach ($event in 'aof-fsync-always', 'aof-write', 'command', 'fast-command') {
        $latency[$event] = @((Get-LatencyHistory $event) | Where-Object $inPhase)
    }

    if ($pings.Count -eq 0 -or $loops.Count -lt 2) { throw 'The probes have no samples in the measured phase.' }
    $reads = $run.nbomber | Where-Object { $_.scenario -eq "$Scenario-availability" }
    $report = [ordered]@{
        run                     = $file.Name
        commit                  = [string](& git -C $root rev-parse HEAD)
        availabilityP95Ms       = $reads.p95Ms
        ping                    = [ordered]@{
            windows                = $pings.Count
            shareMaxAtLeast200Ms   = Get-Share $pings { $_.maxMs -ge 200 }
            maxMs                  = ($pings | Measure-Object -Property maxMs -Maximum).Maximum
            medianOfWindowP99Ms    = @($pings | Sort-Object p99Ms)[[int][Math]::Floor($pings.Count / 2)].p99Ms
        }
        loopBusy                = [Math]::Round(($loops[-1].busyUsec - $loops[0].busyUsec) / 1000 / ($loops[-1].atMs - $loops[0].atMs), 3)
        msPerCycle              = [Math]::Round(($loops[-1].busyUsec - $loops[0].busyUsec) / 1000 / ($loops[-1].cycles - $loops[0].cycles), 2)
        fsyncSecondsAtLeast200Ms = @($latency['aof-fsync-always'] | Where-Object { $_.ms -ge 200 }).Count
        cpu                     = $cpu
        latency                 = $latency
        pingSamples             = $pings
        loopSamples             = $loops
    }
    $output = Join-Path $results "$($file.BaseName)-redis-probe.json"
    [IO.File]::WriteAllText($output, ($report | ConvertTo-Json -Depth 5), (New-Object Text.UTF8Encoding($false)))
    Write-Host "Probe: reads P95 $($reads.p95Ms) ms; ping windows with max >= 200 ms $($report.ping.shareMaxAtLeast200Ms), max $($report.ping.maxMs) ms; fsync seconds >= 200 ms $($report.fsyncSecondsAtLeast200Ms); loop busy $($report.loopBusy); redis throttled $($cpu['redis-primary'].throttledPeriods), api throttled $($cpu['api'].throttledPeriods). Written $output"
}
finally {
    foreach ($container in $ping, $loop) {
        if (& docker ps --all --quiet --filter "name=^$container$") { & docker rm --force $container | Out-Null }
    }
    & docker compose -f $compose stop | Out-Null
}
exit $loadExit
