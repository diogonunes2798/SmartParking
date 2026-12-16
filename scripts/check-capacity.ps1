#Requires -Version 5.1
<#
.SYNOPSIS
    Whether the machine holds variant H, the API, the load generator and the observability within the Docker
    VM, without swapping (guide F5, step 11; F5-STEP11; F6-RAMP).
.DESCRIPTION
    ALL DATA OF VARIANT H IS DELETED. Runs the heaviest loads, one after the other, E3 (scripts/
    run-scenario.ps1) and two steps of the ramp of F1, 340/s and the highest one, and samples every 5 s meanwhile: the VM's memory and swap
    counters, the memory of every container and the paging of Windows. A load passes if, in its measured phase,
    no page goes in or out of the VM's swap, no container stops, restarts or runs out of memory, the generator
    is throttled in at most 1 % of its periods and sends the target rate within 1 %.

    Writes to results/raw/capacity/<time>/: samples.json, summary.json and, in ramp-<rate>/, the result of each ramp
    step; the result of E3 goes to its own folder under results/raw/formative/. A folder without summary.json
    is a check that did not finish. The observability stack must be able to start (deploy/.env).

    Exit code: 0 if every load passes, 1 otherwise.
.EXAMPLE
    powershell -File scripts/check-capacity.ps1
