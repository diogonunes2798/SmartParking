#Requires -Version 5.1
<#
.SYNOPSIS
    Builds one evaluation dataset of a variant (H by default; F6, step 8: V-PG, V-MG) from nothing, snapshots it and restores it once
    (guide F5, step 7d; F5-H-CLK, F5-H-SEED, F5-H-SNAP).
.DESCRIPTION
    Datasets (same catalogue in all: 10 zones, 50 parks, 5000 slots, 5000 drivers, 2000 open sessions):
      catalogue  no events
      day1       1 day of history, 17 events/s (about 1.47 M events), for H1
      days120    120 days of history, 10 % density (about 144 000 events/day), lifecycle off during the build
    Steps: remove the stack and every volume; start the engines with the simulated clock at the end of
    the window; run the seeder (catalogue, then history) with the application stopped; start the
    application; wait for the outbox, the availability state and the aggregation; snapshot (the capture
    must not pass -RestoreAt); restore and confirm the content. Nothing is changed if a step fails:
    the script stops and says which. It DELETES every volume of variant H and leaves the application
    running at the restore instant. Keeps deploy/.env's secrets, the plate key and the certificate.

    The record of the build goes to results/raw/datasets/; the snapshot and the restore have their own
    records in results/raw/snapshots/. An existing snapshot of the dataset is never overwritten.
.EXAMPLE
    powershell -File scripts/build-dataset.ps1 -Dataset days120 -WindowEnd 2026-12-06 -RestoreAt 2026-12-06T06:00:00Z
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [ValidateSet('catalogue', 'day1', 'days120')] [string] $Dataset,
    [Parameter(Mandatory)] [ValidatePattern('^\d{4}-\d{2}-\d{2}$')] [string] $WindowEnd,
    [Parameter(Mandatory)] [ValidatePattern('^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$')] [string] $RestoreAt,
    [ValidateSet('H', 'VPG', 'VMG')] [string] $Variant = 'H',
    [ValidateRange(60, 14400)] [int] $TimeoutSeconds = 7200,
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Import-Module (Join-Path $PSScriptRoot 'snapshot\Snapshot.psm1') -Force
Set-Variant $Variant

$root = Get-RepositoryRoot
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root 'results\raw\datasets' }
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$OutputDirectory = (Resolve-Path $OutputDirectory).Path
Remove-Item Env:CLOCK_OFFSET -ErrorAction SilentlyContinue
Remove-Item Env:LIFECYCLE_ENABLED -ErrorAction SilentlyContinue

$plan = @{
    catalogue = @{ Days = 0; ReportMs = 0; Lifecycle = 'true' }
    day1      = @{ Days = 1; ReportMs = 294117; Lifecycle = 'true' }
    days120   = @{ Days = 120; ReportMs = 3000000; Lifecycle = 'false' }
}[$Dataset]

$culture = [System.Globalization.CultureInfo]::InvariantCulture
$utc = [System.Globalization.DateTimeStyles]'AssumeUniversal, AdjustToUniversal'
$windowEndAt = [DateTimeOffset]::ParseExact($WindowEnd, 'yyyy-MM-dd', $culture, $utc)
$restoreInstant = [DateTimeOffset]::Parse($RestoreAt, $culture, $utc)
$instant = "yyyy-MM-dd'T'HH:mm:ss'Z'"
if ($restoreInstant -le $windowEndAt) { throw 'The restore instant must be after the end of the window.' }
if ($windowEndAt -gt [DateTimeOffset]::UtcNow) { throw 'The window ends in the future: the history must be backdated.' }

foreach ($image in 'parking-api:local', 'parking-workers:local', 'parking-migrator:local', 'parking-seeder:local') {
    & docker image inspect $image *> $null
    if ($LASTEXITCODE -ne 0) { throw "Image $image not found. Build the images first: powershell -File scripts/build-images.ps1" }
}
$existing = @(Invoke-Docker @('volume', 'ls', '--quiet', '--filter', "label=parking.snapshot=$(Get-SnapshotName $Dataset)"))
if ($existing.Count -gt 0) {
    throw "A snapshot of '$Dataset' already exists. To replace it, remove its volumes first: docker volume rm $($existing -join ' ')"
}

$resetScript = Join-Path $PSScriptRoot 'reset.ps1'
$snapshotScript = Join-Path $PSScriptRoot 'snapshot.ps1'
$restoreScript = Join-Path $PSScriptRoot 'restore.ps1'

function Invoke-Sql([string] $Sql) {
    $output = Invoke-Compose @('exec', '-T', 'postgres-primary', 'gosu', 'postgres', 'psql', '-d', 'parking', '-v', 'ON_ERROR_STOP=1', '-XtAc', $Sql)
    return ($output -join "`n").Trim()
}

function Invoke-Seeder([string[]] $Arguments) {
    # With the application stopped; the lines the seeder prints (counts, hash) go into the record.
    $output = @(Invoke-Compose (@('--profile', 'seed', 'run', '--rm', '--no-deps', '-T', 'seeder') + $Arguments))
    $output | ForEach-Object { Write-Host "$_" }
    return $output
}

$phases = [ordered]@{}
$seeded = [ordered]@{}
$whole = [System.Diagnostics.Stopwatch]::StartNew()
$watch = [System.Diagnostics.Stopwatch]::StartNew()
$previousLifecycle = Get-Content -Path (Join-Path $root 'deploy\.env') -ErrorAction SilentlyContinue | Where-Object { $_ -match '^\s*LIFECYCLE_ENABLED\s*=' }

