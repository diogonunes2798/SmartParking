# What reset.ps1, snapshot.ps1 and restore.ps1 share: docker and compose calls, the simulated clock in
# deploy/.env, and the reads of the stores of variant H. Every read runs inside the store's container,
# with the credentials the container already holds.

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$script:Root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$script:ComposeFile = Join-Path $script:Root 'deploy\compose.h.yml'
$script:EnvFile = Join-Path $script:Root 'deploy\.env'
$script:Utf8 = New-Object System.Text.UTF8Encoding $false
$script:Redis = 'redis-cli --tls --cacert /etc/redis/tls/ca.crt -h localhost'
$script:Mongosh = 'mongosh --quiet --tls --tlsCAFile /etc/mongo/tls/ca.crt -u root -p $MONGO_ROOT_PASSWORD --authenticationDatabase admin'

$AppServices = @('api', 'workers-1', 'workers-2', 'workers-3', 'workers-4')
$WorkerServices = @('workers-1', 'workers-2', 'workers-3', 'workers-4')
$StoreServices = @('postgres-primary', 'postgres-replica', 'mongo1', 'mongo2', 'mongo3', 'redis-primary', 'redis-replica')

function Invoke-Docker {
    # Returns what docker wrote on stdout. Progress goes to stderr, which 'Stop' would turn into an
    # error; the exit code is the failure signal.
    param([Parameter(Mandatory)] [string[]] $Arguments)

    $ErrorActionPreference = 'Continue'
    $all = @(& docker @Arguments 2>&1)
    $code = $LASTEXITCODE
    if ($code -ne 0) {
        $text = ($all | ForEach-Object { "$_" }) -join "`n"
        throw "docker $($Arguments -join ' ') failed with exit code $code.`n$text"
    }
    return @($all | Where-Object { $_ -isnot [System.Management.Automation.ErrorRecord] } | ForEach-Object { "$_" })
}

function Invoke-Compose {
    param([Parameter(Mandatory)] [string[]] $Arguments)

    return Invoke-Docker (@('compose', '-f', $script:ComposeFile) + $Arguments)
}

# For long jobs: shows the output as it comes.
function Invoke-ComposeLive {
    param([Parameter(Mandatory)] [string[]] $Arguments)

    $ErrorActionPreference = 'Continue'
    & docker compose -f $script:ComposeFile @Arguments 2>&1 | ForEach-Object { Write-Host "$_" }
    if ($LASTEXITCODE -ne 0) { throw "docker compose $($Arguments -join ' ') failed with exit code $LASTEXITCODE." }
}

function Set-EnvValue {
    param([Parameter(Mandatory)] [string] $Name, [Parameter(Mandatory)] [string] $Value)

    $lines = @(Get-Content -Path $script:EnvFile | Where-Object { $_ -notmatch "^\s*$Name\s*=" })
    [System.IO.File]::WriteAllText($script:EnvFile, ((($lines + "$Name=$Value") -join "`n") + "`n"), $script:Utf8)
}

# The simulated clock (F5-7A). Compose requires it, so it is written before any compose call.
function Set-ClockOffset {
    param([Parameter(Mandatory)] [string] $Offset)

    Set-EnvValue 'CLOCK_OFFSET' $Offset
}

# The lifecycle of workers-1 (the J1 switch). Kept in deploy/.env so that a later 'compose up' by hand
# does not turn it back on over restored data: what it expires does not come back. A variable of the
# same name in the shell would still win over the file, so it is removed from this process.
function Set-Lifecycle {
    param([Parameter(Mandatory)] [bool] $Enabled)

    if ($env:LIFECYCLE_ENABLED) {
        Write-Warning "LIFECYCLE_ENABLED=$($env:LIFECYCLE_ENABLED) of the shell is ignored by this script, but wins in later compose calls."
    }
    Set-EnvValue 'LIFECYCLE_ENABLED' $Enabled.ToString().ToLowerInvariant()
}

