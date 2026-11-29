# Runs the standing edge-hunt scan once (property 7 of the ideal bench,
# product/docs/architecture/ideal-bench-plan.md). Invoked hidden via run_hidden.vbs from the
# APEX-EdgeScan scheduled task. Read-only research: EdgeEngine.scan() screens the wired source
# space (funding/premium/OI/positioning/taker/liquidation/price, single features and equal-weight
# composites), account-checks every cheap-screen survivor, appends to
# storage/research/trials_ledger.jsonl, and writes storage/research/last_scan.json. Touches no
# runtime/live state and is never on the trading path -- same guarantee as every other research
# script in this repo (see repository guidelines "The One Bench File Law").
Set-Location C:\APEX\product\research

# THIS JOB COULD NOT SAY WHY IT DIED, AND ON 2026-08-29 THAT MATTERED (fixed 2026-08-29).
#
# The task runs through run_hidden.vbs, which redirects nothing, and the scheduler's LastTaskResult
# is wscript's exit code rather than this script's -- so a run that crashed and a run that finished
# looked identical from outside. That is the third instance of this shape in the repo (memory note
# `scheduled_refresh_can_silently_vanish`), and it bit again: the 2026-08-29 run started at 05:15,
# left no last_scan.json, and there is NO RECORD of whether it crashed, was killed by hand, or ran
# out of memory. All three were plausible that morning and not one of them was checkable.
#
# Both streams are captured, stderr to its own file so a traceback is never interleaved into the
# middle of a results table, and the exit code is written beside them.
$logDir = 'C:\APEX\runtime\logs'
$stamp  = Get-Date -Format 'yyyyMMdd'
$outLog = Join-Path $logDir "edge_scan_$stamp.log"
$errLog = Join-Path $logDir "edge_scan_$stamp.err"

# BelowNormal priority: this box also runs APEX-LIVE/APEX-PROD (real-money trading services).
# Measured 2026-08-12: ~4.3min isolated, ~15.5min under contention with other work but with
# correct, identical results either way -- this run must never be the reason the live loop's
# timing degrades, so it yields the CPU rather than compete for it.
#
# -u is not cosmetic. Redirected, python buffers stdout in ~8KB blocks, so reading the log during a
# twelve-hour run shows an empty file and a progress check becomes indistinguishable from a hang.
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = 'python'
$psi.Arguments = '-u edge_engine.py --scan --source-tag scheduled_scan'
$psi.WorkingDirectory = 'C:\APEX\product\research'
$psi.UseShellExecute = $false
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$proc = [System.Diagnostics.Process]::Start($psi)
try { $proc.PriorityClass = [System.Diagnostics.ProcessPriorityClass]::BelowNormal } catch {}

# Read both pipes ASYNCHRONOUSLY, and that is a correctness requirement rather than a style choice.
# Draining one to completion before touching the other deadlocks the child the moment the unread
# pipe fills its buffer -- a long job with chatty stdout would hang forever waiting for a reader.
$stdoutTask = $proc.StandardOutput.ReadToEndAsync()
$stderrTask = $proc.StandardError.ReadToEndAsync()
$proc.WaitForExit()

Set-Content -Path $outLog -Value $stdoutTask.Result -Encoding utf8
Set-Content -Path $errLog -Value $stderrTask.Result -Encoding utf8
Add-Content -Path $outLog -Encoding utf8 -Value ''
Add-Content -Path $outLog -Encoding utf8 -Value ("[exit code $($proc.ExitCode) at " +
    (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ']')
if ($proc.ExitCode -ne 0) {
    Add-Content -Path $outLog -Encoding utf8 -Value "SCAN FAILED -- traceback in edge_scan_$stamp.err"
}
exit $proc.ExitCode
