<#
.SYNOPSIS
  End-to-end smoke test of variant H in the compose (F3 steps 12c to 12e).
.DESCRIPTION
  Proves, on the running stack and with the credentials the compose gives each service:
    1. the API is ready (PostgreSQL, MongoDB and Redis over TLS, each with its own role);
    2. a park, a slot and a sensor created through the API reach Redis through the outbox, the
       publisher and the configuration projector (workers, user parking_workers);
    3. an event posted through the API reaches the slot's state in Redis through MongoDB, the stream
       and the occupancy projector;
    4. the availability query answers 200 with the right count;
    5. Redis denied nothing: ACL LOG is empty.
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

function New-Token([string] $Role) {
  $now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
  $header = ConvertTo-Base64Url ([Text.Encoding]::UTF8.GetBytes('{"alg":"HS256","typ":"JWT"}'))
  $claims = [ordered]@{ sub = [guid]::NewGuid().ToString(); role = $Role; iss = 'parking-test-issuer'; aud = 'parking-api'; iat = $now; nbf = $now; exp = $now + 600 }
  $payload = ConvertTo-Base64Url ([Text.Encoding]::UTF8.GetBytes(($claims | ConvertTo-Json -Compress)))
  $hmac = [Security.Cryptography.HMACSHA256]::new([Text.Encoding]::UTF8.GetBytes($script:SigningKey))
  $signature = ConvertTo-Base64Url ($hmac.ComputeHash([Text.Encoding]::UTF8.GetBytes("$header.$payload")))
  return "$header.$payload.$signature"
}


function Invoke-Api([string] $Method, [string] $Path, [string] $Role, $Body = $null) {
  # curl.exe (Windows 10 and later) checks the server certificate against our CA (--cacert), host name included,
  # and returns the status code of a 4xx or 5xx without failing.
  $response = New-TemporaryFile
  $payload = $null
  try {
    $arguments = @('--silent', '--show-error', '--ssl-no-revoke', '--resolve', 'api:8443:127.0.0.1', '--cacert', $CaFile, '--request', $Method,
      '--header', "Authorization: Bearer $(New-Token $Role)", '--output', $response.FullName, '--write-out', '%{http_code}')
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

# state:ready is set by the rebuild of F5; until it exists the smoke test sets it, as the rebuild will.
Invoke-Redis @('SET', 'state:ready', '1') | Out-Null

$event = @{ eventId = [guid]::NewGuid().ToString(); sensorId = $sensor.Body.id; slotId = $slot.Body.id; type = 'occupied'; occurredAt = [DateTimeOffset]::UtcNow.AddSeconds(-1).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"); sensorType = 'magnetic-v1' }
$accepted = Invoke-Api POST '/api/v1/occupancy-events' 'Sensor' $event
Assert-That ($accepted.Status -eq 202) 'POST /occupancy-events is 202'

Wait-Until { (Invoke-Redis @('HGET', "slot:$($slot.Body.id)", 'state')) -eq 'occupied' } 'the event did not reach the slot state in Redis'
Assert-That $true 'the event reached the slot state in Redis (MongoDB, stream, occupancy projector)'

$availability = Invoke-Api GET "/api/v1/availability?parkId=$($park.Body.id)&vehicleType=Car" 'Driver'
Assert-That ($availability.Status -eq 200 -and $availability.Body.free.Car -eq 0) 'GET /availability is 200 with 0 free Car slots'

Start-Sleep -Seconds 6   # one republisher round (5 s) and the reconcilers run their Redis commands too
$denied = Invoke-Redis @('ACL', 'LOG')
Assert-That ([string]::IsNullOrWhiteSpace($denied)) 'ACL LOG is empty: Redis denied no command to the API or the workers'

Write-Host 'SMOKE OK'
