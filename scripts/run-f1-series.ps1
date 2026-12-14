#Requires -Version 5.1
<#
.SYNOPSIS
    A series of F1 drains in interleaved order, each on a freshly restored day1 (guide F5, step 8d; decisions F5-F1-REP
    and F6-RAMP).
.DESCRIPTION
    ALL DATA OF VARIANT H IS DELETED, once per run. The series starts with one warm-up drain, which is not counted, and
    then runs five blocks that hold each number of consumers once: 1-2-4, 4-2-1, 2-4-1, 4-1-2, 2-1-4. Every other run
    counts; a run that fails is listed as failed and the series goes on. The manifest beside the results names the
    result file of every run and gives, from those files, the median throughput of each n, the efficiency
    T_n / (n * T_1) from the medians and the efficiency of each block.
    About three hours and a half. Nothing else should be running on the machine.
.EXAMPLE
    powershell -File scripts/run-f1-series.ps1
#>
[CmdletBinding()]
param(
    # F5-F1-REP2: the size of the backlog of every run, the warm-up included.
    [ValidateRange(3000, 60000)] [int] $Backlog = 60000,
    # For rehearsals: the first n blocks only.
    [ValidateRange(1, 5)] [int] $Blocks = 5,
    # scripts/run-scenario.ps1 gives each series its own folder.
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$compose = Join-Path $root 'deploy\compose.h.yml'
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root 'results\raw\f1' }
New-Item -ItemType Directory -Force $outputDirectory | Out-Null
# F6-RAMP (90a): the order is fixed.
$order = @(@(1, 2, 4, 4, 2, 1, 2, 4, 1, 4, 1, 2, 2, 1, 4)[0..(3 * $Blocks - 1)])

function Invoke-Drain([int] $Consumers, [switch] $WarmUp) {
    $known = @(Get-ChildItem $outputDirectory -Filter 'drain-*.json' | ForEach-Object { $_.Name })
    & docker compose -f $compose stop api workers-1 workers-2 workers-3 workers-4 | Out-Null
    & powershell -NoProfile -File (Join-Path $PSScriptRoot 'restore.ps1') -Dataset day1 -OutputDirectory $outputDirectory | Out-Host
    if ($LASTEXITCODE -ne 0) { return $null }
    $arguments = @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'run-f1.ps1'), '-Consumers', $Consumers, '-Backlog', $Backlog, '-OutputDirectory', $outputDirectory)
    if ($WarmUp) { $arguments += '-WarmUp' }
    & powershell @arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { return $null }
    return Get-ChildItem $outputDirectory -Filter 'drain-*.json' | Where-Object { $known -notcontains $_.Name } | Select-Object -First 1
}

function Get-Median([double[]] $Values) {
    $sorted = @($Values | Sort-Object)
    $middle = [Math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2) { return $sorted[$middle] }
    return ($sorted[$middle - 1] + $sorted[$middle]) / 2
}

$started = [DateTimeOffset]::UtcNow
Write-Host 'Warm-up run (not counted).'
$warmUp = Invoke-Drain -Consumers 1 -WarmUp
if (-not $warmUp) { throw 'The warm-up run failed: no series.' }

$runs = New-Object System.Collections.Generic.List[object]
for ($i = 0; $i -lt $order.Count; $i++) {
    $n = $order[$i]
    Write-Host "Run $($i + 1) of $($order.Count): $n consumer(s)."
    $file = Invoke-Drain -Consumers $n
    $result = if ($file) { Get-Content $file.FullName -Raw | ConvertFrom-Json } else { $null }
    $runs.Add([pscustomobject]@{
            position          = $i + 1
            block             = [int][Math]::Floor($i / 3) + 1
            consumers         = $n
            file              = if ($file) { $file.Name } else { $null }
            messagesPerSecond = if ($result) { $result.messagesPerSecond } else { $null }
        })
}

$good = @($runs | Where-Object { $_.file })
$medians = [ordered]@{}
foreach ($n in 1, 2, 4) {
    $values = @($good | Where-Object { $_.consumers -eq $n } | ForEach-Object { [double]$_.messagesPerSecond })
    if ($values.Count -gt 0) { $medians["$n"] = [Math]::Round((Get-Median $values), 2) }
}
$efficiency = [ordered]@{}
foreach ($n in 2, 4) {
    if ($medians.Contains('1') -and $medians.Contains("$n")) { $efficiency["$n"] = [Math]::Round($medians["$n"] / ($n * $medians['1']), 3) }
}
$perBlock = foreach ($block in 1..$Blocks) {
    $inBlock = @{}
    $good | Where-Object { $_.block -eq $block } | ForEach-Object { $inBlock[[int]$_.consumers] = [double]$_.messagesPerSecond }
    $entry = [ordered]@{ block = $block }
    foreach ($n in 2, 4) {
        if ($inBlock.ContainsKey(1) -and $inBlock.ContainsKey($n)) { $entry["efficiency$n"] = [Math]::Round($inBlock[$n] / ($n * $inBlock[1]), 3) }
    }
    [pscustomobject]$entry
}

$series = [ordered]@{
    scenario              = 'F1-drain-series'
    kind                  = 'formative'
    commit                = (& git -C $root rev-parse HEAD)
    startedAtUtc          = $started.ToString('o')
    endedAtUtc            = [DateTimeOffset]::UtcNow.ToString('o')
    backlog               = $Backlog
    warmUp                = $warmUp.Name
    runs                  = $runs.ToArray()
    medianMessagesPerSecond = $medians
    efficiencyFromMedians = $efficiency
    efficiencyPerBlock    = @($perBlock)
}
$output = Join-Path $outputDirectory "series-$([DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssZ')).json"
[IO.File]::WriteAllText($output, ($series | ConvertTo-Json -Depth 4), (New-Object Text.UTF8Encoding($false)))
Write-Host "Written $output"
