#Requires -Version 5.1
<#
.SYNOPSIS
    One complete run of E1, E2, E3 or of a part of F1 (guide F5, step 10; F5-STEP10 and F5-MED; F6, steps 8 and 10: the
    three variants, the ramp and the drain series of F1, F6-RAMP).
.DESCRIPTION
    ALL DATA OF THE VARIANT IS DELETED. In order:
    1. refuses with uncommitted code, with images built from other code, or if the run's folder exists;
    2. brings the observability up, stops the application and restores the dataset day1;
    3. runs the scenario with its warm-up (5 min; 3 min for a ramp step) (scripts/run-load.ps1), which also records the queue, the
       PostgreSQL and MongoDB profile and the metrics of the measured phase;
    4. checks the integrity of the data (scripts/integrity.ps1);
    5. writes manifest.json last: versions, seed, commit, whether the run is valid, which criteria of the
       scenario it met, and the sha256 of every file of the folder.

    A rehearsal goes to results/raw/formative/<scenario>/<variant>/<time>/. -Summative writes to
    results/raw/<scenario>/<variant>/<repetition>/ and needs the tag eval-v1 with no change since in the code or
    the deployment. A run that is not valid is kept and repeated with -Attempt 2, in <repetition>-r2.
    A folder without manifest.json is a run that did not finish.

    E1 is the reference record (F5-E1-INFO): criteriaMet is null and its values carry no verdict.

    F1-RAMP (H and V-PG) repeats steps 2 to 5 at each arrival rate, in step-<rate>/, from 17/s to 510/s. A step that
    is not valid is repeated once, in step-<rate>-r2/. The ramp stops at the first valid step that fails a criterion
    of saturation (F6-RAMP, F6-RAMP2): an unanswered request or an answer that was not the expected one, the P95 of the reads or of the session writes, or, in H, the share
    of changes visible within 1 s. The saturation point is the last rate that passed.

    F1-DRAIN (H) is the series of scripts/run-f1-series.ps1: one warm-up and five blocks of 1, 2 and 4 consumers. A drain
    that fails is listed, and the run is valid if every number of consumers has a counted drain.

    J1 (H) is one condition of one pair (F6-J1): the history of days120, the lifecycle on or off, 24 h of the nominal load
    with no profiler and no samplers, then storage, CPU and the checks of the archive. The verdict over the three pairs
    is not computed here.

    V-PG and V-MG have no stream, outbox or projector (decision Q1): the criteria about the queue and about
    the share of events visible within 1 s are recorded as not applicable, with the reason (decisions 61a and
    62a); the integrity check compares the state with the events in the one store (scripts/integrity.ps1).

    Exit code: 0 if the run is valid and meets its criteria (F1-RAMP: valid, and every step that passed kept its
    data whole), 2 if it is not valid, 1 otherwise.
.EXAMPLE
    # Short rehearsal of E2.
    powershell -File scripts/run-scenario.ps1 -Scenario E2 -DurationSeconds 120 -WarmUpSeconds 30 -LatePerMille 0
.EXAMPLE
    # Short rehearsal of two steps of the ramp.
    powershell -File scripts/run-scenario.ps1 -Scenario F1-RAMP -Rates 17,85 -DurationSeconds 60 -WarmUpSeconds 30
.EXAMPLE
    powershell -File scripts/run-scenario.ps1 -Scenario E2 -Repetition 1 -Summative
.EXAMPLE
    powershell -File scripts/run-scenario.ps1 -Scenario J1 -Condition on -Repetition 1 -Summative
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [ValidateSet('E1', 'E2', 'E3', 'F1-RAMP', 'F1-DRAIN', 'J1')] [string] $Scenario,
    [ValidateSet('H', 'VPG', 'VMG')] [string] $Variant = 'H',
    [ValidateRange(1, 99)] [int] $Repetition = 1,
    [switch] $Summative,
    [ValidateRange(1, 9)] [int] $Attempt = 1,
    # For rehearsals only.
    [ValidateRange(1, 86400)] [int] $DurationSeconds,
    [ValidateRange(1, 86400)] [int] $WarmUpSeconds,
    [ValidateRange(0, 1000)] [int] $LatePerMille,
    # F1-RAMP: the rates to run instead of the whole ramp, as "17,85" (powershell -File passes no array).
    [ValidatePattern('^\d+(,\d+)*$')] [string] $Rates,
    # F1-DRAIN.
    [ValidateRange(1, 5)] [int] $Blocks,
    [ValidateRange(3000, 60000)] [int] $Backlog,
    # The connections of the databases, beside each load (F6-READS); not for F1-DRAIN.
    [switch] $SampleConnections,
    # J1: the condition; -Repetition is the pair.
    [ValidateSet('on', 'off')] [string] $Condition,
    # J1 rehearsals: another dataset, the simulated minutes from the restore instant to the load and after the load.
    [ValidateSet('day1', 'days120')] [string] $J1Dataset,
    [ValidateRange(12, 600)] [int] $LeadMinutes,
    [ValidateRange(0, 600)] [int] $SettleMinutes
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$compose = Join-Path $root "deploy\compose.$($Variant.ToLowerInvariant()).yml"
$observability = Join-Path $root 'deploy\compose.observability.yml'
Remove-Item Env:CLOCK_OFFSET -ErrorAction SilentlyContinue
. (Join-Path $PSScriptRoot 'integrity.ps1')
. (Join-Path $PSScriptRoot 'metrics.ps1')
Set-Variant $Variant   # after integrity.ps1, which loads the module again

