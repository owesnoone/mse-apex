# ops/restore_deploy_task.ps1
# -----------------------------------------------------------------------------
# Makes the APEX-Deploy scheduled task runnable by the interactive user (tanki),
# so a non-elevated session -- including an AI's -- can trigger deploys with
# `schtasks /run /tn "APEX-Deploy"` and NO UAC.
#
# WHY THIS EXISTS: setup_nouac.bat once recreated APEX-Deploy to run as
# NT AUTHORITY\SYSTEM. A SYSTEM-owned task cannot be triggered from the tanki
# session (schtasks /run -> "Access is denied"), which silently locked the AI
# out of deploys while the deploy itself still worked when an admin ran it. This
# restores the task to run as the interactive user at Highest privileges -- which
# executes elevated WITHOUT a UAC prompt (scheduled tasks with RunLevel Highest
# do not prompt), exactly the pre-setup_nouac.bat behaviour.
#
# RUN ONCE, ELEVATED, to bootstrap out of a SYSTEM-locked state. Thereafter it is
# also called (idempotent, non-fatal) from the top of the elevated
# stop_publish_start.ps1 on every deploy, so the task can never silently drift
# back to SYSTEM again.
#
# It does NOT grant the AI admin rights and does NOT touch real-money arming --
# it only fixes WHO owns the deploy task.
# -----------------------------------------------------------------------------
$ErrorActionPreference = 'Stop'

$taskName = 'APEX-Deploy'
$scriptPath = 'C:\APEX\stop_publish_start.ps1'

# Prefer the user who owns C:\APEX; fall back to the current user. Never SYSTEM.
$targetUser = $null
try {
    $owner = (Get-Acl 'C:\APEX').Owner   # e.g. "DESKTOP\tanki"
    if ($owner -and $owner -notmatch 'SYSTEM|Administrators|TrustedInstaller') { $targetUser = $owner }
} catch {}
if (-not $targetUser) { $targetUser = "$env:USERDOMAIN\$env:USERNAME" }

$action  = New-ScheduledTaskAction -Execute 'powershell.exe' `
    -Argument "-WindowStyle Hidden -NoProfile -ExecutionPolicy Bypass -File $scriptPath"
# A ONCE trigger far in the future -- the task is only ever fired on demand via
# `schtasks /run`, never on this schedule. Mirrors the original registration.
$trigger = New-ScheduledTaskTrigger -Once -At ([DateTime]::Today.AddDays(1).AddHours(23).AddMinutes(59))
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
    -StartWhenAvailable -ExecutionTimeLimit (New-TimeSpan -Hours 2)
$principal = New-ScheduledTaskPrincipal -UserId $targetUser -LogonType Interactive -RunLevel Highest

# DO NOTHING WHEN THERE IS NOTHING TO RESTORE.
#
# CORRECTION 2026-08-20: this was first committed claiming it had DEADLOCKED the deploy -- called from
# stop_publish_start.ps1, which runs inside the APEX-Deploy task, unregistering the running task and so
# waiting on itself. That story was wrong. The next deploy, with this fix in place, took 1,083 seconds
# and completed fine; the one before it was killed at fifteen minutes and would very likely have
# finished too. THE DEPLOY IS SIMPLY SLOW -- up to twenty minutes -- and twice that day a slow deploy
# was diagnosed as a broken one and interfered with.
#
# The change below still stands on its own: unregistering and re-registering a scheduled task on every
# deploy is destructive work done to fix a condition that is almost never true, and on both incidents
# the owner was already correct. But it is a tidy-up, not a fix for a hang that was never demonstrated.
#
# The restore exists for ONE condition: something flipped the task's owner to SYSTEM, which locks a
# non-elevated session out of `schtasks /run`. So check for that condition and touch nothing otherwise.
# On both of the slow deploys the owner was already correct, so the destructive path was being taken to
# fix a problem that was not there.
if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
    $current = (Get-ScheduledTask -TaskName $taskName).Principal.UserId
    $ownerOk = ($current -notmatch 'SYSTEM') -and ($current -match [regex]::Escape($targetUser.Split('\')[-1]))
    if ($ownerOk) {
        Write-Host "APEX-Deploy is already owned by $current -- nothing to restore, leaving the task alone."
        return
    }

    Write-Host "APEX-Deploy is owned by $current -- restoring to $targetUser."
    Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
}
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Settings $settings -Principal $principal | Out-Null
Write-Host "APEX-Deploy is now runnable by $targetUser (Interactive, Highest) -- schtasks /run works from a non-elevated session, no UAC."
