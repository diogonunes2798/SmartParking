<#
.SYNOPSIS
  End-to-end smoke test of variant H in the compose (F3 steps 12c to 12e; sessions for the
  checkpoint of the guide).
.DESCRIPTION
  Proves, on the running stack and with the credentials the compose gives each service:
    1. the API is ready (PostgreSQL, MongoDB and Redis over TLS, each with its own role);
    2. a park, a slot and a sensor created through the API reach Redis through the outbox, the
       publisher and the configuration projector (workers, user parking_workers);
    3. an event posted through the API reaches the slot's state in Redis through MongoDB, the stream
       and the occupancy projector;
    4. the availability query answers 200 with the right count, and the radius search lists the park;
    5. a session is opened, extended, closed and paid through the API (scenario B1), with its audit
       entries in PostgreSQL and its outbox messages published and consumed from stream:domain;
    6. Redis denied nothing: ACL LOG is empty.
  There is no endpoint for users, vehicles or payment methods (F2-USR), so the script seeds the
  driver with INSERTs as the postgres OS user inside the primary.
  The tokens are minted here (HS256, the local test issuer) from JWT_SIGNING_KEY in deploy/.env.
  Run from the repository root with the stack up:
    docker compose -f deploy/compose.h.yml --env-file deploy/.env up -d --wait
    powershell -File scripts/smoke-h.ps1
#>
[CmdletBinding()]
param(
  # The certificate names "api" (and localhost); HSTS is not sent to localhost by design, so the script uses the real name.
  [string] $BaseUrl = 'https://api:8443',
  [string] $EnvFile,
  [string] $ComposeFile,
  [string] $CaFile
)

$ErrorActionPreference = 'Stop'

# Resolved here, not in the parameter defaults: $PSScriptRoot is not always set when those are evaluated.
if (-not $EnvFile) { $EnvFile = Join-Path $PSScriptRoot '..\deploy\.env' }
if (-not $ComposeFile) { $ComposeFile = Join-Path $PSScriptRoot '..\deploy\compose.h.yml' }
if (-not $CaFile) { $CaFile = Join-Path $PSScriptRoot '..\deploy\certs\ca.crt' }

function Get-EnvValue([string] $Name) {
  $line = Get-Content $EnvFile | Where-Object { $_ -match "^$Name=" } | Select-Object -First 1
  if (-not $line) { throw "$Name is not set in $EnvFile" }
  return $line.Substring($Name.Length + 1)
}

