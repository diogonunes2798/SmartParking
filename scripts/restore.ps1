#Requires -Version 5.1
<#
.SYNOPSIS
    Restores a snapshot of variant H with one command (guião F5, step 7). ALL DATA OF THE STACK IS DELETED.
.DESCRIPTION
    1. Refuses unless the passwords, the plate index key and the Data Protection certificate are those of
       the capture, and every archive has its recorded checksum.
    2. Removes the stack and its volumes, creates them empty and extracts the snapshot into them.
    3. Starts the stores only and compares their content with the capture, replicas included.
    4. Sets the simulated clock to go on from the instant of the capture (F5-7A) and starts the rest.

    The snapshot is only read. -Lifecycle writes LIFECYCLE_ENABLED in deploy/.env, where it stays until
    the next reset or restore. With -Record the local images must be those of the snapshot.
.EXAMPLE
    powershell -File scripts/restore.ps1 -Name catalogue
.EXAMPLE
    powershell -File scripts/restore.ps1 -Name days120 -Lifecycle off
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [ValidatePattern('^[a-z0-9][a-z0-9-]{0,40}$')] [string] $Name,
    [ValidateSet('on', 'off')] [string] $Lifecycle = 'on',
    [switch] $Record,
    # Only to rehearse -Record away from results/.
    [string] $RecordDirectory
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Import-Module (Join-Path $PSScriptRoot 'ParkingStack.psm1') -Force -DisableNameChecking