$j1 = $Scenario -eq 'J1'
$dataset = if (-not $j1) { 'day1' } elseif ($J1Dataset) { $J1Dataset } else { 'days120' }
$lead = if ($LeadMinutes) { $LeadMinutes } else { 30 }
$settle = if ($PSBoundParameters.ContainsKey('SettleMinutes')) { $SettleMinutes } else { 15 }
$kind = if ($Summative) { 'summative' } else { 'formative' }
$ramp = $Scenario -eq 'F1-RAMP'
$drain = $Scenario -eq 'F1-DRAIN'
$monolithic = $Variant -ne 'H'
# F6-RAMP (88a).
$rampRates = @(17, 85, 170, 255, 340, 425, 510)
$given = @($PSBoundParameters.Keys)
$overrides = @('DurationSeconds', 'WarmUpSeconds', 'LatePerMille', 'Rates', 'Blocks', 'Backlog', 'SampleConnections', 'J1Dataset', 'LeadMinutes', 'SettleMinutes' | Where-Object { $given -contains $_ })
$loadOverrides = @()
foreach ($name in 'DurationSeconds', 'WarmUpSeconds', 'LatePerMille') {
    if ($given -contains $name) { $loadOverrides += "-$name", $PSBoundParameters[$name] }
}

# 1. Nothing is touched before these pass.
if ($ramp -and $Variant -eq 'VMG') { throw 'F1-RAMP runs in H and V-PG (spec, K1 and Q19).' }
if ($j1 -and ($monolithic -or -not $Condition -or $SampleConnections)) { throw 'J1 runs in H, takes -Condition on or off and no -SampleConnections.' }
if (-not $j1 -and ($Condition -or $J1Dataset -or $given -contains 'LeadMinutes' -or $given -contains 'SettleMinutes')) { throw '-Condition, -J1Dataset, -LeadMinutes and -SettleMinutes are of J1.' }
if ($drain -and $monolithic) { throw 'F1-DRAIN needs the stream and the workers of variant H.' }
if (-not $ramp -and $Rates) { throw '-Rates is of F1-RAMP.' }
if ($Rates -and @($Rates -split ',' | Where-Object { $rampRates -notcontains [int]$_ }).Count -gt 0) { throw "-Rates takes rates of the ramp: $($rampRates -join ', ')." }
if (-not $drain -and ($given -contains 'Blocks' -or $given -contains 'Backlog')) { throw '-Blocks and -Backlog are of F1-DRAIN.' }
if ($drain -and ($loadOverrides.Count -gt 0 -or $SampleConnections)) { throw 'F1-DRAIN takes -Blocks and -Backlog only.' }
if (& git -C $root status --porcelain -- . ':(exclude)results') { throw 'There is uncommitted code: commit it first.' }
$commit = [string](& git -C $root rev-parse HEAD)
$codePaths = 'src', 'load', 'tools', 'Directory.Packages.props', 'Directory.Build.props', 'global.json'

if ($Summative) {
    if ($overrides.Count -gt 0) { throw "A summative run takes the scenario as the specification defines it: remove -$($overrides -join ', -')." }
    if (-not (& git -C $root tag --list eval-v1)) { throw 'A summative run needs the tag eval-v1.' }
    & git -C $root diff --quiet eval-v1 HEAD -- @codePaths deploy scripts
    if ($LASTEXITCODE -ne 0) { throw 'The code, the deployment or the scripts changed since eval-v1.' }
}

foreach ($name in 'api', 'workers', 'migrator', 'seeder', 'loadgen') {
    $tags = @(& docker image inspect "parking-$($name):local" --format '{{range .RepoTags}}{{println .}}{{end}}')
    if ($LASTEXITCODE -ne 0) { throw "There is no image parking-$($name):local: run scripts/build-images.ps1." }
    $current = @($tags | Where-Object { $_ -match ':([0-9a-f]{7,40})$' } | Where-Object {
            & git -C $root diff --quiet ($_ -split ':')[1] HEAD -- @codePaths
            $LASTEXITCODE -eq 0
        })
    if ($current.Count -eq 0) { throw "parking-$($name):local was not built from this code: run scripts/build-images.ps1." }
}

