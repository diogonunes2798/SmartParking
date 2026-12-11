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
. (Join-Path $PSScriptRoot 'send-common.ps1')

Invoke-SendRun -Root $root -ComposeFile (Join-Path $root 'deploy\compose.h.yml') -Scenario 'I1' -Variant 'H' `
    -OutputDirectory (Join-Path $root 'results\raw\i1') -DurationSeconds $DurationSeconds -ChangeAfterSeconds $ChangeAfterSeconds -Rate $Rate