$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$culture = [Globalization.CultureInfo]::InvariantCulture
$utf8 = New-Object System.Text.UTF8Encoding $false
$volume = "parking-snapshot-$Name"
if (-not $RecordDirectory) { $RecordDirectory = Join-Path $root 'results\raw\history' }
$stamp = [DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssZ')
$timings = [ordered]@{}
$total = [System.Diagnostics.Stopwatch]::StartNew()

function Measure-Step([string] $Key, [scriptblock] $Work) {
    Write-Host "== $Key"
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    & $Work
    $timings[$Key] = [Math]::Round($watch.Elapsed.TotalSeconds, 1)
}

if (@(Invoke-Docker @('volume', 'ls', '-q', '--filter', "name=^$volume`$")).Count -eq 0) {
    throw "Snapshot volume $volume not found; build it with scripts/snapshot.ps1."
}

# Compose needs CLOCK_OFFSET for any call. Zero until the manifest is read.
Set-ClockOffset '00:00:00'
$project = Get-ComposeProject
$manifest = (Invoke-Helper $project.HelperImage @("${volume}:/snapshot:ro") 'cat /snapshot/manifest.json') -join "`n" | ConvertFrom-Json
$capturedAt = ([DateTimeOffset]$manifest.capturedAt).ToUniversalTime()

function Get-Offset {
    # The application's clock goes on from the capture: never back, one second ahead at most.
    $milliseconds = [Math]::Ceiling(($capturedAt - [DateTimeOffset]::UtcNow).TotalMilliseconds + 1000)
    return [TimeSpan]::FromMilliseconds($milliseconds).ToString()
}

# Written early too: if this script fails midway, a later start by hand does not run on the real time.
Set-ClockOffset (Get-Offset)

$fingerprint = Get-DataFingerprint
if ($fingerprint.envSha256 -ne $manifest.fingerprint.envSha256) {
    throw 'deploy/.env does not have the passwords and plate index key of the capture: the data could not be read.'
}
if ($fingerprint.dataProtectionCertificateSha256 -ne $manifest.fingerprint.dataProtectionCertificateSha256) {
    throw 'deploy/certs has another Data Protection certificate than the capture: the personal data could not be read.'
}
$keys = @($project.Volumes | ForEach-Object { $_.Key })
$archived = @($manifest.archives.PSObject.Properties | ForEach-Object { $_.Name })
if (Compare-Object $keys $archived) { throw "The compose volumes ($($keys -join ', ')) are not those of the snapshot ($($archived -join ', '))." }
foreach ($image in $manifest.images.PSObject.Properties) {
    $current = @(Invoke-Docker @('image', 'inspect', "$($image.Name):local", '--format', '{{.Id}}'))[0]
    if ($current -ne $image.Value) {
        $message = "$($image.Name):local is not the image the snapshot was built with."
        if ($Record) { throw $message }
        Write-Warning $message
    }
}

Measure-Step 'verify' {
    $list = ($archived | ForEach-Object { "$($manifest.archives.$_.sha256)  $_.tar" }) -join '\n'
    Invoke-Helper $project.HelperImage @("${volume}:/snapshot:ro") "cd /snapshot && printf '$list\n' | sha256sum --check --quiet" | Out-Null
}

# The containers are created below: the value must be in place first.
Set-Lifecycle ($Lifecycle -eq 'on')
Measure-Step 'recreate' {
    Invoke-Compose @('down', '--volumes', '--remove-orphans') | Out-Null
    Invoke-Compose @('up', '--no-start') | Out-Null
}

Measure-Step 'extract' {
    foreach ($target in $project.Volumes) {
        # Creating the containers may have copied image content into a new volume: emptied first.
        Invoke-Helper $project.HelperImage @("$($target.Name):/dst", "${volume}:/snapshot:ro") `
            "find /dst -mindepth 1 -delete && tar --extract --numeric-owner --preserve-permissions --same-owner --file /snapshot/$($target.Key).tar --directory /dst" | Out-Null
    }
}

Measure-Step 'stores' {
    Invoke-Compose (@('up', '--detach', '--wait') + $StoreServices) | Out-Null
    Wait-MongoPrimary
}

Measure-Step 'compare' {
    foreach ($check in @(
            @{ Store = 'postgres'; Service = 'postgres-primary'; Read = { Get-PostgresHash 'postgres-primary' } },
            @{ Store = 'postgres'; Service = 'postgres-replica'; Read = { Get-PostgresHash 'postgres-replica' } },
            @{ Store = 'mongo'; Service = 'mongo1'; Read = { Get-MongoHash 'mongo1' } },
            @{ Store = 'mongo'; Service = 'mongo2'; Read = { Get-MongoHash 'mongo2' } },
            @{ Store = 'mongo'; Service = 'mongo3'; Read = { Get-MongoHash 'mongo3' } },
            @{ Store = 'redis'; Service = 'redis-primary'; Read = { Get-RedisHash 'redis-primary' } },
            @{ Store = 'redis'; Service = 'redis-replica'; Read = { Get-RedisHash 'redis-replica' } })) {
        $expected = @($manifest.hashes.($check.Store)) -join "`n"
        $actual = @(& $check.Read) -join "`n"
        if ($actual -cne $expected) { throw "$($check.Service) differs from the capture.`nExpected:`n$expected`nFound:`n$actual" }
        Write-Host "  $($check.Service): as captured."
    }
}

$previousLifecycle = $env:LIFECYCLE_ENABLED
$env:LIFECYCLE_ENABLED = $null
try {
    $offset = Get-Offset
    Set-ClockOffset $offset
    Measure-Step 'application' { Invoke-Compose @('up', '--detach', '--wait') | Out-Null }
}
finally { $env:LIFECYCLE_ENABLED = $previousLifecycle }

# The manifests of the identifiers, for the load generator.
$directory = Join-Path $root "deploy\seed\$Name"
New-Item -ItemType Directory -Force $directory | Out-Null
$files = 'cp /snapshot/manifest.json /snapshot/catalogue.json /out/ && if [ -f /snapshot/history.json ]; then cp /snapshot/history.json /out/; fi'
Invoke-Helper $project.HelperImage @("${volume}:/snapshot:ro", "${directory}:/out") $files | Out-Null

$timings['total'] = [Math]::Round($total.Elapsed.TotalSeconds, 1)
if ($Record) {
    New-Item -ItemType Directory -Force $RecordDirectory | Out-Null
    $path = Join-Path $RecordDirectory "restore-$Name-$stamp.json"
    if (Test-Path $path) { throw "$path already exists: raw results are never overwritten." }
    $record = [ordered]@{
        snapshot = $Name; snapshotCapturedAt = $manifest.capturedAt; restoredAtUtc = [DateTimeOffset]::UtcNow.ToString('o', $culture)
        commit = (& git -C $root rev-parse HEAD); clockOffset = $offset; lifecycle = $Lifecycle; contentAsCaptured = $true; seconds = $timings
    }
    [System.IO.File]::WriteAllText($path, ($record | ConvertTo-Json) + "`n", $utf8)
    Write-Host "Written $path"
}
Write-Host "Snapshot $Name restored; clock offset $offset. Identifiers in $directory."
Write-Host ($timings.GetEnumerator() | ForEach-Object { "  $($_.Key): $($_.Value) s" } | Out-String)
