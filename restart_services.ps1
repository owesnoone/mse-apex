# restart_services.ps1
# -----------------------------------------------------------------------------
# Brings the APEX services to RUNNING from whatever state they are in.
#
# Rewritten 2026-08-07 after a live incident. The previous version opened with
# `net stop APEX-LIVE` under $ErrorActionPreference='Stop', so when the services
# were ALREADY stopped it threw on line 19 and never reached the start commands --
# the recovery tool failed in exactly the situation it exists to recover from. That
# happened for real: a deploy hung after stopping both services and exited without
# restoring them, and this script could not bring them back. Ten minutes of live
# trading downtime with 15 open positions, restored by hand with sc.exe.
#
# Design rules that follow from that:
#   * IDEMPOTENT. Works from Running, Stopped, or half-and-half. Never assumes.
#   * BOUNDED. Every wait has a deadline. A recovery tool must not hang; hanging is
#     the failure mode it is recovering from.
#   * The GOAL IS RUNNING. Stopping is a means. If a stop fails but the service is
#     already stopped, that is success, not an error.
#
# NO UAC, NO elevation required -- provided grant_service_control.ps1 has run once
# on the elevated deploy path (it grants Interactive/Authenticated Users the
# Start/Stop rights this script uses). If you get "Access is denied", the grant has
# not been applied: run one deploy (schtasks /run /tn "APEX-Deploy") and it
# self-applies.
#
# This does a plain restart -- it does NOT republish binaries. Use the deploy task
# when you need new binaries live.
#
# Usage:  powershell -ExecutionPolicy Bypass -File C:\APEX\restart_services.ps1
#         powershell -ExecutionPolicy Bypass -File C:\APEX\restart_services.ps1 -StartOnly
# -----------------------------------------------------------------------------
param(
    # Skip the stop phase: use when services are known down and you only need them up.
    [switch]$StartOnly,
    [int]$StopTimeoutSec = 45,
    [int]$StartTimeoutSec = 60
)

$ErrorActionPreference = 'Continue'   # deliberately NOT 'Stop' -- see header
$services = @('APEX-PROD', 'APEX-LIVE')

function Get-State([string]$name) {
    $s = Get-Service -Name $name -ErrorAction SilentlyContinue
    if ($null -eq $s) { return 'ABSENT' }
    return $s.Status.ToString()
}

function Wait-State([string]$name, [string]$want, [int]$timeoutSec) {
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $deadline) {
        if ((Get-State $name) -eq $want) { return $true }
        Start-Sleep -Milliseconds 500
    }
    return ((Get-State $name) -eq $want)
}

# sc.exe is invoked through Start-Process with an explicit wait, never inline. An
# inline `& sc.exe stop X | ForEach-Object {...}` blocks the pipeline with no
# timeout if the Service Control Manager is busy -- that is precisely where the
# deploy hung, twice, with no way out.
function Invoke-Sc([string]$verb, [string]$name, [int]$timeoutSec = 20) {
    try {
        $p = Start-Process -FilePath 'sc.exe' -ArgumentList @($verb, $name) `
                           -NoNewWindow -PassThru -ErrorAction Stop
        if (-not $p.WaitForExit($timeoutSec * 1000)) {
            Write-Warning "sc.exe $verb $name did not return within ${timeoutSec}s; abandoning that call"
            try { $p.Kill() } catch { }
            return $false
        }
        return $true
    }
    catch {
        Write-Warning "sc.exe $verb ${name}: $($_.Exception.Message)"
        return $false
    }
}

Write-Host ('restart_services: start at ' + [DateTime]::UtcNow.ToString('o'))
foreach ($svc in $services) { Write-Host ("  before: $svc = " + (Get-State $svc)) }

if (-not $StartOnly) {
    foreach ($svc in @('APEX-LIVE', 'APEX-PROD')) {
        if ((Get-State $svc) -eq 'Stopped') {
            Write-Host "  $svc already stopped, nothing to stop"
            continue
        }
        Write-Host "  stopping $svc ..."
        [void](Invoke-Sc 'stop' $svc)
        if (-not (Wait-State $svc 'Stopped' $StopTimeoutSec)) {
            Write-Warning "  $svc did not stop within ${StopTimeoutSec}s; killing its process"
            $servicePid = (Get-CimInstance Win32_Service -Filter "Name='$svc'" -ErrorAction SilentlyContinue).ProcessId
            if ($servicePid -gt 0) { Stop-Process -Id $servicePid -Force -ErrorAction SilentlyContinue }
            [void](Wait-State $svc 'Stopped' 10)
        }
    }
    Start-Sleep -Seconds 2
}

foreach ($svc in $services) {
    if ((Get-State $svc) -eq 'Running') {
        Write-Host "  $svc already running"
        continue
    }
    Write-Host "  starting $svc ..."
    [void](Invoke-Sc 'start' $svc)
    if (-not (Wait-State $svc 'Running' $StartTimeoutSec)) {
        Write-Warning "  $svc did NOT reach Running within ${StartTimeoutSec}s"
    }
}

$final = @{}
foreach ($svc in $services) { $final[$svc] = Get-State $svc }
foreach ($svc in $services) { Write-Host ("  after:  $svc = " + $final[$svc]) }

$down = @($services | Where-Object { $final[$_] -ne 'Running' })
if ($down.Count -gt 0) {
    Write-Host ('restart_services: FAILED -- still not running: ' + ($down -join ', ')) -ForegroundColor Red
    exit 1
}
Write-Host 'restart_services: OK -- both services running'
exit 0
