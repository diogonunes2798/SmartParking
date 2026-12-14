<#
.SYNOPSIS
  End-to-end smoke test of variant V-MG in the compose (F6, step 5).
.DESCRIPTION
  Proves, on the running stack: the API is ready on MongoDB alone; a park, a slot and a sensor are counted
  at once; an event is accepted, shows in availability and in the radius search, a repetition is a duplicate
  and an invalid one is kept; a session is opened, extended, closed and paid (B1), with its audit entries
  and its revenue in the same transaction; the audit log cannot be changed by the application's role; and
  with both secondaries paused no write is confirmed, so the API answers 503 each time (decision 48a).
  The driver is seeded with an insert as root inside mongo1, as smoke-vpg.ps1 does with psql.
  Run from the repository root with the stack up (the other variants down: the ports are the same):
    docker compose -f deploy/compose.vmg.yml up -d --wait
    powershell -File scripts/smoke-vmg.ps1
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
if (-not $ComposeFile) { $ComposeFile = Join-Path $PSScriptRoot '..\deploy\compose.vmg.yml' }
if (-not $CaFile) { $CaFile = Join-Path $PSScriptRoot '..\deploy\certs\ca.crt' }

. (Join-Path $PSScriptRoot 'smoke-common.ps1')

# mongosh in mongo1 as root; the password stays in the container's environment and the script goes through
# stdin, so neither reaches a command line. The last line of the output is the value the script printed.
function Invoke-Mongo([string] $Script) {
  $output = $Script | & docker compose -f $ComposeFile --env-file $EnvFile exec -T mongo1 bash -c 'mongosh --quiet --tls --tlsCAFile /etc/mongo/tls/ca.crt --host localhost --authenticationDatabase admin -u root -p $MONGO_ROOT_PASSWORD parking --file /dev/stdin'
  if ($LASTEXITCODE -ne 0) { throw "mongosh failed for: $Script" }
  return ($output -join "`n").Trim()
}

$script:SigningKey = Get-EnvValue 'JWT_SIGNING_KEY'
# The offset the API runs with, from the container itself.
$container = & docker compose -f $ComposeFile --env-file $EnvFile ps --quiet api
if (-not $container) { throw 'The API of V-MG is not running.' }
$offset = & docker inspect $container --format '{{range .Config.Env}}{{println .}}{{end}}' | Where-Object { $_ -like 'Clock__Offset=*' } | Select-Object -First 1
$script:ClockOffset = [TimeSpan]::Parse($offset.Substring('Clock__Offset='.Length), [Globalization.CultureInfo]::InvariantCulture)

Assert-That ((Invoke-Api GET '/health/ready' 'Driver').Status -eq 200) 'GET /health/ready is 200 (MongoDB over TLS, as parking_app)'
$services = @(& docker compose -f $ComposeFile --env-file $EnvFile config --services)
Assert-That (@($services | Where-Object { $_ -match 'postgres|redis' }).Count -eq 0) "the variant has no PostgreSQL or Redis ($($services -join ', '))"
Assert-That ((Invoke-Mongo 'print(rs.status().members.filter(m => m.stateStr === "PRIMARY" || m.stateStr === "SECONDARY").length)') -eq '3') 'a replica set of three nodes'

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
Assert-That ([int](Invoke-Mongo 'print(db.rejected_events.countDocuments({}))') -ge 1) 'the rejected event is kept'

$nearby = Invoke-Api GET '/api/v1/parks/nearby?lat=38.7107&lon=-9.1366&radiusM=500&sort=availability' 'Driver'
$mine = @($nearby.Body.parks | Where-Object { $_.parkId -eq $park.Body.id })
Assert-That ($nearby.Status -eq 200 -and $mine.Count -eq 1 -and $mine[0].total -eq 0 -and $mine[0].distanceM -le 1) 'GET /parks/nearby is 200 and lists the park with 0 free slots'

# Session (scenario B1). A tariff cannot start in the past (F2-TAR2): start it shortly and wait.
$tariff = Invoke-Api POST '/api/v1/tariffs' 'ParkOperator' @{ zoneId = $zoneId; validFrom = Get-UtcText 3; validTo = $null; pricePerHour = 2.00; minimumPerPeriod = 1.00; maximumPerPeriod = 15.00 }
Assert-That ($tariff.Status -eq 201) 'POST /tariffs is 201'

$driverId = [guid]::NewGuid().ToString()
$vehicleId = [guid]::NewGuid().ToString()
$paymentMethodId = [guid]::NewGuid().ToString()
# Minimal documents, with the fields the repositories read; the plate and the token are not personal data here.
Invoke-Mongo @"
db.users.insertOne({ _id: UUID('$driverId'), _rev: NumberLong(1) });
db.vehicles.insertOne({ _id: UUID('$vehicleId'), _rev: NumberLong(1), userId: UUID('$driverId'), type: 'Car' });
db.payment_methods.insertOne({ _id: UUID('$paymentMethodId'), _rev: NumberLong(1), userId: UUID('$driverId'), type: 'Card', token: 'tok_test_visa' });
"@ | Out-Null
Assert-That ((Invoke-Mongo "print(db.payment_methods.countDocuments({ userId: UUID('$driverId') }))") -eq '1') 'a driver with a vehicle and a payment method is seeded'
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