function Get-EnvValue {
    param([Parameter(Mandatory)] [string] $Name)

    $line = @(Get-Content -Path $script:EnvFile | Where-Object { $_ -match "^\s*$Name\s*=" }) | Select-Object -Last 1
    if (-not $line) { throw "$Name is not set in $($script:EnvFile)." }
    return ($line -split '=', 2)[1]
}

function Get-TextHash {
    param([Parameter(Mandatory)] [AllowEmptyString()] [string] $Text)

    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { return -join ($sha.ComputeHash($script:Utf8.GetBytes($Text)) | ForEach-Object { $_.ToString('x2') }) }
    finally { $sha.Dispose() }
}

function Wait-MongoPrimary {
    param([int] $TimeoutSeconds = 120)

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        try {
            Invoke-Compose @('exec', '-T', 'mongo1', 'mongosh', '--quiet', '--tls', '--tlsCAFile', '/etc/mongo/tls/ca.crt',
                '--host', 'localhost', '--eval', 'quit(db.hello().isWritablePrimary ? 0 : 1)') | Out-Null
            Write-Host 'mongo1 is PRIMARY.'
            return
        }
        catch { Start-Sleep -Seconds 2 }
    }
    throw "mongo1 did not become PRIMARY within $TimeoutSeconds s."
}

# Throws unless every service has a running container. No service restarts on its own, so one that
# died stays exited. The exit code says more than OOMKilled: .NET can run out of managed memory and die
# without the kernel killing it.
function Assert-ServicesRunning {
    param([Parameter(Mandatory)] [string[]] $Services)

    $containers = @(Invoke-Compose @('ps', '--all', '--format', 'json') | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json })
    $down = @(foreach ($service in $Services) {
            $container = @($containers | Where-Object { $_.Service -eq $service })
            if ($container.Count -eq 0) { "$service has no container" }
            elseif ($container[0].State -ne 'running') { "$service is $($container[0].State), exit code $($container[0].ExitCode)" }
        })
    if ($down.Count -gt 0) { throw "Required services are not running: $($down -join '; '). See docker compose logs." }
}

function Wait-Until {
    # Polls a condition that returns $null when met, or a text saying what is still missing. Fails at
    # once if one of -Services stops: what is awaited would never happen.
    param(
        [Parameter(Mandatory)] [string] $What,
        [Parameter(Mandatory)] [scriptblock] $Missing,
        [int] $TimeoutSeconds = 600,
        [int] $PollSeconds = 5,
        [string[]] $Services = @()
    )

    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    $reported = 0
    while ($true) {
        if ($Services.Count -gt 0) { Assert-ServicesRunning $Services }
        $left = & $Missing
        if (-not $left) {
            Write-Host ("{0}: done after {1:N0} s." -f $What, $watch.Elapsed.TotalSeconds)
            return
        }
        if ($watch.Elapsed.TotalSeconds -gt $TimeoutSeconds) { throw "$What not reached within $TimeoutSeconds s: $left" }
        if ($watch.Elapsed.TotalSeconds - $reported -ge 60) {
            $reported = $watch.Elapsed.TotalSeconds
            Write-Host "$What, waiting: $left"
        }
        Start-Sleep -Seconds $PollSeconds
    }
}

function Invoke-ScriptInContainer {
    # Copies a script into a container and runs a shell command on it, so no quoting reaches the shell.
    param(
        [Parameter(Mandatory)] [string] $Service,
        [Parameter(Mandatory)] [string] $Text,
        [Parameter(Mandatory)] [string] $Target,
        [Parameter(Mandatory)] [string] $Command
    )

    $file = New-TemporaryFile
    try {
        [System.IO.File]::WriteAllText($file.FullName, $Text.Replace("`r`n", "`n"), $script:Utf8)
        # docker cp keeps the mode of the temporary file; the stores' own users must be able to read it.
        Invoke-Compose @('cp', $file.FullName, "${Service}:$Target") | Out-Null
        return Invoke-Compose @('exec', '-T', $Service, 'sh', '-c', $Command)
    }
    finally { Remove-Item $file.FullName -ErrorAction SilentlyContinue }
}

