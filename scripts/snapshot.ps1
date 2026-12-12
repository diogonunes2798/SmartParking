#Requires -Version 5.1
<#
.SYNOPSIS
    Takes a snapshot of every volume of a variant, under the name of a dataset (guide F5, step 7).
.DESCRIPTION
    The stack must be up, holding a dataset just built. The script:
    1. waits until the outbox is empty, and requires the availability state ready and the aggregation
       up to the window's end;
    2. stops the API and the workers, and notes the simulated instant of the capture;
    3. fails if any container stopped, restarted or ran out of memory, and notes each MongoDB node's
       peak memory;
    4. computes a logical digest of every engine in separate containers (F5-H(6));
    5. stops the engines and copies every volume into snapshot volumes, each as one tar with its
       sha256 (F5-H(5)); nothing is copied to Windows;
    6. writes the manifest into a snapshot volume and as a new file in results/raw/snapshots/.

    RestoreAt is the instant every restore of this dataset starts the simulated clock at, the same in
    every variant and repetition (F5-H-CLK); it has no default. The capture must not be past it, in any
    variant. The first aggregation after a restore computes the hours between the window's end and
    this instant, with no events: each slot keeps its last state through them. Choose it as small as
    the slowest build allows. An existing snapshot of the dataset is never overwritten. The engines and the
    application stay stopped.
.EXAMPLE
    powershell -File scripts/snapshot.ps1 -Dataset <name> -WindowEnd <yyyy-MM-dd> -RestoreAt <yyyy-MM-ddTHH:mm:ssZ>
.EXAMPLE
    # Rehearsal: manifest outside results/.
    powershell -File scripts/snapshot.ps1 -Dataset rehearsal -WindowEnd 2027-04-01 -RestoreAt 2027-04-02T00:00:00Z -OutputDirectory C:\temp\snapshots
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [ValidatePattern('^[a-z0-9][a-z0-9-]{0,30}$')] [string] $Dataset,
    [Parameter(Mandatory)] [ValidatePattern('^\d{4}-\d{2}-\d{2}$')] [string] $WindowEnd,
    [Parameter(Mandatory)] [ValidatePattern('^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$')] [string] $RestoreAt,
    [ValidateSet('H', 'VPG', 'VMG')] [string] $Variant = 'H',
    [ValidateRange(10, 14400)] [int] $TimeoutSeconds = 1800,
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Import-Module (Join-Path $PSScriptRoot 'snapshot\Snapshot.psm1') -Force
Set-Variant $Variant

$root = Get-RepositoryRoot
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root 'results\raw\snapshots' }
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$OutputDirectory = (Resolve-Path $OutputDirectory).Path
# compose reads deploy/.env; a value left in the shell would override it.
Remove-Item Env:CLOCK_OFFSET -ErrorAction SilentlyContinue

$culture = [System.Globalization.CultureInfo]::InvariantCulture
$utc = [System.Globalization.DateTimeStyles]'AssumeUniversal, AdjustToUniversal'
$windowEndAt = [DateTimeOffset]::ParseExact($WindowEnd, 'yyyy-MM-dd', $culture, $utc)
$restoreInstant = [DateTimeOffset]::Parse($RestoreAt, $culture, $utc)
$instant = "yyyy-MM-dd'T'HH:mm:ss'Z'"

$config = Get-ComposeConfig
$project = $config.name
$volumes = @(Get-Volumes $config)
$existing = @(Invoke-Docker @('volume', 'ls', '--quiet', '--filter', "label=parking.snapshot=$(Get-SnapshotName $Dataset)"))
if ($existing.Count -gt 0) {
    throw "A snapshot of '$Dataset' already exists. To replace it, remove its volumes first: docker volume rm $($existing -join ' ')"
}

$services = @(Get-Engines) + @(Get-Applications)
Assert-Running $services

function Invoke-Sql([string] $Sql) {
    # No double quotes in $Sql: Windows PowerShell does not escape them for native programs.
    $output = Invoke-Compose @('exec', '-T', 'postgres-primary', 'gosu', 'postgres', 'psql', '-d', 'parking', '-v', 'ON_ERROR_STOP=1', '-XtAc', $Sql)
    return ($output -join "`n").Trim()
}

