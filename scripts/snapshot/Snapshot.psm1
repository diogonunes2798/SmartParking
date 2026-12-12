#Requires -Version 5.1
# What scripts/snapshot.ps1 and scripts/restore.ps1 share (guide F5, step 7; F5-H, F5-H-CLK; F6, step 8: the three variants).

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:Root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$script:Variant = 'H'
$script:ComposeFile = Join-Path $script:Root 'deploy\compose.h.yml'
$script:EnvFile = Join-Path $script:Root 'deploy\.env'
$script:Utf8 = New-Object System.Text.UTF8Encoding $false

# What differs between the variants: the compose file, the containers that hold data (engines) and the
# ones that run the code (applications), and a service whose image the helper containers use (it needs
# bash, tar, sha256sum and find; H keeps the Redis image it always used).
$script:Variants = @{
    H   = @{
        Engines      = 'postgres-primary', 'postgres-replica', 'mongo1', 'mongo2', 'mongo3', 'redis-primary', 'redis-replica'
        Applications = 'api', 'workers-1', 'workers-2', 'workers-3', 'workers-4'
        HelperFrom   = 'redis-primary'
    }
    VPG = @{
        Engines      = 'postgres-primary', 'postgres-replica'
        Applications = 'api', 'workers-1'
        HelperFrom   = 'postgres-primary'
    }
    VMG = @{
        Engines      = 'mongo1', 'mongo2', 'mongo3'
        Applications = 'api', 'workers-1'
        HelperFrom   = 'mongo1'
    }
}
$script:Engines = $script:Variants.H.Engines
$script:Applications = $script:Variants.H.Applications

# Every script calls this once, right after importing the module; the default is H.
function Set-Variant([ValidateSet('H', 'VPG', 'VMG')] [string] $Name) {
    $script:Variant = $Name
    $script:ComposeFile = Join-Path $script:Root "deploy\compose.$($Name.ToLowerInvariant()).yml"
    $script:Engines = $script:Variants[$Name].Engines
    $script:Applications = $script:Variants[$Name].Applications
}

function Get-Variant { $script:Variant }
function Get-Engines { $script:Engines }
function Get-Applications { $script:Applications }
function Get-HelperImage([object] $Config) { return $Config.services.($script:Variants[$script:Variant].HelperFrom).image }
function Get-RepositoryRoot { $script:Root }

function Invoke-Docker([string[]] $Arguments, [switch] $AllowFailure) {
    # docker reports progress on stderr; the exit code is the failure signal.
    $ErrorActionPreference = 'Continue'
    $errors = New-TemporaryFile
    try {
        $output = & docker @Arguments 2> $errors.FullName
        if ($LASTEXITCODE -ne 0 -and -not $AllowFailure) {
            $detail = (Get-Content $errors.FullName | Select-Object -Last 5) -join "`n"
            # Arguments are not echoed whole: some carry file contents or settings.
            throw "docker $($Arguments[0]) $($Arguments[1]) failed with exit code $LASTEXITCODE. $detail"
        }
        return $output
    }
    finally { Remove-Item $errors.FullName -ErrorAction SilentlyContinue }
}

function Invoke-Compose([string[]] $Arguments) {
    return Invoke-Docker (@('compose', '-f', $script:ComposeFile) + $Arguments)
}

function Get-ComposeConfig {
    return (Invoke-Compose @('config', '--format', 'json')) -join "`n" | ConvertFrom-Json
}

# The pinned images of the compose file are the only ones helper containers use.
function Get-Image([object] $Config, [string] $Service) { return $Config.services.$Service.image }

function Get-Volumes([object] $Config) {
    foreach ($key in @($Config.volumes.PSObject.Properties.Name | Sort-Object)) {
        [pscustomobject]@{ Key = $key; Name = $Config.volumes.$key.name }
    }
}

function Get-EnvValue([string] $Name) {
    foreach ($line in Get-Content -Path $script:EnvFile) {
        if ($line -match "^\s*$Name\s*=(.*)$") { return $Matches[1] }
    }
    throw "$Name is not set in deploy/.env."
}

