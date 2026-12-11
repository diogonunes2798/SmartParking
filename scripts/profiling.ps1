#Requires -Version 5.1
<#
.SYNOPSIS
    pg_stat_statements and the MongoDB profiler of a measured run (F5-PROFILE): functions to dot-source, used
    by run-load.ps1 and run-f1.ps1. -Variant (default H) says which engines the variant has: H both, V-PG
    only PostgreSQL, V-MG only MongoDB (F6, step 8); the other engine's entry in the profile is null.
.DESCRIPTION
    Start-Profiling creates the pg_stat_statements extension if the restored dataset lacks it, resets its
    counters and turns the MongoDB profiler on (level 1, operations of 100 ms or more) on the primary.
    Save-Profile writes the summary to a new file and turns the profiler off. Only summaries are kept:
    the text of a PostgreSQL statement is kept only for SELECT, INSERT, UPDATE, DELETE and WITH, which
    pg_stat_statements normalises (no values); MongoDB commands are never read.
#>

function Invoke-ProfilingSql([string] $Compose, [string] $Sql) {
    # On standard input: Windows PowerShell would drop the double quotes of an argument.
    $reply = @($Sql | & docker compose -f $Compose exec -T postgres-primary gosu postgres psql -d parking -X -q -t -A -v ON_ERROR_STOP=1)
    if ($LASTEXITCODE -ne 0) { throw 'Reading pg_stat_statements failed.' }
    return ($reply -join '')
}

function Invoke-ProfilingMongo([string] $Compose, [string] $Root, [string] $Action) {
    & docker compose -f $Compose cp (Join-Path $Root 'scripts\profiling\mongo-profile.js') mongo1:/tmp/mongo-profile.js | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Copying the profiler script failed.' }
    # Through the replica set, so it runs on the primary; the root password stays inside the container.
    $command = 'mongosh --quiet --tls --tlsCAFile /etc/mongo/tls/ca.crt ''mongodb://mongo1,mongo2,mongo3/?replicaSet=rs0&authSource=admin'' -u root -p $MONGO_ROOT_PASSWORD --file /tmp/mongo-profile.js'
    $reply = @(& docker compose -f $Compose exec -T -e "PROFILE_ACTION=$Action" mongo1 sh -c $command)
    if ($LASTEXITCODE -ne 0) { throw "The MongoDB profiler ($Action) failed." }
    return (($reply | Where-Object { $_ -like '{*' }) -join '') | ConvertFrom-Json
}

function Get-ProfilingCompose([string] $Root, [string] $Variant) {
    return Join-Path $Root "deploy\compose.$($Variant.ToLowerInvariant()).yml"
}

function Start-Profiling([string] $Root, [string] $Variant = 'H') {
    $compose = Get-ProfilingCompose $Root $Variant
    if ($Variant -ne 'VMG') {
        Invoke-ProfilingSql $compose 'CREATE EXTENSION IF NOT EXISTS pg_stat_statements; SELECT pg_stat_statements_reset();' | Out-Null
    }
    if ($Variant -ne 'VPG') { Invoke-ProfilingMongo $compose $Root 'start' | Out-Null }
}

function Save-Profile([string] $Root, [string] $Path, [string] $Run, [string] $Variant = 'H') {
    $compose = Get-ProfilingCompose $Root $Variant
    $sql = @'
SELECT coalesce(json_agg(s), '[]') FROM (
  SELECT queryid::text AS queryid, calls, round(total_exec_time::numeric, 1) AS total_ms, round(mean_exec_time::numeric, 3) AS mean_ms, rows,
         CASE WHEN query ~* '^\s*(select|insert|update|delete|with)\M' THEN left(query, 500) ELSE '(utility statement)' END AS query
  FROM pg_stat_statements
  WHERE dbid = (SELECT oid FROM pg_database WHERE datname = 'parking')
  ORDER BY total_exec_time DESC LIMIT 30) s;
'@
    $statements = if ($Variant -ne 'VMG') { Invoke-ProfilingSql $compose $sql } else { $null }
    $mongo = if ($Variant -ne 'VPG') { Invoke-ProfilingMongo $compose $Root 'stop' } else { $null }
    $profile = [ordered]@{
        run              = $Run
        variant          = $Variant
        postgresPrimary  = if ($null -ne $statements) { @($statements | ConvertFrom-Json | ForEach-Object { $_ }) } else { $null }
        mongoPrimary     = $mongo
    }
    [IO.File]::WriteAllText($Path, ($profile | ConvertTo-Json -Depth 6), (New-Object Text.UTF8Encoding($false)))
    $statementCount = if ($null -ne $statements) { @($profile.postgresPrimary).Count } else { 0 }
    $shapes = if ($null -ne $mongo) { @($mongo.shapes).Count } else { 0 }
    Write-Host "Profile ($Variant): $statementCount PostgreSQL statements, $shapes slow MongoDB shapes. Written $Path"
}