#>
[CmdletBinding()]
param(
    [ValidateRange(1, 5000)] [int[]] $RampRates = @(340, 595),
    [int] $RampSeed = 20261305
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$compose = Join-Path $root 'deploy\compose.h.yml'
# Stays up while the variant is reset, and /proc/meminfo and /proc/vmstat are the whole VM's in any container.
$probe = 'parking-obs-cadvisor-1'

if (& git -C $root status --porcelain -- . ':(exclude)results') { throw 'There is uncommitted code: commit it first.' }

$leaf = "results\raw\capacity\$([DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssZ'))"
$folder = Join-Path $root $leaf
if (Test-Path $folder) { throw "$leaf exists: results are never overwritten." }
New-Item -ItemType Directory -Force $folder | Out-Null

$samples = New-Object System.Collections.Generic.List[object]

function ConvertTo-MiB([string] $Text) {
    if ($Text -notmatch '^([0-9.]+)\s*([KMG]?i?B)$') { return $null }
    $number = [double]::Parse($Matches[1], [Globalization.CultureInfo]::InvariantCulture)
    $factor = switch ($Matches[2]) { 'B' { 1 / 1MB } 'KiB' { 1 / 1KB } 'MiB' { 1 } 'GiB' { 1KB } default { return $null } }
    return [Math]::Round($number * $factor, 1)
}

# A sample that cannot be taken whole is left out: the count of samples is checked per load.
function Add-Sample {
    try {
        $lines = & docker exec $probe cat /proc/meminfo /proc/vmstat
        if ($LASTEXITCODE -ne 0) { return }
        $vm = @{}
        foreach ($line in $lines) {
            if ($line -match '^(MemTotal|MemAvailable|SwapTotal|SwapFree):\s+(\d+) kB$') { $vm[$Matches[1]] = [long]$Matches[2] }
            elseif ($line -match '^(pswpin|pswpout|oom_kill) (\d+)$') { $vm[$Matches[1]] = [long]$Matches[2] }
        }
        # The VM's clock, as the measured window of a load.
        $at = [long](& docker exec $probe date +%s)
        $containers = [ordered]@{}
        foreach ($row in @(& docker stats --no-stream --format '{{.Name}}|{{.MemUsage}}')) {
            $name, $usage = $row -split '\|', 2
            $mib = ConvertTo-MiB (($usage -split '/')[0].Trim())
            if ($null -ne $mib) { $containers[$name] = $mib }
        }
        $windows = Get-CimInstance Win32_PerfFormattedData_PerfOS_Memory
        $samples.Add([ordered]@{
                atUnixSeconds            = $at
                vmMemTotalKiB            = $vm['MemTotal']
                vmMemAvailableKiB        = $vm['MemAvailable']
                vmSwapUsedKiB            = $vm['SwapTotal'] - $vm['SwapFree']
                vmSwapInPages            = $vm['pswpin']
                vmSwapOutPages           = $vm['pswpout']
                vmOomKills               = $vm['oom_kill']
                containersMiB            = $containers
                windowsAvailableMiB      = [long]$windows.AvailableMBytes
                windowsPagesInputPerSec  = [long]$windows.PagesInputPersec
            })
    }
    catch { Write-Warning "Sample left out: $($_.Exception.Message)" }
}

# Written after each load, so that a failure later on loses no measurement.
function Save-Samples {
    [IO.File]::WriteAllText((Join-Path $folder 'samples.json'), (ConvertTo-Json -InputObject $samples.ToArray() -Depth 4 -Compress) + "`n", (New-Object Text.UTF8Encoding($false)))
}

function Invoke-Sampled([string[]] $Arguments) {
    $process = Start-Process powershell -ArgumentList $Arguments -NoNewWindow -PassThru
    # Reading the handle keeps the exit code available after the process ends (Windows PowerShell 5.1).
    $null = $process.Handle
    while (-not $process.HasExited) {
        Add-Sample
        Start-Sleep -Seconds 5
    }
    $process.WaitForExit()
    Save-Samples
    return $process.ExitCode
}

# The containers of both projects, as they are after a load: each was created by that load's restore.
function Get-Troubled {
    $ids = @(& docker ps --all --quiet --filter 'label=com.docker.compose.project=parking-h') +
    @(& docker ps --all --quiet --filter 'label=com.docker.compose.project=parking-obs')
    $rows = & docker inspect @ids --format '{{.Name}}|{{.State.Status}}|{{.State.ExitCode}}|{{.State.OOMKilled}}|{{.RestartCount}}'
    return @($rows | Where-Object {
            $name, $status, $exit, $oom, $restarts = $_ -split '\|'
            $oom -eq 'true' -or $restarts -ne '0' -or ($status -ne 'running' -and $exit -ne '0')
        })
}

function New-Check([string] $Name, [string] $Limit, $Value, [bool] $Passed) {
    return [ordered]@{ name = $Name; limit = $Limit; value = $Value; passed = $Passed }
}

# The verdict of one load, over the samples inside its measured window (the one of its metrics file).
function Measure-Load([string] $Name, [string] $Directory, [string] $Prefix, [int] $LoadExit, [object[]] $Troubled) {
    $result = @(Get-ChildItem $Directory -Filter '*.json' | Where-Object { $_.Name -match "^$Prefix-\d{8}T\d{6}Z\.json$" })
    if ($result.Count -ne 1) { throw "$Name left no result (exit code $LoadExit)." }
    $report = Get-Content $result[0].FullName -Raw | ConvertFrom-Json
    $metrics = Get-Content (Join-Path $Directory "$($result[0].BaseName)-metrics.json") -Raw | ConvertFrom-Json
    $from = [DateTimeOffset]::Parse($metrics.startedAtUtc, [Globalization.CultureInfo]::InvariantCulture).ToUnixTimeSeconds()
    $to = [DateTimeOffset]::Parse($metrics.endedAtUtc, [Globalization.CultureInfo]::InvariantCulture).ToUnixTimeSeconds()
    $inside = @($samples | Where-Object { $_.atUnixSeconds -ge $from -and $_.atUnixSeconds -le $to })
    # At least one sample every 15 s of the window, or there is nothing to prove.
    $needed = [Math]::Floor(($to - $from) / 15)
    $enough = $inside.Count -ge $needed -and $inside.Count -ge 2
    $first = if ($enough) { $inside[0] }
    $last = if ($enough) { $inside[$inside.Count - 1] }
    $swapIn = if ($enough) { $last.vmSwapInPages - $first.vmSwapInPages }
    $swapOut = if ($enough) { $last.vmSwapOutPages - $first.vmSwapOutPages }
    $oomKills = if ($enough) { $last.vmOomKills - $first.vmOomKills }
    $throttled = @($metrics.values.cpuThrottledShare | Where-Object { $_.labels.container_label_com_docker_compose_service -eq 'loadgen' })
    $throttledShare = if ($throttled.Count -eq 1) { $throttled[0].value }
    $rate = $report.measuredEventsPerSecond / $report.eventsPerSecond
    $checks = @(
        New-Check 'samplesInTheMeasuredWindow' ">= $needed" $inside.Count $enough
        New-Check 'vmPagesSwappedIn' '0' $swapIn ($enough -and $swapIn -eq 0)
        New-Check 'vmPagesSwappedOut' '0' $swapOut ($enough -and $swapOut -eq 0)
        New-Check 'vmOomKills' '0' $oomKills ($enough -and $oomKills -eq 0)
        New-Check 'containersStoppedRestartedOrOutOfMemory' 'none' ($Troubled -join ', ') ($Troubled.Count -eq 0)
        New-Check 'generatorThrottledShare' '<= 0.01' $throttledShare (($null -ne $throttledShare) -and $throttledShare -le 0.01)
        New-Check 'eventsSentOfTheTargetRate' 'within 1 %' ([Math]::Round($report.measuredEventsPerSecond, 3)) ([Math]::Abs($rate - 1) -le 0.01)
    )
    $observed = $null
    if ($enough) {
        $sums = @($inside | ForEach-Object { ($_.containersMiB.Values | Measure-Object -Sum).Sum })
        $observability = @($inside | ForEach-Object { ($_.containersMiB.GetEnumerator() | Where-Object { $_.Key -like 'parking-obs-*' } | Measure-Object -Property Value -Sum).Sum })
        $observed = [ordered]@{
            vmMemTotalMiB                = [Math]::Round($first.vmMemTotalKiB / 1KB)
            vmLowestMemAvailableMiB      = [Math]::Round(($inside | ForEach-Object { $_.vmMemAvailableKiB } | Measure-Object -Minimum).Minimum / 1KB)
            vmSwapUsedMiB                = [Math]::Round($last.vmSwapUsedKiB / 1KB, 1)
            containersPeakSumMiB         = [Math]::Round(($sums | Measure-Object -Maximum).Maximum)
            observabilityPeakSumMiB      = [Math]::Round(($observability | Measure-Object -Maximum).Maximum)
            windowsLowestAvailableMiB    = ($inside | ForEach-Object { $_.windowsAvailableMiB } | Measure-Object -Minimum).Minimum
            windowsHighestPagesInputPerSec = ($inside | ForEach-Object { $_.windowsPagesInputPerSec } | Measure-Object -Maximum).Maximum
        }
    }
    return [ordered]@{
        load     = $Name
        result   = $result[0].FullName.Substring($root.Length + 1).Replace('\', '/')
        loadExit = $LoadExit
        passed   = @($checks | Where-Object { -not $_.passed }).Count -eq 0
        checks   = $checks
        observed = $observed
    }
}

$startedAt = [DateTimeOffset]::UtcNow
& docker compose -f (Join-Path $root 'deploy\compose.observability.yml') up --detach --wait | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Starting the observability failed.' }

$loads = New-Object System.Collections.Generic.List[object]

# E3, which restores day1 itself.
$formative = Join-Path $root 'results\raw\formative\E3\H'
$known = @(Get-ChildItem $formative -Directory -ErrorAction SilentlyContinue | ForEach-Object { $_.Name })
$exit = Invoke-Sampled @('-NoProfile', '-File', "`"$(Join-Path $PSScriptRoot 'run-scenario.ps1')`"", '-Scenario', 'E3')
$run = @(Get-ChildItem $formative -Directory | Where-Object { $known -notcontains $_.Name })
if ($run.Count -ne 1) { throw "E3 left no folder (exit code $exit)." }
$loads.Add((Measure-Load 'E3' $run[0].FullName 'E3' $exit @(Get-Troubled)))

# The ramp steps, each from the same dataset. The restore refuses while the application runs.
for ($i = 0; $i -lt $RampRates.Count; $i++) {
    $rate = $RampRates[$i]
    $directory = Join-Path $folder "ramp-$rate"
    New-Item -ItemType Directory -Force $directory | Out-Null
    & docker compose -f $compose stop api workers-1 workers-2 workers-3 workers-4 | Out-Null
    & powershell -NoProfile -File (Join-Path $PSScriptRoot 'restore.ps1') -Dataset day1 -OutputDirectory $directory | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Restoring day1 failed.' }
    $exit = Invoke-Sampled @('-NoProfile', '-File', "`"$(Join-Path $PSScriptRoot 'run-load.ps1')`"", '-Scenario', 'F1-RAMP', '-Rate', $rate,
        '-Seed', ($RampSeed + $i), '-LatePerMille', 0, '-OutputDirectory', "`"$directory`"")
    $loads.Add((Measure-Load "F1-RAMP $rate/s" $directory 'F1-RAMP' $exit @(Get-Troubled)))
}

$passed = @($loads | Where-Object { -not $_.passed }).Count -eq 0
$summary = [ordered]@{
    commit        = [string](& git -C $root rev-parse HEAD)
    startedAtUtc  = $startedAt.ToString('o')
    finishedAtUtc = [DateTimeOffset]::UtcNow.ToString('o')
    passed        = $passed
    loads         = $loads.ToArray()
}
$utf8 = New-Object Text.UTF8Encoding($false)
[IO.File]::WriteAllText((Join-Path $folder 'summary.json'), ($summary | ConvertTo-Json -Depth 6) + "`n", $utf8)

foreach ($load in $loads) {
    Write-Host "$($load.load): passed=$($load.passed)"
    foreach ($item in $load.checks) { Write-Host "  $(if ($item.passed) { 'ok  ' } else { 'FAIL' }) $($item.name) = $($item.value) ($($item.limit))" }
}
Write-Host "passed=$passed. Written $leaf\summary.json"
if (-not $passed) { exit 1 }
exit 0
