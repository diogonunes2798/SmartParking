#Requires -Version 5.1
<#
.SYNOPSIS
    Short J1 trial in the compose: lifecycle on against off (F4-D10, F4-J1). Formative values.
.DESCRIPTION
    For each condition: reset variant H (ALL ITS DATA IS DELETED), seed the same history with the
    lifecycle off, wait until the seeded events are eligible, recreate workers-1 with the condition's
    LIFECYCLE_ENABLED, send the live load, wait for the TTL monitor and measure.

    CPU is the cumulative usage_usec of every variant container (cgroup cpu.stat) between the start
    and the end of the load; workers-1 is new at the start, so it counts from zero. Storage is, on the
    primary: MongoDB space in use (data and indexes, minus free), the PostgreSQL database, the Redis
    data directory and the archive files the manifest marks (Q4, F4-J1). With the lifecycle on, the
    archive files are copied out and checked against the manifest.

    Writes new files in results/raw/j1/. The load runs on the same host as the system, which affects
    what it measures. One pair and one lifecycle run per window: nothing here decides J1.
.EXAMPLE
    powershell -File scripts/run-j1-short.ps1
.EXAMPLE
    # Rehearsal: small, one condition, outside results/.
    powershell -File scripts/run-j1-short.ps1 -Condition on -Slots 10 -EventsPerDay 4 -DurationSeconds 120 -OutputDirectory C:\temp\j1
#>
[CmdletBinding()]
param(
    [ValidateSet('on', 'off')] [string[]] $Condition = @('on', 'off'),
    [ValidateRange(60, 3500)] [int] $DurationSeconds = 1800,
    [ValidateRange(1, 5000)] [int] $Slots = 200,
    [ValidateRange(1, 1000)] [int] $EventsPerDay = 12,
    [ValidateRange(91, 400)] [int] $Days = 120,
    [int] $Seed = 20261202,
    [ValidateRange(1, 256)] [int] $Concurrency = 32,
    # More than the aggregation overlap (5 min): until then the seeded events are not eligible.
    [ValidateRange(330, 3600)] [int] $SettleSeconds = 360,
    # The UTC day the history ends (default: today). Give a pair's first day to repeat one half later.
    [ValidatePattern('^\d{4}-\d{2}-\d{2}$')] [string] $Day,
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$compose = Join-Path $root 'deploy\compose.h.yml'
$envFile = Join-Path $root 'deploy\.env'
$ca = Join-Path $root 'deploy\certs\ca.crt'
$simulator = Join-Path $root 'tools\Parking.Simulator'
$utf8 = New-Object System.Text.UTF8Encoding $false

$rehearsal = [bool]$OutputDirectory
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root 'results\raw\j1' }
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$OutputDirectory = (Resolve-Path $OutputDirectory).Path
$run = [DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')

# The same window for both conditions, computed once.
$today = if ($Day) {
    [DateTime]::SpecifyKind([DateTime]::ParseExact($Day, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture), 'Utc')
}
else { [DateTime]::SpecifyKind([DateTime]::UtcNow.Date, 'Utc') }
$historyStart = $today.AddDays(-$Days).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")
# Whole days certainly older than the retention: what the summaries must keep unchanged.
$oldBefore = $today.AddDays(-90).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")

$commit = (& git -C $root rev-parse HEAD)
$changes = [bool](& git -C $root status --porcelain -- . ':(exclude)results')

. (Join-Path $PSScriptRoot 'j1-common.ps1')

function Invoke-Simulator([string[]] $Arguments) {
    # Through the environment, never the command line; removed when the command ends.
    $line = Get-Content $envFile | Where-Object { $_ -match '^JWT_SIGNING_KEY=' } | Select-Object -First 1
    if (-not $line) { throw "JWT_SIGNING_KEY is not set in $envFile" }
    $env:PARKING_JWT_SIGNING_KEY = $line.Substring('JWT_SIGNING_KEY='.Length)
    try {
        & dotnet run --project $simulator -c Release --no-build -- @Arguments | Out-Host
        return $LASTEXITCODE
    }
    finally { Remove-Item Env:PARKING_JWT_SIGNING_KEY }
}

function Write-NewFile([string] $Path, $Value) {
    $bytes = $utf8.GetBytes(($Value | ConvertTo-Json -Depth 8))
    $file = New-Object System.IO.FileStream $Path, ([System.IO.FileMode]::CreateNew)
    try { $file.Write($bytes, 0, $bytes.Length) } finally { $file.Dispose() }
}

function Wait-Until([scriptblock] $Test, [int] $Seconds, [string] $Failure) {
    $deadline = [DateTime]::UtcNow.AddSeconds($Seconds)
    while (-not (& $Test)) {
        if ([DateTime]::UtcNow -gt $deadline) { throw $Failure }
        Start-Sleep -Seconds 10
    }
}

& dotnet build $simulator -c Release --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'The simulator did not build.' }

