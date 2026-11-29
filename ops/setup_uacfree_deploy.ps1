# ops/setup_uacfree_deploy.ps1
# =============================================================================
# ONE-TIME UAC-FREE DEPLOY BOOTSTRAP. Run ONCE, as Administrator.
#
# After this, an AI or any non-elevated session deploys and restarts APEX with
# NO UAC, forever:
#   deploy:  schtasks /run /tn "APEX-Deploy"
#   restart: powershell -File C:\APEX\restart_services.ps1
#
# It does exactly two things, both of which the running services and the deploy
# task then keep self-applying, so this never needs running again:
#   1) grant_service_control.ps1  -> service DACL lets Interactive/Authenticated
#      users Start/Stop APEX-PROD/LIVE without elevation.
#   2) restore_deploy_task.ps1    -> APEX-Deploy task runs as the interactive user
#      (tanki) at Highest privileges, so `schtasks /run` fires it elevated with no
#      UAC prompt. (Never SYSTEM -- a SYSTEM task cannot be triggered from the tanki
#      session, which is the exact lock this whole setup removes.)
#
# It grants the AI NO admin rights and does NOT arm or start real-money trading.
# Real-money arming (MAINNET_BURN_IN_ARMED.json with the I_ACCEPT_REAL_MONEY_RISK
# token) stays a deliberate human action, by policy -- not a technical barrier.
# Full guide: C:\APEX\product\docs\runbooks\deployment.md
# =============================================================================
$ErrorActionPreference = 'Continue'

# Refuse to run non-elevated -- the two steps below need admin, and a half-applied
# setup is worse than a clear "run me as admin" message.
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    ).IsInRole([Security.Principal.WindowsBuiltinRole]::Administrator)
if (-not $isAdmin) {
    Write-Host "This bootstrap must run ELEVATED. Right-click PowerShell -> Run as administrator, then:" -ForegroundColor Yellow
    Write-Host "  powershell -NoProfile -ExecutionPolicy Bypass -File C:\APEX\ops\setup_uacfree_deploy.ps1" -ForegroundColor Yellow
    exit 1
}

Write-Host "== APEX UAC-free deploy bootstrap ==" -ForegroundColor Cyan

Write-Host "[1/2] Granting UAC-free service Start/Stop (DACL)..."
try { & 'C:\APEX\ops\grant_service_control.ps1'; Write-Host "      OK" -ForegroundColor Green }
catch { Write-Host "      FAILED: $($_.Exception.Message)" -ForegroundColor Red }

Write-Host "[2/2] Restoring APEX-Deploy task ownership to the interactive user..."
try { & 'C:\APEX\ops\restore_deploy_task.ps1'; Write-Host "      OK" -ForegroundColor Green }
catch { Write-Host "      FAILED: $($_.Exception.Message)" -ForegroundColor Red }

# Verify the end state so the operator sees it worked.
Write-Host "== Verification ==" -ForegroundColor Cyan
try {
    $owner = (Get-ScheduledTask -TaskName 'APEX-Deploy' -ErrorAction Stop).Principal.UserId
    if ($owner -match 'SYSTEM') {
        Write-Host "  APEX-Deploy owner = $owner  <-- STILL SYSTEM, deploy will stay locked. Re-run elevated." -ForegroundColor Red
    } else {
        Write-Host "  APEX-Deploy owner = $owner  -> schtasks /run works UAC-free from any session." -ForegroundColor Green
    }
} catch {
    Write-Host "  APEX-Deploy task not found -- restore step did not register it." -ForegroundColor Red
}
Write-Host ""
Write-Host "Done. From now on, deploy with:  schtasks /run /tn ""APEX-Deploy""   (no UAC)" -ForegroundColor Cyan
