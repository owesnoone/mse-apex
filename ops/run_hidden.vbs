' Launches a PowerShell script with NO console window at all.
'
' WHY THIS EXISTS. powershell.exe is a CONSOLE application: Windows creates the console
' host before the script gets to run, so `-WindowStyle Hidden` hides a window that has
' already flashed. Under a Task Scheduler principal with LogonType=InteractiveToken that
' flash lands in the logged-on user's session. APEX-DeployWatchdog repeats every 5
' minutes, so the operator saw a PowerShell window appear roughly 288 times a day.
'
' The correct fix is LogonType=S4U (run whether the user is logged on or not), which puts
' the task in a non-interactive session where no window can exist. That requires
' administrator rights to set and the UAC prompt cannot reach the operator from an agent
' session, so this is the unprivileged equivalent: wscript.exe is a GUI host and creates
' no console of its own, and Run(..., 0, False) starts the child hidden from the start
' rather than hiding it afterwards.
'
' NOT TO BE CONFUSED WITH run_as_admin.vbs, which is banned in this repo. That one
' requests ELEVATION and its UAC prompt goes unanswered. This one requests nothing and
' changes no privilege level -- it only suppresses a window.
Dim shell, cmd
Set shell = CreateObject("WScript.Shell")
cmd = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File """ & WScript.Arguments(0) & """"
For i = 1 To WScript.Arguments.Count - 1
    cmd = cmd & " " & WScript.Arguments(i)
Next
shell.Run cmd, 0, False