function Set-EnvValue([string] $Name, [string] $Value) {
    # UTF-8 without BOM and LF endings, as docker compose expects.
    $lines = @(Get-Content -Path $script:EnvFile | Where-Object { $_ -notmatch "^\s*$Name\s*=" }) + "$Name=$Value"
    [System.IO.File]::WriteAllText($script:EnvFile, (($lines -join "`n") + "`n"), $script:Utf8)
}

# The database users and the key of the plate index live in the volumes or depend on them: a restore
# under other secrets gives a stack that cannot log in or find a plate. The clock and the lifecycle
# switch are run settings. This digest stays inside the snapshot volumes, never in results/.
function Get-SecretsDigest {
    $lines = @(Get-Content -Path $script:EnvFile |
        Where-Object { $_ -match '^\s*[A-Z0-9_]+\s*=' -and $_ -notmatch '^\s*(CLOCK_OFFSET|LIFECYCLE_ENABLED)\s*=' } |
        Sort-Object)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { return -join ($sha.ComputeHash($script:Utf8.GetBytes($lines -join "`n")) | ForEach-Object { $_.ToString('x2') }) }
    finally { $sha.Dispose() }
}

function Get-CertificateFingerprint {
    return (Get-FileHash -Algorithm SHA256 (Join-Path $script:Root 'deploy\certs\data-protection.crt')).Hash.ToLowerInvariant()
}

function Get-ContainerId([string] $Service) {
    return (Invoke-Compose @('ps', '--all', '--quiet', $Service)) | Select-Object -First 1
}

function Get-ContainerState([string] $Service) {
    $id = Get-ContainerId $Service
    if (-not $id) { return $null }
    return ((Invoke-Docker @('inspect', $id)) -join "`n" | ConvertFrom-Json)[0]
}

# A container that stopped, restarted or ran out of memory means the data is not what it seems.
function Assert-Running([string[]] $Services) {
    foreach ($service in $Services) {
        $container = Get-ContainerState $service
        if (-not $container) { throw "$service has no container." }
        if (-not $container.State.Running) { throw "$service is not running (exit code $($container.State.ExitCode))." }
        if ($container.State.OOMKilled) { throw "$service was killed for lack of memory." }
        if ($container.RestartCount -ne 0) { throw "$service restarted $($container.RestartCount) time(s)." }
    }
}

# A throwaway container with its own quota (orchestration.md), so its memory is not the node's.
function Invoke-Helper {
    param(
        [Parameter(Mandatory)] [string] $Image,
        [Parameter(Mandatory)] [string] $Command,
        [string[]] $Mounts = @(),
        [string] $Network,
        [string[]] $PassEnvironment = @()
    )

    $arguments = @('run', '--rm', '--cpus', '2', '--memory', '1g', '--entrypoint', 'bash')
    if ($Network) { $arguments += '--network', $Network }
    # By name only: the value is taken from this process, never written on a command line.
    foreach ($name in $PassEnvironment) { $arguments += '--env', $name }
    foreach ($mount in $Mounts) { $arguments += '--volume', $mount }
    return Invoke-Docker ($arguments + @($Image, '-c', $Command))
}

