#Requires -Version 5.1
<#
.SYNOPSIS
    L2, encryption at rest (Q7, F4-SEC): is BitLocker on for the drive that holds Docker's disk image?
.DESCRIPTION
    Reads the volume's System.Volume.BitLockerProtection property, which needs no elevation:
    1 on, 2 off, 3 encrypting, 4 decrypting, 5 suspended, 6 locked, 0 not encryptable. Only the
    drive letter is recorded, never a path (it would carry the Windows user name). Writes a new file
    in results/raw/l2/ unless -NoRecord is given, and exits with 1 when protection is not on.
    Confirm by hand, in an elevated prompt, with: manage-bde -status C:
.EXAMPLE
    powershell -File scripts/check-bitlocker.ps1
#>
[CmdletBinding()]
param([switch] $NoRecord)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$images = @('Docker\wsl\disk\docker_data.vhdx', 'Docker\wsl\data\ext4.vhdx') |
    ForEach-Object { Join-Path $env:LOCALAPPDATA $_ } |
    Where-Object { Test-Path $_ }
if (-not $images) { throw "Docker Desktop's disk image was not found in its default location; if it was moved, check that drive by hand." }

$drive = [System.IO.Path]::GetPathRoot(@($images)[0]).TrimEnd('\')
$protection = (New-Object -ComObject Shell.Application).NameSpace("$drive\").Self.ExtendedProperty('System.Volume.BitLockerProtection')
$names = @{ 0 = 'not-encryptable'; 1 = 'on'; 2 = 'off'; 3 = 'encrypting'; 4 = 'decrypting'; 5 = 'suspended'; 6 = 'locked' }
$state = if ($null -ne $protection -and $names.ContainsKey([int]$protection)) { $names[[int]$protection] } else { 'unknown' }

Write-Host "BitLocker protection of $drive (Docker disk image): $state"

if (-not $NoRecord) {
    $directory = Join-Path $root 'results\raw\l2'
    New-Item -ItemType Directory -Force $directory | Out-Null
    $file = Join-Path $directory "$([DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')).json"
    $record = [ordered]@{
        scenario = 'L2'
        check = 'bitlocker-docker-disk'
        takenAt = [DateTimeOffset]::UtcNow.ToString('o')
        commit = (& git -C $root rev-parse HEAD)
        drive = $drive
        value = $protection
        state = $state
    }
    [System.IO.File]::WriteAllText($file, (($record | ConvertTo-Json) + "`n"), (New-Object System.Text.UTF8Encoding($false)))
    Write-Host "Written $file"
}

if ($state -ne 'on') { exit 1 }
