# What J1 measures (F4-J1, Q4): storage, CPU and the archive of variant H. Shared by run-j1-short.ps1 and the J1 of
# run-scenario.ps1, to be dot-sourced. The caller sets $compose (the compose file of H), $utf8 (UTF-8 without BOM) and
# $oldBefore (the UTC instant whose older summaries must not change).

$services = 'api', 'workers-1', 'workers-2', 'workers-3', 'workers-4', 'postgres-primary', 'postgres-replica',
    'mongo1', 'mongo2', 'mongo3', 'redis-primary', 'redis-replica'

function Invoke-J1Compose([string[]] $Arguments) {
    # Progress goes to stderr, which 'Stop' would turn into an error; the exit code is the signal.
    $ErrorActionPreference = 'Continue'
    $output = & docker compose -f $compose @Arguments
    if ($LASTEXITCODE -ne 0) { throw "docker compose $($Arguments -join ' ') failed with exit code $LASTEXITCODE." }
    return $output
}

function Invoke-Sql([string] $Sql) {
    # No double quotes in $Sql: Windows PowerShell does not escape them for native programs.
    $output = Invoke-J1Compose @('exec', '-T', 'postgres-primary', 'gosu', 'postgres', 'psql', '-d', 'parking', '-v', 'ON_ERROR_STOP=1', '-XtAc', $Sql)
    return ($output -join "`n").Trim()
}

function Invoke-Mongo([string] $Script) {
    # Through a file, so no quoting reaches the shell; the root password stays inside the container.
    $file = New-TemporaryFile
    try {
        [System.IO.File]::WriteAllText($file.FullName, $Script, $utf8)
        Invoke-J1Compose @('cp', $file.FullName, 'mongo1:/tmp/j1.js') | Out-Null
        $command = 'mongosh --quiet --tls --tlsCAFile /etc/mongo/tls/ca.crt --host localhost -u root -p $MONGO_ROOT_PASSWORD --authenticationDatabase admin --file /tmp/j1.js'
        $output = Invoke-J1Compose @('exec', '-T', 'mongo1', 'sh', '-c', $command)
        return (($output | Where-Object { $_ -like '{*' }) -join '') | ConvertFrom-Json
    }
    finally { Remove-Item $file.FullName -ErrorAction SilentlyContinue }
}

