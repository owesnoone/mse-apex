# Register-BackupTask.ps1 - Registers the APEX backup script in Windows Task Scheduler
# Run as Administrator.
$ErrorActionPreference = 'Stop'

$taskName = "APEX-Backup"
$scriptPath = "C:\APEX\product\tools\backup\Backup-APEX.ps1"

if (-not (Test-Path $scriptPath)) {
    throw "Backup script not found at: $scriptPath"
}

Write-Host "Registering scheduled task '$taskName'..."

# 1. Define action: Run powershell.exe hidden in background
$action = New-ScheduledTaskAction -Execute "powershell.exe" -Argument "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$scriptPath`""

# 2. Define triggers:
# Trigger A: Run every day at 2:00 AM
$triggerTime = (Get-Date).Date.AddHours(2) # 2:00 AM today or tomorrow
$triggerDaily = New-ScheduledTaskTrigger -Daily -At $triggerTime.ToString("HH:mm")

$triggers = @($triggerDaily)

# 3. Define settings:
# - Run as soon as possible if scheduled run is missed
# - Allow start on batteries, do not stop on batteries
# - Restart up to 3 times on failure
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 15)

# 4. Define principal: Run under current logged-in user with Highest Privileges (admin rights)
# This is necessary because H:\ (external backup storage) is a user-specific mapped drive.
$currentUser = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
$principal = New-ScheduledTaskPrincipal -UserId $currentUser -LogonType Interactive -RunLevel Highest

# 5. Register the task
# Delete existing task if exists
if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
    Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
    Write-Host "Unregistered existing task '$taskName'."
}

Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $triggers -Settings $settings -Principal $principal | Out-Null

Write-Host "Scheduled task '$taskName' successfully registered in Windows Task Scheduler!"
Write-Host "Settings: Runs daily at $($triggerTime.ToString('HH:mm')) under account '$currentUser'."
exit 0
