#Requires -Version 5.1
<#
.SYNOPSIS
    Runs one load scenario (NBomber, open model) against the stack that is up, of variant H (guide F5, step 8) or,
    with -Variant, of V-PG or V-MG (F6, step 8).
.DESCRIPTION
    The stack must be up with a dataset restored (scripts/restore.ps1). V-PG and V-MG have no stream or outbox (Q1): the
    queue is not sampled and -queue.json says so; their engines are profiled alone (pg_stat_statements for V-PG, the
    MongoDB profiler for V-MG). The events carry the time of the
    stack's simulated clock, read from the running API (F5-H-CLK), so the offset is never taken from
    deploy/.env, which goes stale. The JWT signing key comes from deploy/.env through the compose file, into the
    environment of the load container only. The result goes to results/raw/load/ as a new file, with the
    commit, the seed, the start and the sha256 of the plan; the NBomber report goes beside it. -OutputDirectory
    puts all of it elsewhere (scripts/run-scenario.ps1 gives each run its own folder).
    Without -DurationSeconds and -WarmUpSeconds the scenario runs as the specification defines it.
    Except for F1-BACKLOG, which needs the workers stopped, the queue is sampled during the run and until
    it is empty (scripts/queue-sampler.ps1, F5-QUEUE), into a file beside the result named -queue.json.
    pg_stat_statements and the MongoDB profiler cover the same run (scripts/profiling.ps1, F5-PROFILE),
    into a file named -profile.json. With the observability stack up, the Prometheus metrics of the measured
    phase go to a file named -metrics.json (scripts/metrics.ps1, F5-METRICS).
.EXAMPLE
    # Short rehearsal of E1.
    powershell -File scripts/run-load.ps1 -Scenario E1 -DurationSeconds 60 -WarmUpSeconds 10 -LatePerMille 0
.EXAMPLE
    # One step of the ramp of F1 (scripts/run-scenario.ps1 -Scenario F1-RAMP runs them all).
    powershell -File scripts/run-load.ps1 -Scenario F1-RAMP -Rate 170 -Seed 20261301
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [ValidateSet('E1', 'E2', 'E3', 'F1-BACKLOG', 'F1-RAMP', 'J1')] [string] $Scenario,
    # Sensor deliveries per second of a ramp step; only F1-RAMP takes it.
    [ValidateRange(1, 5000)] [int] $Rate,
    [int] $Seed = 20261204,   # never the datasets' own seed, 20261203: the event ids would repeat the history's
    [ValidateRange(1, 86400)] [int] $DurationSeconds,
    [ValidateRange(1, 86400)] [int] $WarmUpSeconds,
    # Events sent out of order, per thousand (default 5, the 0.5 % of the spec). A run too short for a slot to
    # report twice cannot have any: a rehearsal gives 0 and says so in its result.
    [ValidateRange(0, 1000)] [int] $LatePerMille,
    [ValidateSet('H', 'VPG', 'VMG')] [string] $Variant = 'H',
    [ValidateSet('formative', 'summative')] [string] $Kind = 'formative',
    # The connections of the databases, into -connections.json (scripts/connection-sampler.ps1, F6-READS).
    [switch] $SampleConnections,
    # The simulated instant of the first event (ISO 8601), so that two runs send the same load (J1); default a minute after now.
    [string] $Start,
    # No queue sampler and no database profiler, which cost CPU inside the quotas (J1, decision 94).
    [switch] $NoSampling,
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if ($Variant -ne 'H' -and $Scenario -eq 'F1-BACKLOG') { throw 'F1-BACKLOG needs the stream and the workers of variant H (no stream in V-PG and V-MG, Q1).' }
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root 'results\raw\load' }
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$OutputDirectory = (Resolve-Path $OutputDirectory).Path

$envFile = Join-Path $root 'deploy\.env'
$line = Get-Content $envFile | Where-Object { $_ -match '^JWT_SIGNING_KEY=' } | Select-Object -First 1
if (-not $line) { throw "JWT_SIGNING_KEY is not set in $envFile" }

