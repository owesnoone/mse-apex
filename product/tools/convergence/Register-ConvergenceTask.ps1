# Register-ConvergenceTask.ps1 - Registers the APEX Convergence Daemon in Windows Task Scheduler.
# Phase 2D of architecture design docs: runs `operator converge` once a day
# so convergence between benchmark and paper trading is measured continuously ("спортзал", not a
# one-off 10-minute check). Unlike Register-BackupTask.ps1 (which needs elevation to write encrypted
# archives to a protected drive), this task only reads runtime files and writes a report -- no admin
# rights required, so it registers under the current user's standard token (no UAC prompt).
$ErrorActionPreference = 'Stop'

$taskName = "APEX-ConvergenceDaemon"
$scriptPath = "C:\APEX\product\tools\convergence\Run-DailyConvergence.ps1"

if (-not (Test-Path $scriptPath)) {
    throw "Convergence runner script not found at: $scriptPath"
}

Write-Host "Registering scheduled task '$taskName'..."

# 1. Define action: Run powershell.exe hidden in background
$action = New-ScheduledTaskAction -Execute "powershell.exe" -Argument "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$scriptPath`""

# 2. Define trigger: once a day at 03:00 (after the daily calibration loop, before market open peaks)
$triggerTime = (Get-Date).Date.AddHours(3)
$triggerDaily = New-ScheduledTaskTrigger -Daily -At $triggerTime.ToString("HH:mm")

# 3. Define settings: same resilience posture as the backup task
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 15)

# 4. Define principal: run under the current logged-in user at standard (Limited) privilege --
# reading runtime files and writing a report needs no elevation, so registration does not require UAC.
$currentUser = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
$principal = New-ScheduledTaskPrincipal -UserId $currentUser -LogonType Interactive -RunLevel Limited

# 5. Register the task (replace if it already exists)
if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
    Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
    Write-Host "Unregistered existing task '$taskName'."
}

Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $triggerDaily -Settings $settings -Principal $principal | Out-Null

Write-Host "Scheduled task '$taskName' successfully registered in Windows Task Scheduler!"
Write-Host "Settings: Runs daily at $($triggerTime.ToString('HH:mm')) under account '$currentUser'."
exit 0