$audit = Invoke-Mongo "print(db.audit_entries.find({ entityId: UUID('$sessionId') }).sort({ occurredAt: 1, _id: 1 }).toArray().map(e => e.action).join(','))"
Assert-That ($audit -eq 'opened,extended,closed,paid') "the audit log has the four changes in order ($audit)"
$revenue = Invoke-Mongo "print(db.revenue_month.aggregate([{ `$match: { slotId: UUID('$($slot.Body.id)') } }, { `$group: { _id: null, total: { `$sum: '`$amount' } } }]).toArray().map(r => r.total.toString()).join(','))"
Assert-That ($revenue -eq '1.00' -or $revenue -eq '1') "the revenue of the payment is in the month ($revenue)"
$collections = Invoke-Mongo 'print(db.getCollectionNames().filter(n => n.includes("outbox") || n.includes("inbox")).length)'
Assert-That ($collections -eq '0') 'no outbox or inbox collection: the effects were applied by the command itself'

# The application's role may add audit entries but never change them (the role of V-MG).
$appPassword = Get-EnvValue 'MONGO_APP_PASSWORD'
$probe = "try { db.audit_entries.updateOne({}, { `$set: { action: 1 } }); print('allowed') } catch (e) { print(e.codeName) }"
# Passed by name: docker reads the value from this process's environment.
$env:SMOKE_APP_PASSWORD = $appPassword
try {
  $refused = $probe | & docker compose -f $ComposeFile --env-file $EnvFile exec -T -e SMOKE_APP_PASSWORD mongo1 bash -c 'mongosh --quiet --tls --tlsCAFile /etc/mongo/tls/ca.crt --host localhost --authenticationDatabase admin -u parking_app -p $SMOKE_APP_PASSWORD parking --file /dev/stdin'
}
finally {
  Remove-Item Env:SMOKE_APP_PASSWORD
}
Assert-That (($refused -join '').Trim() -eq 'Unauthorized') 'the application role cannot update an audit entry'

# Personal data (RNF-06, L2). The seeded driver has none (F4-SEC): this checks the route, the role,
# that the payment stays and that the audit records it. Encryption is proven by the tests.
$erase = "/api/v1/users/$driverId/personal-data"
Assert-That ((Invoke-Api DELETE $erase 'Driver' -Subject $driverId).Status -eq 403) 'DELETE personal data is 403 for the driver'
Assert-That ((Invoke-Api DELETE $erase 'Admin').Status -eq 204) 'DELETE personal data is 204 for Admin'
Assert-That ((Invoke-Mongo "print(db.payments.countDocuments({ sessionId: UUID('$sessionId') }))") -eq '1') 'the payment stays after the erasure'
Assert-That ((Invoke-Mongo "print(db.audit_entries.countDocuments({ entityId: UUID('$driverId'), action: 'erased' }))") -eq '1') 'the erasure is audited'
$ring = & docker compose -f $ComposeFile --env-file $EnvFile exec -T api bash -c 'cd /home/app/keys && ls key-*.xml | wc -l && grep -L EncryptedData key-*.xml | wc -l'
if ($LASTEXITCODE -ne 0) { throw 'could not read the key ring in the api container' }
Assert-That ([int]$ring[0] -ge 1 -and [int]$ring[1] -eq 0) "the key ring has $($ring[0]) key(s), none in clear"

# Decision 48a: with the secondaries paused no write reaches a majority, so an event is not accepted, and the
# same event sent again is not taken for a duplicate either: the first write's majority is not confirmed.
$paused = $false
try {
  & docker compose -f $ComposeFile --env-file $EnvFile pause mongo2 mongo3 | Out-Null
  if ($LASTEXITCODE -ne 0) { throw 'could not pause the secondaries' }
  $paused = $true
  $lost = @{ eventId = [guid]::NewGuid().ToString(); sensorId = $sensor.Body.id; slotId = $slot.Body.id; type = 'free'; occurredAt = Get-UtcText -0.5; sensorType = 'magnetic-v1' }
  $first = Invoke-Api POST '/api/v1/occupancy-events' 'Sensor' $lost
  $second = Invoke-Api POST '/api/v1/occupancy-events' 'Sensor' $lost
  Assert-That ($first.Status -eq 503) "an event is 503 while no majority acknowledges it ($($first.Status))"
  Assert-That ($second.Status -eq 503) "the same event again is 503, not a duplicate ($($second.Status))"
}
finally {
  if ($paused) { & docker compose -f $ComposeFile --env-file $EnvFile unpause mongo2 mongo3 | Out-Null }
}
Wait-Until { (Invoke-Api GET '/health/ready' 'Driver').Status -eq 200 } 'the API is not ready after the secondaries resumed' 120
Assert-That ((Invoke-Api POST '/api/v1/occupancy-events' 'Sensor' $lost).Status -in 200, 202) 'the event is accepted once the majority is back'

Write-Host 'SMOKE OK'
