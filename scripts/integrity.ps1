#Requires -Version 5.1
<#
.SYNOPSIS
    The integrity check of a measured run (F5-STEP10; F6, step 8: the three variants): functions to dot-source, used by
    run-scenario.ps1.
.DESCRIPTION
    Get-IntegrityCounts is taken before the load and Test-Integrity after it, once the measured window is
    closed. Nothing here runs while the load does. The checks: every accepted event is stored and every
    invalid one rejected; nothing is pending, unpublished or unread; the sessions the API accepted exist;
    the availability state in Redis is the latest stored event of every slot and its counters add up; and
    no container of the stack stopped, restarted or ran out of memory.
#>

# The caller sets the variant (Set-Variant) after dot-sourcing this file.
Import-Module (Join-Path $PSScriptRoot 'snapshot\Snapshot.psm1') -Force
. (Join-Path $PSScriptRoot 'profiling.ps1')   # Invoke-ProfilingSql

function Invoke-IntegrityMongo([string] $Action) {
    Invoke-Compose @('cp', (Join-Path $PSScriptRoot 'integrity\mongo-state.js'), 'mongo1:/tmp/mongo-state.js') | Out-Null
    # Through the replica set, so it reads the primary; the root password stays inside the container.
    $command = 'mongosh --quiet --tls --tlsCAFile /etc/mongo/tls/ca.crt ''mongodb://mongo1,mongo2,mongo3/?replicaSet=rs0&authSource=admin'' -u root -p $MONGO_ROOT_PASSWORD --file /tmp/mongo-state.js'
    return @(Invoke-Compose @('exec', '-T', '-e', "INTEGRITY_ACTION=$Action", 'mongo1', 'sh', '-c', $command))
}

function Invoke-IntegrityRedis([string[]] $Arguments) {
    $env:REDISCLI_AUTH = Get-EnvValue 'REDIS_PASSWORD'
    try { return @(Invoke-Compose (@('exec', '-T', '-e', 'REDISCLI_AUTH', 'redis-primary', 'redis-cli', '--tls', '--cacert', '/etc/redis/tls/ca.crt') + $Arguments)) }
    finally { Remove-Item Env:REDISCLI_AUTH -ErrorAction SilentlyContinue }
}

# Messages of each consumer group not read or not acknowledged. The reply is flat: field, value, ...
function Get-UnreadMessages([string] $Stream) {
    $reply = @(Invoke-IntegrityRedis @('XINFO', 'GROUPS', $Stream))
    $unread = [long]0
    for ($i = 0; $i + 1 -lt $reply.Count; $i += 2) {
        if ($reply[$i] -in 'pending', 'lag' -and $reply[$i + 1]) { $unread += [long]$reply[$i + 1] }
    }
    return $unread
}

# The lines of a query run by psql in the primary, one per row.
function Invoke-IntegritySql([string] $Sql) {
    $compose = Join-Path (Get-RepositoryRoot) "deploy\compose.$((Get-Variant).ToLowerInvariant()).yml"
    # On standard input: Windows PowerShell would drop the double quotes of an argument.
    $reply = @($Sql | & docker compose -f $compose exec -T postgres-primary gosu postgres psql -d parking -X -q -t -A -v ON_ERROR_STOP=1)
    if ($LASTEXITCODE -ne 0) { throw 'A query of the integrity check failed.' }
    return $reply
}

# Counts before and after the load. V-PG and V-MG have no outbox, no pending flag and no stream (decision Q1):
# those counts are null and their checks are recorded as not applicable.
function Get-IntegrityCounts {
    switch (Get-Variant) {
        'H' {
            $mongo = (@(Invoke-IntegrityMongo 'counts') | Where-Object { $_ -like '{*' }) -join '' | ConvertFrom-Json
            $sql = 'SELECT (SELECT count(*) FROM core.sessions) || '' '' || (SELECT count(*) FROM messaging.outbox WHERE published_at IS NULL);'
            $postgres = (Invoke-ProfilingSql (Join-Path (Get-RepositoryRoot) 'deploy\compose.h.yml') $sql) -split ' '
            return [pscustomobject]@{
                events         = [long]$mongo.events
                pending        = [long]$mongo.pending
                rejected       = [long]$mongo.rejected
                sessions       = [long]$postgres[0]
                outboxPending  = [long]$postgres[1]
                unreadMessages = (Get-UnreadMessages 'stream:occupancy') + (Get-UnreadMessages 'stream:domain')
            }
        }
        'VPG' {
            $row = (@(Invoke-IntegritySql 'SELECT (SELECT count(*) FROM ingest.occupancy_events) || '' '' || (SELECT count(*) FROM ingest.rejected_events) || '' '' || (SELECT count(*) FROM core.sessions);') -join '') -split ' '
            return [pscustomobject]@{ events = [long]$row[0]; pending = $null; rejected = [long]$row[1]; sessions = [long]$row[2]; outboxPending = $null; unreadMessages = $null }
        }
        'VMG' {
            $mongo = (@(Invoke-IntegrityMongo 'counts') | Where-Object { $_ -like '{*' }) -join '' | ConvertFrom-Json
            return [pscustomobject]@{ events = [long]$mongo.events; pending = $null; rejected = [long]$mongo.rejected; sessions = [long]$mongo.sessions; outboxPending = $null; unreadMessages = $null }
        }
    }
}

