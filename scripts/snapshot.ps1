#Requires -Version 5.1
<#
.SYNOPSIS
    Builds a snapshot of variant H with one command (guião F5, step 7). ALL DATA OF THE STACK IS DELETED.
.DESCRIPTION
    1. Resets the stack, with the lifecycle off: nothing may expire while the data is built.
    2. Seeds the catalogue with the workers running and waits for the outbox to empty.
    3. With -HistoryDays: stops the workers, loads the history, removes state:ready (the loaded events
       never passed through Redis) and starts the workers, which rebuild it and aggregate.
    4. Waits for the stores to be quiet, and with a history checks the rebuilt state and the aggregates.
    5. Stops the application, hashes every store (replicas must match), stops the stores and archives
       every volume of the project into the Docker volume parking-snapshot-<Name>, with its manifest.

    The stack is left stopped; scripts/restore.ps1 brings it back. A snapshot is never overwritten.
    With -Record the manifest is also written to results/raw/history/ and the tree must be clean.
.EXAMPLE
    powershell -File scripts/snapshot.ps1 -Name catalogue -Seed 20261203 -Record
.EXAMPLE
    # Rehearsal, 50 slots, nothing in results/.
    powershell -File scripts/snapshot.ps1 -Name rehearsal -Seed 7 -Zones 2 -ParksPerZone 1 -SlotsPerPark 25 -Drivers 60 -OpenSessions 20 -HistoryDays 3 -ReportSeconds 600
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [ValidatePattern('^[a-z0-9][a-z0-9-]{0,40}$')] [string] $Name,
    [Parameter(Mandatory)] [int] $Seed,
    [ValidateRange(1, 100)] [int] $Zones = 10,
    [ValidateRange(1, 100)] [int] $ParksPerZone = 5,
    [ValidateRange(1, 1000)] [int] $SlotsPerPark = 100,
    [ValidateRange(1, 100000)] [int] $Drivers = 5000,
    [ValidateRange(0, 100000)] [int] $OpenSessions = 2000,
    [ValidateRange(0, 400)] [int] $HistoryDays = 0,
    [ValidateRange(0, 86400)] [double] $ReportSeconds = 0,
    [ValidateRange(60, 86400)] [int] $TimeoutSeconds = 7200,
    [switch] $Record,
    # Only to rehearse -Record away from results/.
    [string] $RecordDirectory
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Import-Module (Join-Path $PSScriptRoot 'ParkingStack.psm1') -Force -DisableNameChecking

if ($HistoryDays -gt 0 -and $ReportSeconds -le 0) { throw '-HistoryDays needs -ReportSeconds.' }