try {
    # The clock starts at the end of the window: the offset is rounded up to the second, so it is never before it.
    $seconds = [Math]::Ceiling(($windowEndAt - [DateTimeOffset]::UtcNow).TotalSeconds)
    $offset = [TimeSpan]::FromSeconds($seconds).ToString('c')
    $started = [DateTimeOffset]::UtcNow
    Write-Host "Clock offset $offset (the simulated clock starts at $($windowEndAt.ToString($instant)))."
    & powershell -NoProfile -File $resetScript -Variant $Variant -EnginesOnly "-ClockOffset:$offset"
    if ($LASTEXITCODE -ne 0) { throw 'reset.ps1 failed.' }
    Set-EnvValue 'LIFECYCLE_ENABLED' $plan.Lifecycle
    $phases.secondsToStartEngines = [Math]::Round($watch.Elapsed.TotalSeconds, 1)

    $watch.Restart()
    $seeded.catalogue = Invoke-Seeder @('catalogue')
    $phases.secondsToSeedCatalogue = [Math]::Round($watch.Elapsed.TotalSeconds, 1)

    if ($plan.Days -gt 0) {
        $watch.Restart()
        $seeded.history = Invoke-Seeder @('history', '--window-end', $WindowEnd, '--days', "$($plan.Days)", '--report-ms', "$($plan.ReportMs)")
        $phases.secondsToLoadHistory = [Math]::Round($watch.Elapsed.TotalSeconds, 1)
    }

    $watch.Restart()
    # A MongoDB node still applying the history reports unhealthy and fails "up --wait" (F5-H-7d): try again while it recovers.
    foreach ($try in 1..10) {
        try { Invoke-Compose @('up', '--detach', '--wait') | Out-Null; break }
        catch {
            if ($try -eq 10) { throw }
            Write-Host "The stack is not healthy yet (attempt $try of 10); waiting a minute."
            Start-Sleep -Seconds 60
        }
    }
    $phases.secondsToStartApplication = [Math]::Round($watch.Elapsed.TotalSeconds, 1)

    # The whole drain, which the snapshot only waits for at the end (accepted option a: the cause is investigated in step 8).
    # V-PG and V-MG have no outbox (decision Q1): the history is complete when the seeder ends.
    if ($Variant -eq 'H') {
        $watch.Restart()
        $outboxAtStart = [long](Invoke-Sql 'select count(*) from messaging.outbox')
        while ([long](Invoke-Sql 'select count(*) from messaging.outbox') -ne 0) {
            if ($watch.Elapsed.TotalSeconds -gt $TimeoutSeconds) { throw "The outbox did not empty within $TimeoutSeconds s." }
            Start-Sleep -Seconds 5
        }
        $phases.outboxRowsAfterStart = $outboxAtStart
        $phases.secondsToDrainOutbox = [Math]::Round($watch.Elapsed.TotalSeconds, 1)
    }

    $simulatedNow = [DateTimeOffset]::UtcNow + [TimeSpan]::ParseExact($offset, 'c', $culture)
    Write-Host "Taking the snapshot (simulated clock $($simulatedNow.ToString($instant)), restore at $RestoreAt)."
    $watch.Restart()
    & powershell -NoProfile -File $snapshotScript -Dataset $Dataset -Variant $Variant -WindowEnd $WindowEnd -RestoreAt $RestoreAt -TimeoutSeconds $TimeoutSeconds
    if ($LASTEXITCODE -ne 0) { throw 'snapshot.ps1 failed; nothing was recorded for the dataset.' }
    $phases.secondsToSnapshot = [Math]::Round($watch.Elapsed.TotalSeconds, 1)

    $watch.Restart()
    & powershell -NoProfile -File $restoreScript -Dataset $Dataset -Variant $Variant
    if ($LASTEXITCODE -ne 0) { throw 'restore.ps1 failed.' }
    $phases.secondsToRestore = [Math]::Round($watch.Elapsed.TotalSeconds, 1)

    $record = [ordered]@{
        dataset                   = $Dataset
        variant                   = $Variant
        commit                    = (& git -C $root rev-parse HEAD)
        uncommittedChanges        = [bool](& git -C $root status --porcelain -- . ':(exclude)results')
        startedAtUtc              = $started.ToString('o')
        finishedAtUtc             = [DateTimeOffset]::UtcNow.ToString('o')
        windowEnd                 = $windowEndAt.ToString($instant)
        days                      = $plan.Days
        reportIntervalMs          = $plan.ReportMs
        restoreAt                 = $restoreInstant.ToString($instant)
        buildClockOffset          = $offset
        lifecycleEnabledDuringBuild = $plan.Lifecycle
        phases                    = $phases
        secondsTotal              = [Math]::Round($whole.Elapsed.TotalSeconds, 1)
        seeder                    = $seeded
    }
    $file = Join-Path $OutputDirectory "$Dataset$(Get-RecordInfix)-build-$([DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')).json"
    Write-NewFile $file (($record | ConvertTo-Json -Depth 6) + "`n")
    Write-Host "Dataset '$Dataset' built, snapshotted and restored. Written $file"
}
finally {
    # The switch is a run setting, not part of the dataset: the file goes back to how it was.
    $envPath = Join-Path $root 'deploy\.env'
    if (Test-Path $envPath) {
        $lines = @(Get-Content -Path $envPath | Where-Object { $_ -notmatch '^\s*LIFECYCLE_ENABLED\s*=' })
        if ($previousLifecycle) { $lines += $previousLifecycle }
        [System.IO.File]::WriteAllText($envPath, (($lines -join "`n") + "`n"), (New-Object System.Text.UTF8Encoding $false))
    }
}
