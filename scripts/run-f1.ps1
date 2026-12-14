#Requires -Version 5.1
<#
.SYNOPSIS
    One drain measurement of F1: the throughput of 1, 2 or 4 identical consumers (guide F5, step 8d; decision F5-F1).
.DESCRIPTION
    The stack must be up with a dataset restored (scripts/restore.ps1), and it is restored again before the next measurement.
    The workers are stopped, a backlog of sensor events is accepted by the API (scenario F1-BACKLOG), the given number of
    consumers is started with the F1 override (identical quotas, projector only) and stream:occupancy is sampled until nothing
    is left. The throughput is the slope between the samples where 90 % and 10 % of the backlog remain, so the start of the
    containers is not in it. The result, with every sample, goes to results/raw/f1/ as a new file; the efficiency
    T_n / (n * T_1) is computed from these files, not here.
    At both ends of that window the cgroup counters of the engines and of the consumers are read, so the result also
    says how much CPU each container used and for how long its quota held it back. The counters of Redis (event loop
    cycles, commands and the latency monitor) are read around the ingestion and around the window: with
    appendfsync always, a wait for the disk does not show as CPU.
    The API gives up on a publish after 1 s and the XADD still lands later, so the backlog is only counted once the
    stream stops growing.
.EXAMPLE
    # Short rehearsal.
    powershell -File scripts/run-f1.ps1 -Consumers 2 -Backlog 6000
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [ValidateSet(1, 2, 4)] [int] $Consumers,
    # Below the 100 000 of MAXLEN of stream:occupancy, so nothing unread is trimmed.
    [ValidateRange(3000, 60000)] [int] $Backlog = 30000,
    [ValidateRange(60, 7200)] [int] $TimeoutSeconds = 3600,
    # The run that opens a series and is not counted (F5-F1-REP); the result says so.
    [switch] $WarmUp,
    # Where the results go; scripts/run-f1-series.ps1 gives each series its own folder.
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$compose = Join-Path $root 'deploy\compose.h.yml'
$override = Join-Path $root 'deploy\compose.f1.yml'
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root 'results\raw\f1' }
New-Item -ItemType Directory -Force $outputDirectory | Out-Null

$line = Get-Content (Join-Path $root 'deploy\.env') | Where-Object { $_ -match '^REDIS_PASSWORD=' } | Select-Object -First 1
if (-not $line) { throw 'REDIS_PASSWORD is not set in deploy/.env' }
$env:REDISCLI_AUTH = $line.Substring('REDIS_PASSWORD='.Length)

# Messages not yet read plus read and not acknowledged, per consumer group of a stream.
function Get-Backlog([string] $Stream) {
    $reply = @(& docker compose -f $compose exec -T -e REDISCLI_AUTH redis-primary redis-cli --tls --cacert /etc/redis/tls/ca.crt XINFO GROUPS $Stream)
    if ($LASTEXITCODE -ne 0) { throw "XINFO GROUPS $Stream failed." }
    $groups = [ordered]@{}
    $name = $null; $pending = 0; $lag = 0
    # The reply is flat: field, value, field, value, ... and each group starts at "name".
    for ($i = 0; $i + 1 -lt $reply.Count; $i += 2) {
        switch ($reply[$i]) {
            'name' { $name = $reply[$i + 1] }
            'pending' { $pending = [long]$reply[$i + 1] }
            'lag' { $lag = if ($reply[$i + 1]) { [long]$reply[$i + 1] } else { 0 }; $groups[$name] = $pending + $lag }
        }
    }
    return $groups
}

# What is left for the consumers of the sensor events.
function Get-Remaining {
    $groups = Get-Backlog 'stream:occupancy'
    if (-not $groups.Contains('projectors')) { throw 'The group projectors does not exist: restore a dataset first.' }
    return $groups['projectors']
}

function Invoke-Redis {
    $reply = @(& docker compose -f $compose exec -T -e REDISCLI_AUTH redis-primary redis-cli --tls --cacert /etc/redis/tls/ca.crt @args)
    if ($LASTEXITCODE -ne 0) { throw "redis-cli $args failed." }
    return $reply
}

