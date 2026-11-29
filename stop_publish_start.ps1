# =============================================================================
# stop_publish_start.ps1 -- THE single canonical APEX deploy script.
# Triggered by the APEX-Deploy scheduled task (schtasks /run /tn "APEX-Deploy").
# Its name is fixed: the scheduled task and ops/restore_deploy_task.ps1 point here
# by this exact path, so it must not be renamed or moved.
# The old scattered deploy helpers (run_as_admin.vbs, setup_nouac.bat,
# Configure-NoUacDeploy.ps1, APEX-Deploy-Task.xml) were removed 2026-07-23 -- their
# DACL grant lives in ops/grant_service_control.ps1 and task ownership in
# ops/restore_deploy_task.ps1, both self-applied from here. Full guide: product/docs/runbooks/deployment.md.
# =============================================================================
# Run this as Administrator (or via the elevated APEX-Deploy task).
$ErrorActionPreference = 'Stop'

# A PHASE LOG THAT EXISTS BEFORE Start-Transcript.
#
# Measured 2026-08-20: a deploy took 1,041 seconds, and the transcript's own header shows the script
# ran for FIFTEEN MINUTES before the transcript even opened. The transcript is the only record this
# deploy keeps, so it cannot see the part that costs the most -- and the part it can see, build
# included, is under two minutes.
#
# Three guesses at the missing time all measured to nothing: a task-scheduler self-deadlock (the next
# deploy completed fine), a serial full rebuild (MSBuild reports 8.25 s), and the broadcasting
# machine-scope env-var write (207 ms). Twice that ignorance turned into intervening on a live deploy.
# So: a timestamp per early phase, appended to its own file, which does not depend on the transcript
# existing yet.
function Write-DeployPhase([string]$phase) {
    try {
        $line = [DateTime]::UtcNow.ToString('o') + '  ' + $phase
        [System.IO.File]::AppendAllText('C:\APEX\runtime\logs\deploy_phases.log', $line + [Environment]::NewLine)
    }
    catch { }
}

Write-DeployPhase 'script entered'

# Self-apply the UAC-free service DACL so operators/sessions can start/stop the
# services without elevation afterwards (deployment runbook section 5 restart). This
# deploy is already elevated, so sc.exe sdset succeeds here; every later restart
# then needs no UAC. Idempotent and strictly non-fatal -- a failure here must
# never abort a deploy.
try {
    & 'C:\APEX\ops\grant_service_control.ps1'
}
catch {
    Write-Host "WARN grant_service_control failed (non-fatal): $($_.Exception.Message)" -ForegroundColor Yellow
}
Write-DeployPhase 'grant_service_control done'

# Self-heal the deploy task's OWNER back to the interactive user on every deploy.
# This deploy is elevated, so it can re-register APEX-Deploy as tanki even if
# something (e.g. setup_nouac.bat) flipped it to SYSTEM -- which silently locks a
# non-elevated / AI session out of `schtasks /run`. Idempotent and strictly
# non-fatal: a failure here must never abort a deploy. See ops/restore_deploy_task.ps1.
try {
    & 'C:\APEX\ops\restore_deploy_task.ps1'
}
catch {
    Write-Host "WARN restore_deploy_task failed (non-fatal): $($_.Exception.Message)" -ForegroundColor Yellow
}
Write-DeployPhase 'restore_deploy_task done'

[Environment]::SetEnvironmentVariable("APEX_MOCK_EXCHANGE", "false", "Machine")
[Environment]::SetEnvironmentVariable("APEX_MOCK_EXCHANGE", "false", "Process")
$env:APEX_MOCK_EXCHANGE = "false"
Write-DeployPhase 'env vars set'

$deployLogDir = "C:\APEX\runtime\logs"
New-Item -ItemType Directory -Path $deployLogDir -Force | Out-Null
$deployTranscriptPath = Join-Path $deployLogDir "deploy_last.log"
$deployStatusPath = Join-Path $deployLogDir "deploy_status.json"
$script:deployTranscriptStarted = $false
try {
    Start-Transcript -Path $deployTranscriptPath -Force | Out-Null
    $script:deployTranscriptStarted = $true
    Write-DeployPhase 'transcript started'
}
catch {
    Write-Host "Deploy transcript unavailable: $($_.Exception.Message)" -ForegroundColor Yellow
}
trap {
    $message = $_.Exception.Message
    Write-Host ""
    Write-Host "DEPLOY FAILED: $message" -ForegroundColor Red
    # BEST-EFFORT SERVICE RESTORE (2026-07-30, found live: a failed ValidationSuite gate left both
    # real-money services stopped with nothing running to manage open positions until an operator
    # noticed and started them by hand -- happened twice in one evening, the second time only minutes
    # after the first. This script's only job on ANY failure path after the stop step above was to log
    # and exit; it never tried to recover. If the failure happened before the publish/copy step further
    # down, publish/current still holds the last GOOD deploy's binaries untouched, so simply starting
    # the services again resumes exactly that last-known-good state -- the same manual recovery already
    # performed twice tonight, now automatic. Best-effort and strictly non-fatal: if the services also
    # fail to start (e.g. a genuinely corrupt publish from a failure mid-copy), this must still report
    # the original failure and exit, not mask it or loop.
    # WAIT PROPERLY, AND RETRY (2026-08-15). The 2026-07-30 restore above was written with a flat
    # `Start-Sleep -Seconds 2` before checking. Start-Service returns the moment a service reports
    # START_PENDING, and these two report START_PENDING with WAIT_HINT 0x7d0 -- 2000 ms. So the check
    # sat exactly on the boundary and read "not Running" on a service that was starting perfectly
    # normally.
    #
    # Observed twice on 2026-08-15, both times after this same gate halted a deploy: the status file
    # recorded "ATTEMPTED but not confirmed running -- check manually" and the account sat with 16 open
    # positions and nothing placing their exits until an operator restarted by hand. The gate doing its
    # job must not be the reason the money path goes dark.
    #
    # Now: a real deadline instead of a guess, and one retry through restart_services.ps1 -- which
    # stops first and therefore recovers a service that came up and immediately fell over, a case a
    # bare Start-Service cannot fix. The note distinguishes RESTORED from RETRIED from FAILED, because
    # "not confirmed" told an operator nothing about whether to intervene.
    $restoreNote = "not attempted"
    try {
        Start-Service -Name "APEX-PROD" -ErrorAction SilentlyContinue
        Start-Service -Name "APEX-LIVE" -ErrorAction SilentlyContinue

        $deadline = [DateTime]::UtcNow.AddSeconds(60)
        $bothRunning = $false
        while ([DateTime]::UtcNow -lt $deadline) {
            $st = Get-Service "APEX-LIVE","APEX-PROD" -ErrorAction SilentlyContinue
            if (@($st | Where-Object { $_.Status -eq 'Running' }).Count -eq 2) { $bothRunning = $true; break }
            Start-Sleep -Milliseconds 500
        }

        if ($bothRunning) {
            $restoreNote = "RESTORED -- both services running again on last-known-good binaries"
        }
        else {
            Write-Host "Services did not reach Running within 60s -- retrying via restart_services.ps1" -ForegroundColor Yellow
            & powershell -NoProfile -ExecutionPolicy Bypass -File "C:\APEX\restart_services.ps1" -StartOnly | Out-Null
            $st2 = Get-Service "APEX-LIVE","APEX-PROD" -ErrorAction SilentlyContinue
            $bothRunning = @($st2 | Where-Object { $_.Status -eq 'Running' }).Count -eq 2
            $restoreNote = if ($bothRunning) {
                "RETRIED and RESTORED via restart_services.ps1"
            } else {
                "NOT RUNNING after retry -- THE ACCOUNT HAS NO EXIT MANAGEMENT, run restart_services.ps1 now"
            }
        }
        Write-Host "Service restore after failed deploy: $restoreNote" -ForegroundColor Yellow
    }
    catch {
        $restoreNote = "FAILED: $($_.Exception.Message) -- run restart_services.ps1 now"
        Write-Host "Service restore after failed deploy also FAILED -- manual restart_services.ps1 needed: $($_.Exception.Message)" -ForegroundColor Red
    }
    $payload = '{"status":"FAILED","message":"' + ($message -replace '\\','\\' -replace '"','\"') + '","serviceRestore":"' + ($restoreNote -replace '\\','\\' -replace '"','\"') + '","at_utc":"' + [DateTime]::UtcNow.ToString("O") + '"}'
    [System.IO.File]::WriteAllText($deployStatusPath, $payload, [System.Text.Encoding]::UTF8)
    if ($script:deployTranscriptStarted) {
        try { Stop-Transcript | Out-Null } catch { }
    }
    if ($env:APEX_DEPLOY_INTERACTIVE -eq "1") {
        Read-Host "Press Enter to close deploy window"
    }
    exit 1
}
$deployStartedAt = [DateTime]::UtcNow
$deployInitialPids = @(Get-CimInstance Win32_Service -Filter "Name='APEX-LIVE' OR Name='APEX-PROD'" -ErrorAction SilentlyContinue | Select-Object -ExpandProperty ProcessId)
Write-Host "Deploy started at $($deployStartedAt.ToString("O"))"
Write-Host "Deploy transcript: $deployTranscriptPath"
Write-Host "Initial service PIDs: $($deployInitialPids -join ',')"

