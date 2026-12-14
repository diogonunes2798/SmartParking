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
$services = 'api', 'workers-1', 'workers-2', 'workers-3', 'workers-4', 'postgres-primary', 'postgres-replica',
    'mongo1', 'mongo2', 'mongo3', 'redis-primary', 'redis-replica'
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

function Invoke-Docker([string[]] $Arguments) {
    # Progress goes to stderr, which 'Stop' would turn into an error; the exit code is the signal.
    $ErrorActionPreference = 'Continue'
    $output = & docker compose -f $compose @Arguments
    if ($LASTEXITCODE -ne 0) { throw "docker compose $($Arguments -join ' ') failed with exit code $LASTEXITCODE." }
    return $output
}

function Invoke-Sql([string] $Sql) {
    # No double quotes in $Sql: Windows PowerShell does not escape them for native programs.
    $output = Invoke-Docker @('exec', '-T', 'postgres-primary', 'gosu', 'postgres', 'psql', '-d', 'parking', '-v', 'ON_ERROR_STOP=1', '-XtAc', $Sql)
    return ($output -join "`n").Trim()
}

function Invoke-Mongo([string] $Script) {
    # Through a file, so no quoting reaches the shell; the root password stays inside the container.
    $file = New-TemporaryFile
    try {
        [System.IO.File]::WriteAllText($file.FullName, $Script, $utf8)
        Invoke-Docker @('cp', $file.FullName, 'mongo1:/tmp/j1.js') | Out-Null
        $command = 'mongosh --quiet --tls --tlsCAFile /etc/mongo/tls/ca.crt --host localhost -u root -p $MONGO_ROOT_PASSWORD --authenticationDatabase admin --file /tmp/j1.js'
        $output = Invoke-Docker @('exec', '-T', 'mongo1', 'sh', '-c', $command)
        return (($output | Where-Object { $_ -like '{*' }) -join '') | ConvertFrom-Json
    }
    finally { Remove-Item $file.FullName -ErrorAction SilentlyContinue }
}

