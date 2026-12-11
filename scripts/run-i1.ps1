#Requires -Version 5.1
<#
.SYNOPSIS
    I1 in the compose: a new sensor type introduced at the nominal rate, with a 100 ms probe (F4-I1).
.DESCRIPTION
    Requires the variant H stack up. Runs the simulator's "send" command against it and writes a new
    file in results/raw/i1/. Values measured here are formative: the final run belongs to F7. The
    load and the probe run on the same host as the system, which affects what they measure.
.EXAMPLE
    powershell -File scripts/run-i1.ps1
#>
[CmdletBinding()]
param(
    [ValidateRange(20, 3600)] [int] $DurationSeconds = 180,
    [ValidateRange(5, 3500)] [int] $ChangeAfterSeconds = 60,
    [double] $Rate = 17
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$envFile = Join-Path $root 'deploy\.env'
$ca = Join-Path $root 'deploy\certs\ca.crt'

$line = Get-Content $envFile | Where-Object { $_ -match '^JWT_SIGNING_KEY=' } | Select-Object -First 1
if (-not $line) { throw "JWT_SIGNING_KEY is not set in $envFile" }

# The offset the API runs with, from the container itself: a restored stack has a simulated clock (F5-H).
$container = (& docker compose -f (Join-Path $root 'deploy\compose.h.yml') ps --quiet api | Select-Object -First 1)
if (-not $container) { throw 'The API is not running.' }
$offset = (& docker inspect $container --format '{{range .Config.Env}}{{println .}}{{end}}' | Where-Object { $_ -like 'Clock__Offset=*' } | Select-Object -First 1)
if (-not $offset) { throw 'The API has no Clock__Offset.' }
$offset = $offset.Substring('Clock__Offset='.Length)

$directory = Join-Path $root 'results\raw\i1'
New-Item -ItemType Directory -Force $directory | Out-Null
$output = Join-Path $directory "$([DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')).json"
$commit = (& git -C $root rev-parse HEAD)
# About the code under test: results of earlier runs, not yet committed, are not changes to it.
$changes = [bool](& git -C $root status --porcelain -- . ':(exclude)results')

& dotnet build (Join-Path $root 'tools\Parking.Simulator') -c Release --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'The simulator did not build.' }

$arguments = @(
    'run', '--project', (Join-Path $root 'tools\Parking.Simulator'), '-c', 'Release', '--no-build', '--',
    'send', '--base-url', 'https://localhost:8443', '--ca', $ca, '--rate', $Rate.ToString([Globalization.CultureInfo]::InvariantCulture),
    '--duration-seconds', $DurationSeconds, '--change-after-seconds', $ChangeAfterSeconds, '--out', $output, '--commit', $commit, '--clock-offset', $offset)
if ($changes) { $arguments += '--uncommitted' }

# Through the environment, never the command line; removed when the run ends.
$env:PARKING_JWT_SIGNING_KEY = $line.Substring('JWT_SIGNING_KEY='.Length)
try { & dotnet @arguments; $code = $LASTEXITCODE }
finally { Remove-Item Env:PARKING_JWT_SIGNING_KEY }

if ($code -ne 0) { throw "The run failed or measured failures (exit code $code); see $output" }
Write-Host "Written $output"