function Get-RedisCounters {
    $wanted = 'total_commands_processed', 'eventloop_cycles', 'eventloop_duration_sum', 'eventloop_duration_cmd_sum'
    $values = [ordered]@{ at = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() / 1000 }
    foreach ($line in Invoke-Redis INFO stats) {
        $key, $value = $line -split ':', 2
        if ($wanted -contains $key) { $values[$key] = [long]$value }
    }
    return $values
}

# What the latency monitor saw since the last reset, as redis-cli prints it.
function Get-RedisLatency {
    return [ordered]@{ latest = @(Invoke-Redis LATENCY LATEST); fsyncAlways = @(Invoke-Redis LATENCY HISTORY aof-fsync-always) }
}

# CPU counters of the cgroup of each service, with the instant each one was read.
function Get-CpuCounters([string[]] $Services) {
    $counters = [ordered]@{}
    foreach ($service in $Services) {
        $reply = @(& docker compose -f $compose exec -T $service cat /sys/fs/cgroup/cpu.max /sys/fs/cgroup/cpu.stat)
        if ($LASTEXITCODE -ne 0) { throw "Reading the CPU counters of $service failed." }
        $quota, $period = $reply[0] -split ' '
        $values = @{ quotaCores = [double]$quota / [double]$period; at = $watch.Elapsed.TotalSeconds }
        foreach ($line in $reply[1..($reply.Count - 1)]) { $key, $value = $line -split ' '; $values[$key] = [long]$value }
        $counters[$service] = $values
    }
    return $counters
}

# Use of each container between the two readings: cores used and the share of the periods in which the quota stopped it.
function Get-CpuUse($First, $Last) {
    foreach ($service in $First.Keys) {
        $a = $First[$service]; $b = $Last[$service]
        $elapsed = $b['at'] - $a['at']
        $periods = $b['nr_periods'] - $a['nr_periods']
        [pscustomobject]@{
            service          = $service
            quotaCores       = $a['quotaCores']
            usedCores        = [Math]::Round(($b['usage_usec'] - $a['usage_usec']) / 1e6 / $elapsed, 3)
            throttledPeriods = if ($periods -gt 0) { [Math]::Round(($b['nr_throttled'] - $a['nr_throttled']) / $periods, 3) } else { 0 }
        }
    }
}

