# Shared by run-i1.ps1 and run-i3.ps1: the simulator's "send" command against a running stack, with the
# result written as a new file under results/raw/<scenario>/. Dot-source it.

function Invoke-SendRun {
    param(
        [Parameter(Mandatory)] [string] $Root,
        [Parameter(Mandatory)] [string] $ComposeFile,
        [Parameter(Mandatory)] [string] $Scenario,
        [Parameter(Mandatory)] [string] $Variant,
        [Parameter(Mandatory)] [string] $OutputDirectory,
        [int] $DurationSeconds,
        [int] $ChangeAfterSeconds,
        [double] $Rate
    )

    $envFile = Join-Path $Root 'deploy\.env'
    $ca = Join-Path $Root 'deploy\certs\ca.crt'

    $line = Get-Content $envFile | Where-Object { $_ -match '^JWT_SIGNING_KEY=' } | Select-Object -First 1
    if (-not $line) { throw "JWT_SIGNING_KEY is not set in $envFile" }

    # The offset the API runs with, from the container itself: a restored stack has a simulated clock (F5-H).
    $container = (& docker compose -f $ComposeFile --env-file $envFile ps --quiet api | Select-Object -First 1)
    if (-not $container) { throw "The API of $Variant is not running." }
    $offset = (& docker inspect $container --format '{{range .Config.Env}}{{println .}}{{end}}' | Where-Object { $_ -like 'Clock__Offset=*' } | Select-Object -First 1)
    if (-not $offset) { throw 'The API has no Clock__Offset.' }
    $offset = $offset.Substring('Clock__Offset='.Length)

    New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
    $output = Join-Path $OutputDirectory "$([DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')).json"
    $commit = (& git -C $Root rev-parse HEAD)
    # About the code under test: results of earlier runs, not yet committed, are not changes to it.
    $changes = [bool](& git -C $Root status --porcelain -- . ':(exclude)results')

    & dotnet build (Join-Path $Root 'tools\Parking.Simulator') -c Release --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'The simulator did not build.' }

    $arguments = @(
        'run', '--project', (Join-Path $Root 'tools\Parking.Simulator'), '-c', 'Release', '--no-build', '--',
        'send', '--base-url', 'https://localhost:8443', '--ca', $ca, '--rate', $Rate.ToString([Globalization.CultureInfo]::InvariantCulture),
        '--duration-seconds', $DurationSeconds, '--change-after-seconds', $ChangeAfterSeconds, '--out', $output, '--commit', $commit,
        '--clock-offset', $offset, '--scenario', $Scenario, '--variant', $Variant)
    if ($changes) { $arguments += '--uncommitted' }

    # Through the environment, never the command line; removed when the run ends.
    $env:PARKING_JWT_SIGNING_KEY = $line.Substring('JWT_SIGNING_KEY='.Length)
    try { & dotnet @arguments; $code = $LASTEXITCODE }
    finally { Remove-Item Env:PARKING_JWT_SIGNING_KEY }

    if ($code -ne 0) { throw "The run failed or measured failures (exit code $code); see $output" }
    Write-Host "Written $output"
}