# One digest per engine and file volume, computed while the application is stopped.
function Get-ContentDigest([object] $Config) {
    $network = $Config.networks.parking.name
    $certificate = Join-Path $script:Root 'deploy\certs\ca.crt'
    $scripts = "$(Join-Path $script:Root 'scripts'):/scripts:ro"
    $volumes = @{}
    Get-Volumes $Config | ForEach-Object { $volumes[$_.Key] = $_.Name }
    $helper = Get-HelperImage $Config
    $hasPostgres = $script:Variant -in 'H', 'VPG'
    $hasMongo = $script:Variant -in 'H', 'VMG'
    $env:PGPASSWORD = Get-EnvValue 'POSTGRES_PASSWORD'
    $env:MONGO_ROOT_PASSWORD = Get-EnvValue 'MONGO_ROOT_PASSWORD'
    if ($script:Variant -eq 'H') { $env:REDISCLI_AUTH = Get-EnvValue 'REDIS_PASSWORD' }
    try {
        $digest = [ordered]@{}
        if ($hasPostgres) {
            $digest.postgres = @(Invoke-Helper -Image (Get-Image $Config 'postgres-primary') -Network $network `
                -Mounts $scripts, "${certificate}:/tls/ca.crt:ro" -PassEnvironment 'PGPASSWORD' -Command 'bash /scripts/snapshot/hash-postgres.sh')
        }
        if ($hasMongo) {
            $digest.mongo = @(Invoke-Helper -Image (Get-Image $Config 'mongo1') -Network $network `
                -Mounts $scripts, "${certificate}:/etc/mongo/tls/ca.crt:ro" -PassEnvironment 'MONGO_ROOT_PASSWORD' -Command 'bash /scripts/snapshot/hash-mongo.sh')
        }
        if ($script:Variant -eq 'H') {
            $digest.redis = @(Invoke-Helper -Image (Get-Image $Config 'redis-primary') -Network $network `
                -Mounts $scripts, "${certificate}:/tls/ca.crt:ro" -PassEnvironment 'REDISCLI_AUTH' -Command 'bash /scripts/snapshot/hash-redis.sh')
        }
        foreach ($key in 'events-archive', 'data-protection-keys') {
            $digest[$key] = @(Invoke-Helper -Image $helper `
                -Mounts $scripts, "$($volumes[$key]):/volume:ro" -Command 'bash /scripts/snapshot/hash-files.sh')
        }
        return $digest
    }
    finally { Remove-Item Env:PGPASSWORD, Env:MONGO_ROOT_PASSWORD, Env:REDISCLI_AUTH -ErrorAction SilentlyContinue }
}

# The names of the parts whose digest differs, with the lines that do.
function Compare-ContentDigest([object] $Expected, [object] $Actual) {
    foreach ($part in $Expected.PSObject.Properties.Name) {
        $before = @($Expected.$part)
        $after = @($Actual[$part])
        foreach ($line in $before) { if ($after -cnotcontains $line) { "${part}: expected $line" } }
        foreach ($line in $after) { if ($before -cnotcontains $line) { "${part}: found    $line" } }
    }
}

# H keeps the names its snapshots were taken with (F5); the other variants carry theirs, so that a dataset of
# the same name never meets another variant's (decision 60a). The dot cannot appear in a dataset name.
function Get-SnapshotName([string] $Dataset) {
    if ($script:Variant -eq 'H') { return $Dataset }
    return "$Dataset.$($script:Variant.ToLowerInvariant())"
}

function Get-SnapshotVolumeName([string] $Dataset, [string] $Key) { return "parking-snapshot-$(Get-SnapshotName $Dataset)--$Key" }

# The part of a record's file name that tells the variant: empty for H, whose files are named as before.
function Get-RecordInfix { if ($script:Variant -eq 'H') { return '' } else { return "-$($script:Variant.ToLowerInvariant())" } }

function Write-NewFile([string] $Path, [string] $Text) {
    if (Test-Path $Path) { throw "$Path already exists: results are never overwritten." }
    [System.IO.File]::WriteAllText($Path, $Text, $script:Utf8)
}

function Read-SnapshotManifest([object] $Config, [string] $Dataset) {
    $volume = Get-SnapshotVolumeName $Dataset 'manifest'
    if (-not (Invoke-Docker @('volume', 'ls', '--quiet', '--filter', "name=^$volume$"))) { throw "There is no snapshot of '$Dataset'." }
    $text = Invoke-Helper -Image (Get-HelperImage $Config) -Mounts "${volume}:/manifest:ro" -Command 'cat /manifest/manifest.json'
    return ($text -join "`n") | ConvertFrom-Json
}

Export-ModuleMember -Function *-*
