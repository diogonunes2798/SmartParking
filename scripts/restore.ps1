#Requires -Version 5.1
<#
.SYNOPSIS
    Restores a variant from the snapshot of a dataset and proves it is the same content (guide F5, step 7; F6, step 8).
.DESCRIPTION
    ALL DATA OF THE VARIANT IS DELETED (-Variant, default H). The script:
    1. refuses if the restore instant is before the capture, if the secrets or the data protection
       certificate differ from the snapshot's, or if a copy's sha256 does not match, all before
       anything is deleted;
    2. removes the stack and its volumes, lets compose create them again and extracts the copies;
    3. starts the engines only and compares their logical digests with the manifest's (F5-H(6));
    4. sets CLOCK_OFFSET in deploy/.env so that the simulated clock starts at the dataset's restore
       instant (F5-H-CLK), and starts the application;
    5. writes a new file in results/raw/snapshots/ with the times (Q6).

    -VerifyOnly compares the digests of the running engines with the snapshot's, with the application
    stopped, and changes nothing.
.EXAMPLE
    powershell -File scripts/restore.ps1 -Dataset days120
.EXAMPLE
    powershell -File scripts/restore.ps1 -Dataset rehearsal -OutputDirectory C:\temp\snapshots
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [ValidatePattern('^[a-z0-9][a-z0-9-]{0,30}$')] [string] $Dataset,
    [ValidateSet('H', 'VPG', 'VMG')] [string] $Variant = 'H',
    [switch] $VerifyOnly,
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Import-Module (Join-Path $PSScriptRoot 'snapshot\Snapshot.psm1') -Force
Set-Variant $Variant

$root = Get-RepositoryRoot
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root 'results\raw\snapshots' }
Remove-Item Env:CLOCK_OFFSET -ErrorAction SilentlyContinue

$culture = [System.Globalization.CultureInfo]::InvariantCulture
$utc = [System.Globalization.DateTimeStyles]'AssumeUniversal, AdjustToUniversal'
$config = Get-ComposeConfig
$manifest = Read-SnapshotManifest $config $Dataset
if ($manifest.variant -ne $Variant) { throw "The snapshot of '$Dataset' is of variant $($manifest.variant), not $Variant." }

function Assert-Same {
    $differences = @(Compare-ContentDigest $manifest.content (Get-ContentDigest $config))
    if ($differences.Count -gt 0) {
        $differences | ForEach-Object { Write-Host $_ }
        throw "The content differs from the snapshot of '$Dataset' ($($differences.Count) line(s))."
    }
    Write-Host 'The content is the same as in the snapshot.'
}

$running = @(Get-Applications | Where-Object { $state = Get-ContainerState $_; $state -and $state.State.Running })
if ($VerifyOnly) {
    if ($running.Count -gt 0) { throw "Stop the application first: $($running -join ', ')." }
    Assert-Running @(Get-Engines)
    Assert-Same
    return
}

$restoreAt = [DateTimeOffset]::Parse($manifest.restoreAt, $culture, $utc)
$captured = [DateTimeOffset]::Parse($manifest.capturedSimulatedAt, $culture, $utc)
if ($restoreAt -lt $captured) { throw 'The restore instant is before the capture: the clock would go back.' }
if ((Get-SecretsDigest) -ne $manifest.secretsSha256) { throw 'The secrets in deploy/.env are not the ones the snapshot was taken with.' }
if ((Get-CertificateFingerprint) -ne $manifest.dataProtectionCertSha256) { throw 'The data protection certificate is not the one the snapshot was taken with.' }
if ($running.Count -gt 0) { throw "Stop the application first: $($running -join ', ')." }

$volumes = @(Get-Volumes $config)
$declared = @($volumes | ForEach-Object { $_.Key } | Sort-Object)
$copied = @($manifest.volumes.PSObject.Properties.Name | Sort-Object)
if (($declared -join ',') -ne ($copied -join ',')) { throw "The snapshot's volumes are not the compose file's." }