function Get-MongoState([string] $ReceivedSince) {
    $since = if ($ReceivedSince) { "events.countDocuments({ receivedAt: { `$gte: new Date('$ReceivedSince') } })" } else { '0' }
    return Invoke-Mongo @"
const d = db.getSiblingDB('parking');
const s = d.stats({ scale: 1, freeStorage: 1 });
const events = d.getCollection('occupancy_events');
print(JSON.stringify({
  dataSize: Number(s.dataSize), storageSize: Number(s.storageSize), freeStorageSize: Number(s.freeStorageSize),
  indexSize: Number(s.indexSize), indexFreeStorageSize: Number(s.indexFreeStorageSize),
  events: events.countDocuments({}), pending: events.countDocuments({ pending: true }),
  expiring: events.countDocuments({ expireAt: { `$ne: null } }), receivedSince: $since
}));
"@
}

function Get-DirectoryBytes([string] $Service, [string] $Path) {
    return [long](((Invoke-Docker @('exec', '-T', $Service, 'du', '-sb', $Path)) -join "`n") -split '\s+')[0]
}

function Get-Manifest {
    $json = Invoke-Sql "select coalesce(json_agg(json_build_object('file', file_name, 'count', document_count, 'sha256', sha256, 'state', state) order by created_at), '[]') from analytics.archive_batches"
    # Assigned first: Windows PowerShell 5.1 emits a JSON array as one object.
    $parsed = $json | ConvertFrom-Json
    return @($parsed | ForEach-Object { $_ })
}

function Get-ArchiveFiles {
    $sizes = @{}
    $lines = Invoke-Docker @('exec', '-T', 'workers-1', 'sh', '-c', 'if [ -d /home/app/archive ]; then cd /home/app/archive && find . -type f -printf ''%s %f\n''; fi')
    foreach ($line in @($lines)) {
        if ($line) { $size, $name = $line -split ' ', 2; $sizes[$name] = [long]$size }
    }
    return $sizes
}

function Get-Storage {
    $mongo = Get-MongoState ''
    $inUse = $mongo.storageSize - $mongo.freeStorageSize + $mongo.indexSize - $mongo.indexFreeStorageSize
    $postgres = [long](Invoke-Sql "select pg_database_size('parking')")
    $redis = Get-DirectoryBytes 'redis-primary' '/data'
    $files = Get-ArchiveFiles
    $marked = @(Get-Manifest | Where-Object { $_.state -eq 'Marked' })
    $markedBytes = [long]0
    foreach ($batch in $marked) { $markedBytes += $files[$batch.file] }
    return [ordered]@{
        takenAtUtc = [DateTimeOffset]::UtcNow.ToString('o')
        primaryTotalBytes = [long]($inUse + $postgres + $redis + $markedBytes)
        mongoInUseBytes = [long]$inUse
        mongo = $mongo
        postgresDatabaseBytes = $postgres
        redisDataBytes = $redis
        archive = [ordered]@{ markedFiles = $marked.Count; markedBytes = $markedBytes; filesOnVolume = $files.Count }
        # Every copy, with oplog, WAL and replicas: the physical total, recorded apart (Q4).
        volumeBytes = [ordered]@{
            'postgres-primary' = Get-DirectoryBytes 'postgres-primary' '/var/lib/postgresql'
            'postgres-replica' = Get-DirectoryBytes 'postgres-replica' '/var/lib/postgresql'
            mongo1 = Get-DirectoryBytes 'mongo1' '/data/db'
            mongo2 = Get-DirectoryBytes 'mongo2' '/data/db'
            mongo3 = Get-DirectoryBytes 'mongo3' '/data/db'
            'redis-primary' = Get-DirectoryBytes 'redis-primary' '/data'
            'redis-replica' = Get-DirectoryBytes 'redis-replica' '/data'
        }
    }
}

function Get-CpuMicroseconds {
    $usage = [ordered]@{}
    foreach ($service in $services) {
        $stat = Invoke-Docker @('exec', '-T', $service, 'cat', '/sys/fs/cgroup/cpu.stat')
        $line = @($stat | Where-Object { $_ -like 'usage_usec *' })[0]
        $usage[$service] = [long]($line -split ' ')[1]
    }
    return $usage
}

function Get-StartTimes {
    $times = [ordered]@{}
    foreach ($service in $services) {
        $id = (Invoke-Docker @('ps', '-q', $service)) -join ''
        $times[$service] = (& docker inspect -f '{{.State.StartedAt}} {{.RestartCount}}' $id)
    }
    return $times
}

function Get-OldSummaries {
    $json = Invoke-Sql "select coalesce(json_agg(t order by t.day), '[]') from (select to_char(period_start at time zone 'UTC', 'YYYY-MM-DD') as day, count(*) as hours, sum(occupied_seconds) as occupied_seconds, sum(transitions) as transitions from analytics.occupancy_hour where period_start < '$oldBefore' group by 1) t"
    $parsed = $json | ConvertFrom-Json
    return @($parsed | ForEach-Object { $_ })
}

function Test-Archive {
    $manifest = @(Get-Manifest)
    $temporary = Join-Path ([System.IO.Path]::GetTempPath()) "parking-j1-$([guid]::NewGuid().ToString('N'))"
    $problems = New-Object System.Collections.Generic.List[string]
    $ids = New-Object 'System.Collections.Generic.HashSet[string]'
    $documents = 0
    try {
        if ($manifest.Count -gt 0) { Invoke-Docker @('cp', 'workers-1:/home/app/archive', $temporary) | Out-Null }
        $sha = [System.Security.Cryptography.SHA256]::Create()
        $pattern = [regex] '"_id"\s*:\s*\{\s*"\$binary"\s*:\s*\{\s*"base64"\s*:\s*"([^"]+)"'
        foreach ($batch in $manifest) {
            if ($batch.state -ne 'Marked') { $problems.Add("$($batch.file): state $($batch.state)"); continue }
            $path = Join-Path $temporary $batch.file
            if (-not (Test-Path $path)) { $problems.Add("$($batch.file): missing"); continue }
            $content = New-Object System.IO.MemoryStream
            $stream = [System.IO.File]::OpenRead($path)
            $gzip = New-Object System.IO.Compression.GZipStream $stream, ([System.IO.Compression.CompressionMode]::Decompress)
            try { $gzip.CopyTo($content) } finally { $gzip.Dispose(); $stream.Dispose() }
            $bytes = $content.ToArray()
            $hash = -join ($sha.ComputeHash($bytes) | ForEach-Object { $_.ToString('x2') })
            $lines = @([System.Text.Encoding]::UTF8.GetString($bytes).Split([char]10) | Where-Object { $_ })
            if ($hash -ne $batch.sha256.Trim()) { $problems.Add("$($batch.file): hash differs") }
            if ($lines.Count -ne $batch.count) { $problems.Add("$($batch.file): $($lines.Count) lines, manifest $($batch.count)") }
            foreach ($line in $lines) {
                $match = $pattern.Match($line)
                if (-not $match.Success -or -not $ids.Add($match.Groups[1].Value)) { $problems.Add("$($batch.file): missing or repeated _id"); break }
            }
            $documents += $lines.Count
        }
    }
    finally {
        if (Test-Path $temporary) { Remove-Item -Recurse -Force $temporary }
    }
    return [ordered]@{ batches = $manifest.Count; documents = $documents; distinctIds = $ids.Count; problems = @($problems | Select-Object -First 20) }
}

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
        if (@(Get-Manifest).Count -ne 0) { throw 'Something was archived while the lifecycle was off.' }

        $before = Get-Storage
        $summariesBefore = Get-OldSummaries

        $env:LIFECYCLE_ENABLED = $enabled
        $windowStart = [DateTime]::UtcNow
        Invoke-Docker @('up', '--detach', '--no-deps', '--force-recreate', '--wait', 'workers-1') | Out-Null
        $actual = ((Invoke-Docker @('exec', '-T', 'workers-1', 'printenv', 'Lifecycle__Enabled')) -join '').Trim()
        if ($actual -ne $enabled) { throw "workers-1 has Lifecycle__Enabled=$actual, expected $enabled." }

        # The offset the API runs with, from the container itself: a restored stack has a simulated clock (F5-H-CLK).
        $api = (Invoke-Docker @('ps', '--quiet', 'api')) | Select-Object -First 1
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
        $log = @(Invoke-Docker @('logs', '--no-log-prefix', '--since', $windowStart.ToString('o'), 'workers-1') |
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