function Invoke-Sql {
    param([Parameter(Mandatory)] [string] $Sql, [string] $Service = 'postgres-primary')

    $output = Invoke-ScriptInContainer $Service $Sql '/tmp/parking.sql' 'gosu postgres psql -d parking -v ON_ERROR_STOP=1 -XtAq -f /tmp/parking.sql'
    return ($output -join "`n").Trim()
}

function Invoke-Mongo {
    # The script prints one JSON object on one line. Only mongo1 holds the root password, so the other
    # members are reached from it, with a direct connection to the one named.
    param([Parameter(Mandatory)] [string] $Script, [string] $Member = 'mongo1')

    $address = if ($Member -eq 'mongo1') { 'localhost' } else { $Member }
    $output = Invoke-ScriptInContainer 'mongo1' $Script '/tmp/parking.js' "$($script:Mongosh) --host $address --file /tmp/parking.js"
    return (($output | Where-Object { $_ -like '{*' }) -join '') | ConvertFrom-Json
}

function Invoke-RedisScript {
    param([Parameter(Mandatory)] [string] $Lua, [string] $Service = 'redis-primary')

    return Invoke-ScriptInContainer $Service $Lua '/tmp/parking.lua' "$($script:Redis) --eval /tmp/parking.lua"
}

function Invoke-Redis {
    # Arguments without spaces or quotes only.
    param([Parameter(Mandatory)] [string] $Command, [string] $Service = 'redis-primary')

    return Invoke-Compose @('exec', '-T', $Service, 'sh', '-c', "$($script:Redis) $Command")
}

# What the data of a snapshot is tied to: the passwords stored in the volumes, the plate index key and the
# certificate that encrypts the Data Protection key ring. Only hashes leave this function.
function Get-DataFingerprint {
    $keys = 'POSTGRES_PASSWORD', 'POSTGRES_REPLICATION_PASSWORD', 'POSTGRES_APP_PASSWORD', 'MONGO_ROOT_PASSWORD',
        'MONGO_APP_PASSWORD', 'PERSONAL_DATA_PLATE_KEY'
    return [ordered]@{
        envSha256                       = Get-TextHash (($keys | ForEach-Object { "$_=$(Get-EnvValue $_)" }) -join "`n")
        dataProtectionCertificateSha256 = (Get-FileHash -Algorithm SHA256 (Join-Path $script:Root 'deploy\certs\data-protection.crt')).Hash.ToLowerInvariant()
    }
}

# Names the volumes of the project and the image used to archive them (one already pinned by digest).
function Get-ComposeProject {
    $config = (Invoke-Compose @('config', '--format', 'json')) -join "`n" | ConvertFrom-Json
    return [pscustomobject]@{
        Name        = $config.name
        Volumes     = @($config.volumes.PSObject.Properties | ForEach-Object { [pscustomobject]@{ Key = $_.Name; Name = $_.Value.name } } | Sort-Object Key)
        HelperImage = $config.services.'redis-primary'.image
    }
}

# Runs a bash command in a throwaway container with no network. No double quotes in the command.
function Invoke-Helper {
    param(
        [Parameter(Mandatory)] [string] $Image,
        [Parameter(Mandatory)] [string[]] $Mounts,
        [Parameter(Mandatory)] [string] $Command
    )

    $arguments = @('run', '--rm', '--network', 'none', '--user', '0:0', '--entrypoint', 'bash')
    foreach ($mount in $Mounts) { $arguments += @('--volume', $mount) }
    return Invoke-Docker ($arguments + @($Image, '-eu', '-o', 'pipefail', '-c', $Command))
}

