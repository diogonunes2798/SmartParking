#Requires -Version 5.1
<#
.SYNOPSIS
    The connections of the databases during a load run (F6-READS): functions to dot-source, used by run-load.ps1
    -SampleConnections. For formative runs only.
.DESCRIPTION
    Sampler containers on the stack's network, outside the system's quotas, as in scripts/queue-sampler.ps1 (which
    this file needs dot-sourced first): every 5 s, the client backends of the parking database in pg_stat_activity
    (H and V-PG) and serverStatus().connections of the MongoDB primary (H and V-MG). Each sample opens or holds
    connections of its own: the PostgreSQL count leaves its own backend out, but that backend takes one of
    max_connections; the MongoDB count includes the sampler, the monitoring of the drivers and the replica set.
#>

function Start-ConnectionSampler([string] $Root, [string] $Variant) {
    $compose = Join-Path $Root "deploy\compose.$($Variant.ToLowerInvariant()).yml"
    $config = (& docker compose -f $compose config --format json | Out-String) | ConvertFrom-Json
    $network = $config.networks.parking.name
    $authority = (Join-Path $Root 'deploy\certs\ca.crt') + ':/ca.crt:ro'
    $suffix = [Guid]::NewGuid().ToString('N').Substring(0, 8)
    # Assigned first: Windows PowerShell 5.1 does not take two "if" values in a hash literal.
    $postgresName = if ($Variant -ne 'VMG') { "parking-connections-postgres-$suffix" }
    $mongoName = if ($Variant -ne 'VPG') { "parking-connections-mongo-$suffix" }
    $sampler = [pscustomobject]@{ Postgres = $postgresName; Mongo = $mongoName }

    # Single quotes only inside the programs: Windows PowerShell drops the double quotes of an argument.
    $postgres = @'
export PGSSLMODE=verify-full PGSSLROOTCERT=/ca.crt
while true; do
psql -h postgres-primary -U postgres -d parking -X -q -t -A <<'SQL'
SELECT (extract(epoch FROM clock_timestamp()) * 1000)::bigint || ' ' || count(*) || ' ' || count(*) FILTER (WHERE state = 'active') || ' ' || current_setting('max_connections')
FROM pg_stat_activity WHERE datname = 'parking' AND backend_type = 'client backend' AND pid <> pg_backend_pid();
SQL
sleep 5
done
'@
    $mongo = @'
const uri = 'mongodb://root:' + encodeURIComponent(process.env.MONGO_ROOT_PASSWORD) + '@mongo1,mongo2,mongo3/?replicaSet=rs0&tls=true&authSource=admin&tlsCAFile=/ca.crt';
const admin = new Mongo(uri).getDB('admin');
while (true) { const c = admin.serverStatus().connections; print(Date.now() + ' ' + Number(c.current) + ' ' + Number(c.active) + ' ' + (Number(c.current) + Number(c.available))); sleep(5000); }
'@

    # The secrets reach the containers by name (-e NAME), never on a command line.
    $env:PGPASSWORD = Get-QueueSecret $Root 'POSTGRES_PASSWORD'
    $env:MONGO_ROOT_PASSWORD = Get-QueueSecret $Root 'MONGO_ROOT_PASSWORD'
    try {
        if ($sampler.Postgres) {
            & docker run --detach --name $sampler.Postgres --cpus 0.25 --memory 128m --network $network -v $authority -e PGPASSWORD $config.services.'postgres-primary'.image sh -c ($postgres -replace "`r", '') | Out-Null
            if ($LASTEXITCODE -ne 0) { throw 'Starting the PostgreSQL connection sampler failed.' }
        }
        if ($sampler.Mongo) {
            & docker run --detach --name $sampler.Mongo --cpus 0.5 --memory 512m --network $network -v $authority -e MONGO_ROOT_PASSWORD $config.services.mongo1.image mongosh --quiet --nodb --eval ($mongo -replace "`r", '') | Out-Null
            if ($LASTEXITCODE -ne 0) { throw 'Starting the MongoDB connection sampler failed.' }
        }
    }
    catch {
        Remove-ConnectionSampler $sampler
        throw
    }
    finally {
        Remove-Item Env:PGPASSWORD, Env:MONGO_ROOT_PASSWORD -ErrorAction SilentlyContinue
    }

    return $sampler
}

# The samples of one sampler: connections open, connections at work and the limit of the server.
function Read-ConnectionSamples([string] $Container) {
    $samples = New-Object System.Collections.Generic.List[object]
    foreach ($line in @(& docker logs $Container)) {
        if ($line -match '^(\d{13}) (\d+) (\d+) (\d+)$') {
            $samples.Add([pscustomobject]@{ atMs = [long]$Matches[1]; open = [long]$Matches[2]; active = [long]$Matches[3]; limit = [long]$Matches[4] })
        }
    }
    return , $samples.ToArray()
}

function Save-Connections($Sampler, [string] $Path, [string] $Run) {
    $record = [ordered]@{ run = $Run; intervalSeconds = 5 }
    foreach ($engine in 'Postgres', 'Mongo') {
        if (-not $Sampler.$engine) { continue }
        $samples = Read-ConnectionSamples $Sampler.$engine
        if ($samples.Count -eq 0) { throw "The $engine connection sampler recorded nothing." }
        $record[$engine.ToLowerInvariant()] = [ordered]@{
            maxOpen   = ($samples | Measure-Object -Property open -Maximum).Maximum
            maxActive = ($samples | Measure-Object -Property active -Maximum).Maximum
            limit     = $samples[0].limit
            samples   = $samples
        }
    }
    [IO.File]::WriteAllText($Path, ($record | ConvertTo-Json -Depth 4), (New-Object Text.UTF8Encoding($false)))
    Write-Host "Connections: written $Path"
}

function Remove-ConnectionSampler($Sampler) {
    foreach ($container in $Sampler.Postgres, $Sampler.Mongo) {
        if ($container -and (& docker ps --all --quiet --filter "name=^$container$")) { & docker rm --force $container | Out-Null }
    }
}