$image = Get-HelperImage $config
$total = [System.Diagnostics.Stopwatch]::StartNew()
$watch = [System.Diagnostics.Stopwatch]::StartNew()
Write-Host 'Checking the copies.'
foreach ($key in $declared) {
    $copy = Get-SnapshotVolumeName $Dataset $key
    $found = [string](Invoke-Helper -Image $image -Mounts "${copy}:/from:ro" -Command 'sha256sum /from/data.tar | cut -d'' '' -f1')
    if ($found -ne $manifest.volumes.$key.sha256) { throw "The copy of $key does not match its sha256: nothing was changed." }
}
$checkSeconds = [Math]::Round($watch.Elapsed.TotalSeconds, 1)

Write-Host 'Removing the stack and restoring the volumes.'
$watch.Restart()
& powershell -NoProfile -File (Join-Path $PSScriptRoot 'ensure-network.ps1')
if ($LASTEXITCODE -ne 0) { throw 'Creating the telemetry network failed.' }
Invoke-Compose @('down', '--volumes', '--remove-orphans') | Out-Null
# compose creates its own volumes, with its labels; creating them by hand would not.
Invoke-Compose @('up', '--no-start') | Out-Null
foreach ($volume in $volumes) {
    $copy = Get-SnapshotVolumeName $Dataset $volume.Key
    # Creating the containers copied image files into some volumes: only the snapshot's content stays.
    Invoke-Helper -Image $image -Mounts "${copy}:/from:ro", "$($volume.Name):/to" `
        -Command 'set -euo pipefail; find /to -mindepth 1 -delete; tar --numeric-owner -xpf /from/data.tar -C /to' | Out-Null
}
$extractSeconds = [Math]::Round($watch.Elapsed.TotalSeconds, 1)

Write-Host 'Starting the engines.'
$watch.Restart()
Invoke-Compose (@('up', '--detach', '--wait') + @(Get-Engines)) | Out-Null
$engineSeconds = [Math]::Round($watch.Elapsed.TotalSeconds, 1)

$watch.Restart()
Assert-Same
$digestSeconds = [Math]::Round($watch.Elapsed.TotalSeconds, 1)

# Last before the application starts, so that the clock starts at the restore instant.
$seconds = [Math]::Floor(($restoreAt - [DateTimeOffset]::UtcNow).TotalSeconds)
$offset = [TimeSpan]::FromSeconds($seconds).ToString('c')
Set-EnvValue 'CLOCK_OFFSET' $offset
$watch.Restart()
# A MongoDB node catching up with a large dataset can be unhealthy for a while (F5-H-7d): try again before giving up.
foreach ($try in 1..10) {
    try { Invoke-Compose @('up', '--detach', '--wait') | Out-Null; break }
    catch {
        if ($try -eq 10) { throw }
        Write-Host "The stack is not healthy yet (attempt $try of 10); waiting a minute."
        Start-Sleep -Seconds 60
    }
}
$applicationSeconds = [Math]::Round($watch.Elapsed.TotalSeconds, 1)
Assert-Running (@(Get-Engines) + @(Get-Applications))
$logged = @(Invoke-Compose @('logs', '--no-log-prefix', 'api') | Where-Object { $_ -match 'Clock offset' } | Select-Object -Last 1)

$result = [ordered]@{
    dataset                   = $Dataset
    variant                   = $Variant
    commit                    = (& git -C $root rev-parse HEAD)
    uncommittedChanges        = [bool](& git -C $root status --porcelain -- . ':(exclude)results')
    restoredAtUtc             = [DateTimeOffset]::UtcNow.ToString('o')
    snapshotTakenAtUtc        = $manifest.takenAtUtc
    restoreAt                 = $manifest.restoreAt
    clockOffset               = $offset
    clockLog                  = ($logged -join '').Trim()
    contentIdentical          = $true
    secondsToCheckCopies      = $checkSeconds
    secondsToRestoreVolumes   = $extractSeconds
    secondsToStartEngines     = $engineSeconds
    secondsToDigest           = $digestSeconds
    secondsToStartApplication = $applicationSeconds
    secondsTotal              = [Math]::Round($total.Elapsed.TotalSeconds, 1)
}
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$file = Join-Path (Resolve-Path $OutputDirectory).Path "$Dataset$(Get-RecordInfix)-restore-$([DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')).json"
Write-NewFile $file (($result | ConvertTo-Json) + "`n")
Write-Host "Restored '$Dataset'. Written $file"