function Get-MongoState([string] $ReceivedSince) {
    $since = if ($ReceivedSince) { "events.countDocuments({ receivedAt: { `$gte: new Date('$ReceivedSince') } })" } else { '0' }
    return Invoke-Mongo @"
const d = db.getSiblingDB('parking');
const s = d.stats({ scale: 1, freeStorage: 1 });
const events = d.getCollection('occupancy_events');
print(JSON.stringify({
  dataSize: Number(s.dataSize), storageSize: Number(s.storageSize), freeStorageSize: Number(s.freeStorageSize),
  indexSize: Number(s.indexSize), indexFreeStorageSize: Number(s.indexFreeStorageSize),
  events: events.countDocuments({}), pending: events.countDocuments({ pending: true }),
  expiring: events.countDocuments({ expireAt: { `$ne: null } }), receivedSince: $since
}));
"@
}

function Get-DirectoryBytes([string] $Service, [string] $Path) {
    return [long](((Invoke-J1Compose @('exec', '-T', $Service, 'du', '-sb', $Path)) -join "`n") -split '\s+')[0]
}

function Get-ArchiveManifest {
    $json = Invoke-Sql "select coalesce(json_agg(json_build_object('file', file_name, 'count', document_count, 'sha256', sha256, 'state', state) order by created_at), '[]') from analytics.archive_batches"
    # Assigned first: Windows PowerShell 5.1 emits a JSON array as one object.
    $parsed = $json | ConvertFrom-Json
    return @($parsed | ForEach-Object { $_ })
}

function Get-ArchiveFiles {
    $sizes = @{}
    $lines = Invoke-J1Compose @('exec', '-T', 'workers-1', 'sh', '-c', 'if [ -d /home/app/archive ]; then cd /home/app/archive && find . -type f -printf ''%s %f\n''; fi')
    foreach ($line in @($lines)) {
        if ($line) { $size, $name = $line -split ' ', 2; $sizes[$name] = [long]$size }
    }
    return $sizes
}

function Get-Storage {
    $mongo = Get-MongoState ''
    $inUse = $mongo.storageSize - $mongo.freeStorageSize + $mongo.indexSize - $mongo.indexFreeStorageSize
    $postgres = [long](Invoke-Sql "select pg_database_size('parking')")
    $redis = Get-DirectoryBytes 'redis-primary' '/data'
    $files = Get-ArchiveFiles
    $marked = @(Get-ArchiveManifest | Where-Object { $_.state -eq 'Marked' })
    $markedBytes = [long]0
    foreach ($batch in $marked) { $markedBytes += $files[$batch.file] }
    return [ordered]@{
        takenAtUtc = [DateTimeOffset]::UtcNow.ToString('o')
        primaryTotalBytes = [long]($inUse + $postgres + $redis + $markedBytes)
        mongoInUseBytes = [long]$inUse
        mongo = $mongo
        postgresDatabaseBytes = $postgres
        redisDataBytes = $redis
        archive = [ordered]@{ markedFiles = $marked.Count; markedBytes = $markedBytes; filesOnVolume = $files.Count }
        # Every copy, with oplog, WAL and replicas: the physical total, recorded apart (Q4).
        volumeBytes = [ordered]@{
            'postgres-primary' = Get-DirectoryBytes 'postgres-primary' '/var/lib/postgresql'
            'postgres-replica' = Get-DirectoryBytes 'postgres-replica' '/var/lib/postgresql'
            mongo1 = Get-DirectoryBytes 'mongo1' '/data/db'
            mongo2 = Get-DirectoryBytes 'mongo2' '/data/db'
            mongo3 = Get-DirectoryBytes 'mongo3' '/data/db'
            'redis-primary' = Get-DirectoryBytes 'redis-primary' '/data'
            'redis-replica' = Get-DirectoryBytes 'redis-replica' '/data'
        }
    }
}

function Get-CpuMicroseconds {
    $usage = [ordered]@{}
    foreach ($service in $services) {
        $stat = Invoke-J1Compose @('exec', '-T', $service, 'cat', '/sys/fs/cgroup/cpu.stat')
        $line = @($stat | Where-Object { $_ -like 'usage_usec *' })[0]
        $usage[$service] = [long]($line -split ' ')[1]
    }
    return $usage
}

function Get-StartTimes {
    $times = [ordered]@{}
    foreach ($service in $services) {
        $id = (Invoke-J1Compose @('ps', '-q', $service)) -join ''
        $times[$service] = (& docker inspect -f '{{.State.StartedAt}} {{.RestartCount}}' $id)
    }
    return $times
}

function Get-OldSummaries {
    $json = Invoke-Sql "select coalesce(json_agg(t order by t.day), '[]') from (select to_char(period_start at time zone 'UTC', 'YYYY-MM-DD') as day, count(*) as hours, sum(occupied_seconds) as occupied_seconds, sum(transitions) as transitions from analytics.occupancy_hour where period_start < '$oldBefore' group by 1) t"
    $parsed = $json | ConvertFrom-Json
    return @($parsed | ForEach-Object { $_ })
}

# -AllowUnfinished: a batch that is not Marked (one the lifecycle was in the middle of when it stopped) is listed in
# `unfinished`, with its documents counted apart, instead of being a problem; only the Marked ones are read back.
function Test-Archive([switch] $AllowUnfinished) {
    $manifest = @(Get-ArchiveManifest)
    $unfinished = @($manifest | Where-Object { $AllowUnfinished -and $_.state -ne 'Marked' })
    $manifest = @($manifest | Where-Object { -not ($AllowUnfinished -and $_.state -ne 'Marked') })
    $temporary = Join-Path ([System.IO.Path]::GetTempPath()) "parking-j1-$([guid]::NewGuid().ToString('N'))"
    $problems = New-Object System.Collections.Generic.List[string]
    $ids = New-Object 'System.Collections.Generic.HashSet[string]'
    $documents = 0
    try {
        if ($manifest.Count -gt 0) { Invoke-J1Compose @('cp', 'workers-1:/home/app/archive', $temporary) | Out-Null }
        $sha = [System.Security.Cryptography.SHA256]::Create()
        $pattern = [regex] '"_id"\s*:\s*\{\s*"\$binary"\s*:\s*\{\s*"base64"\s*:\s*"([^"]+)"'
        foreach ($batch in $manifest) {
            if ($batch.state -ne 'Marked') { $problems.Add("$($batch.file): state $($batch.state)"); continue }
            $path = Join-Path $temporary $batch.file
            if (-not (Test-Path $path)) { $problems.Add("$($batch.file): missing"); continue }
            $content = New-Object System.IO.MemoryStream
            $stream = [System.IO.File]::OpenRead($path)
            $gzip = New-Object System.IO.Compression.GZipStream $stream, ([System.IO.Compression.CompressionMode]::Decompress)
            try { $gzip.CopyTo($content) } finally { $gzip.Dispose(); $stream.Dispose() }
            $bytes = $content.ToArray()
            $hash = -join ($sha.ComputeHash($bytes) | ForEach-Object { $_.ToString('x2') })
            $lines = @([System.Text.Encoding]::UTF8.GetString($bytes).Split([char]10) | Where-Object { $_ })
            if ($hash -ne $batch.sha256.Trim()) { $problems.Add("$($batch.file): hash differs") }
            if ($lines.Count -ne $batch.count) { $problems.Add("$($batch.file): $($lines.Count) lines, manifest $($batch.count)") }
            foreach ($line in $lines) {
                $match = $pattern.Match($line)
                if (-not $match.Success -or -not $ids.Add($match.Groups[1].Value)) { $problems.Add("$($batch.file): missing or repeated _id"); break }
            }
            $documents += $lines.Count
        }
    }
    finally {
        if (Test-Path $temporary) { Remove-Item -Recurse -Force $temporary }
    }
    return [ordered]@{
        batches = $manifest.Count; documents = $documents; distinctIds = $ids.Count; problems = @($problems | Select-Object -First 20)
        unfinished = @($unfinished | ForEach-Object { "$($_.file): $($_.state)" }); unfinishedDocuments = [long](($unfinished | Measure-Object -Property count -Sum).Sum)
    }
}