# The offset the API runs with, from the container itself.
$compose = Join-Path $root "deploy\compose.$($Variant.ToLowerInvariant()).yml"
$container = (& docker compose -f $compose ps --quiet api | Select-Object -First 1)
if (-not $container) { throw 'The API is not running: restore a dataset first (scripts/restore.ps1).' }
$offset = (& docker inspect $container --format '{{range .Config.Env}}{{println .}}{{end}}' | Where-Object { $_ -like 'Clock__Offset=*' } | Select-Object -First 1)
if (-not $offset) { throw 'The API has no Clock__Offset.' }
$offset = $offset.Substring('Clock__Offset='.Length)

$commit = (& git -C $root rev-parse HEAD)
# About the code under test: results of earlier runs, not yet committed, are not changes to it.
$changes = [bool](& git -C $root status --porcelain -- . ':(exclude)results')
$output = Join-Path $OutputDirectory "$Scenario-$([DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssZ')).json"

# The generator runs in the compose service "loadgen" (2 vCPU, 2 GB; orchestration.md), on the stack's network,
# so the API is reached as https://api:8443 with the CA of the stack. The folder of the run is mounted at /results,
# over the one of the compose file.
$name = [IO.Path]::GetFileName($output)

# E2, E3 and the ramp add availability reads and session opens (F5-LOAD-MIX). A session open needs a driver, one of the driver's vehicles
# and a free slot, which the API does not list: the ids are read from the restored dataset, in a fixed order, into a file beside
# the result. Ids only, no personal data.
$poolArguments = @()
if ($Scenario -in 'E2', 'E3', 'F1-RAMP', 'J1') {
    $sql = @'
WITH v AS (
  SELECT ve.user_id, ve.id AS vehicle_id, row_number() OVER (ORDER BY ve.id) AS n
  FROM core.vehicles ve
  WHERE NOT EXISTS (SELECT 1 FROM core.sessions s WHERE s.vehicle_id = ve.id AND s.status = 'Open')),
s AS (
  SELECT sl.id AS slot_id, row_number() OVER (ORDER BY sl.id) AS n
  FROM core.slots sl
  WHERE sl.is_active AND NOT EXISTS (SELECT 1 FROM core.sessions x WHERE x.slot_id = sl.id AND x.status = 'Open'))
SELECT v.user_id, v.vehicle_id, s.slot_id FROM v JOIN s USING (n) ORDER BY n
'@
    if ($Variant -eq 'VMG') {
        # The same rows from the collections, by mongosh through the replica set (the root password stays in the container).
        & docker compose -f $compose cp (Join-Path $root 'scripts\profiling\mongo-pool.js') mongo1:/tmp/mongo-pool.js | Out-Null
        $command = 'mongosh --quiet --tls --tlsCAFile /etc/mongo/tls/ca.crt ''mongodb://mongo1,mongo2,mongo3/?replicaSet=rs0&authSource=admin'' -u root -p $MONGO_ROOT_PASSWORD --file /tmp/mongo-pool.js'
        $rows = & docker compose -f $compose exec -T mongo1 sh -c $command | Where-Object { $_ -like 'ROW*' } | ForEach-Object { $_.Substring(4) }
    }
    else {
        $rows = & docker compose -f $compose exec -T postgres-primary gosu postgres psql -d parking -X -t -A -F "`t" -c $sql
    }
    if ($LASTEXITCODE -ne 0) { throw 'Reading the pool of session opens failed.' }
    $poolFile = Join-Path $OutputDirectory "$([IO.Path]::GetFileNameWithoutExtension($output))-pool.tsv"
    [IO.File]::WriteAllLines($poolFile, [string[]]@($rows | Where-Object { $_ }), (New-Object Text.UTF8Encoding($false)))
    $poolArguments = @('--pool', "/results/$([IO.Path]::GetFileName($poolFile))")
}
$arguments = @(
    'compose', '-f', $compose, '--profile', 'load', 'run', '--rm', '--no-deps', '-T', '-v', "$($OutputDirectory):/results",
    '-e', "Clock__Offset=$offset", 'loadgen',
    '--scenario', $Scenario, '--base-url', 'https://api:8443', '--ca', '/tls/ca.crt',
    '--clock-offset', $offset, '--seed', $Seed, '--commit', $commit, '--out', "/results/$name", '--kind', $Kind)