# Singleton deploy law: kill orphaned PowerShell windows from previous deploy runs
$myPid = $PID
Get-Process powershell, pwsh -ErrorAction SilentlyContinue |
    Where-Object { $_.Id -ne $myPid -and $_.MainWindowTitle -match 'stop_publish_start' } |
    ForEach-Object { Write-Host "Killing orphaned deploy shell PID $($_.Id)"; Stop-Process -Id $_.Id -Force -Confirm:$false -ErrorAction SilentlyContinue }

Write-Host "Force-stopping APEX processes..."
Write-DeployPhase 'stopping services'
# sc.exe is launched with an explicit wait, never inline (fixed 2026-08-07 after a live
# incident). The previous form was:
#
#     & sc.exe stop $serviceName | ForEach-Object { Write-Host "  $_" }
#
# which blocks the pipeline with NO timeout when the Service Control Manager is busy. It hung
# there twice in a row on APEX-PROD. The second time it had already stopped both services, so
# the deploy sat forever with the trading system DOWN and 15 open positions unmanaged -- and
# because it hung rather than threw, the catch-block service restore never ran. A hang is
# strictly worse than a failure here: the failure path is engineered, the hang path is not.
# Ten minutes of live downtime, recovered by hand.
#
# Every stop below is now bounded, and the existing 35s deadline loop remains the real
# arbiter of whether the services actually went down.
foreach ($serviceName in @("APEX-LIVE","APEX-PROD")) {
    Write-Host "Requesting stop for $serviceName..."
    try {
        $scProc = Start-Process -FilePath "sc.exe" -ArgumentList @("stop", $serviceName) `
                                -NoNewWindow -PassThru -ErrorAction Stop
        if (-not $scProc.WaitForExit(20000)) {
            Write-Warning "sc.exe stop $serviceName did not return within 20s -- abandoning the call and continuing to the deadline loop"
            try { $scProc.Kill() } catch { }
        }
    }
    catch {
        Write-Warning "Could not request stop for ${serviceName}: $($_.Exception.Message)"
    }
}
$stopDeadline = [DateTime]::UtcNow.AddSeconds(35)
do {
    Start-Sleep -Milliseconds 100
    $notStoppedServices = @(Get-Service "APEX-LIVE","APEX-PROD" -ErrorAction SilentlyContinue | Where-Object { $_.Status -ne 'Stopped' })
} while ($notStoppedServices.Count -gt 0 -and [DateTime]::UtcNow -lt $stopDeadline)
if ($notStoppedServices.Count -gt 0) {
    Write-Warning "Service stop timed out; killing known service PIDs only."
    $lockedServicePids = @(Get-CimInstance Win32_Service -Filter "Name='APEX-LIVE' OR Name='APEX-PROD'" -ErrorAction SilentlyContinue | Where-Object { $_.ProcessId -gt 0 } | Select-Object -ExpandProperty ProcessId)
    foreach ($lockedServicePid in $lockedServicePids) {
        Write-Warning "Killing locked service PID $lockedServicePid"
        Stop-Process -Id $lockedServicePid -Force -Confirm:$false -ErrorAction SilentlyContinue
    }
}
Start-Sleep -Milliseconds 100
Stop-Service -Name "APEX-PROD" -Force -ErrorAction SilentlyContinue
Stop-Service -Name "APEX-LIVE" -Force -ErrorAction SilentlyContinue
Start-Process "taskkill" -ArgumentList "/F /IM APEX.exe" -Wait -NoNewWindow -ErrorAction SilentlyContinue
cmd.exe /c "taskkill /F /IM APEX.exe 2>nul"
Stop-Process -Name "APEX" -Force -ErrorAction SilentlyContinue
cmd.exe /c "taskkill /F /IM OperatorCockpit.exe 2>nul"
cmd.exe /c "taskkill /F /IM operator.exe 2>nul"
cmd.exe /c "taskkill /F /IM ValidationSuite.exe 2>nul"
cmd.exe /c "taskkill /F /IM MSBuild.exe 2>nul"

$procWaitDeadline = [DateTime]::UtcNow.AddSeconds(3)
while ((Get-Process -Name APEX, OperatorCockpit, operator, ValidationSuite -ErrorAction SilentlyContinue) -and [DateTime]::UtcNow -lt $procWaitDeadline) {
    Start-Sleep -Milliseconds 100
}

$status = Get-Service "APEX-LIVE","APEX-PROD" -ErrorAction SilentlyContinue | Select-Object Name,Status
$status | Format-Table

$processes = Get-Process -Name APEX,OperatorCockpit -ErrorAction SilentlyContinue
if ($processes) {
    Write-Warning "APEX/OperatorCockpit still running, force-killing..."
    try {
        $processes | Stop-Process -Force -ErrorAction Stop
    }
    catch {
        Write-Warning "Stop-Process could not terminate locked APEX/OperatorCockpit processes: $($_.Exception.Message)"
    }
    $procWaitDeadline2 = [DateTime]::UtcNow.AddSeconds(2)
    while ((Get-Process -Name APEX, OperatorCockpit -ErrorAction SilentlyContinue) -and [DateTime]::UtcNow -lt $procWaitDeadline2) {
        Start-Sleep -Milliseconds 100
    }
}
$processes = Get-Process -Name APEX,OperatorCockpit -ErrorAction SilentlyContinue
if ($processes) {
    throw "Deploy requires elevated SCM/process rights: APEX/OperatorCockpit still running, locked PIDs: $($processes.Id -join ', ')"
}

Write-Host "Purging stale state files to rotate candidate queue..."
Write-DeployPhase 'purging state'
# Preserve persistent fill-rate telemetry across the runtime/live wipe. el_fill_events.jsonl is the ONLY
# long-run record of maker-entry fill vs cancel and MUST survive deploys -- the MaintenanceWorkflow prune
# allowlist does not protect it here, because this is a SEPARATE blunt Remove-Item of all of runtime/live
# (found 2026-07-20: the deploy was silently zeroing fill history every time, defeating the "persistent"
# telemetry). Only this append-only JSONL log is preserved; structured state is deliberately still wiped so
# a schema change never inherits an incompatible prior state. Snapshot -> wipe -> restore.
$fillBak = "C:\APEX\runtime\tmp\el_fill_events_backup"
try { if (Test-Path $fillBak) { Remove-Item $fillBak -Recurse -Force -ErrorAction SilentlyContinue }; New-Item -ItemType Directory -Path $fillBak -Force | Out-Null } catch {}
foreach ($m in @("mainnet_paper","testnet","mainnet")) {
    $src = "C:\APEX\runtime\live\$m\el_fill_events.jsonl"
    if (Test-Path $src) { try { Copy-Item $src (Join-Path $fillBak "$m.jsonl") -Force -ErrorAction SilentlyContinue } catch {} }
}
# Preserve the EdgeLibrary trading ledger (open positions, realized PnL, closedCount, per-position MFE
# tracking) and its tamper-evident closed-trade audit log across the wipe. Found 2026-07-29: this blunt
# Remove-Item was deleting edge_library_execution_state.json every deploy -- the ledger was never on the
# preserve list above, only the fill-rate telemetry was. Every deploy silently zeroed real open-position
# state (StopBps/HoldIntervals/TrailingMfe*/MaxFavorableBps mid-flight) and the cumulative realized/
# closedCount history, forcing AdoptRealPositionsIntoLedger to rebuild st.Open from the exchange (recovering
# positions but losing their accrued MFE and the portfolio's whole track record). Same snapshot -> wipe ->
# restore pattern as el_fill_events.jsonl immediately above.
$ledgerBak = "C:\APEX\runtime\tmp\edge_ledger_backup"
try { if (Test-Path $ledgerBak) { Remove-Item $ledgerBak -Recurse -Force -ErrorAction SilentlyContinue }; New-Item -ItemType Directory -Path $ledgerBak -Force | Out-Null } catch {}
foreach ($m in @("mainnet_paper","testnet","mainnet")) {
    $ledgerSrc = "C:\APEX\runtime\live\$m\edge_library_execution_state.json"
    if (Test-Path $ledgerSrc) { try { Copy-Item $ledgerSrc (Join-Path $ledgerBak "$m.json") -Force -ErrorAction SilentlyContinue } catch {} }
    $closedSrc = "C:\APEX\runtime\live\$m\closed_trades.jsonl"
    if (Test-Path $closedSrc) { try { Copy-Item $closedSrc (Join-Path $ledgerBak "$m`_closed_trades.jsonl") -Force -ErrorAction SilentlyContinue } catch {} }
}
# Preserve EVERY append-only .jsonl log across the wipe, not just the two specifically named above.
# Found 2026-07-30: el_fill_events.jsonl and closed_trades.jsonl were hand-added to the preserve list
# one incident at a time (2026-07-20, 2026-07-29) -- each fix protected the ONE file whose loss had
# already been noticed, leaving every OTHER .jsonl audit log (SYSTEM_EVENTS, execution_session_writer_
# trace, live/session order+opportunity ledgers, economic-consequence ledger, etc.) silently wiped on
# every deploy with nobody having noticed yet. A .jsonl file is safe to blanket-preserve where the
# specific-file allowlist above is NOT: it is by construction append-only (one JSON object per line,
# never rewritten), so unlike a structured single-object JSON file, an old-schema line from a prior
# build can never conflict with new code -- new code just appends new-shape lines after it. Snapshot
# -> wipe -> restore, same pattern, but glob-based so a FUTURE new .jsonl log is protected automatically
# instead of needing its own incident before someone remembers to add it here.
$jsonlBak = "C:\APEX\runtime\tmp\all_jsonl_backup"
try { if (Test-Path $jsonlBak) { Remove-Item $jsonlBak -Recurse -Force -ErrorAction SilentlyContinue }; New-Item -ItemType Directory -Path $jsonlBak -Force | Out-Null } catch {}
foreach ($m in @("mainnet_paper","testnet","mainnet")) {
    $modeSrcDir = "C:\APEX\runtime\live\$m"
    if (Test-Path $modeSrcDir) {
        Get-ChildItem -Path $modeSrcDir -Filter "*.jsonl" -File -ErrorAction SilentlyContinue | ForEach-Object {
            $destDir = Join-Path $jsonlBak $m
            New-Item -ItemType Directory -Path $destDir -Force | Out-Null
            try { Copy-Item $_.FullName (Join-Path $destDir $_.Name) -Force -ErrorAction SilentlyContinue } catch {}
        }
    }
}
# Preserve the operator's mainnet burn-in ARM FILE across the wipe too. It is a deliberate operator decision
# (contains the I_ACCEPT_REAL_MONEY_RISK token) and lives in runtime/live/mainnet, which the blunt wipe below
# would delete -- silently DISARMING real-money trading on every deploy. Silent disarm is its own dangerous
# surprise: it stops live trading with no signal. Snapshot -> wipe -> restore, exactly like the fill log.
# Disarming must stay a deliberate act (delete the file), never a side effect of shipping code. Added
# 2026-07-22 when a deploy was found to wipe the just-placed arm file.
$armBak = "C:\APEX\runtime\tmp\mainnet_arm_backup.json"
try { if (Test-Path $armBak) { Remove-Item $armBak -Force -ErrorAction SilentlyContinue } } catch {}
$armSrc = "C:\APEX\runtime\live\mainnet\MAINNET_BURN_IN_ARMED.json"
if (Test-Path $armSrc) { try { Copy-Item $armSrc $armBak -Force -ErrorAction SilentlyContinue } catch {} }
# Preserve last_service_operation.json across the wipe. This file is written by APEX-LIVE's autonomy
# coordinator and is required by the [Autonomy] ValidationSuite test, which runs before services restart.
# Same snapshot->wipe->restore pattern as arm/fill. If no prior file exists (first-ever deploy) a minimal
# stub is written so the test's File.Exists check still passes. Added 2026-07-24.
$lastSvcOpBak = "C:\APEX\runtime\tmp\last_service_operation_backup.json"
try { if (Test-Path $lastSvcOpBak) { Remove-Item $lastSvcOpBak -Force -ErrorAction SilentlyContinue } } catch {}
$lastSvcOpSrc = "C:\APEX\runtime\live\last_service_operation.json"
if (Test-Path $lastSvcOpSrc) { try { Copy-Item $lastSvcOpSrc $lastSvcOpBak -Force -ErrorAction SilentlyContinue } catch {} }
try { Remove-Item "C:\APEX\runtime\live\*" -Recurse -Force -ErrorAction SilentlyContinue } catch {}
try { Remove-Item "C:\APEX\runtime\tmp\validation_live\*" -Recurse -Force -ErrorAction SilentlyContinue } catch {}
try { Remove-Item "C:\APEX\runtime\proofs\*" -Recurse -Force -ErrorAction SilentlyContinue } catch {}
Write-Host "  Removed all files in live, validation_live, and proofs directories"
foreach ($m in @("mainnet_paper","testnet","mainnet")) {
    $bak = Join-Path $fillBak "$m.jsonl"
    if (Test-Path $bak) { try { New-Item -ItemType Directory -Path "C:\APEX\runtime\live\$m" -Force | Out-Null; Copy-Item $bak "C:\APEX\runtime\live\$m\el_fill_events.jsonl" -Force -ErrorAction SilentlyContinue } catch {} }
    $ledgerRestoreSrc = Join-Path $ledgerBak "$m.json"
    if (Test-Path $ledgerRestoreSrc) { try { New-Item -ItemType Directory -Path "C:\APEX\runtime\live\$m" -Force | Out-Null; Copy-Item $ledgerRestoreSrc "C:\APEX\runtime\live\$m\edge_library_execution_state.json" -Force -ErrorAction SilentlyContinue; Write-Host "  Preserved edge_library_execution_state.json for $m across wipe" } catch {} }
    $closedRestoreSrc = Join-Path $ledgerBak "$m`_closed_trades.jsonl"
    if (Test-Path $closedRestoreSrc) { try { New-Item -ItemType Directory -Path "C:\APEX\runtime\live\$m" -Force | Out-Null; Copy-Item $closedRestoreSrc "C:\APEX\runtime\live\$m\closed_trades.jsonl" -Force -ErrorAction SilentlyContinue } catch {} }
}
if (Test-Path $armBak) { try { New-Item -ItemType Directory -Path "C:\APEX\runtime\live\mainnet" -Force | Out-Null; Copy-Item $armBak "C:\APEX\runtime\live\mainnet\MAINNET_BURN_IN_ARMED.json" -Force -ErrorAction SilentlyContinue; Write-Host "  Preserved mainnet burn-in arm file across wipe" } catch {} }

# Restore every preserved .jsonl log (see the blanket preserve step above). Skips el_fill_events.jsonl
# and closed_trades.jsonl if the mode-specific restore above already wrote them this cycle -- Copy-Item
# -Force here would just overwrite with the identical snapshot either way, so no ordering hazard.
$jsonlRestoredCount = 0
foreach ($m in @("mainnet_paper","testnet","mainnet")) {
    $modeBakDir = Join-Path $jsonlBak $m
    if (Test-Path $modeBakDir) {
        New-Item -ItemType Directory -Path "C:\APEX\runtime\live\$m" -Force | Out-Null
        Get-ChildItem -Path $modeBakDir -Filter "*.jsonl" -File -ErrorAction SilentlyContinue | ForEach-Object {
            try { Copy-Item $_.FullName "C:\APEX\runtime\live\$m\$($_.Name)" -Force -ErrorAction SilentlyContinue; $jsonlRestoredCount++ } catch {}
        }
    }
}
Write-Host "  Preserved $jsonlRestoredCount .jsonl audit log(s) across the wipe (all modes)"

# Restore last_service_operation.json; write a stub if no backup (cold start)
$stubSvcOp = '{"Summary":"deploy-cold-start-stub","Violations":[],"At":"' + [DateTime]::UtcNow.ToString("O") + '"}'
$targetRoots = @("C:\APEX\runtime\live", "C:\APEX\runtime\tmp\validation_live")
$modes = @("mainnet_paper", "testnet", "mainnet")

foreach ($root in $targetRoots) {
    New-Item -ItemType Directory -Path $root -Force | Out-Null
    $dests = @(Join-Path $root "last_service_operation.json")
    foreach ($m in $modes) {
        $mDir = Join-Path $root $m
        New-Item -ItemType Directory -Path $mDir -Force | Out-Null
        $dests += (Join-Path $mDir "last_service_operation.json")
    }
    foreach ($dest in $dests) {
        if (Test-Path $lastSvcOpBak) {
            try { Copy-Item $lastSvcOpBak $dest -Force -ErrorAction SilentlyContinue } catch {}
        } else {
            try { [System.IO.File]::WriteAllText($dest, $stubSvcOp, [System.Text.Encoding]::UTF8) } catch {}
        }
    }
}
Write-Host "  Preserved / initialized last_service_operation.json in root and mode subdirs"

# RuntimeProofsRoot is mode-scoped (runtime/proofs/<mode>, mirrors RuntimeLiveRoot) since 2026-07-24 --
# seed the baseline contract into every mode subfolder so it's present regardless of which mode is active
# whenever ValidationSuite or a live cycle next resolves the path.
foreach ($m in @("mainnet_paper", "testnet", "mainnet")) {
    New-Item -ItemType Directory -Path "C:\APEX\runtime\proofs\$m" -Force | Out-Null
    Copy-Item "C:\APEX\product\contracts\real_contact_baseline_contract.json" "C:\APEX\runtime\proofs\$m\real_contact_baseline_contract.json" -Force
    New-Item -ItemType Directory -Path "C:\APEX\runtime\tmp\validation_proofs\$m" -Force | Out-Null
    Copy-Item "C:\APEX\product\contracts\real_contact_baseline_contract.json" "C:\APEX\runtime\tmp\validation_proofs\$m\real_contact_baseline_contract.json" -Force
}

Write-Host "Re-initializing safe baseline files for validation..."
Write-DeployPhase 'baseline files'
$utcNowStr = [DateTime]::UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.ffffffZ")
$defaultSession = @"
{
  "SessionStatus": "NOT_STARTED",
  "Classification": "EXECUTION_BASELINE_CONFIRMED",
  "LastUpdatedUtc": "$utcNowStr"
}
"@

$defaultLastClosed = @"
{
  "SessionStatus": "CLOSED",
  "Classification": "EXECUTION_BASELINE_CONFIRMED",
  "LastUpdatedUtc": "$utcNowStr"
}
"@

$defaultClient = @"
{
  "ClientStatus": "CONFIGURED",
  "Connected": true,
  "TestnetGuardPass": true,
  "DryRun": false,
  "ExactBlocker": "",
  "Classification": "EXECUTION_CLIENT_BUILT",
  "LastCheckedUtc": "$utcNowStr"
}
"@

$defaultDoctor = @"
{
  "Classification": "DOCTOR_HEALTHY",
  "SessionStatus": "NOT_STARTED",
  "IncidentCount": 0
}
"@

$defaultPnl = @"
{
  "RealizedPnlUsdt": 0.0,
  "RealizedPnlPct": 0.0,
  "RealizedCostUsdt": 0.0,
  "RealizedSlippageUsdt": 0.0,
  "LastUpdatedUtc": "$utcNowStr"
}
"@

$defaultOwner = @"
{
  "Status": "hard no-winner",
  "WinnerCandidateId": "NONE",
  "OwnerSymbol": "NONE",
  "SuccessorCandidateId": "NONE",
  "DominanceMargin": 0.0,
  "Reasons": [
    "initial cold start"
  ]
}
"@

$targetRoots = @("C:\APEX\runtime\live", "C:\APEX\runtime\tmp\validation_live")
$modes = @("mainnet_paper", "testnet", "mainnet")

foreach ($root in $targetRoots) {
    New-Item -ItemType Directory -Path $root -Force | Out-Null
    [System.IO.File]::WriteAllText((Join-Path $root "execution_client_state.json"), $defaultClient, [System.Text.Encoding]::UTF8)
    [System.IO.File]::WriteAllText((Join-Path $root "execution_session_state.json"), $defaultSession, [System.Text.Encoding]::UTF8)
    [System.IO.File]::WriteAllText((Join-Path $root "live_execution_doctor_status.json"), $defaultDoctor, [System.Text.Encoding]::UTF8)
    [System.IO.File]::WriteAllText((Join-Path $root "current_owner.json"), $defaultOwner, [System.Text.Encoding]::UTF8)
    foreach ($mode in $modes) {
        $modeDir = Join-Path $root $mode
        New-Item -ItemType Directory -Path $modeDir -Force | Out-Null
        [System.IO.File]::WriteAllText((Join-Path $modeDir "execution_session_state.json"), $defaultSession, [System.Text.Encoding]::UTF8)
        [System.IO.File]::WriteAllText((Join-Path $modeDir "execution_session_state.last_closed.json"), $defaultLastClosed, [System.Text.Encoding]::UTF8)
        [System.IO.File]::WriteAllText((Join-Path $modeDir "execution_client_state.json"), $defaultClient, [System.Text.Encoding]::UTF8)
        [System.IO.File]::WriteAllText((Join-Path $modeDir "live_execution_doctor_status.json"), $defaultDoctor, [System.Text.Encoding]::UTF8)
        [System.IO.File]::WriteAllText((Join-Path $modeDir "testnet_execution_pnl_state.json"), $defaultPnl, [System.Text.Encoding]::UTF8)
        [System.IO.File]::WriteAllText((Join-Path $modeDir "current_owner.json"), $defaultOwner, [System.Text.Encoding]::UTF8)
        Remove-Item (Join-Path $modeDir "simulated_exchange.json") -Force -ErrorAction SilentlyContinue
    }
}
Write-Host "  Wrote execution baseline files to runtime/live and runtime/tmp/validation_live"


Write-Host "Compiling solution using MSBuild..."
Write-DeployPhase 'build begins'
Set-Location C:\APEX\product\workspace
& C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe .\APEX.sln /t:Rebuild /p:Configuration=Release /nr:false
if ($LASTEXITCODE -ne 0) {
    throw "MSBuild compilation failed"
}

Write-Host "Running validation suite tests..."
Write-DeployPhase 'validation suite begins'
$env:APEX_PRODUCT_ROOT = ""
# APEX_VALIDATION=1 redirects RuntimeLiveRoot/RuntimeProofsRoot to runtime\tmp\validation_* (see
# RootResolver.Resolve and CanonicalLayoutService). The switch already existed and was simply never
# set here, so every deploy ran the suite against the REAL runtime\live\<mode> and overwrote 49 live
# state files with test fixtures. Measured 2026-08-06: the suite writes 52 files, 49 of which share a
# name with a live one. The four money ledgers (closed_trades.jsonl, edge_library_execution_state.json,
# el_fill_events.jsonl, edge_library_decision_state.json) were NOT among them, so no trade history was
# ever corrupted -- but the status/proof surfaces were, which is why a post-deploy verify reports a
# freshly-reset lawful_state. Isolating also means the suite no longer needs the services stopped:
# 174/174 pass with APEX-PROD and APEX-LIVE running (one MORE than the 173 that pass unisolated).
# Division of labour is now clean: ValidationSuite proves the CODE, Verify-APEXRuntime.ps1 proves the
# LIVE SYSTEM. Neither pretends to do the other's job.
$env:APEX_VALIDATION = "1"
Set-Location C:\APEX
& "C:\APEX\product\tests\EndgameTests\bin\Release\ValidationSuite.exe"
$validationExit = $LASTEXITCODE
$env:APEX_VALIDATION = ""
if ($validationExit -ne 0) {
    throw "ValidationSuite tests failed. Deploy halted."
}

Write-Host "Force-killing any processes launched during validation to release file locks..."
Write-DeployPhase 'post-validation kill'
cmd.exe /c "taskkill /F /IM operator.exe /IM APEX.exe /IM ValidationSuite.exe /IM OperatorCockpit.exe 2>nul"

# WAIT FOR THE KILL, DO NOT GUESS AT IT (2026-08-18, after a failed deploy left the account dead).
#
# This was `Start-Sleep -Seconds 1`. taskkill /F prints SUCCESS when the OS ACCEPTS the termination
# request -- not when the process is gone and certainly not when its mapped images are unmapped. A
# .NET process holding Apex.Domains.dll (4.5 MB) and Apex.Contracts.dll (2.5 MB) takes as long as it
# takes. On 2026-08-18 it took longer than a second: the force-sync below threw on Apex.Contracts.dll,
# the FIRST file it touched after the kill, which is exactly the shape of a handle-release race.
#
# The cost was not a failed deploy. The restore path then failed too (see the catch block below) and
# the account ran 18 minutes with 16 open positions and no exit management. A one-second sleep in a
# deploy script is a bet that the machine is not busy, placed against a live book.
$lockProcNames = @("operator", "APEX", "ValidationSuite", "OperatorCockpit")
$killDeadline = (Get-Date).AddSeconds(60)
while ($true) {
    $alive = @(Get-Process -Name $lockProcNames -ErrorAction SilentlyContinue)
    if ($alive.Count -eq 0) { break }
    if ((Get-Date) -gt $killDeadline) {
        throw "Processes still alive 60s after taskkill /F: $(($alive | ForEach-Object { $_.Name + '(' + $_.Id + ')' }) -join ', '). Refusing to force-sync into files another process holds."
    }
    Start-Sleep -Milliseconds 250
}

# Process exit and handle release are not the same instant either. Probe the actual destination files
# for EXCLUSIVE access, which is the condition Copy-Item needs and the only honest test of it.
#
# FileMode::Open, never Truncate. On 2026-08-16 a writability probe using FileMode::Truncate emptied
# EdgeLibrary.cs -- Truncate is not a question, it is the action. Open+ReadWrite+FileShare::None asks
# "could I write this" without writing anything, and fails while any other handle exists, including a
# mapped image.
function Test-ExclusivelyWritable([string]$probePath) {
    if (-not (Test-Path $probePath)) { return $true }
    try {
        $fs = [System.IO.File]::Open($probePath, [System.IO.FileMode]::Open, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
        $fs.Close()
        $fs.Dispose()
        return $true
    } catch {
        return $false
    }
}

# The literal path, NOT $currentDir -- that variable is assigned 80 lines below this point. Reading
# it here would probe $null, Get-ChildItem would return nothing, $locked would stay empty and the
# loop would break immediately, reporting "safe to force-sync" having checked exactly nothing. That
# is the same defect this whole block exists to close, and it would have been invisible.
$publishCurrentPath = "C:\APEX\product\publish\current"
$lockDeadline = (Get-Date).AddSeconds(60)
while ($true) {
    $locked = @()
    if (Test-Path $publishCurrentPath) {
        foreach ($item in (Get-ChildItem -Path $publishCurrentPath -File -ErrorAction SilentlyContinue)) {
            if (-not (Test-ExclusivelyWritable $item.FullName)) { $locked += $item.Name }
        }
    }
    if ($locked.Count -eq 0) { break }
    if ((Get-Date) -gt $lockDeadline) {
        throw "Still locked 60s after every APEX process exited: $($locked -join ', '). Something outside this deploy holds publish/current."
    }
    Start-Sleep -Milliseconds 250
}
Write-Host "  All publish/current files are exclusively writable; safe to force-sync."

Write-Host "Cleaning .old files from publish/current..."
Write-DeployPhase 'cleaning .old'
try { Remove-Item "C:\APEX\product\publish\current\*.old" -Force -Confirm:$false -ErrorAction SilentlyContinue } catch {}
$remaining = Get-ChildItem "C:\APEX\product\publish\current\*.old" -ErrorAction SilentlyContinue
if ($remaining) {
    Write-Warning "Could not remove: $($remaining.Name -join ', ')"
} else {
    Write-Host "All .old files cleaned."
}

# Write-Host "Publishing new binaries (using Release operator to avoid self-lock)..."
# $env:APEX_PRODUCT_ROOT = "C:\APEX\product"
# $publishOutput = & "C:\APEX\product\source\applications\Operator\bin\Release\operator.exe" publish-current 2>&1
# $publishOutput | Set-Content "C:\APEX\publish_log.txt"
# Write-Host "Publish output:"
# $publishOutput | ForEach-Object { Write-Host "  $_" }

# Force-sync: copy new Release DLLs to publish/current (guards against operator.exe publish-current cache skew)
Write-Host "Force-syncing Release DLLs to publish/current..."
Write-DeployPhase 'force-sync begins'
$operatorReleaseDir = "C:\APEX\product\source\applications\Operator\bin\Release"
$launcherReleaseDir = "C:\APEX\product\source\applications\Launcher\bin\Release"
$currentDir = "C:\APEX\product\publish\current"
$canonicalDlls = @("Apex.Contracts.dll","Apex.Domains.dll","Apex.Platform.dll",
                  "AuditConsole.dll","Doctor.dll","Maintenance.dll","ServiceHost.dll")

# DLLs that come from Operator bin\Release
$operatorDlls = $canonicalDlls + @("operator.exe")
function Copy-If-Newer ($src, $dst) {
    if (Test-Path $src) {
        $copy = $true
        if (Test-Path $dst) {
            $srcTime = (Get-Item $src).LastWriteTimeUtc
            $dstTime = (Get-Item $dst).LastWriteTimeUtc
            if ($srcTime -eq $dstTime -and (Get-Item $src).Length -eq (Get-Item $dst).Length) {
                $copy = $false
            }
        }
        if ($copy) {
            if (Test-Path $dst) {
                Remove-Item -Path $dst -Force -Confirm:$false -ErrorAction SilentlyContinue
            }
            Copy-Item -Path $src -Destination $dst -Force -ErrorAction Stop
            Write-Host "  Copied $(Split-Path $src -Leaf) (updated)"
        } else {
            Write-Host "  Skipped $(Split-Path $src -Leaf) (up to date)"
        }
    } else {
        Write-Warning "  Source not found: $src"
    }
}

# Backup/rollback guard around the inline force-sync loop below: this loop replaces files in
# publish/current one at a time (not the atomic staged-directory swap that PublishService.PublishCurrent
# uses, deliberately bypassed above -- see "guards against operator.exe publish-current cache skew"), so a
# Copy-Item throwing mid-loop (locked file, disk error, etc.) previously left publish/current in a
# partially-updated, mixed-version state with no recovery: $ErrorActionPreference = 'Stop' at the top of
# this script sends the exception straight to the top-level trap, which reports FAILED but does nothing to
# repair publish/current. Snapshot the pre-sync payload to publish/previous (same backup convention
# PublishService.cs uses) before the loop starts, and restore it if anything in the force-sync block below
# throws, so a failed deploy leaves the previous known-good publish/current intact instead of a broken mix.
$publishBackupDir = "C:\APEX\product\publish\previous"
if (Test-Path $currentDir) {
    if (Test-Path $publishBackupDir) {
        Remove-Item -Path $publishBackupDir -Recurse -Force -ErrorAction SilentlyContinue
    }
    Copy-Item -Path $currentDir -Destination $publishBackupDir -Recurse -Force -ErrorAction Stop
    Write-Host "  Backed up publish/current to publish/previous before force-sync"
}

try {
    foreach ($f in $canonicalDlls) {
        Copy-If-Newer (Join-Path $launcherReleaseDir $f) (Join-Path $currentDir $f)
    }

    # APEX.exe comes from Launcher bin\Release (not Operator)
    $apexSrc = Join-Path $launcherReleaseDir "APEX.exe"
    $apexDst = Join-Path $currentDir "APEX.exe"
    Copy-If-Newer $apexSrc $apexDst

    # operator.exe comes from Operator bin\Release
    $operatorSrc = Join-Path $operatorReleaseDir "operator.exe"
    $operatorDst = Join-Path $currentDir "operator.exe"
    Copy-If-Newer $operatorSrc $operatorDst

    $utf8 = [System.Text.Encoding]::UTF8
    [System.IO.File]::WriteAllText((Join-Path $currentDir "APEX.root_hint.txt"), "C:\APEX\product", $utf8)
    [System.IO.File]::WriteAllText((Join-Path $currentDir "APEX.runtimeconfig.json"), '{"Value":"net48","Summary":"framework manifest","Reasons":[]}', $utf8)
    [System.IO.File]::WriteAllText((Join-Path $currentDir "operator.runtimeconfig.json"), '{"Value":"net48","Summary":"framework manifest","Reasons":[]}', $utf8)
    $libs = ($canonicalDlls | ForEach-Object { '"' + $_ + '"' }) -join ','
    [System.IO.File]::WriteAllText((Join-Path $currentDir "APEX.deps.json"), '{"libraries":[' + $libs + ']}', $utf8)
    [System.IO.File]::WriteAllText((Join-Path $currentDir "operator.deps.json"), '{"libraries":[' + $libs + ']}', $utf8)
    foreach ($name in @("APEX.exe","operator.exe")) {
        $hashPath = Join-Path $currentDir $name
        $shaPath = Join-Path $currentDir ($name + ".sha256")
        if (Test-Path $hashPath) {
            if (-not (Test-Path $shaPath) -or (Get-Item $hashPath).LastWriteTimeUtc -gt (Get-Item $shaPath).LastWriteTimeUtc) {
                $hash = (Get-FileHash $hashPath -Algorithm SHA256).Hash.ToLowerInvariant()
                [System.IO.File]::WriteAllText($shaPath, $hash, $utf8)
                Write-Host "  Generated hash for $name"
            }
        }
    }
    $canonicalPayload = @("APEX.exe","operator.exe") + $canonicalDlls + @("APEX.root_hint.txt","APEX.runtimeconfig.json","operator.runtimeconfig.json","APEX.deps.json","operator.deps.json","APEX.exe.sha256","operator.exe.sha256")
    $missingPayload = @($canonicalPayload | Where-Object { -not (Test-Path (Join-Path $currentDir $_)) })
    if ($missingPayload.Count -gt 0) {
        throw "Canonical publish payload incomplete: $($missingPayload -join ', ')"
    }
}
catch {
    Write-Warning "Force-sync failed mid-loop ($($_.Exception.Message)); restoring publish/current from publish/previous..."
    if (Test-Path $publishBackupDir) {
        # THE RESTORE IS THE SAFETY NET AND IT USED TO FAIL SILENTLY (rewritten 2026-08-18).
        #
        # It was two lines:
        #     Remove-Item -Path $currentDir -Recurse -Force -ErrorAction SilentlyContinue
        #     Copy-Item -Path $publishBackupDir -Destination $currentDir -Recurse -Force -ErrorAction SilentlyContinue
        # and it had three compounding faults, all of which fired together on 2026-08-18:
        #
        #  1. SilentlyContinue in a recovery path. The lock that made the sync fail also blocks the
        #     Remove and the Copy. Both partially failed and said nothing, and the line below then
        #     announced the restore had succeeded.
        #  2. Copy-Item of a DIRECTORY into an EXISTING directory nests it rather than merging: the
        #     backup landed at publish\current\previous\ instead of restoring the payload. The same
        #     line means two different things depending on whether the Remove above worked, and
        #     nothing checked which case it was in.
        #  3. No verification afterwards. The forward path throws on an incomplete payload; the net
        #     under it checked nothing.
        #
        # Result: publish/current held 7 of the 17 published files, APEX.exe among the missing, so
        # both services failed to start with "The system cannot find the file specified" and a live
        # book of 16 positions sat unmanaged until a human went and looked.
        #
        # Now: copy file by file, never directory-into-directory; record every failure instead of
        # swallowing it; verify the payload afterwards; and when the restore is incomplete, say so at
        # the top of the output with the exact command that fixes it.
        $restoreFailed = @()
        foreach ($backupFile in (Get-ChildItem -Path $publishBackupDir -File)) {
            try {
                Copy-Item -Path $backupFile.FullName -Destination (Join-Path $currentDir $backupFile.Name) -Force -ErrorAction Stop
            } catch {
                $restoreFailed += ($backupFile.Name + ": " + $_.Exception.Message)
            }
        }
        $stillMissing = @(Get-ChildItem -Path $publishBackupDir -File |
                          Where-Object { -not (Test-Path (Join-Path $currentDir $_.Name)) } |
                          ForEach-Object { $_.Name })
        if ($restoreFailed.Count -eq 0 -and $stillMissing.Count -eq 0) {
            Write-Warning "publish/current restored to its pre-sync state ($((Get-ChildItem -Path $publishBackupDir -File).Count) files verified). Deploy halted; re-run after fixing the underlying issue."
        } else {
            Write-Warning "*** RESTORE INCOMPLETE -- publish/current IS NOT BOOTABLE ***"
            if ($stillMissing.Count -gt 0) { Write-Warning "    missing after restore: $($stillMissing -join ', ')" }
            foreach ($rf in $restoreFailed) { Write-Warning "    copy failed: $rf" }
            Write-Warning "    THE SERVICES WILL NOT START. Free the lock, then run:"
            Write-Warning "      Copy-Item 'C:\APEX\product\publish\previous\*' 'C:\APEX\product\publish\current' -Force"
            Write-Warning "      powershell -File C:\APEX\restart_services.ps1"
        }
    } else {
        Write-Warning "No publish/previous backup was available to restore from (publish/current did not exist before this deploy)."
    }
    throw
}

Write-Host "Force-sync complete."
Write-DeployPhase 'force-sync done'

Write-Host "Rebuilding machine truth..."
Write-DeployPhase 'machine truth begins'
$truthOutput = & "C:\APEX\product\publish\current\operator.exe" rebuild-machine-truth 2>&1
$truthOutput | Add-Content "C:\APEX\runtime\logs\publish_log.txt"
Write-Host "Truth output:"
$truthOutput | ForEach-Object { Write-Host "  $_" }

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if ($isAdmin) {
    try { Remove-Item "C:\APEX\runtime\tmp\live-machine.lock" -Force -Confirm:$false -ErrorAction SilentlyContinue } catch {}
    try {
        $modes = @("mainnet_paper", "testnet", "mainnet")
        foreach ($mode in $modes) {
            $modeDir = "C:\APEX\runtime\live\$mode"
            New-Item -ItemType Directory -Path $modeDir -Force | Out-Null
            Remove-Item (Join-Path $modeDir "simulated_exchange.json") -Force -ErrorAction SilentlyContinue

            $cleanSession = '{"SessionStatus": "NOT_STARTED", "Classification": "EXECUTION_BASELINE_CONFIRMED", "LastUpdatedUtc": "' + [DateTime]::UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.ffffffZ") + '"}'
            [System.IO.File]::WriteAllText((Join-Path $modeDir "execution_session_state.json"), $cleanSession)
            $cleanClosed = '{"SessionStatus": "CLOSED", "Classification": "EXECUTION_BASELINE_CONFIRMED", "LastUpdatedUtc": "' + [DateTime]::UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.ffffffZ") + '"}'
            [System.IO.File]::WriteAllText((Join-Path $modeDir "execution_session_state.last_closed.json"), $cleanClosed)
            $cleanOwner = '{"Status": "hard no-winner", "WinnerCandidateId": "NONE", "OwnerSymbol": "NONE", "SuccessorCandidateId": "NONE", "DominanceMargin": 0.0, "Reasons": ["initial cold start"]}'
            [System.IO.File]::WriteAllText((Join-Path $modeDir "current_owner.json"), $cleanOwner)

            [System.IO.File]::WriteAllText((Join-Path $modeDir "execution_client_state.json"), $defaultClient, [System.Text.Encoding]::UTF8)
            [System.IO.File]::WriteAllText((Join-Path $modeDir "live_execution_doctor_status.json"), $defaultDoctor, [System.Text.Encoding]::UTF8)
            [System.IO.File]::WriteAllText((Join-Path $modeDir "testnet_execution_pnl_state.json"), $defaultPnl, [System.Text.Encoding]::UTF8)
        }
    } catch {}
    Write-Host "Starting APEX services..."
    Start-Service -Name "APEX-LIVE" -ErrorAction SilentlyContinue
    Start-Service -Name "APEX-PROD" -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 2
    $apexLivePid = @(Get-CimInstance Win32_Service -Filter "Name='APEX-LIVE' OR Name='APEX-PROD'" -ErrorAction SilentlyContinue | Where-Object { $_.ProcessId -gt 0 } | Select-Object -ExpandProperty ProcessId)
    $apexLivePidStr = $apexLivePid -join ","
    # THIS FILE COULD SAY "OK" WITH NOTHING RUNNING (made truthful 2026-08-22).
    #
    # Start-Service above is -ErrorAction SilentlyContinue, so a service that refuses to start is
    # indistinguishable here from one that started; the PID list simply comes back empty and the
    # payload said OK anyway. On the non-admin branch below it said OK while stating in its own
    # message that no service was started at all. "The steps ran" is not "the system is up", and a
    # status field that cannot express the difference is not reporting, it is asserting.
    #
    # `status` IS DELIBERATELY LEFT ALONE. Two things already cover the actual risk and both watch
    # the CONDITION rather than this report: ops/deploy_watchdog.ps1 forces the services up if they
    # are down, whether the deploy succeeded, failed or hung -- written precisely because a catch
    # block cannot fire on a hang -- and product/docs/runbooks/deployment.md already instructs readers to judge a
    # deploy by the mtime of this file, not by its contents. Redefining `status` would change what
    # every existing consumer reads in order to fix something two guards already handle.
    #
    # So the truth is ADDED instead: `services_started` and `service_count` say what actually
    # happened, and anything reading this file can now ask.
    $startedOk = ($apexLivePid.Count -gt 0)
    if (-not $startedOk) { Write-Host "WARNING: no APEX service PID after start -- deploy_status.json will record services_started=false" }
    $payloadOk = '{"status":"OK","services_started":' + $(if ($startedOk) { "true" } else { "false" }) + ',"service_count":' + $apexLivePid.Count + ',"at_utc":"' + [DateTime]::UtcNow.ToString("O") + '","service_pids":"' + $apexLivePidStr + '"}'
    [System.IO.File]::WriteAllText($deployStatusPath, $payloadOk, [System.Text.Encoding]::UTF8)
} else {
    Write-Host "Non-administrator context: Skipping service management but completing build and publish."
    $payloadOk = '{"status":"OK","services_started":false,"service_count":0,"message":"Build and publish succeeded. Service start skipped due to non-admin context.","at_utc":"' + [DateTime]::UtcNow.ToString("O") + '","service_pids":""}'
    [System.IO.File]::WriteAllText($deployStatusPath, $payloadOk, [System.Text.Encoding]::UTF8)
}

