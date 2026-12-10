#Requires -Version 5.1
<#
.SYNOPSIS
    Creates the network the application shares with Prometheus, if it does not exist (F5-OBS-NET).
.DESCRIPTION
    The compose files declare it as external, so that bringing a variant down, as every restore does,
    does not take it from Prometheus, and neither stack needs the other to be up. It is internal: no
    route out of Docker. reset.ps1 and restore.ps1 call this; run it before bringing up
    deploy/compose.observability.yml on a machine where neither has run.
.EXAMPLE
    powershell -File scripts/ensure-network.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$name = 'parking-telemetry'
if (-not (& docker network ls --quiet --filter "name=^$name$")) {
    & docker network create --internal $name | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Creating the network $name failed." }
}