$arguments += $poolArguments
if ($PSBoundParameters.ContainsKey('Rate')) { $arguments += @('--rate', $Rate) }
if ($Start) { $arguments += @('--start', $Start) }
if ($changes) { $arguments += '--uncommitted' }
if ($PSBoundParameters.ContainsKey('DurationSeconds')) { $arguments += @('--duration-seconds', $DurationSeconds) }
if ($PSBoundParameters.ContainsKey('WarmUpSeconds')) { $arguments += @('--warm-up-seconds', $WarmUpSeconds) }
if ($PSBoundParameters.ContainsKey('LatePerMille')) { $arguments += @('--late-per-mille', $LatePerMille) }

if ($Scenario -eq 'F1-BACKLOG') {
    & docker @arguments
    exit $LASTEXITCODE
}

. (Join-Path $PSScriptRoot 'queue-sampler.ps1')
. (Join-Path $PSScriptRoot 'profiling.ps1')
. (Join-Path $PSScriptRoot 'metrics.ps1')
. (Join-Path $PSScriptRoot 'connection-sampler.ps1')
# The whole run, warm-up included (F5-PROFILE).
if (-not $NoSampling) { Start-Profiling $root $Variant }
$sampler = if ($Variant -eq 'H' -and -not $NoSampling) { Start-QueueSampler $root }
$connections = if ($SampleConnections) { Start-ConnectionSampler $root $Variant }
try {
    & docker @arguments
    $loadExit = $LASTEXITCODE
    if (Test-Path $output) {
        if ($sampler) { Wait-QueueEmpty $sampler }
        $profileFile = Join-Path $OutputDirectory "$([IO.Path]::GetFileNameWithoutExtension($output))-profile.json"
        if (-not $NoSampling) { Save-Profile $root $profileFile $name $Variant }
        $loadEnd = [string](Get-Content $output -Raw | ConvertFrom-Json).lastEventSentAtUtc
        $loadEndMs = [DateTimeOffset]::Parse($loadEnd, [Globalization.CultureInfo]::InvariantCulture).ToUnixTimeMilliseconds()
        if ($sampler) {
            $pendingSamples = Read-QueueSamples $sampler.Mongo
            $streamSamples = Read-QueueSamples $sampler.Redis
            $queue = [ordered]@{
                run              = $name
                commit           = $commit
                loadEndedAtUtc   = $loadEnd
                pending          = Measure-Queue $pendingSamples $loadEndMs
                stream           = Measure-Queue $streamSamples $loadEndMs
                pendingSamples   = $pendingSamples
                streamSamples    = $streamSamples
            }
        }
        elseif ($Variant -eq 'H') {
            $queue = [ordered]@{ run = $name; commit = $commit; loadEndedAtUtc = $loadEnd; applicable = $false; reason = 'The queue was not sampled (-NoSampling).' }
        }
        else {
            # Q1: the event and the state of its slot are one commit; nothing waits to be projected.
            $queue = [ordered]@{
                run            = $name
                commit         = $commit
                variant        = $Variant
                loadEndedAtUtc = $loadEnd
                applicable     = $false
                reason         = 'V-PG and V-MG have no stream, outbox or projector (decision Q1): the queue does not exist.'
            }
        }
        $queueFile = Join-Path $OutputDirectory "$([IO.Path]::GetFileNameWithoutExtension($output))-queue.json"
        [IO.File]::WriteAllText($queueFile, ($queue | ConvertTo-Json -Depth 4), (New-Object Text.UTF8Encoding($false)))
        # The measured phase: the warm-up is left out. The results are on the Docker VM's clock, as Prometheus is.
        $measured = [long](1000 * (Get-Content $output -Raw | ConvertFrom-Json).durationSeconds)
        Save-Metrics (Join-Path $OutputDirectory "$([IO.Path]::GetFileNameWithoutExtension($output))-metrics.json") $name ($loadEndMs - $measured) $loadEndMs
        if ($connections) { Save-Connections $connections (Join-Path $OutputDirectory "$([IO.Path]::GetFileNameWithoutExtension($output))-connections.json") $name }
        if ($sampler) {
            Write-Host "Queue: at load end $($queue.pending.atLoadEnd), empty after $($queue.pending.secondsToEmpty) s, max $($queue.pending.max) (stream max $($queue.stream.max)). Written $queueFile"
        }
        else { Write-Host "Queue: not recorded ($($queue.reason)) Written $queueFile" }
    }
}
finally {
    if ($sampler) { Remove-QueueSampler $sampler }
    if ($connections) { Remove-ConnectionSampler $connections }
}
exit $loadExit