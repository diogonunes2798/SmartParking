#Requires -Version 5.1
<#
.SYNOPSIS
    Resets a variant's docker compose environment to a clean, healthy state.

.DESCRIPTION
    Steps, all idempotent and with no manual intervention:
      0. (-EnginesOnly) starts only the engines and runs the migration; (-ClockOffset) starts the clock simulated.
      1. Create deploy/.env from deploy/.env.example with random passwords, if missing,
         and set CLOCK_OFFSET to zero: empty volumes start on the real clock.
      2. Generate the test TLS material (scripts/new-certs.ps1), if missing.
      3. docker compose down -v: removes the containers and every volume (all data).
      4. docker compose up -d --wait: every container healthy.
      5. Wait for the deterministic topology the measurements assume: mongo1 as
         PRIMARY (priority takeover can lag behind the healthchecks after a restart).

    Volumes hold generated test data only.

.EXAMPLE
    .\scripts\reset.ps1
    .\scripts\reset.ps1 -RegenerateCertificates
#>
[CmdletBinding()]
param(
    [ValidateSet('H', 'VPG', 'VMG')]
    [string] $Variant = 'H',
    [switch] $RegenerateCertificates,
    # Dataset builds (F5, step 7): the engines and the migration only, so that the seeder runs with the application stopped.
    [switch] $EnginesOnly,
    # Simulated-clock offset the stack starts with ([-][d.]hh:mm:ss); zero keeps the real clock.
    [ValidatePattern('^-?(\d+\.)?\d{2}:\d{2}:\d{2}$')]
    [string] $ClockOffset = '00:00:00',
    [ValidateRange(10, 600)]
    [int] $PrimaryTimeoutSeconds = 120
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$deploy = Join-Path $root 'deploy'
$composeFile = Join-Path $deploy "compose.$($Variant.ToLowerInvariant()).yml"
$envFile = Join-Path $deploy '.env'
$envExample = Join-Path $deploy '.env.example'

function Invoke-Compose {
    param([Parameter(Mandatory)] [string[]] $Arguments)

    # docker compose reports progress on stderr; with 'Stop', Windows PowerShell
    # turns that into a terminating error when output is redirected. The exit
    # code is the failure signal.
    $ErrorActionPreference = 'Continue'
    & docker compose -f $composeFile @Arguments 2>&1 | ForEach-Object { Write-Host "$_" }
    if ($LASTEXITCODE -ne 0) {
        throw "docker compose $($Arguments[0]) failed with exit code $LASTEXITCODE."
    }
}

function New-RandomSecret {
    $bytes = New-Object byte[] 24
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    return -join ($bytes | ForEach-Object { $_.ToString('x2') })
}

function Initialize-EnvFile {
    # UTF-8 without BOM and LF endings, as docker compose expects.
    $utf8 = New-Object System.Text.UTF8Encoding $false

    if (-not (Test-Path $envFile)) {
        # Every KEY=value line gets a fresh random value; comments are kept.
        $lines = Get-Content -Path $envExample | ForEach-Object {
            if ($_ -match '^\s*([A-Z0-9_]+)\s*=') { "$($Matches[1])=$(New-RandomSecret)" } else { $_ }
        }
        [System.IO.File]::WriteAllText($envFile, (($lines -join "`n") + "`n"), $utf8)
        Write-Host "Created $envFile with random passwords."
        return
    }

    # Keys added to the example after the file was created get a random value;
    # existing values are never changed.
    $present = @(Get-Content -Path $envFile | ForEach-Object {
        if ($_ -match '^\s*([A-Z0-9_]+)\s*=') { $Matches[1] }
    })
    $added = @(Get-Content -Path $envExample | ForEach-Object {
        if ($_ -match '^\s*([A-Z0-9_]+)\s*=' -and $present -notcontains $Matches[1]) { $Matches[1] }
    })
    if ($added.Count -eq 0) {
        Write-Host "Using existing $envFile."
        return
    }
    $text = [System.IO.File]::ReadAllText($envFile)
    if ($text.Length -gt 0 -and -not $text.EndsWith("`n")) { $text += "`n" }
    $text += (($added | ForEach-Object { "$_=$(New-RandomSecret)" }) -join "`n") + "`n"
    [System.IO.File]::WriteAllText($envFile, $text, $utf8)
    Write-Host "Added to ${envFile}: $($added -join ', ')."
}

function Set-EnvValue {
    param([Parameter(Mandatory)] [string] $Name, [Parameter(Mandatory)] [string] $Value)

    # Replaces the line of the key, or adds it; UTF-8 without BOM and LF endings.
    $lines = @(Get-Content -Path $envFile | Where-Object { $_ -notmatch "^\s*$Name\s*=" }) + "$Name=$Value"
    [System.IO.File]::WriteAllText($envFile, (($lines -join "`n") + "`n"), (New-Object System.Text.UTF8Encoding $false))
}

function Wait-MongoPrimary {
    $ErrorActionPreference = 'Continue'   # see Invoke-Compose
    $deadline = (Get-Date).AddSeconds($PrimaryTimeoutSeconds)
    $probe = 'quit(db.hello().isWritablePrimary ? 0 : 1)'
    while ((Get-Date) -lt $deadline) {
        & docker compose -f $composeFile exec -T mongo1 mongosh --quiet --tls --tlsCAFile /etc/mongo/tls/ca.crt --host localhost --eval $probe | Out-Null
        if ($LASTEXITCODE -eq 0) {
            Write-Host 'mongo1 is PRIMARY.'
            return
        }
        Start-Sleep -Seconds 2
    }
    throw "mongo1 did not become PRIMARY within $PrimaryTimeoutSeconds s."
}

if (-not (Test-Path $composeFile)) { throw "Compose file not found: $composeFile" }

$started = Get-Date
# A variable left in the shell would win over the one written to deploy/.env.
Remove-Item Env:CLOCK_OFFSET -ErrorAction SilentlyContinue

Initialize-EnvFile
Set-EnvValue -Name 'CLOCK_OFFSET' -Value $ClockOffset
& (Join-Path $PSScriptRoot 'new-certs.ps1') -Force:$RegenerateCertificates

# The application services use images built locally (F3 step 12c); without them compose tries to pull
# them from Docker Hub and fails with a confusing error.
# V-MG has no migration: its indexes are created by the application and the seeder.
$images = if ($Variant -eq 'VMG') { 'parking-api:local', 'parking-workers:local' } else { 'parking-api:local', 'parking-workers:local', 'parking-migrator:local' }
foreach ($image in $images) {
    & docker image inspect $image *> $null
    if ($LASTEXITCODE -ne 0) {
        throw "Image $image not found. Build the images first: powershell -File scripts/build-images.ps1"
    }
}

& powershell -NoProfile -File (Join-Path $PSScriptRoot 'ensure-network.ps1')
if ($LASTEXITCODE -ne 0) { throw 'Creating the telemetry network failed.' }
Invoke-Compose @('down', '--volumes', '--remove-orphans')
if ($EnginesOnly) {
    $engines = switch ($Variant) {
        'H' { 'postgres-primary', 'postgres-replica', 'mongo1', 'mongo2', 'mongo3', 'redis-primary', 'redis-replica' }
        'VPG' { 'postgres-primary', 'postgres-replica' }
        'VMG' { 'mongo1', 'mongo2', 'mongo3' }
    }
    Invoke-Compose (@('up', '--detach', '--wait') + $engines)
    # run, not up --wait: a one-shot service can be reported done before it has finished.
    if ($Variant -ne 'VMG') { Invoke-Compose @('run', '--rm', '--no-deps', 'migrator') }
}
else { Invoke-Compose @('up', '--detach', '--wait') }
if ($Variant -in 'H', 'VMG') { Wait-MongoPrimary }

Invoke-Compose @('ps', '--format', 'table {{.Name}}\t{{.Status}}')
Write-Host ("Variant {0} reset in {1:N0} s." -f $Variant, ((Get-Date) - $started).TotalSeconds)
