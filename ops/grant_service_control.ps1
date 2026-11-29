# grant_service_control.ps1
# -----------------------------------------------------------------------------
# Grants Start/Stop rights on APEX-PROD / APEX-LIVE to Interactive Users (IU)
# and Authenticated Users (AU), so that service restarts during normal operation
# need NO UAC and NO elevated operator. Idempotent: safe to run every deploy.
#
# WHY: default service DACL gives IU only query rights (CCLCSWLOCRRC) -> a
# non-elevated `net stop/start` returns "Access is denied", which is what forced
# an operator UAC on every mode-switch restart (deployment runbook section 5).
# Adding RP (SERVICE_START) + WP (SERVICE_STOP) + DT to IU/AU removes that gate.
#
# MUST run elevated (sc.exe sdset needs admin). It is invoked from the elevated
# deploy path (stop_publish_start.ps1) so it self-applies on the next deploy
# without any new UAC prompt. Can also be run standalone once, elevated.
# -----------------------------------------------------------------------------
$ErrorActionPreference = 'Stop'

# SY = LocalSystem (full), BA = Builtin Admins (full), IU = Interactive Users,
# AU = Authenticated Users. IU/AU mask CCLCSWRPWPDTLOCRRC includes RP=start,
# WP=stop, DT=pause/continue plus the default query/read rights.
$sddl = 'D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWRPWPDTLOCRRC;;;IU)(A;;CCLCSWRPWPDTLOCRRC;;;AU)'

foreach ($svc in @('APEX-PROD','APEX-LIVE')) {
    $current = (sc.exe sdshow $svc | Where-Object { $_ -match '^D:' })
    if ($current -and $current.Trim() -eq $sddl) {
        Write-Host ('grant_service_control: ' + $svc + ' already has start/stop DACL (no change)')
        continue
    }
    $out = sc.exe sdset $svc $sddl
    if ($LASTEXITCODE -ne 0) {
        throw ('sc.exe sdset failed for ' + $svc + ': ' + ($out -join ' '))
    }
    Write-Host ('grant_service_control: applied start/stop DACL to ' + $svc)
}
Write-Host 'grant_service_control: DONE'