# One line per table: name, rows and an order-independent sum of the rows' hashes, in constant memory.
function Get-PostgresHash {
    param([string] $Service = 'postgres-primary')

    $tables = @((Invoke-Sql "select format('%I.%I', schemaname, tablename) from pg_tables where schemaname not in ('pg_catalog', 'information_schema') order by 1;" $Service) -split "`n")
    $query = ($tables | ForEach-Object {
            "select '$_', count(*), coalesce(sum(('x' || substr(md5(r::text), 1, 15))::bit(60)::bigint), 0) from $_ as r"
        }) -join "`nunion all`n"
    return @((Invoke-Sql "$query order by 1;" $Service) -split "`n")
}

# One line per collection of the database: name, documents and the server's own content hash (dbHash).
function Get-MongoHash {
    param([string] $Member = 'mongo1')

    $result = Invoke-Mongo @'
const d = db.getSiblingDB('parking');
const hash = d.runCommand({ dbHash: 1 }, { readPreference: 'secondaryPreferred' });
const lines = Object.keys(hash.collections).sort().map(name =>
  name + ' ' + d.getCollection(name).find().readPref('secondaryPreferred').count() + ' ' + hash.collections[name]);
print(JSON.stringify({ lines: lines }));
'@ $Member
    return @($result.lines)
}

# The availability state (dump-state.lua), the number of keys and the two streams with their groups.
function Get-RedisHash {
    param([string] $Service = 'redis-primary')

    $state = @(Invoke-RedisScript ([System.IO.File]::ReadAllText((Join-Path $PSScriptRoot 'dump-state.lua'))) $Service)
    $streams = @(Invoke-RedisScript @'
local lines = { 'dbsize ' .. redis.call('DBSIZE') }
local function field(entry, name)
  for i = 1, #entry, 2 do
    if entry[i] == name then return tostring(entry[i + 1]) end
  end
end
for _, stream in ipairs({ 'stream:domain', 'stream:occupancy' }) do
  if redis.call('EXISTS', stream) == 1 then
    local info = redis.call('XINFO', 'STREAM', stream)
    lines[#lines + 1] = stream .. ' ' .. field(info, 'length') .. ' ' .. field(info, 'last-generated-id')
    for _, group in ipairs(redis.call('XINFO', 'GROUPS', stream)) do
      lines[#lines + 1] = stream .. ' group ' .. field(group, 'name') .. ' ' .. field(group, 'pending') .. ' ' .. field(group, 'last-delivered-id')
    end
  end
end
return lines
'@ $Service)
    return @("state keys $($state.Count)", "state sha256 $(Get-TextHash ($state -join "`n"))") + $streams
}

# Null when every consumer group has read the whole of both streams and acknowledged it.
function Get-StreamBacklog {
    $left = @(Invoke-RedisScript @'
local function field(entry, name)
  for i = 1, #entry, 2 do
    if entry[i] == name then return tostring(entry[i + 1]) end
  end
end
local left = {}
for _, stream in ipairs({ 'stream:domain', 'stream:occupancy' }) do
  if redis.call('EXISTS', stream) == 1 then
    local last = field(redis.call('XINFO', 'STREAM', stream), 'last-generated-id')
    for _, group in ipairs(redis.call('XINFO', 'GROUPS', stream)) do
      if field(group, 'pending') ~= '0' or field(group, 'last-delivered-id') ~= last then
        left[#left + 1] = stream .. '/' .. field(group, 'name') .. ' pending ' .. field(group, 'pending')
      end
    end
  end
end
return left
'@ | Where-Object { $_ })
    if ($left.Count -eq 0) { return $null }
    return $left -join '; '
}

Export-ModuleMember -Variable AppServices, WorkerServices, StoreServices -Function Invoke-Docker, Invoke-Compose,
    Get-DataFingerprint, Get-ComposeProject, Invoke-Helper, Invoke-ComposeLive,
    Set-ClockOffset, Set-Lifecycle, Get-EnvValue, Get-TextHash, Wait-MongoPrimary, Wait-Until, Assert-ServicesRunning, Invoke-Sql, Invoke-Mongo,
    Invoke-RedisScript, Invoke-Redis, Get-PostgresHash, Get-MongoHash, Get-RedisHash, Get-StreamBacklog
