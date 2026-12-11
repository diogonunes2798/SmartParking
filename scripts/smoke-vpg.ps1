<#
.SYNOPSIS
  End-to-end smoke test of variant V-PG in the compose (F6, step 3).
.DESCRIPTION
  Proves, on the running stack: the API is ready on PostgreSQL alone; a park, a slot and a sensor are
  counted at once; an event is accepted, shows in availability and in the radius search, a repetition is a
  duplicate and an invalid one is kept; a session is opened, extended, closed and paid (B1), with its
  audit entries and its revenue in the same transaction, and no outbox or inbox row.
  The driver is seeded with INSERTs as the postgres OS user inside the primary, as in smoke-h.ps1.
  Run from the repository root with the stack up (variant H down: the ports are the same):
    docker compose -f deploy/compose.vpg.yml up -d --wait
    powershell -File scripts/smoke-vpg.ps1
#>
[CmdletBinding()]
param(
  [string] $BaseUrl = 'https://api:8443',
  [string] $EnvFile,
  [string] $ComposeFile,
  [string] $CaFile
)

$ErrorActionPreference = 'Stop'

if (-not $EnvFile) { $EnvFile = Join-Path $PSScriptRoot '..\deploy\.env' }
if (-not $ComposeFile) { $ComposeFile = Join-Path $PSScriptRoot '..\deploy\compose.vpg.yml' }
if (-not $CaFile) { $CaFile = Join-Path $PSScriptRoot '..\deploy\certs\ca.crt' }

. (Join-Path $PSScriptRoot 'smoke-common.ps1')

$script:SigningKey = Get-EnvValue 'JWT_SIGNING_KEY'
# The offset the API runs with, from the container itself.
$container = & docker compose -f $ComposeFile --env-file $EnvFile ps --quiet api
if (-not $container) { throw 'The API of V-PG is not running.' }
$offset = & docker inspect $container --format '{{range .Config.Env}}{{println .}}{{end}}' | Where-Object { $_ -like 'Clock__Offset=*' } | Select-Object -First 1
$script:ClockOffset = [TimeSpan]::Parse($offset.Substring('Clock__Offset='.Length), [Globalization.CultureInfo]::InvariantCulture)

Assert-That ((Invoke-Api GET '/health/ready' 'Driver').Status -eq 200) 'GET /health/ready is 200 (PostgreSQL over TLS, as parking_app)'
$services = @(& docker compose -f $ComposeFile --env-file $EnvFile config --services)
Assert-That (@($services | Where-Object { $_ -match 'mongo|redis' }).Count -eq 0) "the variant has no MongoDB or Redis ($($services -join ', '))"
Assert-That ((Invoke-Sql "SELECT count(*) FROM pg_stat_replication WHERE sync_state = 'sync'") -eq '1') 'one synchronous replica'

$zoneId = [guid]::NewGuid().ToString()
$park = Invoke-Api POST '/api/v1/parks' 'ParkOperator' @{ name = 'Smoke'; latitude = 38.7107; longitude = -9.1366; capacity = 10; type = 'Garage'; operatorId = [guid]::NewGuid().ToString(); zoneId = $zoneId }
Assert-That ($park.Status -eq 201) 'POST /parks is 201'
$slot = Invoke-Api POST '/api/v1/slots' 'ParkOperator' @{ parkId = $park.Body.id; code = 'SMOKE-1'; vehicleType = 'Car' }
Assert-That ($slot.Status -eq 201) 'POST /slots is 201'
$sensor = Invoke-Api POST '/api/v1/sensors' 'ParkOperator' @{ slotId = $slot.Body.id; model = 'magnetic-v1'; firmware = '1.0.0' }
Assert-That ($sensor.Status -eq 201) 'POST /sensors is 201'
$before = Invoke-Api GET "/api/v1/availability?parkId=$($park.Body.id)&vehicleType=Car" 'Driver'
Assert-That ($before.Status -eq 200 -and $before.Body.free.Car -eq 1) 'the new slot is counted as free at once'

$event = @{ eventId = [guid]::NewGuid().ToString(); sensorId = $sensor.Body.id; slotId = $slot.Body.id; type = 'occupied'; occurredAt = Get-UtcText -1; sensorType = 'magnetic-v1' }
Assert-That ((Invoke-Api POST '/api/v1/occupancy-events' 'Sensor' $event).Status -eq 202) 'POST /occupancy-events is 202'
$after = Invoke-Api GET "/api/v1/availability?parkId=$($park.Body.id)&vehicleType=Car" 'Driver'
Assert-That ($after.Body.free.Car -eq 0) 'the event shows in availability as soon as it is answered'
Assert-That ((Invoke-Api POST '/api/v1/occupancy-events' 'Sensor' $event).Status -eq 200) 'the same event again is 200 (duplicate)'
$bad = @{ eventId = [guid]::NewGuid().ToString(); slotId = $slot.Body.id }
Assert-That ((Invoke-Api POST '/api/v1/occupancy-events' 'Sensor' $bad).Status -eq 400) 'an event with missing fields is 400'
Assert-That ([int](Invoke-Sql "SELECT count(*) FROM ingest.rejected_events") -ge 1) 'the rejected event is kept'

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
$outbox = Invoke-Sql 'SELECT (SELECT count(*) FROM messaging.outbox) + (SELECT count(*) FROM messaging.inbox)'
Assert-That ($outbox -eq '0') 'no outbox or inbox row: the effects were applied by the command itself'
$revenue = Invoke-Sql "SELECT sum(amount) FROM analytics.revenue_month WHERE slot_id = '$($slot.Body.id)'"
Assert-That ($revenue -eq '1.00') "the revenue of the payment is in the month ($revenue)"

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

Write-Host 'SMOKE OK'