$leaf = if ($Summative) {
    $run = if ($j1) { "$Repetition-$Condition" } else { "$Repetition" }
    $number = if ($Attempt -eq 1) { $run } else { "$run-r$Attempt" }
    "results\raw\$Scenario\$Variant\$number"
}
else { "results\raw\formative\$Scenario\$Variant\$([DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssZ'))" }
$folder = Join-Path $root $leaf
if (Test-Path $folder) { throw "$leaf exists: results are never overwritten." }
if ($Summative -and $Attempt -gt 1) {
    $before = if ($Attempt -eq 2) { $run } else { "$run-r$($Attempt - 1)" }
    $previous = Join-Path $root "results\raw\$Scenario\$Variant\$before"
    if (-not (Test-Path $previous)) { throw "There is no attempt before this one: $previous" }
    $manifest = Join-Path $previous 'manifest.json'
    if ((Test-Path $manifest) -and (Get-Content $manifest -Raw | ConvertFrom-Json).valid) { throw "The attempt in $previous is valid: it is not repeated." }
}

function New-Judgement([string] $Name, [string] $Limit, $Value, [bool] $Passed) {
    return [ordered]@{ name = $Name; limit = $Limit; value = $Value; passed = $Passed }
}

# A criterion that the variant has no means to measure is kept in the record, with the reason, and neither passes nor fails.
function New-NotApplicableJudgement([string] $Name, [string] $Limit, [string] $Reason) {
    return [ordered]@{ name = $Name; limit = $Limit; value = $null; passed = $true; applicable = $false; reason = $Reason }
}

# What every manifest.json says about where it came from.
function Get-Versions {
    $docker = (& docker info --format '{{json .}}' | Out-String) | ConvertFrom-Json
    return [ordered]@{
        dockerServer = $docker.ServerVersion
        dockerCpus   = $docker.NCPU
        dockerMemory = $docker.MemTotal
        dotnetSdk    = [string](& dotnet --version)
        hostSystem   = [System.Environment]::OSVersion.VersionString
    }
}