function New-Check([string] $Name, $Expected, $Actual) {
    return [ordered]@{ check = $Name; expected = $Expected; actual = $Actual; passed = ($Expected -eq $Actual) }
}

# A check that does not exist in the variant is kept in the record, with the reason, and neither passes nor fails.
function New-NotApplicable([string] $Name, [string] $Reason) {
    return [ordered]@{ check = $Name; expected = $null; actual = $null; passed = $true; applicable = $false; reason = $Reason }
}

$script:NoBus = 'V-PG and V-MG have no outbox, no pending flag, no stream and no Redis state (decision Q1).'

# The availability state in Redis against the latest stored event of every slot, and its counters.
# In V-PG and V-MG the state is in the same store as the events and written in the same transaction (the table
# or collection slot_state): the check is weaker than H's, where two stores and a script keep it. It still
# exercises the ordering rule when late events are sent.
function Test-AvailabilityState {
    $redis = @()
    switch (Get-Variant) {
        'H' {
            $stored = @(Invoke-IntegrityMongo 'state' | Where-Object { $_ -match '^[0-9a-f-]{36} ' })
            Invoke-Compose @('cp', (Join-Path $PSScriptRoot 'integrity\redis-state.lua'), 'redis-primary:/tmp/redis-state.lua') | Out-Null
            $redis = @(Invoke-IntegrityRedis @('--eval', '/tmp/redis-state.lua') | Where-Object { $_ })
            $state = @($redis | Where-Object { $_ -match '^[0-9a-f-]{36} ' })
        }
        'VPG' {
            # The latest event of a slot: newest occurred_at and, on a tie, the greater event_id (the rule of occupancy.lua).
            $stored = @(Invoke-IntegritySql 'SELECT DISTINCT ON (slot_id) slot_id || '' '' || event_id || '' '' || type FROM ingest.occupancy_events ORDER BY slot_id, occurred_at DESC, event_id DESC' | Where-Object { $_ -match '^[0-9a-f-]{36} ' })
            $state = @(Invoke-IntegritySql 'SELECT slot_id || '' '' || event_id || '' '' || state FROM ingest.slot_state' | Where-Object { $_ -match '^[0-9a-f-]{36} ' })
        }
        'VMG' {
            $stored = @(Invoke-IntegrityMongo 'state' | Where-Object { $_ -match '^[0-9a-f-]{36} ' })
            $state = @(Invoke-IntegrityMongo 'slot-state' | Where-Object { $_ -match '^[0-9a-f-]{36} ' })
        }
    }
    if ($stored.Count -eq 0 -or $state.Count -eq 0) { throw 'The state check read nothing.' }
    # A slot that differs gives one line on each side: count slots, not lines.
    $different = @(Compare-Object -ReferenceObject $stored -DifferenceObject $state | ForEach-Object { $_.InputObject.Substring(0, 36) } | Select-Object -Unique).Count
    New-Check 'slotsCompared' $stored.Count $state.Count
    New-Check 'slotsWhoseStateDiffers' 0 $different
    if ((Get-Variant) -eq 'H') { New-Check 'availabilityCountersThatDiffer' 0 @($redis | Where-Object { $_ -like 'mismatch *' }).Count }
    else { New-NotApplicable 'availabilityCountersThatDiffer' 'Availability is counted per query from the slot states (decision 49a): there are no counters to compare.' }
}

# $Report is the result file of the load, $Before the counts taken before it.
function Test-Integrity($Report, $Before) {
    # The queues drain by themselves; what is still there after a minute is a failure.
    $deadline = [DateTime]::UtcNow.AddSeconds(60)
    while ($true) {
        $after = Get-IntegrityCounts
        if ((Get-Variant) -ne 'H') { break }
        if (($after.pending + $after.outboxPending + $after.unreadMessages) -eq 0 -or [DateTime]::UtcNow -gt $deadline) { break }
        Start-Sleep -Seconds 5
    }

    $kinds = $Report.byKind
    $checks = New-Object System.Collections.Generic.List[object]
    $checks.Add((New-Check 'storedEvents' ($kinds.Valid.sent + $kinds.Late.sent) ($after.events - $Before.events)))
    $checks.Add((New-Check 'rejectedEvents' $kinds.Invalid.sent ($after.rejected - $Before.rejected)))
    $checks.Add((New-Check 'openedSessions' $kinds.SessionOpen.asExpected ($after.sessions - $Before.sessions)))
    if ((Get-Variant) -eq 'H') {
        $checks.Add((New-Check 'pendingEvents' 0 $after.pending))
        $checks.Add((New-Check 'unpublishedOutbox' 0 $after.outboxPending))
        $checks.Add((New-Check 'unreadMessages' 0 $after.unreadMessages))
    }
    else {
        foreach ($name in 'pendingEvents', 'unpublishedOutbox', 'unreadMessages') { $checks.Add((New-NotApplicable $name $script:NoBus)) }
    }

    foreach ($check in Test-AvailabilityState) { $checks.Add($check) }

    $broken = New-Object System.Collections.Generic.List[string]
    foreach ($service in @(Get-Engines) + @(Get-Applications)) {
        try { Assert-Running @($service) } catch { $broken.Add($_.Exception.Message) }
    }
    $checks.Add((New-Check 'containersStoppedRestartedOrOutOfMemory' '' ($broken -join ' ')))

    return , $checks.ToArray()
}