function ConvertTo-Base64Url([byte[]] $Bytes) {
  return [Convert]::ToBase64String($Bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')
}

function New-Token([string] $Role, [string] $Subject) {
  # The sessions belong to the token's subject, so the driver's calls pass the same one.
  if (-not $Subject) { $Subject = [guid]::NewGuid().ToString() }
  $now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
  $header = ConvertTo-Base64Url ([Text.Encoding]::UTF8.GetBytes('{"alg":"HS256","typ":"JWT"}'))
  $claims = [ordered]@{ sub = $Subject; role = $Role; iss = 'parking-test-issuer'; aud = 'parking-api'; iat = $now; nbf = $now; exp = $now + 600 }
  $payload = ConvertTo-Base64Url ([Text.Encoding]::UTF8.GetBytes(($claims | ConvertTo-Json -Compress)))
  $hmac = [Security.Cryptography.HMACSHA256]::new([Text.Encoding]::UTF8.GetBytes($script:SigningKey))
  $signature = ConvertTo-Base64Url ($hmac.ComputeHash([Text.Encoding]::UTF8.GetBytes("$header.$payload")))
  return "$header.$payload.$signature"
}


function Invoke-Api([string] $Method, [string] $Path, [string] $Role, $Body = $null, [string] $Subject) {
  # curl.exe (Windows 10 and later) checks the server certificate against our CA (--cacert), host name included,
  # and returns the status code of a 4xx or 5xx without failing.
  $response = New-TemporaryFile
  $payload = $null
  try {
    $arguments = @('--silent', '--show-error', '--ssl-no-revoke', '--resolve', 'api:8443:127.0.0.1', '--cacert', $CaFile, '--request', $Method,
      '--header', "Authorization: Bearer $(New-Token $Role $Subject)", '--output', $response.FullName, '--write-out', '%{http_code}')
    if ($null -ne $Body) {
      $payload = New-TemporaryFile
      [IO.File]::WriteAllText($payload.FullName, ($Body | ConvertTo-Json -Compress))
      $arguments += @('--header', 'Content-Type: application/json', '--data-binary', "@$($payload.FullName)")
    }
    $arguments += "$BaseUrl$Path"
    $status = & curl.exe @arguments
    if ($LASTEXITCODE -ne 0) { throw "curl.exe failed with exit code $LASTEXITCODE for $Method $Path" }
    $text = Get-Content -Raw $response.FullName
    $parsed = if ($text) { try { $text | ConvertFrom-Json } catch { $text } } else { $null }
    return [pscustomobject]@{ Status = [int]$status; Body = $parsed }
  }
  finally {
    Remove-Item $response.FullName -ErrorAction SilentlyContinue
    if ($payload) { Remove-Item $payload.FullName -ErrorAction SilentlyContinue }
  }
}

function Invoke-Redis([string[]] $Arguments) {
  # redis-cli inside the primary, as the default user (REDISCLI_AUTH of the service), over TLS.
  $output = & docker compose -f $ComposeFile --env-file $EnvFile exec -T redis-primary redis-cli --tls --cacert /etc/redis/tls/ca.crt @Arguments
  if ($LASTEXITCODE -ne 0) { throw "redis-cli $($Arguments -join ' ') failed" }
  return ($output -join "`n").Trim()
}

function Invoke-Sql([string] $Sql) {
  # psql inside the primary through peer authentication; no password leaves the container.
  # No double quotes in $Sql: Windows PowerShell does not escape them for native programs.
  $output = & docker compose -f $ComposeFile --env-file $EnvFile exec -T postgres-primary gosu postgres psql -d parking -v ON_ERROR_STOP=1 -XtAc $Sql
  if ($LASTEXITCODE -ne 0) { throw "psql failed for: $Sql" }
  return ($output -join "`n").Trim()
}

function Get-DomainMessages([string] $SessionId) {
  # The session's messages in stream:domain, one per messageId, ordered by occurredAt. The outbox is not
  # read: the reconciler deletes a row as soon as every consumer has recorded it.
  # Without a terminal, redis-cli prints one element per line: field name, then value.
  $lines = @((Invoke-Redis @('XRANGE', 'stream:domain', '-', '+')) -split "`n")
  $found = @{}
  for ($i = 0; $i + 7 -lt $lines.Count; $i++) {
    if ($lines[$i] -eq 'messageId' -and $lines[$i + 2] -eq 'type' -and $lines[$i + 5].Contains($SessionId)) {
      $found[$lines[$i + 1]] = [pscustomobject]@{ Id = $lines[$i + 1]; Type = $lines[$i + 3]; OccurredAt = $lines[$i + 7] }
    }
  }
  return @($found.Values | Sort-Object OccurredAt)
}

# Business instants follow the application's clock, behind the real one after a restore (F5-7A). Tokens
# keep the real time.
function Get-UtcText([double] $OffsetSeconds) {
  $clock = [TimeSpan]::Parse((Get-EnvValue 'CLOCK_OFFSET'), [Globalization.CultureInfo]::InvariantCulture)
  return [DateTimeOffset]::UtcNow.Add($clock).AddSeconds($OffsetSeconds).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'")
}

function Wait-Until([scriptblock] $Condition, [string] $Failure, [int] $Seconds = 30) {
  $deadline = [DateTime]::UtcNow.AddSeconds($Seconds)
  while (-not (& $Condition)) {
    if ([DateTime]::UtcNow -gt $deadline) { throw $Failure }
    Start-Sleep -Milliseconds 250
  }
}

function Assert-That([bool] $Condition, [string] $Message) {
  if (-not $Condition) { throw "SMOKE FAILED: $Message" }
  Write-Host "ok  $Message"
}

$script:SigningKey = Get-EnvValue 'JWT_SIGNING_KEY'
$ready = Invoke-Api GET '/health/ready' 'Driver'
Assert-That ($ready.Status -eq 200) "GET /health/ready is 200 (PostgreSQL, MongoDB and Redis over TLS, each with its own role)"

$headers = & curl.exe --silent --show-error --ssl-no-revoke --resolve api:8443:127.0.0.1 --cacert $CaFile --head "$BaseUrl/health/live"
Assert-That (($headers -join "`n") -match '(?im)^strict-transport-security: max-age=\d+') 'the API answers over HTTPS (certificate checked against our CA) with Strict-Transport-Security'

Invoke-Redis @('ACL', 'LOG', 'RESET') | Out-Null

$zoneId = [guid]::NewGuid().ToString()
$park = Invoke-Api POST '/api/v1/parks' 'ParkOperator' @{ name = 'Smoke'; latitude = 38.7107; longitude = -9.1366; capacity = 10; type = 'Garage'; operatorId = [guid]::NewGuid().ToString(); zoneId = $zoneId }
Assert-That ($park.Status -eq 201) 'POST /parks is 201'
$slot = Invoke-Api POST '/api/v1/slots' 'ParkOperator' @{ parkId = $park.Body.id; code = 'SMOKE-1'; vehicleType = 'Car' }
Assert-That ($slot.Status -eq 201) 'POST /slots is 201'
$sensor = Invoke-Api POST '/api/v1/sensors' 'ParkOperator' @{ slotId = $slot.Body.id; model = 'magnetic-v1'; firmware = '1.0.0' }
Assert-That ($sensor.Status -eq 201) 'POST /sensors is 201'

Wait-Until { (Invoke-Redis @('HGET', "slot:$($slot.Body.id)", 'parkId')) -eq $park.Body.id } 'the slot configuration did not reach Redis'
Assert-That $true 'the park and slot configuration reached Redis (outbox, publisher, configuration projector)'

# The rebuild of workers-1 sets it, also on a cold start with empty stores (spec section 7.3).
Wait-Until { (Invoke-Redis @('EXISTS', 'state:ready')) -eq '1' } 'the rebuild did not mark the state ready'
Assert-That $true 'state:ready was set by the rebuild'

$event = @{ eventId = [guid]::NewGuid().ToString(); sensorId = $sensor.Body.id; slotId = $slot.Body.id; type = 'occupied'; occurredAt = Get-UtcText -1; sensorType = 'magnetic-v1' }
$accepted = Invoke-Api POST '/api/v1/occupancy-events' 'Sensor' $event
Assert-That ($accepted.Status -eq 202) 'POST /occupancy-events is 202'

Wait-Until { (Invoke-Redis @('HGET', "slot:$($slot.Body.id)", 'state')) -eq 'occupied' } 'the event did not reach the slot state in Redis'
Assert-That $true 'the event reached the slot state in Redis (MongoDB, stream, occupancy projector)'

$availability = Invoke-Api GET "/api/v1/availability?parkId=$($park.Body.id)&vehicleType=Car" 'Driver'
Assert-That ($availability.Status -eq 200 -and $availability.Body.free.Car -eq 0) 'GET /availability is 200 with 0 free Car slots'

# Radius search (RF-04): the smoke park, at the searched position, with its slot occupied.
$nearby = Invoke-Api GET '/api/v1/parks/nearby?lat=38.7107&lon=-9.1366&radiusM=500&sort=availability' 'Driver'
$mine = @($nearby.Body.parks | Where-Object { $_.parkId -eq $park.Body.id })
Assert-That ($nearby.Status -eq 200 -and $mine.Count -eq 1 -and $mine[0].total -eq 0 -and $mine[0].distanceM -le 1) 'GET /parks/nearby is 200 and lists the park with 0 free slots'

# Session (scenario B1). A tariff cannot start in the past (F2-TAR2): start it shortly and wait.
$tariff = Invoke-Api POST '/api/v1/tariffs' 'ParkOperator' @{ zoneId = $zoneId; validFrom = Get-UtcText 3; validTo = $null; pricePerHour = 2.00; minimumPerPeriod = 1.00; maximumPerPeriod = 15.00 }
Assert-That ($tariff.Status -eq 201) 'POST /tariffs is 201'

$driverId = [guid]::NewGuid().ToString()
$vehicleId = [guid]::NewGuid().ToString()
$paymentMethodId = [guid]::NewGuid().ToString()
Invoke-Sql "BEGIN; INSERT INTO core.users (id) VALUES ('$driverId'); INSERT INTO core.vehicles (id, user_id, type) VALUES ('$vehicleId', '$driverId', 'Car'); INSERT INTO core.payment_methods (id, user_id, type, token) VALUES ('$paymentMethodId', '$driverId', 'Card', 'tok_test_visa'); COMMIT;" | Out-Null
Assert-That ((Invoke-Sql "SELECT count(*) FROM core.payment_methods WHERE user_id = '$driverId'") -eq '1') 'a driver with a vehicle and a payment method is seeded'
Start-Sleep -Seconds 5   # past the tariff's validFrom, with a margin for clock drift of the Docker VM

$opened = Invoke-Api POST '/api/v1/sessions' 'Driver' @{ slotId = $slot.Body.id; vehicleId = $vehicleId; plannedEndAt = Get-UtcText 3600 } $driverId
Assert-That ($opened.Status -eq 201 -and $opened.Body.status -eq 'Open' -and $opened.Body.tariffId -eq $tariff.Body.id) 'POST /sessions is 201, Open, with the zone tariff'
$sessionId = $opened.Body.id
$extended = Invoke-Api POST "/api/v1/sessions/$sessionId/extend" 'Driver' @{ plannedEndAt = Get-UtcText 10800 } $driverId
Assert-That ($extended.Status -eq 200) 'POST /sessions/{id}/extend is 200'
$closed = Invoke-Api POST "/api/v1/sessions/$sessionId/close" 'Driver' @{ paymentMethodId = $null } $driverId
Assert-That ($closed.Status -eq 200 -and $closed.Body.status -eq 'Closed' -and $closed.Body.amount -eq 1.00) 'POST /sessions/{id}/close is 200, Closed, amount 1.00 (the minimum)'
$paid = Invoke-Api POST "/api/v1/sessions/$sessionId/payment" 'Driver' @{ paymentMethodId = $paymentMethodId } $driverId
Assert-That ($paid.Status -eq 200 -and $paid.Body.status -eq 'Paid') 'POST /sessions/{id}/payment is 200, Paid'
$read = Invoke-Api GET "/api/v1/sessions/$sessionId" 'Driver' $null $driverId
Assert-That ($read.Status -eq 200 -and $read.Body.status -eq 'Paid') 'GET /sessions/{id} is 200, Paid'

$audit = Invoke-Sql "SELECT string_agg(action, ',' ORDER BY occurred_at) FROM audit.entries WHERE entity_id = '$sessionId'"
Assert-That ($audit -eq 'opened,extended,closed,paid') "the audit log has the four changes in order ($audit)"
Wait-Until { @(Get-DomainMessages $sessionId).Count -eq 4 } 'the four session messages did not reach stream:domain'
$messages = @(Get-DomainMessages $sessionId)
$types = $messages.Type -join ','
Assert-That ($types -eq 'sessions.opened,sessions.extended,sessions.closed,sessions.paid') "the four session messages were published to stream:domain ($types)"
$ids = ($messages | ForEach-Object { "'$($_.Id)'" }) -join ','
Wait-Until { (Invoke-Sql "SELECT count(*) FROM messaging.inbox WHERE consumer IN ('configuration', 'revenue') AND message_id IN ($ids)") -eq '8' } 'the session messages were not consumed by both consumers'
Assert-That $true 'both consumers of stream:domain recorded the four messages in their inbox'
$revenue = Invoke-Sql "SELECT sum(amount) FROM analytics.revenue_month WHERE slot_id = '$($slot.Body.id)'"
Assert-That ($revenue -eq '1.00') "the revenue projector added the payment once to the month ($revenue)"

# Personal data (RNF-06, L2). The seeded driver has none (F4-SEC): this checks the route, the role,
# that the payment stays and that the audit records it. Encryption is proven by the tests.
$erase = "/api/v1/users/$driverId/personal-data"
Assert-That ((Invoke-Api DELETE $erase 'Driver' -Subject $driverId).Status -eq 403) 'DELETE personal data is 403 for the driver'
Assert-That ((Invoke-Api DELETE $erase 'Admin').Status -eq 204) 'DELETE personal data is 204 for Admin'
Assert-That ((Invoke-Sql "SELECT count(*) FROM core.payments WHERE session_id = '$sessionId'") -eq '1') 'the payment stays after the erasure'
Assert-That ((Invoke-Sql "SELECT count(*) FROM audit.entries WHERE entity_id = '$driverId' AND action = 'erased'") -eq '1') 'the erasure is audited'
# The key ring of Data Protection is on its volume, with every key encrypted.
$ring = & docker compose -f $ComposeFile --env-file $EnvFile exec -T api bash -c 'cd /home/app/keys && ls key-*.xml | wc -l && grep -L EncryptedData key-*.xml | wc -l'
if ($LASTEXITCODE -ne 0) { throw 'could not read the key ring in the api container' }
Assert-That ([int]$ring[0] -ge 1 -and [int]$ring[1] -eq 0) "the key ring has $($ring[0]) key(s), none in clear"

Start-Sleep -Seconds 6   # one republisher round (5 s) and the reconcilers run their Redis commands too
$denied = Invoke-Redis @('ACL', 'LOG')
Assert-That ([string]::IsNullOrWhiteSpace($denied)) 'ACL LOG is empty: Redis denied no command to the API or the workers'

Write-Host 'SMOKE OK'