# Keeps the machine awake while the script runs (ES_CONTINUOUS | ES_SYSTEM_REQUIRED); no setting changes.
$power = Add-Type -Name Power -Namespace Parking -PassThru -MemberDefinition '[System.Runtime.InteropServices.DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint esFlags);'
$power::SetThreadExecutionState([uint32]'0x80000001') | Out-Null

try {
    foreach ($name in $Condition) {
        Write-Host "=== J1 short: lifecycle $name ==="
        $prefix = Join-Path $OutputDirectory "$run-$name"
        $enabled = if ($name -eq 'on') { 'true' } else { 'false' }

        $env:LIFECYCLE_ENABLED = 'false'
        $resetStarted = [DateTime]::UtcNow
        & (Join-Path $PSScriptRoot 'reset.ps1')
        $resetSeconds = ([DateTime]::UtcNow - $resetStarted).TotalSeconds

        $seedArguments = @('seed', '--base-url', 'https://localhost:8443', '--ca', $ca, '--seed', $Seed, '--start', $historyStart,
            '--days', $Days, '--slots', $Slots, '--events-per-day', $EventsPerDay, '--concurrency', $Concurrency,
            '--out', "$prefix-seed.json", '--commit', $commit)
        if ($changes) { $seedArguments += '--uncommitted' }
        if ((Invoke-Simulator $seedArguments) -ne 0) { throw "Seeding failed; see $prefix-seed.json" }
        $seeded = [DateTime]::UtcNow

        Wait-Until { (Get-MongoState '').pending -eq 0 } 1800 'Events still pending 30 min after seeding.'
        $remaining = $SettleSeconds - ([DateTime]::UtcNow - $seeded).TotalSeconds
        if ($remaining -gt 0) { Write-Host "Waiting $([int]$remaining) s until the seeded events are eligible."; Start-Sleep -Seconds ([int][Math]::Ceiling($remaining)) }
        $watermark = "select coalesce(max(received_watermark) > '$($seeded.ToString('o'))', false) from analytics.aggregation_state"
        # At full size the pass after the seeding recomputes up to 120 days of every slot.
        Wait-Until { (Invoke-Sql $watermark) -eq 't' } 2700 'The aggregation did not catch up with the seeded events.'
        # At least the settle wait: the true catch-up is no longer than this (a Q6 data point).
        $catchUpSeconds = ([DateTime]::UtcNow - $seeded).TotalSeconds
        if (@(Get-ArchiveManifest).Count -ne 0) { throw 'Something was archived while the lifecycle was off.' }

        $before = Get-Storage
        $summariesBefore = Get-OldSummaries

        $env:LIFECYCLE_ENABLED = $enabled
        $windowStart = [DateTime]::UtcNow
        Invoke-J1Compose @('up', '--detach', '--no-deps', '--force-recreate', '--wait', 'workers-1') | Out-Null
        $actual = ((Invoke-J1Compose @('exec', '-T', 'workers-1', 'printenv', 'Lifecycle__Enabled')) -join '').Trim()
        if ($actual -ne $enabled) { throw "workers-1 has Lifecycle__Enabled=$actual, expected $enabled." }

        # The offset the API runs with, from the container itself: a restored stack has a simulated clock (F5-H-CLK).
        $api = (Invoke-J1Compose @('ps', '--quiet', 'api')) | Select-Object -First 1
        $offset = (& docker inspect $api --format '{{range .Config.Env}}{{println .}}{{end}}' | Where-Object { $_ -like 'Clock__Offset=*' } | Select-Object -First 1)
        if (-not $offset) { throw 'The API has no Clock__Offset.' }
        $offset = $offset.Substring('Clock__Offset='.Length)

        $startTimes = Get-StartTimes
        $cpuStart = Get-CpuMicroseconds
        $cpuStart['workers-1'] = [long]0
        $loadStart = [DateTime]::UtcNow
        $sendArguments = @('send', '--scenario', 'J1', '--base-url', 'https://localhost:8443', '--ca', $ca, '--rate', '17',
            '--duration-seconds', $DurationSeconds, '--new-sensors', '0', '--probe-interval-ms', '1000',
            '--clock-offset', $offset, '--out', "$prefix-send.json", '--commit', $commit)
        if ($changes) { $sendArguments += '--uncommitted' }
        $sendExit = Invoke-Simulator $sendArguments
        $cpuEnd = Get-CpuMicroseconds
        $loadEnd = [DateTime]::UtcNow
        if (-not (Test-Path "$prefix-send.json")) { throw "The load wrote no result (exit code $sendExit)." }

        $restarted = @()
        $endTimes = Get-StartTimes
        foreach ($service in $services) { if ($startTimes[$service] -ne $endTimes[$service]) { $restarted += $service } }

        Wait-Until { (Get-MongoState '').expiring -eq 0 } 900 'Events with expireAt still stored after 15 min.'
        Start-Sleep -Seconds 120   # a checkpoint, so the sizes reflect the deletions
        $after = Get-Storage
        $summariesAfter = Get-OldSummaries
        $live = (Get-MongoState $loadStart.ToString('o')).receivedSince

        $cpu = [ordered]@{}
        $cpuSeconds = 0.0
        foreach ($service in $services) {
            $cpu[$service] = [Math]::Round(($cpuEnd[$service] - $cpuStart[$service]) / 1e6, 3)
            $cpuSeconds += $cpu[$service]
        }

        $archive = Test-Archive
        $expired = $before.mongo.events + $live - $after.mongo.events
        $log = @(Invoke-J1Compose @('logs', '--no-log-prefix', '--since', $windowStart.ToString('o'), 'workers-1') |
                Where-Object { $_ -match 'Archived \d+ events|failed verification|run failed|inbox rows' })
        $send = Get-Content -Raw "$prefix-send.json" | ConvertFrom-Json

        $result = [ordered]@{
            scenario = 'J1'
            kind = if ($rehearsal) { 'rehearsal' } else { 'formative' }
            lifecycle = $name
            commit = $commit
            uncommittedChanges = $changes
            parameters = [ordered]@{ durationSeconds = $DurationSeconds; slots = $Slots; eventsPerDay = $EventsPerDay; days = $Days; seed = $Seed; historyStart = $historyStart; historyEndDay = $today.ToString('yyyy-MM-dd'); settleSeconds = $SettleSeconds; concurrency = $Concurrency }
            resetSeconds = [Math]::Round($resetSeconds, 1)
            seededToCaughtUpSeconds = [Math]::Round($catchUpSeconds, 1)
            window = [ordered]@{ workersRecreatedAtUtc = $windowStart.ToString('o'); loadStartUtc = $loadStart.ToString('o'); loadEndUtc = $loadEnd.ToString('o') }
            liveEventsStored = $live
            sendFailures = [ordered]@{ load = $send.result.load.failed; probeRequests = $send.result.probe.failedRequests }
            cpuSeconds = [ordered]@{ total = [Math]::Round($cpuSeconds, 3); perMillionLiveEvents = if ($live -gt 0) { [Math]::Round($cpuSeconds / $live * 1e6, 1) } else { $null }; byService = $cpu }
            restartedDuringWindow = $restarted
            storageBefore = $before
            storageAfter = $after
            expiredEvents = $expired
            archiveCheck = $archive
            lifecycleLog = $log
            summariesOlderThan = $oldBefore
            oldSummariesUnchanged = (($summariesBefore | ConvertTo-Json -Compress -Depth 4) -ceq ($summariesAfter | ConvertTo-Json -Compress -Depth 4))
            oldSummaries = $summariesAfter
        }
        Write-NewFile "$prefix.json" $result
        Write-Host "Written $prefix.json"

        # Checked after writing: a failed check is a finding to read, not a result to lose.
        $failures = @()
        if ($expired -ne $archive.documents) { $failures += "expired $expired, archived $($archive.documents)" }
        if ($archive.problems.Count -gt 0) { $failures += $archive.problems }
        if ($archive.distinctIds -ne $archive.documents) { $failures += 'repeated ids in the archive' }
        if (-not $result.oldSummariesUnchanged) { $failures += 'old summaries changed' }
        if ($name -eq 'on' -and $archive.documents -eq 0) { $failures += 'lifecycle on and nothing archived' }
        if ($name -eq 'off' -and $archive.batches -ne 0) { $failures += 'lifecycle off and something archived' }
        if ($restarted.Count -gt 0) { $failures += "restarted: $($restarted -join ', ')" }
        if ($failures.Count -gt 0) { throw "J1 short ($name) failed its checks: $($failures -join '; ')" }
    }
}
finally {
    Remove-Item Env:LIFECYCLE_ENABLED -ErrorAction SilentlyContinue
    $power::SetThreadExecutionState([uint32]'0x80000000') | Out-Null
}