function Get-ComposeHashes {
    $hashes = [ordered]@{}
    foreach ($file in $compose, $observability) { $hashes[(Split-Path $file -Leaf)] = (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant() }
    return $hashes
}

# Written last, and never over another: a folder without it did not finish.
function Write-Manifest([string] $Directory, $Manifest) {
    $hashes = [ordered]@{}
    foreach ($file in Get-ChildItem $Directory -Recurse -File | Sort-Object FullName) {
        $hashes[$file.FullName.Substring($Directory.Length + 1).Replace('\', '/')] = (Get-FileHash $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    $Manifest['versions'] = Get-Versions
    $Manifest['composeFiles'] = Get-ComposeHashes
    $Manifest['files'] = $hashes
    $stream = New-Object IO.FileStream((Join-Path $Directory 'manifest.json'), [IO.FileMode]::CreateNew)
    try {
        $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes(($Manifest | ConvertTo-Json -Depth 6) + "`n")
        $stream.Write($bytes, 0, $bytes.Length)
    }
    finally { $stream.Dispose() }
}

# Steps 2 to 5 for one load run, into its own folder. Returns the manifest.
function Invoke-MeasuredRun([string] $Directory, [int] $Seed, [object[]] $LoadArguments) {
    $startedAt = [DateTimeOffset]::UtcNow
    New-Item -ItemType Directory -Force $Directory | Out-Null

    # 2. The stack.
    Invoke-Compose (@('stop') + @(Get-Applications)) | Out-Null
    & powershell -NoProfile -File (Join-Path $PSScriptRoot 'restore.ps1') -Dataset $dataset -Variant $Variant -OutputDirectory $Directory | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Restoring the dataset failed.' }

    $images = [ordered]@{}
    foreach ($service in @(Get-Engines) + @(Get-Applications)) {
        $container = Get-ContainerState $service
        $images[$service] = [ordered]@{ image = $container.Config.Image; id = $container.Image }
        if ($service -eq 'api' -and @($container.Config.Env | Where-Object { $_ -eq 'Redis__ProfileCommands=true' }).Count -gt 0) {
            throw 'The API is profiling the Redis commands: that is never on in a measured run.'
        }
    }
    $images['loadgen'] = [ordered]@{ image = 'parking-loadgen:local'; id = [string](& docker image inspect parking-loadgen:local --format '{{.Id}}') }

    # 3. The load.
    $counts = Get-IntegrityCounts
    $arguments = @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'run-load.ps1'), '-Scenario', $Scenario, '-Variant', $Variant, '-Seed', $Seed, '-Kind', $kind, '-OutputDirectory', $Directory)
    $arguments += $LoadArguments
    if ($SampleConnections) { $arguments += '-SampleConnections' }
    & powershell @arguments | Out-Host
    $loadExit = $LASTEXITCODE

    $resultFile = @(Get-ChildItem $Directory -Filter '*.json' | Where-Object { $_.Name -match "^$Scenario-\d{8}T\d{6}Z\.json$" })
    if ($resultFile.Count -ne 1) { throw "The load left no result (exit code $loadExit)." }
    $report = Get-Content $resultFile[0].FullName -Raw | ConvertFrom-Json
    $base = Join-Path $Directory $resultFile[0].BaseName
    $queue = Get-Content "$base-queue.json" -Raw | ConvertFrom-Json

    # 4. Integrity, after the measured window.
    $integrity = Test-Integrity $report $counts

    # 5. Validity and criteria (F5-MED), then the manifest.
    $metrics = if (Test-Path "$base-metrics.json") { Get-Content "$base-metrics.json" -Raw | ConvertFrom-Json } else { $null }
    $generatorCpu = $null
    $visible = @()
    if ($metrics) {
        $generator = @($metrics.values.cpuCores | Where-Object { $_.labels.container_label_com_docker_compose_service -eq 'loadgen' })
        if ($generator.Count -eq 1) { $generatorCpu = $generator[0].value }
        $visible = @($metrics.values.visibleWithin1sShare | Where-Object { $null -ne $_.value })
    }

    $deviation = [Math]::Abs($report.measuredEventsPerSecond / $report.eventsPerSecond - 1)
    $containers = @($integrity | Where-Object { $_.check -eq 'containersStoppedRestartedOrOutOfMemory' })[0]
    $validity = @(
        New-Judgement 'eventsSentOfTheTargetRate' 'within 1 %' ([Math]::Round($report.measuredEventsPerSecond, 3)) ($deviation -le 0.01)
        New-Judgement 'generatorCpuCores' '<= 1.6' $generatorCpu (($null -ne $generatorCpu) -and $generatorCpu -le 1.6)
        New-Judgement 'containers' 'none stopped, restarted or out of memory' $containers.actual $containers.passed
        New-Judgement 'metricsRecorded' 'present' ($null -ne $metrics) ($null -ne $metrics)
    )

    $criteria = New-Object System.Collections.Generic.List[object]
    foreach ($part in @{ Suffix = '-availability'; Name = 'availabilityP95Ms'; Limit = 200 }, @{ Suffix = '-sessions'; Name = 'sessionWriteP95Ms'; Limit = 2000 }) {
        $row = @($report.nbomber | Where-Object { $_.scenario -eq "$Scenario$($part.Suffix)" })
        # E1 has no mix.
        if ($row.Count -eq 1) { $criteria.Add((New-Judgement $part.Name "< $($part.Limit)" $row[0].p95Ms ($row[0].p95Ms -lt $part.Limit))) }
        elseif ($ramp) { $criteria.Add((New-Judgement $part.Name "< $($part.Limit)" $null $false)) }
    }
    $noQueue = 'V-PG and V-MG have no stream, outbox or projector (decision Q1): the state is committed with the event, before the 202 (decision 62a).'
    if ($monolithic) {
        $criteria.Add((New-NotApplicableJudgement 'lowestShareVisibleWithin1s' '>= 0.95' 'The state is committed with the event, before the 202, so there is no window to measure (decision 61a); the integrity check compares the state with the events.'))
    }
    else {
        $lowest = if ($visible.Count -gt 0) { ($visible | Measure-Object -Property value -Minimum).Minimum } else { $null }
        $criteria.Add((New-Judgement 'lowestShareVisibleWithin1s' '>= 0.95' $lowest (($null -ne $lowest) -and $lowest -ge 0.95)))
    }
    $recorded = New-Object System.Collections.Generic.List[object]
    if ($ramp) {
        # F6-RAMP (84a, 87a) and F6-RAMP2 (91a): saturation judges the answers the client got and the visibility; the queue is recorded.
        $silent = $report.unanswered + $report.noAnswer
        $criteria.Add((New-Judgement 'unanswered' '0' $silent ($silent -eq 0)))
        $criteria.Add((New-Judgement 'notAsExpected' '0' $report.notAsExpected ($report.notAsExpected -eq 0)))
        if (-not $monolithic) {
            $recorded.Add([ordered]@{ name = 'unappliedAtLoadEnd'; value = $queue.pending.atLoadEnd })
            $recorded.Add([ordered]@{ name = 'secondsToEmptyQueue'; value = $queue.pending.secondsToEmpty })
        }
    }
    else {
        $lost = $report.unanswered + $report.notAsExpected
        $criteria.Add((New-Judgement 'unansweredOrNotAsExpected' '0' $lost ($lost -eq 0)))
        # The most events that may still be unapplied when the load ends (spec section 12).
        $lagLimit = if ($Scenario -eq 'E3') { 170 } else { 17 }
        if ($monolithic) {
            $criteria.Add((New-NotApplicableJudgement 'unappliedAtLoadEnd' "<= $lagLimit" $noQueue))
            $criteria.Add((New-NotApplicableJudgement 'secondsToEmptyQueue' '< 60' $noQueue))
        }
        else {
            $criteria.Add((New-Judgement 'unappliedAtLoadEnd' "<= $lagLimit" $queue.pending.atLoadEnd (($null -ne $queue.pending.atLoadEnd) -and $queue.pending.atLoadEnd -le $lagLimit)))
            $criteria.Add((New-Judgement 'secondsToEmptyQueue' '< 60' $queue.pending.secondsToEmpty (($null -ne $queue.pending.secondsToEmpty) -and $queue.pending.secondsToEmpty -lt 60)))
        }
    }

    $valid = @($validity | Where-Object { -not $_.passed }).Count -eq 0
    $criteriaMet = @($criteria | Where-Object { -not $_.passed }).Count -eq 0
    # E1 is the reference record (F5-E1-INFO): its values are kept, neither passed nor failed.
    if ($Scenario -eq 'E1') {
        $values = @($criteria | ForEach-Object {
                if ($_.Contains('applicable')) { [ordered]@{ name = $_.name; value = $null; applicable = $false; reason = $_.reason } }
                else { [ordered]@{ name = $_.name; value = $_.value } }
            })
        $criteria = New-Object System.Collections.Generic.List[object]
        foreach ($item in $values) { $criteria.Add($item) }
        $criteriaMet = $null
    }
    $intact = @($integrity | Where-Object { -not $_.passed }).Count -eq 0

    $manifest = [ordered]@{
        scenario        = $Scenario
        variant         = $Variant
        kind            = $kind
        repetition      = $Repetition
        attempt         = $Attempt
        seed            = $Seed
        commit          = $commit
        evalV1Commit    = if (& git -C $root tag --list eval-v1) { [string](& git -C $root rev-list -n 1 eval-v1) } else { $null }
        dataset         = $dataset
        overrides       = $overrides
        startedAtUtc    = $startedAt.ToString('o')
        finishedAtUtc   = [DateTimeOffset]::UtcNow.ToString('o')
        loadExitCode    = $loadExit
        valid           = $valid
        criteriaMet     = $criteriaMet
        integrityPassed = $intact
        validity        = $validity
        criteria        = $criteria.ToArray()
        recorded        = $recorded.ToArray()
        integrity       = $integrity
        images          = $images
    }
    Write-Manifest $Directory $manifest

    foreach ($item in @($validity) + $criteria.ToArray()) {
        if ($item.Contains('applicable')) { Write-Host "n/a  $($item.name): $($item.reason)" }
        elseif ($item.Contains('passed')) { Write-Host "$(if ($item.passed) { 'ok  ' } else { 'FAIL' }) $($item.name) = $($item.value) ($($item.limit))" }
        else { Write-Host "info $($item.name) = $($item.value)" }
    }
    foreach ($item in $recorded) { Write-Host "info $($item.name) = $($item.value)" }
    foreach ($item in $integrity) {
        if ($item.Contains('applicable')) { Write-Host "n/a  $($item.check): $($item.reason)"; continue }
        Write-Host "$(if ($item.passed) { 'ok  ' } else { 'FAIL' }) $($item.check): expected $($item.expected), got $($item.actual)"
    }
    Write-Host "valid=$valid criteriaMet=$criteriaMet integrityPassed=$intact. Written $($Directory.Substring($root.Length + 1))\manifest.json"
    return $manifest
}

# The observability is part of every run (F5-MED).
New-Item -ItemType Directory -Force $folder | Out-Null
& powershell -NoProfile -File (Join-Path $PSScriptRoot 'ensure-network.ps1') | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Creating the telemetry network failed.' }
Invoke-Docker @('compose', '-f', $observability, 'up', '--detach', '--wait') | Out-Null
if (-not (Test-Prometheus)) { throw 'Prometheus is not ready.' }
$startedAt = [DateTimeOffset]::UtcNow

# The day of J1 (F6-J1; F4-J1 for what is measured; Q4, Q5, Q6). The history is restored with the lifecycle off, the
# condition is applied to workers-1 ten simulated minutes before the load, and the window closes at a fixed simulated
# instant after it, so both conditions of a pair send the same plan and are measured over the same time. Test-Integrity
# does not serve here: with the lifecycle on, stored events expire.
if ($j1) {
    $utf8 = New-Object Text.UTF8Encoding($false)
    $culture = [Globalization.CultureInfo]::InvariantCulture
    $instant = "yyyy-MM-dd'T'HH:mm:ss'Z'"
    . (Join-Path $PSScriptRoot 'j1-common.ps1')
    # Keeps the machine awake while the script runs (ES_CONTINUOUS | ES_SYSTEM_REQUIRED); no setting changes.
    $power = Add-Type -Name Power -Namespace Parking -PassThru -MemberDefinition '[System.Runtime.InteropServices.DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint esFlags);'
    $power::SetThreadExecutionState([uint32]'0x80000001') | Out-Null

    function Wait-Simulated([DateTimeOffset] $At, [TimeSpan] $Offset) {
        while (($left = ($At - ([DateTimeOffset]::UtcNow + $Offset)).TotalSeconds) -gt 0) { Start-Sleep -Seconds ([int][Math]::Ceiling([Math]::Min($left, 60))) }
    }

    function Set-Lifecycle([string] $Value) {
        $env:LIFECYCLE_ENABLED = $Value
        Invoke-J1Compose @('up', '--detach', '--no-deps', '--force-recreate', '--wait', 'workers-1') | Out-Null
        $actual = ((Invoke-J1Compose @('exec', '-T', 'workers-1', 'printenv', 'Lifecycle__Enabled')) -join '').Trim()
        if ($actual -ne $Value) { throw "workers-1 has Lifecycle__Enabled=$actual, expected $Value." }
    }

    try {
        # Set before the restore, which starts workers-1: otherwise the old history is archived before the window.
        $env:LIFECYCLE_ENABLED = 'false'
        Invoke-Compose (@('stop') + @(Get-Applications)) | Out-Null
        & powershell -NoProfile -File (Join-Path $PSScriptRoot 'restore.ps1') -Dataset $dataset -OutputDirectory $folder | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'Restoring the dataset failed.' }
        $restoreFile = @(Get-ChildItem $folder -Filter "$dataset-restore-*.json")
        if ($restoreFile.Count -ne 1) { throw 'The restore left no record.' }
        $restore = Get-Content $restoreFile[0].FullName -Raw | ConvertFrom-Json
        $restoreAt = [DateTimeOffset]::Parse($restore.restoreAt, $culture, [Globalization.DateTimeStyles]'AssumeUniversal, AdjustToUniversal')
        $offset = [TimeSpan]::Parse($restore.clockOffset, $culture)
        $loadStartAt = $restoreAt.AddMinutes($lead)
        $switchAt = $loadStartAt.AddMinutes(-10)
        $oldBefore = ([DateTimeOffset]$restoreAt.Date).AddDays(-90).ToString($instant)
        if (([DateTimeOffset]::UtcNow + $offset) -ge $switchAt) { throw "The restore took longer than the lead of $lead min: use a longer -LeadMinutes." }
        Set-Lifecycle 'false'
        if (@(Get-ArchiveManifest).Count -ne 0) { throw 'The dataset already has archived batches.' }

        # Storage before, five minutes ahead of the switch: the counts over the large history take a while.
        Wait-Simulated $switchAt.AddMinutes(-5) $offset
        $before = Get-Storage
        $summariesBefore = Get-OldSummaries

        Wait-Simulated $switchAt $offset
        Set-Lifecycle $(if ($Condition -eq 'on') { 'true' } else { 'false' })
        $windowStart = [DateTimeOffset]::UtcNow + $offset
        $startTimes = Get-StartTimes
        $cpuStart = Get-CpuMicroseconds
        $cpuStart['workers-1'] = [long]0

        $seed = 20274000 + $Repetition
        $arguments = @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'run-load.ps1'), '-Scenario', 'J1', '-Seed', $seed, '-Kind', $kind,
            '-Start', $loadStartAt.ToString($instant), '-NoSampling', '-OutputDirectory', $folder)
        $arguments += $loadOverrides
        & powershell @arguments | Out-Host
        $loadExit = $LASTEXITCODE
        $resultFile = @(Get-ChildItem $folder -Filter '*.json' | Where-Object { $_.Name -match '^J1-\d{8}T\d{6}Z\.json$' })
        if ($resultFile.Count -ne 1) { throw "The load left no result (exit code $loadExit)." }
        $report = Get-Content $resultFile[0].FullName -Raw | ConvertFrom-Json

        $windowEndAt = $loadStartAt.AddSeconds($report.warmUpSeconds + $report.durationSeconds).AddMinutes($settle)
        Wait-Simulated $windowEndAt $offset
        # The instants of the reads of the window end, so a slow read shows in the record (the CPU read once took 38 min).
        $waitEndedAt = [DateTimeOffset]::UtcNow
        $cpuEnd = Get-CpuMicroseconds
        $windowEnd = [DateTimeOffset]::UtcNow + $offset
        $cpuReadSeconds = [Math]::Round(([DateTimeOffset]::UtcNow - $waitEndedAt).TotalSeconds, 1)
        $endTimes = Get-StartTimes
        $restarted = @($startTimes.Keys | Where-Object { $startTimes[$_] -ne $endTimes[$_] })
        # The lifecycle stops, in both conditions, before anything is counted: it sets expireAt in MongoDB and only then marks
        # the batch in PostgreSQL, so no pair of counts taken while it runs is of one instant. The window and the CPU are over.
        Set-Lifecycle 'false'
        $frozenAt = [DateTimeOffset]::UtcNow
        $after = Get-Storage
        $summariesAfter = Get-OldSummaries
        # The TTL monitor still moves events from "expiring" to deleted, which keeps their sum: read until two readings agree.
        $accounted = $null
        $accountedStable = $false
        $countReads = 0
        while ($countReads -lt 10 -and -not $accountedStable) {
            $countReads++
            $state = Get-MongoState $windowStart.ToString('o')
            $reading = $before.mongo.events + $state.receivedSince - $state.events + $state.expiring
            $accountedStable = $reading -eq $accounted
            $accounted = $reading
            if (-not $accountedStable) { Start-Sleep -Seconds 20 }
        }
        $live = $state.receivedSince
        $expired = $before.mongo.events + $live - $state.events
        $archive = Test-Archive -AllowUnfinished
    }
    finally {
        Remove-Item Env:LIFECYCLE_ENABLED -ErrorAction SilentlyContinue
        $power::SetThreadExecutionState([uint32]'0x80000000') | Out-Null
    }

    $cpu = [ordered]@{}
    $cpuSeconds = 0.0
    foreach ($service in $startTimes.Keys) {
        $cpu[$service] = [Math]::Round(($cpuEnd[$service] - $cpuStart[$service]) / 1e6, 3)
        $cpuSeconds += $cpu[$service]
    }

    $metricsFile = Join-Path $folder "$($resultFile[0].BaseName)-metrics.json"
    $metrics = if (Test-Path $metricsFile) { Get-Content $metricsFile -Raw | ConvertFrom-Json } else { $null }
    # The if inside the @(): as a value it would hand back a lone element, which has no Count.
    $generator = @(if ($metrics) { $metrics.values.cpuCores | Where-Object { $_.labels.container_label_com_docker_compose_service -eq 'loadgen' } })
    $generatorCpu = if ($generator.Count -eq 1) { $generator[0].value } else { $null }
    $deviation = [Math]::Abs($report.measuredEventsPerSecond / $report.eventsPerSecond - 1)
    $validity = @(
        New-Judgement 'eventsSentOfTheTargetRate' 'within 1 %' ([Math]::Round($report.measuredEventsPerSecond, 3)) ($deviation -le 0.01)
        New-Judgement 'generatorCpuCores' '<= 1.6' $generatorCpu (($null -ne $generatorCpu) -and $generatorCpu -le 1.6)
        New-Judgement 'containers' 'none restarted' ($restarted -join ' ') ($restarted.Count -eq 0)
        New-Judgement 'metricsRecorded' 'present' ($null -ne $metrics) ($null -ne $metrics)
    )

    $accepted = $report.byKind.Valid.sent + $report.byKind.Late.sent
    $integrity = @(
        New-Check 'storedLiveEvents' $accepted $live
        New-Check 'unappliedEvents' 0 $state.pending
        # Every event that left or is about to leave the collection is in the archive. The lifecycle is stopped, so this is
        # exact unless it stopped inside a batch: that one's events may or may not be marked, so the count lies between the
        # Marked batches and all of them, and the batch is named in the manifest.
        [ordered]@{
            check = 'expiredOrExpiringEventsArchived'; expected = "$($archive.documents) to $($archive.documents + $archive.unfinishedDocuments)"; actual = $accounted
            passed = ($accounted -ge $archive.documents) -and ($accounted -le $archive.documents + $archive.unfinishedDocuments)
        }
        New-Check 'expiredOrExpiringCountSettled' $true $accountedStable
        New-Check 'archiveProblems' '' ($archive.problems -join '; ')
        New-Check 'repeatedIdsInTheArchive' 0 ($archive.documents - $archive.distinctIds)
        New-Check 'oldSummariesUnchanged' $true (($summariesBefore | ConvertTo-Json -Compress -Depth 4) -ceq ($summariesAfter | ConvertTo-Json -Compress -Depth 4))
        New-Check 'archivedOnlyWithTheLifecycleOn' ($Condition -eq 'on') ($archive.documents -gt 0)
    )
    $valid = @($validity | Where-Object { -not $_.passed }).Count -eq 0
    $intact = @($integrity | Where-Object { -not $_.passed }).Count -eq 0

    # Both conditions of a pair must have sent the same plan.
    $other = Join-Path (Split-Path $folder -Parent) "$Repetition-$(if ($Condition -eq 'on') { 'off' } else { 'on' })"
    $planMatchesPair = $null
    if ($Summative -and (Test-Path (Join-Path $other 'manifest.json'))) {
        $planMatchesPair = (Get-Content (Join-Path $other 'manifest.json') -Raw | ConvertFrom-Json).planSha256 -eq $report.plan.sha256
    }

    Write-Manifest $folder ([ordered]@{
            scenario        = $Scenario
            variant         = $Variant
            kind            = $kind
            condition       = $Condition
            repetition      = $Repetition
            attempt         = $Attempt
            seed            = $seed
            planSha256      = $report.plan.sha256
            planMatchesPair = $planMatchesPair
            commit          = $commit
            dataset         = $dataset
            overrides       = $overrides
            startedAtUtc    = $startedAt.ToString('o')
            finishedAtUtc   = [DateTimeOffset]::UtcNow.ToString('o')
            clockOffset     = $offset.ToString('c')
            windowStart     = $windowStart.ToString('o')
            loadStart       = $loadStartAt.ToString('o')
            windowEnd       = $windowEnd.ToString('o')
            loadExitCode    = $loadExit
            valid           = $valid
            integrityPassed = $intact
            validity        = $validity
            integrity       = $integrity
            # The raw values of the condition; the verdict (storage >= 10 %, CPU >= 5 % lower) takes the three pairs.
            cpuSeconds      = [ordered]@{ total = [Math]::Round($cpuSeconds, 3); liveEvents = $live; byService = $cpu }
            storageBefore   = $before
            storageAfter    = $after
            expiredEvents   = $expired
            archive         = $archive
            windowEndReads  = [ordered]@{
                targetUtc = $windowEndAt.AddSeconds(-$offset.TotalSeconds).ToString('o'); waitEndedUtc = $waitEndedAt.ToString('o')
                secondsToReadTheCpu = $cpuReadSeconds; lifecycleStoppedUtc = $frozenAt.ToString('o'); countReads = $countReads
            }
        })
    foreach ($item in $validity) { Write-Host "$(if ($item.passed) { 'ok  ' } else { 'FAIL' }) $($item.name) = $($item.value) ($($item.limit))" }
    foreach ($item in $integrity) { Write-Host "$(if ($item.passed) { 'ok  ' } else { 'FAIL' }) $($item.check): expected $($item.expected), got $($item.actual)" }
    Write-Host "valid=$valid integrityPassed=$intact. Written $leaf\manifest.json"
    if (-not $valid) { exit 2 }
    if (-not $intact) { exit 1 }
    exit 0
}

