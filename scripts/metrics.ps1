#Requires -Version 5.1
<#
.SYNOPSIS
    The Prometheus metrics of a measured window of variant H (F5-METRICS): functions to dot-source, used by
    run-load.ps1.
.DESCRIPTION
    Save-Metrics asks Prometheus (deploy/compose.observability.yml) for the window and writes one new JSON
    file: CPU, CPU throttling and memory per container (cAdvisor), the server-side P95 and count per HTTP
    route, the share of changes visible within 1 s per consumer (RNF-01), and the largest thread pool queue,
    thread count and Kestrel connection queue, with the GC pause time, per host. Counters are the increase
    over the window, as Prometheus extrapolates it from samples 5 s apart. The queries are in the file.
#>

$script:Prometheus = 'http://127.0.0.1:9090'

function Test-Prometheus {
    try {
        Invoke-WebRequest -UseBasicParsing -TimeoutSec 5 -Uri "$script:Prometheus/-/ready" | Out-Null
        return $true
    }
    catch { return $false }
}

# One row per series of an instant query evaluated at the end of the window.
function Invoke-PrometheusQuery([string] $Query, [long] $AtMs) {
    $at = ($AtMs / 1000.0).ToString([Globalization.CultureInfo]::InvariantCulture)
    $uri = "$script:Prometheus/api/v1/query?time=$at&query=$([Uri]::EscapeDataString($Query))"
    $reply = Invoke-RestMethod -TimeoutSec 30 -Uri $uri
    if ($reply.status -ne 'success') { throw "Prometheus refused: $Query" }
    return , @($reply.data.result | ForEach-Object {
            $value = 0.0
            $known = [double]::TryParse($_.value[1], [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$value)
            # NaN (nothing observed) has no JSON form.
            [pscustomobject]@{ labels = $_.metric; value = if ($known -and -not [double]::IsNaN($value) -and -not [double]::IsInfinity($value)) { [Math]::Round($value, 4) } else { $null } }
        })
}

function Save-Metrics([string] $Path, [string] $Run, [long] $StartMs, [long] $EndMs) {
    if (-not (Test-Prometheus)) {
        Write-Warning 'Prometheus is not up: no metrics recorded for this run (docker compose -f deploy/compose.observability.yml up -d --wait).'
        return
    }
    $w = "$([int][Math]::Round(($EndMs - $StartMs) / 1000.0))s"
    $containers = 'container_label_com_docker_compose_service!=""'
    $by = 'sum by (container_label_com_docker_compose_service)'
    $queries = [ordered]@{
        cpuCores             = "$by (rate(container_cpu_usage_seconds_total{$containers}[$w]))"
        cpuThrottledShare    = "$by (increase(container_cpu_cfs_throttled_periods_total{$containers}[$w])) / $by (increase(container_cpu_cfs_periods_total{$containers}[$w]))"
        # Comparable between idle and load, which the share is not (F6-IDLE, 82a).
        cpuThrottledSeconds  = "$by (increase(container_cpu_cfs_throttled_seconds_total{$containers}[$w]))"
        memoryMaxBytes       = "max by (container_label_com_docker_compose_service) (max_over_time(container_memory_working_set_bytes{$containers}[$w]))"
        httpP95Seconds       = "histogram_quantile(0.95, sum by (le, job, http_route) (increase(http_server_request_duration_seconds_bucket[$w])))"
        httpRequests         = "sum by (job, http_route) (increase(http_server_request_duration_seconds_count[$w]))"
        visibleWithin1sShare = "sum by (consumer) (increase(parking_consistency_window_seconds_bucket{le=~`"1|1[.]0`"}[$w])) / sum by (consumer) (increase(parking_consistency_window_seconds_count[$w]))"
        threadPoolQueueMax   = "max by (job, instance) (max_over_time(dotnet_thread_pool_queue_length[$w]))"
        threadPoolThreadsMax = "max by (job, instance) (max_over_time(dotnet_thread_pool_thread_count[$w]))"
        kestrelQueuedMax     = "max by (job, instance) (max_over_time(kestrel_queued_connections[$w]))"
        gcPauseSeconds       = "sum by (job, instance) (increase(dotnet_gc_pause_time_seconds_total[$w]))"
        httpOver250msShare   = "1 - sum by (job, http_route) (increase(http_server_request_duration_seconds_bucket{le=`"0.25`"}[$w])) / sum by (job, http_route) (increase(http_server_request_duration_seconds_count[$w]))"
        # Only when the Redis commands are profiled (F5-E3-PROFILE); empty otherwise.
        redisCommands        = "sum by (command) (increase(parking_redis_command_phase_seconds_count{phase=`"elapsed`"}[$w]))"
        redisPhaseP95Seconds = "histogram_quantile(0.95, sum by (le, command, phase) (increase(parking_redis_command_phase_seconds_bucket[$w])))"
        redisSlowByPhase     = "sum by (command, phase) (increase(parking_redis_command_slow_total[$w]))"
    }
    $values = [ordered]@{}
    foreach ($name in $queries.Keys) { $values[$name] = Invoke-PrometheusQuery $queries[$name] $EndMs }
    # A run without any of these has nothing to prove: better to fail than to write an empty record.
    foreach ($name in 'cpuCores', 'httpRequests') {
        if ($values[$name].Count -eq 0) { throw "Prometheus has no $name for the window of $Run." }
    }
    $record = [ordered]@{
        run          = $Run
        startedAtUtc = [DateTimeOffset]::FromUnixTimeMilliseconds($StartMs).ToString('O')
        endedAtUtc   = [DateTimeOffset]::FromUnixTimeMilliseconds($EndMs).ToString('O')
        queries      = $queries
        values       = $values
    }
    [IO.File]::WriteAllText($Path, ($record | ConvertTo-Json -Depth 6), (New-Object Text.UTF8Encoding($false)))
    Write-Host "Metrics: $($values.Keys.Count) queries over $w. Written $Path"
}
