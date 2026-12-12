#Requires -Version 5.1
<#
.SYNOPSIS
    One complete run of E1, E2 or E3 on a variant, H by default (guide F5, step 10; F5-STEP10 and F5-MED; F6, step 8: V-PG and V-MG).
.DESCRIPTION
    ALL DATA OF THE VARIANT IS DELETED. In order:
    1. refuses with uncommitted code, with images built from other code, or if the run's folder exists;
    2. brings the observability up, stops the application and restores the dataset day1;
    3. runs the scenario with its 5 min warm-up (scripts/run-load.ps1), which also records the queue, the
       PostgreSQL and MongoDB profile and the metrics of the measured phase;
    4. checks the integrity of the data (scripts/integrity.ps1);
    5. writes manifest.json last: versions, seed, commit, whether the run is valid, which criteria of the
       scenario it met, and the sha256 of every file of the folder.

    A rehearsal goes to results/raw/formative/<scenario>/H/<time>/. -Summative writes to
    results/raw/<scenario>/H/<repetition>/ and needs the tag eval-v1 with no change since in the code or
    the deployment. A run that is not valid is kept and repeated with -Attempt 2, in <repetition>-r2.
    A folder without manifest.json is a run that did not finish.

    E1 is the reference record (F5-E1-INFO): criteriaMet is null and its values carry no verdict.

    V-PG and V-MG have no stream, outbox or projector (decision Q1): the criteria about the queue and about
    the share of events visible within 1 s are recorded as not applicable, with the reason (decisions 61a and
    62a); the integrity check compares the state with the events in the one store (scripts/integrity.ps1).

    Exit code: 0 if the run is valid and meets its criteria, 2 if it is not valid, 1 otherwise.
.EXAMPLE
    # Short rehearsal of E2.
    powershell -File scripts/run-scenario.ps1 -Scenario E2 -DurationSeconds 120 -WarmUpSeconds 30 -LatePerMille 0
.EXAMPLE
    powershell -File scripts/run-scenario.ps1 -Scenario E2 -Repetition 1 -Summative
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [ValidateSet('E1', 'E2', 'E3')] [string] $Scenario,
    [ValidateSet('H', 'VPG', 'VMG')] [string] $Variant = 'H',
    [ValidateRange(1, 99)] [int] $Repetition = 1,
    [switch] $Summative,
    [ValidateRange(1, 9)] [int] $Attempt = 1,
    # For rehearsals only.
    [ValidateRange(1, 86400)] [int] $DurationSeconds,
    [ValidateRange(1, 86400)] [int] $WarmUpSeconds,
    [ValidateRange(0, 1000)] [int] $LatePerMille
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

$dataset = 'day1'
$kind = if ($Summative) { 'summative' } else { 'formative' }
$seed = 20270000 + 100 * [int]$Scenario.Substring(1) + $Repetition
# The most events that may still be unapplied when the load ends (spec section 12).
$lagLimit = if ($Scenario -eq 'E3') { 170 } else { 17 }
$overrides = @('DurationSeconds', 'WarmUpSeconds', 'LatePerMille' | Where-Object { $PSBoundParameters.ContainsKey($_) })

# 1. Nothing is touched before these pass.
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
    $number = if ($Attempt -eq 1) { "$Repetition" } else { "$Repetition-r$Attempt" }
    "results\raw\$Scenario\$Variant\$number"
}
else { "results\raw\formative\$Scenario\$Variant\$([DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssZ'))" }
$folder = Join-Path $root $leaf
if (Test-Path $folder) { throw "$leaf exists: results are never overwritten." }
if ($Summative -and $Attempt -gt 1) {
    $before = if ($Attempt -eq 2) { "$Repetition" } else { "$Repetition-r$($Attempt - 1)" }
    $previous = Join-Path $root "results\raw\$Scenario\$Variant\$before"
    if (-not (Test-Path $previous)) { throw "There is no attempt before this one: $previous" }
    $manifest = Join-Path $previous 'manifest.json'
    if ((Test-Path $manifest) -and (Get-Content $manifest -Raw | ConvertFrom-Json).valid) { throw "The attempt in $previous is valid: it is not repeated." }
}

# 2. The stack.
$startedAt = [DateTimeOffset]::UtcNow
New-Item -ItemType Directory -Force $folder | Out-Null
& powershell -NoProfile -File (Join-Path $PSScriptRoot 'ensure-network.ps1')
if ($LASTEXITCODE -ne 0) { throw 'Creating the telemetry network failed.' }
Invoke-Docker @('compose', '-f', $observability, 'up', '--detach', '--wait') | Out-Null
if (-not (Test-Prometheus)) { throw 'Prometheus is not ready.' }
Invoke-Compose (@('stop') + @(Get-Applications)) | Out-Null
& powershell -NoProfile -File (Join-Path $PSScriptRoot 'restore.ps1') -Dataset $dataset -Variant $Variant -OutputDirectory $folder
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
$arguments = @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'run-load.ps1'), '-Scenario', $Scenario, '-Variant', $Variant, '-Seed', $seed, '-Kind', $kind, '-OutputDirectory', $folder)
foreach ($name in $overrides) { $arguments += "-$name", $PSBoundParameters[$name] }
& powershell @arguments
$loadExit = $LASTEXITCODE

$resultFile = @(Get-ChildItem $folder -Filter '*.json' | Where-Object { $_.Name -match "^$Scenario-\d{8}T\d{6}Z\.json$" })
if ($resultFile.Count -ne 1) { throw "The load left no result (exit code $loadExit)." }
$report = Get-Content $resultFile[0].FullName -Raw | ConvertFrom-Json
$base = Join-Path $folder $resultFile[0].BaseName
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