if ($drain) {
    $arguments = @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'run-f1-series.ps1'), '-OutputDirectory', $folder)
    foreach ($name in 'Blocks', 'Backlog') { if ($given -contains $name) { $arguments += "-$name", $PSBoundParameters[$name] } }
    & powershell @arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'The series of F1 did not finish.' }
    $file = @(Get-ChildItem $folder -Filter 'series-*.json')
    if ($file.Count -ne 1) { throw 'The series of F1 left no result.' }
    $series = Get-Content $file[0].FullName -Raw | ConvertFrom-Json
    $failed = @($series.runs | Where-Object { -not $_.file }).Count
    # A drain that fails is listed and the series goes on (F5-F1-REP): what it needs is a count for every n.
    $valid = @($series.medianMessagesPerSecond.PSObject.Properties).Count -eq 3
    Write-Manifest $folder ([ordered]@{
            scenario              = $Scenario
            variant               = $Variant
            kind                  = $kind
            repetition            = $Repetition
            attempt               = $Attempt
            commit                = $commit
            dataset               = $dataset
            overrides             = $overrides
            startedAtUtc          = $startedAt.ToString('o')
            finishedAtUtc         = [DateTimeOffset]::UtcNow.ToString('o')
            valid                 = $valid
            failedRuns            = $failed
            series                = $file[0].Name
            efficiencyFromMedians = $series.efficiencyFromMedians
        })
    Write-Host "valid=$valid. Written $leaf\manifest.json"
    if (-not $valid) { exit 2 }
    exit 0
}

