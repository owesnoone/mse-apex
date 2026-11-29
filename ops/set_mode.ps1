param([Parameter(Mandatory=$true)][ValidateSet('mainnet','mainnet_paper','testnet')][string]$Mode)
# ops/set_mode.ps1  <mainnet|mainnet_paper|testnet>
# -----------------------------------------------------------------------------
# Flips the active execution mode and restarts the services to pick it up, in one
# UAC-free command. ActiveModeResolver caches the mode in-process, so a routing
# edit alone does nothing until a restart -- this does both.
#
#   Publish new code:   set_mode.ps1 mainnet_paper   (the deploy gate passes here)
#   Go live real money: set_mode.ps1 mainnet          (requires the arm file too)
#
# It does NOT deploy/publish (binaries are identical across modes -- mode is pure
# runtime config) and does NOT create the real-money arm file. Real trading starts
# only when BOTH the mode is mainnet AND MAINNET_BURN_IN_ARMED.json (with the
# I_ACCEPT_REAL_MONEY_RISK token) is present -- that arming stays the operator's
# deliberate act. Running this to 'mainnet' while already armed WILL resume real
# trading, so it is the operator's go-live switch, run when they intend to.
# -----------------------------------------------------------------------------
$ErrorActionPreference = 'Stop'
$routing = 'C:\APEX\secrets\routing\routing.profiles.json'

$raw = Get-Content $routing -Raw
if ($raw -notmatch '"executionMode"\s*:\s*"([^"]+)"') { throw "executionMode not found in $routing" }
$from = $Matches[1]
$new = $raw -replace '("executionMode"\s*:\s*")[^"]+(")', ('${1}' + $Mode + '${2}')
[System.IO.File]::WriteAllText($routing, $new, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "executionMode: $from -> $Mode"

if ($Mode -eq 'mainnet') {
    $arm = 'C:\APEX\runtime\live\mainnet\MAINNET_BURN_IN_ARMED.json'
    if (Test-Path $arm) { Write-Host "arm file PRESENT -> real trading will resume after restart" -ForegroundColor Yellow }
    else { Write-Host "arm file ABSENT -> mainnet will run OBSERVE-ONLY until you create it" -ForegroundColor Cyan }
}

Write-Host "restarting services to pick up the mode..."
& 'C:\APEX\restart_services.ps1'

Start-Sleep -Seconds 3
foreach ($s in @('APEX-PROD','APEX-LIVE')) {
    try { Write-Host ("  {0} = {1}" -f $s, (Get-Service $s).Status) } catch {}
}
Write-Host "Done. Active mode is now '$Mode'. Confirm with runtime\live\$Mode\edge_library_decision_state.json (ExecutionMode)."