$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$culture = [Globalization.CultureInfo]::InvariantCulture
$utf8 = New-Object System.Text.UTF8Encoding $false
$volume = "parking-snapshot-$Name"
if (-not $RecordDirectory) { $RecordDirectory = Join-Path $root 'results\raw\history' }
$stamp = [DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssZ')
$workDirectory = Join-Path $root "deploy\seed\$Name-$stamp"
$timings = [ordered]@{}

function Measure-Step([string] $Key, [scriptblock] $Work) {
    Write-Host "== $Key"
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    & $Work
    $timings[$Key] = [Math]::Round($watch.Elapsed.TotalSeconds, 1)
}

# --- Preflight ---------------------------------------------------------------

if (@(Invoke-Docker @('volume', 'ls', '-q', '--filter', "name=^$volume`$")).Count -gt 0) {
    throw "The snapshot volume $volume already exists: snapshots are never overwritten."
}
$commit = (& git -C $root rev-parse HEAD)
$short = (& git -C $root rev-parse --short HEAD)
$dirty = [bool](& git -C $root status --porcelain -- . ':(exclude)results')
$images = [ordered]@{}
foreach ($image in 'parking-api', 'parking-workers', 'parking-migrator', 'parking-seeder') {
    $images[$image] = @(Invoke-Docker @('image', 'inspect', "${image}:local", '--format', '{{.Id}}'))[0]
    if ($Record) {
        $built = @(Invoke-Docker @('image', 'inspect', "${image}:$short", '--format', '{{.Id}}'))[0]
        if ($built -ne $images[$image]) { throw "${image}:local was not built from $short; run scripts/build-images.ps1." }
    }
}
if ($Record -and $dirty) { throw '-Record needs a clean working tree.' }

# --- Build -------------------------------------------------------------------

# A variable of the shell would win over deploy/.env; removed while this script runs.
$previousLifecycle = $env:LIFECYCLE_ENABLED
$env:LIFECYCLE_ENABLED = $null
try {
    Measure-Step 'reset' { & (Join-Path $PSScriptRoot 'reset.ps1') }
    # The reset turns it on; no container of workers-1 may expire anything while the data is built.
    Set-Lifecycle $false
    Invoke-Compose @('up', '--detach', '--wait') | Out-Null
    New-Item -ItemType Directory -Force $workDirectory | Out-Null
    $out = "/out/$Name-$stamp"

    Measure-Step 'catalogue' {
        Invoke-ComposeLive @('run', '--rm', '--no-deps', 'seeder', 'catalogue', '--seed', "$Seed",
            '--zones', "$Zones", '--parks-per-zone', "$ParksPerZone", '--slots-per-park', "$SlotsPerPark",
            '--drivers', "$Drivers", '--open-sessions', "$OpenSessions", '--out', "$out/catalogue.json")
    }
    $catalogue = Get-Content -Raw (Join-Path $workDirectory 'catalogue.json') | ConvertFrom-Json

    # Every wait below fails as soon as one of these stops.
    $everything = $AppServices + $StoreServices

    # Published, consumed by every consumer and then deleted by the reconciler: no fixed sleep.
    $outboxEmpty = {
        $count = Invoke-Sql 'select count(*) from messaging.outbox;'
        if ($count -ne '0') { "$count outbox messages" }
    }
    Measure-Step 'outbox' { Wait-Until 'Outbox empty' $outboxEmpty -TimeoutSeconds $TimeoutSeconds -Services $everything }

    $history = $null
    if ($HistoryDays -gt 0) {
        Measure-Step 'history' {
            # An aggregation or a projector running during the load would see only part of it.
            Invoke-Compose (@('stop') + $WorkerServices) | Out-Null
            Invoke-ComposeLive @('run', '--rm', '--no-deps', 'seeder', 'history', '--seed', "$Seed",
                '--catalogue', "$out/catalogue.json", '--days', "$HistoryDays",
                '--report-seconds', $ReportSeconds.ToString($culture), '--out', "$out/history.json")
        }
        $history = Get-Content -Raw (Join-Path $workDirectory 'history.json') | ConvertFrom-Json

        Measure-Step 'rebuildAndAggregation' {
            Invoke-Redis 'DEL state:ready' | Out-Null
            Invoke-Compose (@('up', '--detach', '--wait', '--no-deps') + $WorkerServices) | Out-Null
            $end = ([DateTimeOffset]$history.end).ToUniversalTime().ToString('o', $culture)
            Wait-Until 'State rebuilt' -TimeoutSeconds $TimeoutSeconds -Services $everything {
                if (((Invoke-Redis 'EXISTS state:ready') -join '') -ne '1') { 'state:ready missing' }
            }
            # The clock offset is zero while building, so now() is the application's time.
            Wait-Until 'Aggregation caught up' -TimeoutSeconds $TimeoutSeconds -Services $everything {
                $done = Invoke-Sql "select count(*) from analytics.aggregation_state where aggregated_until >= date_trunc('hour', now() - interval '2 minutes', 'UTC') and received_watermark > '$end';"
                if ($done -ne '1') { 'aggregation behind' }
            }
        }
    }

    $quiet = {
        $missing = @()
        if (((Invoke-Redis 'EXISTS state:ready') -join '') -ne '1') { $missing += 'state:ready missing' }
        $backlog = Get-StreamBacklog
        if ($backlog) { $missing += $backlog }
        $count = Invoke-Sql 'select count(*) from messaging.outbox;'
        if ($count -ne '0') { $missing += "$count outbox messages" }
        $pending = (Invoke-Mongo "print(JSON.stringify({ n: db.getSiblingDB('parking').getCollection('occupancy_events').countDocuments({ pending: true }) }));").n
        if ($pending -ne 0) { $missing += "$pending pending events" }
        if ($missing.Count -gt 0) { $missing -join ', ' }
    }
    Measure-Step 'quiet' { Wait-Until 'Stores quiet' $quiet -TimeoutSeconds $TimeoutSeconds -Services $everything }

    # --- Checks --------------------------------------------------------------

    $counts = Invoke-Mongo @'
const d = db.getSiblingDB('parking');
const events = d.getCollection('occupancy_events');
const first = events.find({}, { _id: 0, occurredAt: 1 }).sort({ occurredAt: 1 }).limit(1).toArray();
print(JSON.stringify({
  events: events.countDocuments({}), expiring: events.countDocuments({ expireAt: { $ne: null } }),
  rejected: d.getCollection('rejected_events').countDocuments({}),
  first: first.length ? first[0].occurredAt.toISOString() : null
}));
'@
    # The TTL monitor runs on the real clock: a document set to expire would change the data later.
    if ($counts.expiring -ne 0 -or $counts.rejected -ne 0) {
        throw "Unexpected documents: $($counts.expiring) with expireAt, $($counts.rejected) rejected."
    }
    $expectedEvents = 0
    if ($history) { $expectedEvents = $history.events }
    if ($counts.events -ne $expectedEvents) { throw "MongoDB holds $($counts.events) events, expected $expectedEvents." }

    $checks = [ordered]@{ events = $counts.events }
    # Peak of the worker that aggregates, since its last start (cgroup v2; includes page cache).
    $peak = [long](@(Invoke-Compose @('exec', '-T', 'workers-1', 'cat', '/sys/fs/cgroup/memory.peak'))[0])
    if ($history) {
        $occupied = @(Invoke-RedisScript @'
local ids = {}
for _, key in ipairs(redis.call('KEYS', 'slot:*')) do
  if redis.call('HGET', key, 'state') == 'occupied' then ids[#ids + 1] = string.sub(key, 6) end
end
return ids
'@ | Where-Object { $_ } | ForEach-Object { ([Guid]$_).ToString() } | Sort-Object)
        $expected = @($history.occupiedAtEnd | ForEach-Object { ([Guid]$catalogue.slots[$_].slotId).ToString() } | Sort-Object)
        if (($occupied -join ',') -ne ($expected -join ',')) {
            throw "Redis shows $($occupied.Count) occupied slots, the history left $($expected.Count): not the same slots."
        }
        $checks['occupiedSlots'] = $occupied.Count

        $first = ([DateTimeOffset]$counts.first).ToUniversalTime().ToString('o', $culture)
        $covered = Invoke-Sql "select count(*) from analytics.aggregation_state where aggregated_from <= date_trunc('hour', '$first'::timestamptz, 'UTC');"
        if ($covered -ne '1') { throw "The aggregates start after the first event ($first)." }
        $firstDay = Invoke-Sql "select coalesce(sum(occupied_seconds), 0) > 0 from analytics.occupancy_hour where period_start < '$first'::timestamptz + interval '1 day';"
        if ($firstDay -ne 't') { throw 'The first day of the history has no occupancy in the aggregates.' }
        $checks['firstEvent'] = $first
        $checks['hourRows'] = [long](Invoke-Sql 'select count(*) from analytics.occupancy_hour;')
    }

    # --- Stop, hash and copy -------------------------------------------------

    Assert-ServicesRunning $everything
    Invoke-Compose (@('stop') + $AppServices) | Out-Null
    $capturedAt = [DateTimeOffset]::UtcNow
    $left = & $outboxEmpty
    if ($left) { throw "Written while stopping: $left." }

    Measure-Step 'hash' {
        $script:hashes = [ordered]@{ postgres = @(Get-PostgresHash); mongo = @(Get-MongoHash); redis = @(Get-RedisHash) }
        foreach ($replica in @(
                @{ Store = 'postgres'; Service = 'postgres-replica'; Read = { Get-PostgresHash 'postgres-replica' } },
                @{ Store = 'mongo'; Service = 'mongo2'; Read = { Get-MongoHash 'mongo2' } },
                @{ Store = 'mongo'; Service = 'mongo3'; Read = { Get-MongoHash 'mongo3' } },
                @{ Store = 'redis'; Service = 'redis-replica'; Read = { Get-RedisHash 'redis-replica' } })) {
            Wait-Until "$($replica.Service) in sync" -TimeoutSeconds 300 -Services $StoreServices {
                if ((@(& $replica.Read) -join "`n") -cne ($script:hashes[$replica.Store] -join "`n")) { 'content differs from the primary' }
            }
        }
    }

    Invoke-Compose @('stop') | Out-Null
    $project = Get-ComposeProject
    Invoke-Docker @('volume', 'create', $volume) | Out-Null
    $archives = [ordered]@{}
    Measure-Step 'copy' {
        foreach ($source in $project.Volumes) {
            $file = "$($source.Key).tar"
            $line = (Invoke-Helper $project.HelperImage @("$($source.Name):/src:ro", "${volume}:/snapshot") `
                    "tar --create --sparse --numeric-owner --file /snapshot/$file --directory /src . && sha256sum /snapshot/$file && stat -c %s /snapshot/$file")
            $archives[$source.Key] = [ordered]@{ sha256 = ($line[0] -split '\s+')[0]; bytes = [long]$line[1] }
            Write-Host ("  {0}: {1:N0} bytes" -f $source.Key, $archives[$source.Key].bytes)
        }
    }

    # --- Manifest ------------------------------------------------------------

    $manifest = [ordered]@{
        name               = $Name
        createdAtUtc       = [DateTimeOffset]::UtcNow.ToString('o', $culture)
        capturedAt         = $capturedAt.ToString('o', $culture)
        commit             = $commit
        uncommittedChanges = $dirty
        images             = $images
        composeSha256      = (Get-FileHash -Algorithm SHA256 (Join-Path $root 'deploy\compose.h.yml')).Hash.ToLowerInvariant()
        helperImage        = $project.HelperImage
        lifecycleEnabled   = $false
        parameters         = [ordered]@{
            seed = $Seed; zones = $Zones; parksPerZone = $ParksPerZone; slotsPerPark = $SlotsPerPark
            drivers = $Drivers; openSessions = $OpenSessions; historyDays = $HistoryDays; reportSeconds = $ReportSeconds
        }
        catalogueSha256    = (Get-FileHash -Algorithm SHA256 (Join-Path $workDirectory 'catalogue.json')).Hash.ToLowerInvariant()
        history            = $null
        fingerprint        = Get-DataFingerprint
        checks             = $checks
        workers1MemoryPeakBytes = $peak
        hashes             = $script:hashes
        archives           = $archives
        seconds            = $timings
    }
    if ($history) {
        # Without the list of occupied slots, which stays in history.json inside the snapshot.
        $manifest.history = $history | Select-Object seed, days, reportSeconds, start, end, slots, events, sha256, elapsedSeconds
    }
    $json = ($manifest | ConvertTo-Json -Depth 6) + "`n"
    [System.IO.File]::WriteAllText((Join-Path $workDirectory 'manifest.json'), $json, $utf8)
    $files = 'cp /work/manifest.json /work/catalogue.json /snapshot/'
    if ($history) { $files += ' && cp /work/history.json /snapshot/' }
    Invoke-Helper $project.HelperImage @("${workDirectory}:/work:ro", "${volume}:/snapshot") $files | Out-Null

    if ($Record) {
        New-Item -ItemType Directory -Force $RecordDirectory | Out-Null
        $path = Join-Path $RecordDirectory "snapshot-$Name-$stamp.json"
        if (Test-Path $path) { throw "$path already exists: raw results are never overwritten." }
        [System.IO.File]::WriteAllText($path, $json, $utf8)
        Write-Host "Written $path"
    }
    Write-Host "Snapshot $volume built. Manifest: $(Join-Path $workDirectory 'manifest.json')"
    Write-Host ($timings.GetEnumerator() | ForEach-Object { "  $($_.Key): $($_.Value) s" } | Out-String)
}
finally {
    $env:LIFECYCLE_ENABLED = $previousLifecycle
}
