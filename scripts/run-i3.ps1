#Requires -Version 5.1
<#
.SYNOPSIS
    I3 in the compose: the change of I1 (a new sensor type at the nominal rate) in V-PG or V-MG (F6-I3).
.DESCRIPTION
    Requires the stack of the variant up and the others down (the ports are the same), on a database in which the
    sender may register its own park (it needs no dataset). Writes a new file in results/raw/i3/<variant>/ with the
    duration of the change, the seconds of unavailability, and the P95 latency of the old type's events before and
    after the change (F6-I3). Values measured here are formative: the final run belongs to F7. The load and the
    probe run on the same host as the system, which affects what they measure.
.EXAMPLE
    docker compose -f deploy/compose.vmg.yml up -d --wait
    powershell -File scripts/run-i3.ps1 -Variant VMG
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [ValidateSet('VPG', 'VMG')] [string] $Variant,
    [ValidateRange(20, 3600)] [int] $DurationSeconds = 180,
    [ValidateRange(5, 3500)] [int] $ChangeAfterSeconds = 60,
    [double] $Rate = 17
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
. (Join-Path $PSScriptRoot 'send-common.ps1')

$compose = if ($Variant -eq 'VPG') { 'compose.vpg.yml' } else { 'compose.vmg.yml' }
Invoke-SendRun -Root $root -ComposeFile (Join-Path $root "deploy\$compose") -Scenario 'I3' -Variant $Variant `
    -OutputDirectory (Join-Path $root "results\raw\i3\$($Variant.ToLowerInvariant())") -DurationSeconds $DurationSeconds -ChangeAfterSeconds $ChangeAfterSeconds -Rate $Rate