if ($ramp) {
    $steps = New-Object System.Collections.Generic.List[object]
    $selected = @(if ($Rates) { $Rates -split ',' | ForEach-Object { [int]$_ } | Sort-Object } else { $rampRates })
    $lastPassed = $null
    $saturatedAt = $null
    $valid = $true
    for ($i = 0; $i -lt $selected.Count; $i++) {
        $rate = $selected[$i]
        # Its own seed per repetition and rate, the same in every variant, whichever rates are run.
        $seed = 20272000 + 100 * $Repetition + [Array]::IndexOf($rampRates, $rate)
        $loadArguments = @('-Rate', $rate) + $loadOverrides
        # The steps send no events out of order (F5-F1-RAMP).
        if ($given -notcontains 'LatePerMille') { $loadArguments += '-LatePerMille', 0 }
        foreach ($try in 1, 2) {
            $name = if ($try -eq 1) { "step-$rate" } else { "step-$rate-r$try" }
            Write-Host "Step $rate/s ($name)."
            $step = Invoke-MeasuredRun (Join-Path $folder $name) $seed $loadArguments
            $steps.Add([ordered]@{ rate = $rate; folder = $name; valid = $step.valid; criteriaMet = $step.criteriaMet; integrityPassed = $step.integrityPassed })
            if ($step.valid) { break }
        }
        if (-not $step.valid) { $valid = $false; break }
        if (-not $step.criteriaMet) { $saturatedAt = $rate; break }
        $lastPassed = $rate
    }
    $intact = @($steps | Where-Object { $_.valid -and $_.criteriaMet -and -not $_.integrityPassed }).Count -eq 0
    Write-Manifest $folder ([ordered]@{
            scenario         = $Scenario
            variant          = $Variant
            kind             = $kind
            repetition       = $Repetition
            attempt          = $Attempt
            commit           = $commit
            dataset          = $dataset
            overrides        = $overrides
            startedAtUtc     = $startedAt.ToString('o')
            finishedAtUtc    = [DateTimeOffset]::UtcNow.ToString('o')
            valid            = $valid
            rates            = $selected
            # Null when the first step already failed, or when the run is not valid.
            saturationPoint  = if ($valid) { $lastPassed } else { $null }
            saturatedAt      = $saturatedAt
            # "Above <the highest rate>": every step passed.
            notReached       = $valid -and ($null -eq $saturatedAt)
            integrityPassed  = $intact
            steps            = $steps.ToArray()
        })
    Write-Host "valid=$valid saturationPoint=$lastPassed saturatedAt=$saturatedAt. Written $leaf\manifest.json"
    if (-not $valid) { exit 2 }
    if (-not $intact) { exit 1 }
    exit 0
}

$seed = 20270000 + 100 * [int]$Scenario.Substring(1) + $Repetition
$run = Invoke-MeasuredRun $folder $seed $loadOverrides
if (-not $run.valid) { exit 2 }
if ((-not $run.integrityPassed) -or ($run.criteriaMet -eq $false)) { exit 1 }
exit 0