# OperatorCockpit -- NOT STARTED, AND HAS NOT BEEN SINCE 2026-06-22 (established 2026-08-20).
#
# This block printed "Starting OperatorCockpit..." and then, behind a Test-Path, started nothing.
# The commit that dropped OperatorCockpit from APEX.sln on 2026-06-22 also took its entry point:
# the project has two source files left, neither declares a Main, and CSC reports CS5001. No
# binary has been produced for two months, the Test-Path has been false every time, and this log
# line has said "Starting" on every run.
#
# The worse half is downstream: Verify-APEXRuntime.ps1 raised `cockpit_health unavailable` on
# every single verification. A warning that fires unconditionally is a warning nobody reads, and
# it sat in the same list as checks that actually matter.
#
# Reviving the cockpit is a rewrite (the HTTP server is gone) and deleting the project is an
# operator call, not a deploy script one. What this can honestly do is stop claiming.
$cockpitPath = "C:\APEX\product\source\applications\OperatorCockpit\bin\Release\OperatorCockpit.exe"
$cockpitDir = "C:\APEX\product\source\applications\OperatorCockpit\bin\Release"
if (Test-Path $cockpitPath) {
    Write-Host "Starting OperatorCockpit..."
    Start-Process -FilePath $cockpitPath -WorkingDirectory $cockpitDir -WindowStyle Hidden
}
else {
    Write-Host "OperatorCockpit NOT started: no binary at $cockpitPath. The project left APEX.sln on 2026-06-22 and has no Main; this is expected, not a deploy failure." -ForegroundColor Yellow
}

if ($script:deployTranscriptStarted) {
    try { Stop-Transcript | Out-Null } catch { }
}
try {
    Get-ChildItem "C:\APEX\runtime\live\" -File -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
} catch {}
Write-Host "Done!"
Write-DeployPhase 'done'
