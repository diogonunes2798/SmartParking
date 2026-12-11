#Requires -Version 5.1
<#
.SYNOPSIS
    The arrival-rate ramp of F1 on variant H (F5-F1-RAMP): one load run per step, from a restored dataset.
.DESCRIPTION
    Restores the dataset once (which DELETES the data of variant H) and then runs scripts/run-load.ps1 with
    the F1-RAMP scenario at each rate, in rising order, each step with its own seed. It stops at the first
    step with more than 1 % of requests without an answer. The steps send no events out of order: too few
    slots report twice in so short a run. Each step leaves its own result in
    results/raw/load/; this script writes no file of its own and prints a line per step.
.EXAMPLE
    powershell -File scripts/run-ramp.ps1
#>
[CmdletBinding()]
param(
    [string] $Dataset = 'day1',
    [ValidateRange(1, 5000)] [int[]] $Rates = @(17, 85, 170, 255, 340)
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$results = Join-Path $root 'results\raw\load'

# The restore refuses while the application runs.
& docker compose -f (Join-Path $root 'deploy\compose.h.yml') stop api workers-1 workers-2 workers-3 workers-4 | Out-Null
& powershell -NoProfile -File (Join-Path $PSScriptRoot 'restore.ps1') -Dataset $Dataset | Out-Host
if ($LASTEXITCODE -ne 0) { throw "Restoring $Dataset failed." }

for ($i = 0; $i -lt $Rates.Count; $i++) {
    $rate = $Rates[$i]
    $known = @(Get-ChildItem $results -Filter 'F1-RAMP-*.json' -ErrorAction SilentlyContinue | ForEach-Object { $_.Name })
    & powershell -NoProfile -File (Join-Path $PSScriptRoot 'run-load.ps1') -Scenario F1-RAMP -Rate $rate -Seed (20261301 + $i) -LatePerMille 0 | Out-Host

    # run-load exits 1 when any answer is not the expected one; the result file says how many had none.
    # The result is <scenario>-<instant>Z.json; the files beside it (-queue, -profile) sort before it.
    $file = Get-ChildItem $results -Filter 'F1-RAMP-*.json' |
        Where-Object { $known -notcontains $_.Name -and $_.Name -match '^F1-RAMP-\d{8}T\d{6}Z\.json$' } | Select-Object -First 1
    if (-not $file) { throw "The step at $rate/s left no result." }
    $result = Get-Content $file.FullName -Raw | ConvertFrom-Json
    $sent = 0
    foreach ($kind in $result.byKind.PSObject.Properties) { $sent += $kind.Value.sent }
    $p95 = ($result.nbomber | ForEach-Object { "$($_.scenario)=$($_.p95Ms) ms" }) -join ', '
    # Lost: still in flight at the end, or timed out or cut before that.
    $lost = $result.unanswered + $result.noAnswer
    Write-Host "Step $rate/s: sent $sent, without answer $lost, not as expected $($result.notAsExpected), P95 $p95"
    if ($lost -gt 0.01 * $sent) {
        Write-Host "Stopped: more than 1 % of the requests at $rate/s had no answer."
        break
    }
}