function Invoke-MongoShell([string] $Statements) {
    $command = 'mongosh --quiet --tls --tlsCAFile /etc/mongo/tls/ca.crt --host localhost -u root -p $MONGO_ROOT_PASSWORD --authenticationDatabase admin --eval ''' + $Statements + ''''
    return [string]((Invoke-Compose @('exec', '-T', 'mongo1', 'sh', '-c', $command)) | Select-Object -Last 1)
}

function Get-EventCount {
    if ($Variant -eq 'VPG') { return [long](Invoke-Sql 'select count(*) from ingest.occupancy_events') }
    return [long](Invoke-MongoShell 'print(db.getSiblingDB(\"parking\").occupancy_events.estimatedDocumentCount())').Trim()
}

# The instant up to which the hourly summaries are computed, as 'yyyy-MM-dd HH:mm:ss' in UTC; empty if none.
function Get-AggregatedUntil {
    if ($Variant -ne 'VMG') {
        return Invoke-Sql 'select to_char(aggregated_until at time zone ''UTC'', ''YYYY-MM-DD HH24:MI:SS'') from analytics.aggregation_state'
    }
    return (Invoke-MongoShell 'var s = db.getSiblingDB(\"parking\").aggregation_state.findOne(); print(s ? s.aggregatedUntil.toISOString().substring(0, 19).replace(\"T\", \" \") : \"\")').Trim()
}

# Everything below that can be wrong is checked before anything is stopped.
# V-PG and V-MG have no outbox and no Redis (decision Q1): the state is written with the event.
$outboxAtStart = $null
$outboxSeconds = $null
$watch = [System.Diagnostics.Stopwatch]::StartNew()
if ($Variant -eq 'H') {
    $outboxAtStart = [long](Invoke-Sql 'select count(*) from messaging.outbox')
    while ([long](Invoke-Sql 'select count(*) from messaging.outbox') -ne 0) {
        if ($watch.Elapsed.TotalSeconds -gt $TimeoutSeconds) { throw "The outbox did not empty within $TimeoutSeconds s." }
        Assert-Running $services
        Start-Sleep -Seconds 5
    }
    $outboxSeconds = [Math]::Round($watch.Elapsed.TotalSeconds, 1)

    $ready = (Invoke-Compose @('exec', '-T', 'redis-primary', 'redis-cli', '--tls', '--cacert', '/etc/redis/tls/ca.crt', 'EXISTS', 'state:ready')) -join ''
    if ($ready.Trim() -ne '1') { throw 'state:ready is not set: the availability state is not built.' }
}

$events = Get-EventCount
$aggregatedUntil = $null
if ($events -gt 0) {
    $watch.Restart()
    while ($true) {
        $until = Get-AggregatedUntil
        if ($until) {
            $aggregatedUntil = [DateTimeOffset]::ParseExact($until, 'yyyy-MM-dd HH:mm:ss', $culture, $utc)
            if ($aggregatedUntil -ge $windowEndAt) { break }
        }
        if ($watch.Elapsed.TotalSeconds -gt $TimeoutSeconds) { throw "The aggregation did not reach the window's end within $TimeoutSeconds s." }
        Assert-Running $services
        Start-Sleep -Seconds 5
    }
}

function Get-RunningSetting([string] $Service, [string] $Name) {
    $line = @((Get-ContainerState $Service).Config.Env | Where-Object { $_.StartsWith("$Name=") })
    if ($line.Count -ne 1) { throw "$Service has no $Name." }
    return $line[0].Substring($Name.Length + 1)
}

$offsetText = Get-RunningSetting 'api' 'Clock__Offset'
$offset = [TimeSpan]::ParseExact($offsetText, 'c', $culture)
$lifecycle = Get-RunningSetting 'workers-1' 'Lifecycle__Enabled'
$images = [ordered]@{}
foreach ($service in 'api', 'workers-1') { $images[$service] = (Get-ContainerState $service).Image }

$early = [DateTimeOffset]::UtcNow + $offset
if ($early -lt $windowEndAt) { throw "The simulated clock ($($early.ToString($instant))) has not reached the window's end." }
if ($early -gt $restoreInstant) { throw "The simulated clock ($($early.ToString($instant))) is past the restore instant ($($restoreInstant.ToString($instant)))." }

Write-Host 'Stopping the application.'
Invoke-Compose (@('stop') + @(Get-Applications)) | Out-Null
$captured = [DateTimeOffset]::UtcNow + $offset
if ($captured -gt $restoreInstant) { throw 'The capture is past the restore instant.' }
foreach ($service in Get-Applications) {
    $state = (Get-ContainerState $service).State
    if ($state.OOMKilled) { throw "$service was killed for lack of memory." }
}
Assert-Running @(Get-Engines)

# Peak memory of each engine node since it started (cgroup v2); the keys keep the names H's manifests have.
function Get-PeakMemory([string[]] $Nodes) {
    $peak = [ordered]@{}
    foreach ($node in $Nodes) { $peak[$node] = [long]((Invoke-Compose @('exec', '-T', $node, 'cat', '/sys/fs/cgroup/memory.peak')) -join '').Trim() }
    return $peak
}
$mongoPeak = if ($Variant -eq 'VPG') { $null } else { Get-PeakMemory @('mongo1', 'mongo2', 'mongo3') }
$postgresPeak = if ($Variant -eq 'H') { $null } elseif ($Variant -eq 'VPG') { Get-PeakMemory @('postgres-primary', 'postgres-replica') } else { $null }

Write-Host 'Computing the content digests.'
$watch.Restart()
$content = Get-ContentDigest $config
$digestSeconds = [Math]::Round($watch.Elapsed.TotalSeconds, 1)
Assert-Running @(Get-Engines)

Write-Host 'Stopping the engines.'
Invoke-Compose (@('stop') + @(Get-Engines)) | Out-Null
foreach ($service in Get-Engines) {
    $state = (Get-ContainerState $service).State
    # A node killed after the grace period did not close its files.
    if ($state.ExitCode -ne 0 -or $state.OOMKilled) { throw "$service did not stop cleanly (exit code $($state.ExitCode))." }
}

$image = Get-HelperImage $config
$created = @()
$completed = $false
try {
    $copies = [ordered]@{}
    $watch.Restart()
    foreach ($volume in $volumes) {
        if (-not (Invoke-Docker @('volume', 'ls', '--quiet', '--filter', "name=^$($volume.Name)$"))) { throw "Volume $($volume.Name) not found." }
        $copy = Get-SnapshotVolumeName $Dataset $volume.Key
        Write-Host "Copying $($volume.Key)."
        Invoke-Docker @('volume', 'create', '--label', "parking.snapshot=$(Get-SnapshotName $Dataset)", $copy) | Out-Null
        $created += $copy
        $result = Invoke-Helper -Image $image -Mounts "$($volume.Name):/from:ro", "${copy}:/to" `
            -Command 'set -euo pipefail; cd /from; tar --numeric-owner -cpf /to/data.tar .; sha256sum /to/data.tar | cut -d'' '' -f1; stat -c %s /to/data.tar'
        $copies[$volume.Key] = [ordered]@{ sha256 = [string]$result[0]; bytes = [long]$result[1] }
    }
    $copySeconds = [Math]::Round($watch.Elapsed.TotalSeconds, 1)

    $manifest = [ordered]@{
        dataset                    = $Dataset
        variant                    = $Variant
        commit                     = (& git -C $root rev-parse HEAD)
        uncommittedChanges         = [bool](& git -C $root status --porcelain -- . ':(exclude)results')
        takenAtUtc                 = [DateTimeOffset]::UtcNow.ToString('o')
        project                    = $project
        windowEnd                  = $windowEndAt.ToString($instant)
        capturedSimulatedAt        = $captured.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'")
        restoreAt                  = $restoreInstant.UtcDateTime.ToString($instant)
        buildClockOffset           = $offsetText
        lifecycleEnabled           = $lifecycle
        events                     = $events
        aggregatedUntil            = if ($aggregatedUntil) { $aggregatedUntil.UtcDateTime.ToString($instant) } else { $null }
        outboxRowsAtStart          = $outboxAtStart
        secondsWaitedForOutbox     = $outboxSeconds
        secondsToDigest            = $digestSeconds
        secondsToCopy              = $copySeconds
        mongoMemoryPeakBytes       = $mongoPeak
        postgresMemoryPeakBytes    = $postgresPeak
        dataProtectionCertSha256   = Get-CertificateFingerprint
        applicationImages          = $images
        volumes                    = $copies
        content                    = $content
    }

    $file = Join-Path $OutputDirectory "$Dataset$(Get-RecordInfix)-$([DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')).json"
    Write-NewFile $file (($manifest | ConvertTo-Json -Depth 6) + "`n")

    # Inside the volumes only: the digest of the secrets does not go to results/.
    $manifest.secretsSha256 = Get-SecretsDigest
    $temporary = Join-Path ([System.IO.Path]::GetTempPath()) "parking-snapshot-$([Guid]::NewGuid().ToString('n'))"
    New-Item -ItemType Directory $temporary | Out-Null
    try {
        [System.IO.File]::WriteAllText((Join-Path $temporary 'manifest.json'), ($manifest | ConvertTo-Json -Depth 6), (New-Object System.Text.UTF8Encoding $false))
        $volume = Get-SnapshotVolumeName $Dataset 'manifest'
        Invoke-Docker @('volume', 'create', '--label', "parking.snapshot=$(Get-SnapshotName $Dataset)", $volume) | Out-Null
        $created += $volume
        Invoke-Helper -Image $image -Mounts "${temporary}:/from:ro", "${volume}:/to" -Command 'cp /from/manifest.json /to/manifest.json' | Out-Null
    }
    finally { Remove-Item -Recurse -Force $temporary -ErrorAction SilentlyContinue }
    $completed = $true
    Write-Host "Snapshot '$Dataset' taken. Written $file"
}
finally {
    # A partial snapshot is never left behind: only the volumes this run created are removed.
    if (-not $completed -and $created.Count -gt 0) { Invoke-Docker (@('volume', 'rm') + $created) -AllowFailure | Out-Null }
}
