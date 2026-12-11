#Requires -Version 5.1
<#
.SYNOPSIS
    The queue of variant H during a load run (F5-QUEUE): functions to dot-source, used by run-load.ps1.
.DESCRIPTION
    Two sampler containers on the stack's network, outside the system's quotas, read once a second: the
    events MongoDB accepted and the projector has not applied (pending: true, the queue of E2 and E3), and
    the lag plus pending of the occupancy group on stream:occupancy, for information. The timestamps come
    from the Docker VM's clock, the same one the load generator reads.
#>

function Get-QueueSecret([string] $Root, [string] $Name) {
    $line = Get-Content (Join-Path $Root 'deploy\.env') | Where-Object { $_ -match "^$Name=" } | Select-Object -First 1
    if (-not $line) { throw "$Name is not set in deploy/.env" }
    return $line.Substring($Name.Length + 1)
}

function Start-QueueSampler([string] $Root) {
    $compose = Join-Path $Root 'deploy\compose.h.yml'
    $config = (& docker compose -f $compose config --format json | Out-String) | ConvertFrom-Json
    $network = $config.networks.parking.name
    $authority = (Join-Path $Root 'deploy\certs\ca.crt') + ':/ca.crt:ro'
    $suffix = [Guid]::NewGuid().ToString('N').Substring(0, 8)
    $sampler = [pscustomobject]@{ Mongo = "parking-queue-mongo-$suffix"; Redis = "parking-queue-redis-$suffix" }

    # Single quotes only inside the programs: Windows PowerShell drops the double quotes of an argument.
    $mongo = @'
const uri = 'mongodb://parking_app:' + encodeURIComponent(process.env.MONGO_APP_PASSWORD) + '@mongo1,mongo2,mongo3/?replicaSet=rs0&tls=true&authSource=admin&tlsCAFile=/ca.crt';
const events = new Mongo(uri).getDB('parking').getCollection('occupancy_events');
while (true) { print(Date.now() + ' ' + events.countDocuments({ pending: true })); sleep(1000); }
'@
    $redis = @'
while true; do
  now=$(date +%s%3N)
  reply=$(redis-cli -h redis-primary --tls --cacert /ca.crt XINFO GROUPS stream:occupancy)
  lag=$(printf '%s\n' $reply | sed -n '/^lag$/{n;p;}')
  pending=$(printf '%s\n' $reply | sed -n '/^pending$/{n;p;}')
  echo $now $(( ${lag:-0} + ${pending:-0} ))
  sleep 1
done
'@

    # The secrets reach the containers by name (-e NAME), never on a command line.
    $env:MONGO_APP_PASSWORD = Get-QueueSecret $Root 'MONGO_APP_PASSWORD'
    $env:REDISCLI_AUTH = Get-QueueSecret $Root 'REDIS_PASSWORD'
    try {
        & docker run --detach --name $sampler.Mongo --cpus 0.5 --memory 512m --network $network -v $authority -e MONGO_APP_PASSWORD $config.services.mongo1.image mongosh --quiet --nodb --eval ($mongo -replace "`r", '') | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Starting the MongoDB sampler failed.' }
        & docker run --detach --name $sampler.Redis --cpus 0.25 --memory 128m --network $network -v $authority -e REDISCLI_AUTH $config.services.'redis-primary'.image sh -c ($redis -replace "`r", '') | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Starting the Redis sampler failed.' }
    }
    catch {
        # A container that failed to start still exists.
        Remove-QueueSampler $sampler
        throw
    }
    finally {
        Remove-Item Env:MONGO_APP_PASSWORD, Env:REDISCLI_AUTH -ErrorAction SilentlyContinue
    }

    return $sampler
}

function Read-QueueSamples([string] $Container) {
    $samples = New-Object System.Collections.Generic.List[object]
    foreach ($line in @(& docker logs $Container)) {
        if ($line -match '^(\d{13}) (\d+)$') { $samples.Add([pscustomobject]@{ atMs = [long]$Matches[1]; depth = [long]$Matches[2] }) }
    }
    return , $samples.ToArray()
}

function Remove-QueueSampler($Sampler) {
    # One at a time, and quietly: after a failed start one of them may not exist.
    foreach ($container in $Sampler.Mongo, $Sampler.Redis) {
        if (& docker ps --all --quiet --filter "name=^$container$") { & docker rm --force $container | Out-Null }
    }
}

# Waits until the accepted events are all applied (a sample at zero taken after the call), or until the limit.
function Wait-QueueEmpty($Sampler, [int] $LimitSeconds = 120) {
    $from = $null
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ($watch.Elapsed.TotalSeconds -lt $LimitSeconds) {
        $samples = Read-QueueSamples $Sampler.Mongo
        if ($samples.Count -gt 0) {
            if (-not $from) { $from = $samples[-1].atMs }
            elseif ($samples[-1].atMs -gt $from -and $samples[-1].depth -eq 0) { return }
        }
        Start-Sleep -Seconds 1
    }
}

# What the samples say about the end of the load: the depth then (the first sample at or after it), how long the queue took to
# reach zero from that instant (null if it did not while it was sampled) and the largest depth of the whole run.
function Measure-Queue([object[]] $Samples, [long] $LoadEndMs) {
    $after = @($Samples | Where-Object { $_.atMs -ge $LoadEndMs })
    $empty = $after | Where-Object { $_.depth -eq 0 } | Select-Object -First 1
    $max = $null
    if ($Samples.Count -gt 0) { $max = ($Samples | Measure-Object -Property depth -Maximum).Maximum }
    return [ordered]@{
        atLoadEnd      = if ($after.Count -gt 0) { $after[0].depth } else { $null }
        secondsToEmpty = if ($empty) { [Math]::Round(($empty.atMs - $LoadEndMs) / 1000.0, 1) } else { $null }
        max            = $max
        samples        = $Samples.Count
    }
}
