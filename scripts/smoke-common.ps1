# Shared by smoke-h.ps1 and smoke-vpg.ps1: tokens of the local test issuer, calls to the API over HTTPS
# against the project's CA, psql in the primary and the assertions. Dot-source after setting $EnvFile,
# $ComposeFile, $CaFile and $BaseUrl.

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

function Invoke-Sql([string] $Sql) {
  # psql inside the primary through peer authentication; no password leaves the container.
  # No double quotes in $Sql: Windows PowerShell does not escape them for native programs.
  $output = & docker compose -f $ComposeFile --env-file $EnvFile exec -T postgres-primary gosu postgres psql -d parking -v ON_ERROR_STOP=1 -XtAc $Sql
  if ($LASTEXITCODE -ne 0) { throw "psql failed for: $Sql" }
  return ($output -join "`n").Trim()
}

# Business times follow the application's simulated clock; token times stay real.
function Get-UtcText([double] $OffsetSeconds) {
  return [DateTimeOffset]::UtcNow.Add($script:ClockOffset).AddSeconds($OffsetSeconds).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'")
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

