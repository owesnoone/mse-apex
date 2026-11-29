# deploy_watchdog.ps1
# -----------------------------------------------------------------------------
# Guarantees the trading services come back UP after a deploy, whether the deploy
# succeeded, failed, or HUNG.
#
# Why this exists. stop_publish_start.ps1 has a well-engineered failure path: on an
# exception it restores the services to the last-known-good binaries and records
# serviceRestore in deploy_status.json. That path has fired correctly and been
# verified. But it is a `catch` block, and a catch block never runs when the script
# HANGS instead of throwing.
#
# On 2026-08-07 that is exactly what happened. The deploy blocked inside an inline
# `sc.exe stop APEX-PROD` after it had already stopped both services, then the task
# was ended -- leaving the live trading system down with 15 open positions and no
# automatic recovery. The engineered safety net was structurally incapable of firing.
# Roughly ten minutes of downtime, ended by a human noticing.
#
# So the watchdog does not trust the deploy to clean up after itself. It watches the
# only thing that actually matters -- are the services running -- and forces them up
# if they are not, regardless of why.
#
# Deliberately NOT a service or a loop: it is a single bounded pass, cheap to run
# from Task Scheduler on a short interval, with no state of its own to corrupt.
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File C:\APEX\ops\deploy_watchdog.ps1
#   powershell -ExecutionPolicy Bypass -File C:\APEX\ops\deploy_watchdog.ps1 -GraceMinutes 15
# -----------------------------------------------------------------------------
param(
    # How long a deploy is allowed to legitimately hold the services down. A normal
    # deploy stops, rebuilds, runs 89 tests and restarts, which takes single-digit
    # minutes; this is deliberately generous so the watchdog never fights a healthy run.
    [int]$GraceMinutes = 12,
    [switch]$WhatIf
)

$ErrorActionPreference = 'Continue'
$services = @('APEX-PROD', 'APEX-LIVE')
$logPath = 'C:\APEX\runtime\logs\deploy_watchdog.log'
$deployLog = 'C:\APEX\runtime\logs\deploy_last.log'

function Write-Line([string]$msg) {
    $line = ('[' + [DateTime]::UtcNow.ToString('o') + '] ' + $msg)
    Write-Host $line
    try { Add-Content -Path $logPath -Value $line -Encoding utf8 } catch { }
}

$state = @{}
foreach ($svc in $services) {
    $s = Get-Service -Name $svc -ErrorAction SilentlyContinue
    $state[$svc] = if ($null -eq $s) { 'ABSENT' } else { $s.Status.ToString() }
}
$down = @($services | Where-Object { $state[$_] -ne 'Running' })

if ($down.Count -eq 0) {
    Write-Line ('OK -- both services running (' + (($services | ForEach-Object { "$_=" + $state[$_] }) -join ', ') + ')')
    exit 0
}

# Services are down. Distinguish "a deploy is legitimately mid-flight" from "a deploy
# died or hung and nothing is coming". The deploy writes continuously to
# deploy_last.log, so its mtime is the liveness signal -- a hung deploy stops writing
# while still holding the services down, which is exactly the case that must be caught.
$deployActive = $false
$ageMin = $null
if (Test-Path $deployLog) {
    $ageMin = ([DateTime]::UtcNow - (Get-Item $deployLog).LastWriteTimeUtc).TotalMinutes
    $deployActive = ($ageMin -lt $GraceMinutes)
}

Write-Line ('DOWN: ' + ($down -join ', ') + ' | deploy_last.log age ' +
            $(if ($null -eq $ageMin) { 'n/a' } else { ('{0:N1}min' -f $ageMin) }) +
            ' | grace ' + $GraceMinutes + 'min')

if ($deployActive) {
    Write-Line 'A deploy appears to be mid-flight (log still being written). Standing down.'
    exit 0
}

Write-Line 'No deploy is writing. Treating this as an abandoned or hung deploy and forcing the services up.'
if ($WhatIf) {
    Write-Line 'WhatIf set -- not acting.'
    exit 0
}

& powershell -NoProfile -ExecutionPolicy Bypass -File 'C:\APEX\restart_services.ps1' -StartOnly
$restartExit = $LASTEXITCODE

foreach ($svc in $services) {
    $s = Get-Service -Name $svc -ErrorAction SilentlyContinue
    $state[$svc] = if ($null -eq $s) { 'ABSENT' } else { $s.Status.ToString() }
}
$stillDown = @($services | Where-Object { $state[$_] -ne 'Running' })

if ($stillDown.Count -gt 0) {
    Write-Line ('ESCALATE -- could not restore: ' + ($stillDown -join ', ') + ' (restart exit ' + $restartExit + ')')
    exit 1
}
Write-Line 'RECOVERED -- both services running again'
exit 0
