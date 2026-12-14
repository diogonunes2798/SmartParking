#Requires -Version 5.1
<#
.SYNOPSIS
  The metrics of each variant with no load (F6, step 9): the floor of CPU throttling under rule 58a.
.DESCRIPTION
  For each variant: stops the stacks of the three, restores the dataset (which starts the stack), waits
  for it to settle and records the Prometheus metrics of a window in which nothing is sent. Only the
  healthchecks and the applications' own periodic work run. DELETES the data of each variant measured.
  Writes results/raw/idle/<time>/: <variant>-metrics.json, the record of each restore and manifest.json.
  Needs the images (scripts/build-images.ps1) and the observability stack
  (docker compose -f deploy/compose.observability.yml up -d --wait).
.EXAMPLE
  powershell -File scripts/measure-idle.ps1
#>
[CmdletBinding()]
param(
    [ValidateSet('H', 'VPG', 'VMG')] [string[]] $Variant = @('H', 'VPG', 'VMG'),
    [string] $Dataset = 'day1',
    [ValidateRange(0, 3600)] [int] $SettleSeconds = 60,
    [ValidateRange(30, 3600)] [int] $DurationSeconds = 300
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path

. (Join-Path $PSScriptRoot 'metrics.ps1')

if (-not (Test-Prometheus)) { throw 'Prometheus is not up (deploy/compose.observability.yml).' }

function Stop-Variants {
    foreach ($name in 'h', 'vpg', 'vmg') {
        # docker writes its progress to stderr, which Windows PowerShell would turn into an error.
        $previous = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        & docker compose -f (Join-Path $root "deploy\compose.$name.yml") down 2>&1 | Out-Null
        $code = $LASTEXITCODE
        $ErrorActionPreference = $previous
        if ($code -ne 0) { throw "docker compose down failed for compose.$name.yml." }
    }
}

$startedAt = [DateTimeOffset]::UtcNow
$directory = Join-Path $root "results\raw\idle\$($startedAt.ToString('yyyyMMddTHHmmssZ'))"
if (Test-Path $directory) { throw "$directory already exists." }
New-Item -ItemType Directory -Force $directory | Out-Null

$manifest = [ordered]@{
    startedAtUtc       = $startedAt.ToString('O')
    commit             = (& git -C $root rev-parse HEAD)
    uncommittedChanges = [bool](& git -C $root status --porcelain -- . ':(exclude)results')
    dataset            = $Dataset
    settleSeconds      = $SettleSeconds
    durationSeconds    = $DurationSeconds
    variants           = @($Variant)
}

foreach ($name in $Variant) {
    Stop-Variants
    & powershell -NoProfile -File (Join-Path $PSScriptRoot 'restore.ps1') -Dataset $Dataset -Variant $name -OutputDirectory $directory
    if ($LASTEXITCODE -ne 0) { throw "Restoring $Dataset in $name failed." }

    Write-Host "$name`: settling for $SettleSeconds s, then measuring $DurationSeconds s with no load."
    Start-Sleep -Seconds $SettleSeconds
    $startMs = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    Start-Sleep -Seconds $DurationSeconds
    $endMs = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    Save-Metrics (Join-Path $directory "$name-metrics.json") "idle-$name" $startMs $endMs
}

Stop-Variants
$manifest['endedAtUtc'] = [DateTimeOffset]::UtcNow.ToString('O')
[IO.File]::WriteAllText((Join-Path $directory 'manifest.json'), ($manifest | ConvertTo-Json -Depth 4), (New-Object Text.UTF8Encoding($false)))
Write-Host "Written $directory"
