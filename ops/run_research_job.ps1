# Run a long research job DETACHED from whoever started it.
#
# WHY. Three multi-hour runs were lost on 2026-08-15 -- an empirical-bar measurement with 88 minutes
# of CPU behind it and two edge hunts -- because they were started as children of an interactive
# session and died when it ended. Nothing was wrong with the jobs; they were simply parented to
# something that does not outlive them.
#
# The project already solves this for collectors and refreshes: a Task Scheduler entry runs under the
# scheduler service, owns its own process tree, and survives anything happening in a shell. This wraps
# the same mechanism for research.
#
# TWO THINGS THAT COST TIME AND ARE FIXED HERE:
#   -u          python block-buffers stdout when it is redirected, so an 88-minute run that is killed
#               before it finishes leaves an EMPTY log. Unbuffered means the log is the progress.
#   BelowNormal same reason APEX-EdgeScan uses it: a research job must never be why the live trading
#               loop's timing degrades.
#
# Usage:
#   ops\run_research_job.ps1 -Script hunt.py
#   ops\run_research_job.ps1 -Script null_bar.py -Arguments "--perms 200 --quick"
#   ops\run_research_job.ps1 -Script hunt.py -Detach          # register + fire a one-shot task

param(
    [Parameter(Mandatory = $true)][string]$Script,
    [string]$Arguments = "",
    [switch]$Detach
)

$ErrorActionPreference = 'Stop'

$research = "C:\APEX\product\research"
$logDir   = "C:\APEX\storage\research\jobs"
$stamp    = (Get-Date).ToUniversalTime().ToString("yyyyMMdd-HHmmss")
$name     = [System.IO.Path]::GetFileNameWithoutExtension($Script)
$log      = Join-Path $logDir "$name-$stamp.log"

if (-not (Test-Path (Join-Path $research $Script))) {
    Write-Output "FATAL: $Script not found in $research"
    exit 2
}
if (-not (Test-Path $logDir)) { New-Item -ItemType Directory -Path $logDir -Force | Out-Null }

# Resolve the interpreter explicitly. `python` on PATH here is a per-user WindowsApps Store alias and
# is useless to a scheduled task -- the same trap run_data_refresh.ps1 hit.
$python = $null
foreach ($cand in @(
    "C:\Users\tanki\AppData\Local\Python\pythoncore-3.14-64\python.exe",
    "C:\Program Files\Python313\python.exe",
    "C:\Program Files\Python312\python.exe")) {
    if (Test-Path $cand) { $python = $cand; break }
}
if (-not $python) { Write-Output "FATAL: no usable python interpreter -- $Script NOT started"; exit 2 }

if ($Detach) {
    # A one-shot Task Scheduler entry: owned by the scheduler service, not by this shell. Starts a
    # minute out so registration lands before the trigger.
    $task = "APEX-Research-$name"
    $when = (Get-Date).AddMinutes(1).ToString("HH:mm")
    # QUOTING, and it silently cost a job. schtasks parses /tr itself, so inner quotes must survive
    # BOTH PowerShell and schtasks. Passing -Arguments "--perms 200 --quick" with ordinary quotes made
    # schtasks read `200` as one of its own options; it printed an error, still registered a task, and
    # reported "detached" -- so the job looked launched and never existed. Escaped \" is what arrives
    # at schtasks as a literal quote, and a non-zero exit is now fatal instead of decorative.
    $q = '\"'
    $inner = "-NoProfile -ExecutionPolicy Bypass -File ${q}C:\APEX\ops\run_research_job.ps1${q} -Script $Script"
    if ($Arguments) { $inner += " -Arguments ${q}$Arguments${q}" }
    schtasks /create /tn $task /tr "powershell.exe $inner" /sc once /st $when /f | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Output "FATAL: schtasks refused the task -- NOTHING was scheduled"; exit 2 }
    schtasks /run /tn $task | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Output "FATAL: task registered but would not start"; exit 2 }
    Write-Output "detached as scheduled task $task (fires now; also armed for $when)"
    Write-Output "log will appear under $logDir"
    exit 0
}

Write-Output "=== $Script $Arguments  ->  $log ==="
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $python
$psi.Arguments = "-u $Script $Arguments"
$psi.WorkingDirectory = $research
$psi.UseShellExecute = $false
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8"

$proc = [System.Diagnostics.Process]::Start($psi)
try { $proc.PriorityClass = [System.Diagnostics.ProcessPriorityClass]::BelowNormal } catch {}

# Stream both pipes to the log as they arrive. Reading them is not optional: a process whose output
# pipe fills up blocks on write and looks exactly like a hang.
$sw = [System.IO.StreamWriter]::new($log, $false, [System.Text.UTF8Encoding]::new($false))
$sw.AutoFlush = $true
while (-not $proc.HasExited) {
    while (-not $proc.StandardOutput.EndOfStream) { $sw.WriteLine($proc.StandardOutput.ReadLine()) }
    Start-Sleep -Milliseconds 200
}
while (-not $proc.StandardOutput.EndOfStream) { $sw.WriteLine($proc.StandardOutput.ReadLine()) }
$err = $proc.StandardError.ReadToEnd()
if ($err) { $sw.WriteLine("--- stderr ---"); $sw.WriteLine($err) }
$sw.WriteLine("=== exit $($proc.ExitCode) at $(Get-Date -Format o) ===")
$sw.Close()

Write-Output "exit $($proc.ExitCode)  log: $log"
exit $proc.ExitCode