function New-Judgement([string] $Name, [string] $Limit, $Value, [bool] $Passed) {
    return [ordered]@{ name = $Name; limit = $Limit; value = $Value; passed = $Passed }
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
}
# A criterion that the variant has no means to measure is kept in the record, with the reason, and neither passes nor fails.
function New-NotApplicableJudgement([string] $Name, [string] $Limit, [string] $Reason) {
    return [ordered]@{ name = $Name; limit = $Limit; value = $null; passed = $true; applicable = $false; reason = $Reason }
}
$monolithic = $Variant -ne 'H'
$noQueue = 'V-PG and V-MG have no stream, outbox or projector (decision Q1): the state is committed with the event, before the 202 (decision 62a).'
if ($monolithic) {
    $criteria.Add((New-NotApplicableJudgement 'lowestShareVisibleWithin1s' '>= 0.95' 'The state is committed with the event, before the 202, so there is no window to measure (decision 61a); the integrity check compares the state with the events.'))
}
else {
    $lowest = if ($visible.Count -gt 0) { ($visible | Measure-Object -Property value -Minimum).Minimum } else { $null }
    $criteria.Add((New-Judgement 'lowestShareVisibleWithin1s' '>= 0.95' $lowest (($null -ne $lowest) -and $lowest -ge 0.95)))
}
$lost = $report.unanswered + $report.notAsExpected
$criteria.Add((New-Judgement 'unansweredOrNotAsExpected' '0' $lost ($lost -eq 0)))
if ($monolithic) {
    $criteria.Add((New-NotApplicableJudgement 'unappliedAtLoadEnd' "<= $lagLimit" $noQueue))
    $criteria.Add((New-NotApplicableJudgement 'secondsToEmptyQueue' '< 60' $noQueue))
}
else {
    $criteria.Add((New-Judgement 'unappliedAtLoadEnd' "<= $lagLimit" $queue.pending.atLoadEnd (($null -ne $queue.pending.atLoadEnd) -and $queue.pending.atLoadEnd -le $lagLimit)))
    $criteria.Add((New-Judgement 'secondsToEmptyQueue' '< 60' $queue.pending.secondsToEmpty (($null -ne $queue.pending.secondsToEmpty) -and $queue.pending.secondsToEmpty -lt 60)))
}

$valid = @($validity | Where-Object { -not $_.passed }).Count -eq 0
$criteriaMet = @($criteria | Where-Object { -not $_.passed }).Count -eq 0
# E1 is the reference record (F5-E1-INFO): its values are kept, neither passed nor failed.
if ($Scenario -eq 'E1') {
    $recorded = @($criteria | ForEach-Object {
        if ($_.Contains('applicable')) { [ordered]@{ name = $_.name; value = $null; applicable = $false; reason = $_.reason } }
        else { [ordered]@{ name = $_.name; value = $_.value } }
    })
    $criteria = New-Object System.Collections.Generic.List[object]
    foreach ($item in $recorded) { $criteria.Add($item) }
    $criteriaMet = $null
}
$intact = @($integrity | Where-Object { -not $_.passed }).Count -eq 0

$hashes = [ordered]@{}
foreach ($file in Get-ChildItem $folder -Recurse -File | Sort-Object FullName) {
    $hashes[$file.FullName.Substring($folder.Length + 1).Replace('\', '/')] = (Get-FileHash $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
}
$composeFiles = [ordered]@{}
foreach ($file in $compose, $observability) { $composeFiles[(Split-Path $file -Leaf)] = (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant() }
$docker = (& docker info --format '{{json .}}' | Out-String) | ConvertFrom-Json

$manifest = [ordered]@{
    scenario        = $Scenario
    variant         = $Variant
    kind            = $kind
    repetition      = $Repetition
    attempt         = $Attempt
    seed            = $seed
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
    integrity       = $integrity
    versions        = [ordered]@{
        dockerServer = $docker.ServerVersion
        dockerCpus   = $docker.NCPU
        dockerMemory = $docker.MemTotal
        dotnetSdk    = [string](& dotnet --version)
        hostSystem   = [System.Environment]::OSVersion.VersionString
    }
    images          = $images
    composeFiles    = $composeFiles
    files           = $hashes
}
$stream = New-Object IO.FileStream((Join-Path $folder 'manifest.json'), [IO.FileMode]::CreateNew)
try {
    $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes(($manifest | ConvertTo-Json -Depth 6) + "`n")
    $stream.Write($bytes, 0, $bytes.Length)
}
finally { $stream.Dispose() }

foreach ($item in @($validity) + $criteria.ToArray()) {
    if ($item.Contains('applicable')) { Write-Host "n/a  $($item.name): $($item.reason)" }
    elseif ($item.Contains('passed')) { Write-Host "$(if ($item.passed) { 'ok  ' } else { 'FAIL' }) $($item.name) = $($item.value) ($($item.limit))" }
    else { Write-Host "info $($item.name) = $($item.value)" }
}
foreach ($item in $integrity) {
    if ($item.Contains('applicable')) { Write-Host "n/a  $($item.check): $($item.reason)"; continue }
    Write-Host "$(if ($item.passed) { 'ok  ' } else { 'FAIL' }) $($item.check): expected $($item.expected), got $($item.actual)" }
Write-Host "valid=$valid criteriaMet=$criteriaMet integrityPassed=$intact. Written $leaf\manifest.json"
if (-not $valid) { exit 2 }
if ((-not $intact) -or ($criteriaMet -eq $false)) { exit 1 }
exit 0