try {
    $workers = @('workers-1', 'workers-2', 'workers-3', 'workers-4')
    & docker compose -f $compose stop @workers
    if ($LASTEXITCODE -ne 0) { throw 'Stopping the workers failed.' }
    $before = Get-Remaining
    if ($before -ne 0) { throw "The stream already has $before messages left: restore the dataset first." }
    # The consumers also project stream:domain: anything left there would be work inside the window.
    $domain = Get-Backlog 'stream:domain'
    $domainLeft = ($domain.Values | Measure-Object -Sum).Sum
    if ($domainLeft -ne 0) { throw "stream:domain still has $domainLeft messages left: restore the dataset first." }

    $rate = 300   # F1-BACKLOG
    # Run time only: nothing in the repository changes and the next restore undoes it.
    Invoke-Redis CONFIG SET latency-monitor-threshold 2 | Out-Null
    Invoke-Redis LATENCY RESET | Out-Null
    $redisBeforeLoad = Get-RedisCounters
    & powershell -NoProfile -File (Join-Path $PSScriptRoot 'run-load.ps1') -Scenario 'F1-BACKLOG' `
        -DurationSeconds ([int][Math]::Ceiling($Backlog / $rate)) -LatePerMille 0 -OutputDirectory $OutputDirectory
    if ($LASTEXITCODE -ne 0) { throw "The backlog run failed; its result is in $OutputDirectory." }
    $settle = [Diagnostics.Stopwatch]::StartNew()
    $atLoadEnd = Get-Remaining
    $accumulated = $atLoadEnd
    $settledSeconds = 0
    while ($settle.Elapsed.TotalSeconds - $settledSeconds -lt 5) {
        if ($settle.Elapsed.TotalSeconds -gt 180) { throw "The stream is still growing after 180 s ($accumulated messages)." }
        Start-Sleep -Milliseconds 500
        $now = Get-Remaining
        if ($now -ne $accumulated) { $accumulated = $now; $settledSeconds = [Math]::Round($settle.Elapsed.TotalSeconds, 1) }
    }
    $ingestion = [ordered]@{
        messagesAtLoadEnd      = $atLoadEnd
        secondsToSettle        = $settledSeconds
        redisBeforeLoad        = $redisBeforeLoad
        redisAfterSettle       = Get-RedisCounters
        latency                = Get-RedisLatency
    }
    Invoke-Redis LATENCY RESET | Out-Null
    if ($accumulated -lt 0.9 * $Backlog) { throw "Only $accumulated of $Backlog messages are in the stream." }

    . (Join-Path $PSScriptRoot 'profiling.ps1')
    Start-Profiling $root
    $started = $workers[0..($Consumers - 1)]
    & docker compose -f $compose -f $override up -d --no-deps @started
    if ($LASTEXITCODE -ne 0) { throw 'Starting the consumers failed.' }

    $watch = [Diagnostics.Stopwatch]::StartNew()
    $samples = New-Object System.Collections.Generic.List[object]
    $measured = @('redis-primary', 'redis-replica', 'mongo1', 'mongo2', 'mongo3', 'postgres-primary') + $started
    $first = $null
    $last = $null
    do {
        $remaining = Get-Remaining
        $samples.Add([pscustomobject]@{ seconds = [Math]::Round($watch.Elapsed.TotalSeconds, 3); remaining = $remaining })
        if (-not $first -and $remaining -le 0.9 * $accumulated) { $redisFirst = Get-RedisCounters; $first = Get-CpuCounters $measured }
        if (-not $last -and $remaining -le 0.1 * $accumulated) { $redisLast = Get-RedisCounters; $last = Get-CpuCounters $measured }
        if ($watch.Elapsed.TotalSeconds -gt $TimeoutSeconds) { throw "Still $remaining messages after $TimeoutSeconds s." }
        if ($remaining -gt 0) { Start-Sleep -Milliseconds 500 }
    } while ($remaining -gt 0)
    & docker compose -f $compose stop @started

    $from = $samples | Where-Object { $_.remaining -le 0.9 * $accumulated } | Select-Object -First 1
    $to = $samples | Where-Object { $_.remaining -le 0.1 * $accumulated } | Select-Object -First 1
    if (-not $from -or -not $to -or $to.seconds -le $from.seconds) { throw 'The drain was too fast for the samples: use a larger backlog.' }
    $throughput = ($from.remaining - $to.remaining) / ($to.seconds - $from.seconds)

    $commit = (& git -C $root rev-parse HEAD)
    $changes = [bool](& git -C $root status --porcelain -- . ':(exclude)results')
    $result = [ordered]@{
        scenario           = 'F1-drain'
        kind               = if ($WarmUp) { 'warm-up' } else { 'formative' }
        commit             = $commit
        uncommittedChanges = $changes
        consumers          = $Consumers
        backlogAsked       = $Backlog
        backlogFound       = $accumulated
        messagesPerSecond  = [Math]::Round($throughput, 2)
        window             = [ordered]@{ fromSeconds = $from.seconds; fromRemaining = $from.remaining; toSeconds = $to.seconds; toRemaining = $to.remaining }
        domainBacklog      = $domain
        cpu                = @(Get-CpuUse $first $last)
        ingestion          = $ingestion
        drain              = [ordered]@{ redisFirst = $redisFirst; redisLast = $redisLast; latency = Get-RedisLatency }
        samples            = $samples.ToArray()
    }
    $output = Join-Path $outputDirectory "drain-$(if ($WarmUp) { 'warmup-' })$Consumers-$([DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssZ')).json"
    [IO.File]::WriteAllText($output, ($result | ConvertTo-Json -Depth 6), (New-Object Text.UTF8Encoding($false)))
    Write-Host "$Consumers consumer(s): $([Math]::Round($throughput, 1)) messages/s. Written $output"
    # Beside the drain's file, and not matching drain-*.json, which the series script collects.
    Save-Profile $root (Join-Path $outputDirectory "profile-$([IO.Path]::GetFileName($output))") ([IO.Path]::GetFileName($output))
}
finally {
    Remove-Item Env:REDISCLI_AUTH -ErrorAction SilentlyContinue
}
