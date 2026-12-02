#Requires -Version 5.1
<#
.SYNOPSIS
    Generates the test CA, the server certificates, the MongoDB keyFile and the Data
    Protection certificate for the docker compose environments.

.DESCRIPTION
    Output goes to deploy/certs, which Git ignores. Test material only: never use it
    outside this prototype.

    TLS is server-side only (decision F1-TLS): clients verify the CA and present no
    certificate. MongoDB members also connect to each other as TLS clients, so the
    MongoDB certificate carries both serverAuth and clientAuth.

    Existing material is kept unless -Force is given, so scripts/reset.ps1 can call
    this script on every run.

.EXAMPLE
    .\scripts\new-certs.ps1
    .\scripts\new-certs.ps1 -Force
#>
[CmdletBinding()]
param(
    [string] $OutputDirectory = (Join-Path $PSScriptRoot '..\deploy\certs'),
    [ValidateRange(1, 825)]
    [int] $ValidDays = 365,
    [switch] $Force
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# Compose service names; every certificate also covers localhost and 127.0.0.1
# so tools on the host can connect through published ports.
$servers = @(
    @{ Name = 'postgres'; Hosts = @('postgres-primary', 'postgres-replica'); ClientAuth = $false },
    @{ Name = 'mongo';    Hosts = @('mongo1', 'mongo2', 'mongo3');           ClientAuth = $true },
    @{ Name = 'redis';    Hosts = @('redis-primary', 'redis-replica');       ClientAuth = $false },
    @{ Name = 'api';      Hosts = @('api');                                  ClientAuth = $false }
)

function Get-OpenSslPath {
    $onPath = Get-Command openssl -ErrorAction SilentlyContinue
    if ($null -ne $onPath) { return $onPath.Source }

    $git = Get-Command git -ErrorAction SilentlyContinue
    if ($null -ne $git) {
        $gitRoot = Split-Path (Split-Path $git.Source -Parent) -Parent
        $candidate = Join-Path $gitRoot 'usr\bin\openssl.exe'
        if (Test-Path $candidate) { return $candidate }
    }

    throw 'openssl not found: install Git for Windows or put openssl on the PATH.'
}

function Invoke-OpenSsl {
    param([Parameter(Mandatory)] [string[]] $Arguments)

    # openssl reports progress on stderr; with 'Stop', Windows PowerShell turns
    # that into a terminating error when the caller redirects output. The exit
    # code is the failure signal.
    $ErrorActionPreference = 'Continue'
    & $script:openssl @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "openssl $($Arguments[0]) failed with exit code $LASTEXITCODE."
    }
}

function New-PrivateKey {
    param([Parameter(Mandatory)] [string] $Path)

    Invoke-OpenSsl @('genpkey', '-quiet', '-algorithm', 'RSA', '-pkeyopt', 'rsa_keygen_bits:3072', '-out', $Path)
}

$script:openssl = Get-OpenSslPath
$OutputDirectory = [System.IO.Path]::GetFullPath($OutputDirectory)
$caCert = Join-Path $OutputDirectory 'ca.crt'

# Regenerate everything unless the complete set is present: an interrupted run
# must not leave a partial set that later runs accept.
$expected = @('ca.crt', 'mongo.pem', 'mongo-keyfile', 'data-protection.crt', 'data-protection.key') +
    @($servers | ForEach-Object { "$($_.Name).crt"; "$($_.Name).key" })
$missing = @($expected | Where-Object { -not (Test-Path (Join-Path $OutputDirectory $_)) })
if ($missing.Count -eq 0 -and -not $Force) {
    Write-Host "Certificates already exist in $OutputDirectory (use -Force to regenerate)."
    return
}

if (Test-Path $OutputDirectory) {
    Remove-Item -Path (Join-Path $OutputDirectory '*') -Force
}
else {
    New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
}

# Certificate authority
$caKey = Join-Path $OutputDirectory 'ca.key'
New-PrivateKey -Path $caKey
Invoke-OpenSsl @(
    'req', '-x509', '-new', '-sha256', '-days', $ValidDays,
    '-key', $caKey, '-out', $caCert,
    '-subj', '/CN=SmartParking Test CA',
    '-addext', 'basicConstraints=critical,CA:TRUE',
    '-addext', 'keyUsage=critical,keyCertSign,cRLSign')

# Server certificates
foreach ($server in $servers) {
    $base = Join-Path $OutputDirectory $server.Name
    $key = "$base.key"
    $csr = "$base.csr"
    $crt = "$base.crt"
    $ext = "$base.ext"

    $names = @($server.Hosts | ForEach-Object { "DNS:$_" }) + @('DNS:localhost', 'IP:127.0.0.1')
    $usage = 'serverAuth'
    if ($server.ClientAuth) { $usage = 'serverAuth,clientAuth' }

    Set-Content -Path $ext -Encoding Ascii -Value @(
        'basicConstraints=critical,CA:FALSE',
        'keyUsage=critical,digitalSignature,keyEncipherment',
        "extendedKeyUsage=$usage",
        "subjectAltName=$($names -join ',')")

    New-PrivateKey -Path $key
    Invoke-OpenSsl @('req', '-new', '-sha256', '-key', $key, '-out', $csr, '-subj', "/CN=$($server.Hosts[0])")
    Invoke-OpenSsl @(
        'x509', '-req', '-sha256', '-days', $ValidDays,
        '-in', $csr, '-CA', $caCert, '-CAkey', $caKey, '-CAcreateserial',
        '-extfile', $ext, '-out', $crt)

    Remove-Item -Path $csr, $ext -Force
}

# MongoDB expects certificate and key in one PEM file.
$mongoPem = Join-Path $OutputDirectory 'mongo.pem'
$mongoParts = @('mongo.crt', 'mongo.key') | ForEach-Object { Get-Content -Raw (Join-Path $OutputDirectory $_) }
[System.IO.File]::WriteAllText($mongoPem, ($mongoParts -join ''), (New-Object System.Text.ASCIIEncoding))

# Shared secret for MongoDB replica set member authentication.
Invoke-OpenSsl @('rand', '-base64', '-out', (Join-Path $OutputDirectory 'mongo-keyfile'), '756')

# Encrypts the API's Data Protection key ring (F4-D9). Self-signed: nothing validates a chain for
# it. Replacing it makes the personal data already encrypted unreadable.
$dataProtectionKey = Join-Path $OutputDirectory 'data-protection.key'
New-PrivateKey -Path $dataProtectionKey
Invoke-OpenSsl @(
    'req', '-x509', '-new', '-sha256', '-days', $ValidDays,
    '-key', $dataProtectionKey, '-out', (Join-Path $OutputDirectory 'data-protection.crt'),
    '-subj', '/CN=SmartParking Data Protection',
    '-addext', 'keyUsage=critical,keyEncipherment,dataEncipherment')

# Every certificate must chain to the CA.
foreach ($server in $servers) {
    Invoke-OpenSsl @('verify', '-CAfile', $caCert, (Join-Path $OutputDirectory "$($server.Name).crt"))
}

Write-Host "Test certificates written to $OutputDirectory."
