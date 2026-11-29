# Incremental refresh of the research data caches. Invoked hidden via run_hidden.vbs from the
# APEX-DataRefresh scheduled task.
#
# WHY THIS EXISTS (2026-08-13, found by a full audit).
# funding_cache, spot_kline_cache, binance_oi_cache and premium_index_cache were all ~150h stale,
# verified by CONTENT (last funding print per symbol), not just file mtime. Two source comments in
# BinanceMainnetReadOnlyClient.cs and Program.cs still describe "the scheduled 8h refresh" and the
# "scheduled backfill-spot-klines all 4h / perp 1d refresh" as if they exist -- they do not. No
# scheduled task on this machine ran any backfill command; the caches had been filled by one-off
# manual scripts (e.g. the now-deleted root download_oi_rest.py, which hardcoded end=2026-08-06).
#
# The consequence was not cosmetic: APEX-EdgeScan (daily standing edge search) screens the funding
# universe, so it was re-scanning a frozen 6-day-old market every night and would have reported
# "no new edge" indefinitely regardless of what actually happened. Live trading was NOT affected --
# entries read live GetAllFundingRates from the API, not this cache (same distinction the 2026-07-20
# data-health audit drew).
#
# COVERAGE, and what is deliberately still missing:
#   funding_cache      -> backfill-funding      (covered here)
#   spot_kline_cache   -> backfill-spot-klines  (covered here)
#   kline_cache        -> backfill-klines. THE _1d SET ONLY. There is no scheduled `backfill-klines
#                         all 1h` anywhere, so _1h files are maintained by the live loop for its own
#                         ~82 symbols and the other ~660 drift. Measured 2026-08-18: median 71h,
#                         worst live 611h, and the daily page flags it.
#                         NOT SILENTLY FIXED, deliberately. _1h is now the FALLBACK for stop
#                         resolution -- mark_price_cache is primary and sits at its source's maximum
#                         freshness -- so the drift costs little and is bounded, while adding 745
#                         symbols of hourly backfill to a nightly job is real API load on a box that
#                         also places real orders. This project has already given itself one IP ban
#                         by being generous with requests. If stop coverage on recent trades ever
#                         falls, look here first; do not add it on a hunch.
#
#                         2026-08-22: IT FELL, AND THE ANSWER WAS NOT HERE. The live checkpoint
#                         dropped to 86.4% coverage against a 90% floor, and this note is where I
#                         looked first, as instructed. Drift has indeed worsened -- median 71h ->
#                         158.5h, 652 of 747 symbols past 48h, and this script's own audit line
#                         prints STALE against its 30h limit while the status file it writes says
#                         "OK -- all refresh steps executed". THAT gap is real and is worth its own
#                         fix: a job whose success criterion is "I ran" cannot report that what it
#                         exists to guarantee is false.
#
#                         But it was not the cause. Measured per trade: 12 of 511 closed trades had
#                         an unpriceable window, every one exiting within the last 36 hours, several
#                         only MINUTES past their final bar (BICOUSDT klines end 17:00, exit 17:21).
#                         A mass 1h backfill would not have fixed those -- nothing prices an exit
#                         that happened more recently than the last bar. The real defect was that
#                         Data.price_at CLAMPED past the end of a series and fabricated a price, and
#                         that the checkpoint counted "newer than the data" as "the model is blind".
#                         Both fixed the same day; the checkpoint now holds those out under their own
#                         ceiling and names this file if the bucket ever gets large.
#
#                         So the deliberate _1h drift STANDS, and the API load it refuses to add
#                         would have bought nothing here. The instruction above was right and the
#                         first thing it saved was an unnecessary backfill.
#   binance_oi_cache    -> ops/refresh_vision_caches.py. Script written 2026-08-13; ACTUALLY CALLED
#                          from here since 2026-08-14. For one day this comment said "covered" while
#                          nothing invoked it -- read the wiring, not the claim.
#   premium_index_cache -> the same script, same history.
#   mark_price_cache    -> product/tools/download_mark_price_klines.py --all --refresh-only, wired
#                          2026-08-14. This is the series the live catastrophe stop triggers on, and
#                          it had no scheduled writer at all.
# Both pull from data.binance.vision, which is public and needs no credentials, so they run as
# Python here rather than through the signed C# operator path. Superseded note kept below for the
# record of what the gap was:
#   binance_oi_cache   -> NO operator command exists. Was manual-only. NOT covered -- writing a new
#                         downloader is its own task and is not silently faked here.
#   premium_index_cache-> NO operator command exists. Same. NOT covered.
#
# Conservative API settings on purpose: this box also runs APEX-LIVE placing real orders against the
# same Binance endpoints, and the kline fetch log already shows -1003 rate-limit responses. Few
# requests per symbol + a wider delay keeps the refresh from competing with the money path.

Set-Location C:\APEX
# THIS SCRIPT USED TO PRODUCE NO LOG AT ALL (fixed 2026-08-18).
#
# It is launched by APEX-DataRefresh through run_hidden.vbs, which calls shell.Run(cmd, 0, False):
# hidden, non-blocking, no output redirection. Every Write-Output below went to a console that does
# not exist. The scheduler's LastTaskResult reads 0 because that is wscript.exe reporting it
# successfully LAUNCHED powershell -- it says nothing about what the refresh did, and wscript has
# already exited by the time the first backfill starts.
#
# So the FATAL branches below -- "no usable python interpreter ... were NOT refreshed", exit 2 --
# were unreadable by construction. The refresh could fail completely, every day, and every
# observable signal would still say success. That is the third appearance of this defect: first the
# caches nothing refreshed at all, then a comment claiming coverage with no caller, now a refresher
# whose output goes nowhere.
#
# Transcript first, status file last, both unconditional. A background job that cannot report is a
# background job nobody can trust.
$refreshLog = "C:\APEX\runtime\logs\data_refresh_last.log"
$refreshStatus = "C:\APEX\runtime\logs\data_refresh_status.json"
try { Start-Transcript -Path $refreshLog -Force | Out-Null } catch {}
$refreshStart = Get-Date

function Write-RefreshStatus([string]$state, [string]$detail) {
    try {
        $obj = [ordered]@{
            status      = $state
            detail      = $detail
            started_utc = $refreshStart.ToUniversalTime().ToString("o")
            ended_utc   = (Get-Date).ToUniversalTime().ToString("o")
            minutes     = [math]::Round(((Get-Date) - $refreshStart).TotalMinutes, 1)
        }
        [System.IO.File]::WriteAllText($refreshStatus, ($obj | ConvertTo-Json -Compress), [System.Text.Encoding]::UTF8)
    } catch {}
}

# An unhandled failure must land in the status file rather than vanishing with the console.
trap {
    Write-RefreshStatus "FAILED" $_.Exception.Message
    try { Stop-Transcript | Out-Null } catch {}
    break
}


$exe = "C:\APEX\product\publish\current\operator.exe"
if (-not (Test-Path $exe)) {
    Write-Output "operator.exe not found at $exe -- refresh skipped"
    Write-RefreshStatus "FAILED" "operator.exe not found"
    try { Stop-Transcript | Out-Null } catch {}
    exit 1
}

# CHILD OUTPUT DOES NOT REACH THE TRANSCRIPT BY ITSELF (fixed 2026-08-18, same day as the transcript).
#
# Start-Transcript records PowerShell's own output stream. A native child started with
# UseShellExecute=$false and no redirection writes straight to the console handle and bypasses it
# entirely. So the transcript showed "download_mark_price_klines.py exit=0" -- which PowerShell wrote
# -- and not one line of what the script itself said.
#
# That mattered immediately. The mark_price cache was a full day behind the newest published archive,
# the downloader ran for 90 minutes, wrote zero files, and exited 0. Its own summary line
# (created/updated/current/empty/failed) would have said which of those it was, and it went nowhere.
# An exit code is not a report: a run that fetched nothing successfully and a run that failed on every
# symbol both exit 0 here.
#
# Redirect both streams, drain them, and echo them into the transcript.
# BelowNormal priority for the same reason APEX-EdgeScan uses it: a background data refresh must
# never be the reason the live trading loop's timing degrades.
function Invoke-Backfill([string[]]$backfillArgs) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $exe
    $psi.Arguments = ($backfillArgs -join ' ')
    $psi.WorkingDirectory = "C:\APEX"
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $proc = [System.Diagnostics.Process]::Start($psi)
    try { $proc.PriorityClass = [System.Diagnostics.ProcessPriorityClass]::BelowNormal } catch {}
    # Read to end BEFORE WaitForExit: a child that fills the pipe buffer blocks forever if nobody
    # drains it, and this one prints per-symbol progress.
    $so = $proc.StandardOutput.ReadToEnd()
    $se = $proc.StandardError.ReadToEnd()
    $proc.WaitForExit()
    if ($so) { $so.TrimEnd() -split "`n" | ForEach-Object { Write-Output ("    " + $_.TrimEnd()) } }
    if ($se) { $se.TrimEnd() -split "`n" | ForEach-Object { Write-Output ("    ERR " + $_.TrimEnd()) } }
    Write-Output "$($backfillArgs[0]) exit=$($proc.ExitCode)"
}

Write-Output "=== APEX data refresh $(Get-Date -Format o) ==="

# backfill-funding <target> <from> <maxRequests> <delayMs>
# from is recent on purpose: the forward-incremental path is what closes the gap, and a deep
# targetFrom would make every run re-walk years of history backwards for no gain.
Invoke-Backfill @("backfill-funding", "all", "2026-08-01", "5", "300")

# backfill-spot-klines <target> <interval> -- 4h is the interval the spot cache is built on.
Invoke-Backfill @("backfill-spot-klines", "all", "4h")

# ── THE 1d SETS, WHICH NOTHING WAS REFRESHING (added 2026-08-17) ─────────────────────────────────
#
# Found by the daily summary on its first run: spot_kline_cache read 283.9h stale. Split by interval
# the picture was exact -- _4h at 4.0h median (this refresh works) and _1d at 284.0h across 401 files.
# kline_cache told the same story: _1d at 284.0h over 483 files, while the intervals the live loop
# maintains for its own 82 symbols sat at 0.2-0.5h. Nothing owned the daily bars.
#
# THIS IS A LIVE-PATH INPUT, not a research nicety. EdgeLibrary.LoadSymbolLiquidityUsd reads
# {SYMBOL}_1d.csv from kline_cache to compute the trailing ADV behind the 2%-of-ADV position cap. With
# the daily bars 12 days behind, 6 of the 16 open positions had NO ADV data at all -- BNCUSDT, BSPUSDT,
# CAPUSDT, GIGADEVUSDT, SOPHUSDT, XAIUSDT -- so the cap was inert on exactly the thin, recently listed
# names it exists to constrain. At a $290 account 2% of any plausible ADV dwarfs a $12 position, so
# nothing was at risk today; the point is that it would have stayed inert while capital grew.
#
# The existing cache validator called both caches PASS throughout, because it measures DEPTH (837 days
# of history) and never asked about recency.
Invoke-Backfill @("backfill-klines", "all", "1d", "2026-06-01", "3", "400")
Invoke-Backfill @("backfill-spot-klines", "all", "1d")

# ── The Binance Vision caches ────────────────────────────────────────────────────────────────────
#
# WIRED 2026-08-14. The header above has claimed since 2026-08-13 that binance_oi_cache and
# premium_index_cache were "COVERED ... by ops/refresh_vision_caches.py (below)". There was no call
# below. The script was written, run once by hand, and never scheduled -- so the two caches were
# exactly as stale as the day it was written, and the comment asserting otherwise is what stopped
# anyone from checking. That is the same defect this file was created to fix, re-created one day
# after it was closed, by a comment instead of by code.
#
# A background refresh must never be able to do nothing quietly. If the interpreter cannot be found
# these steps FAIL LOUDLY and the script exits non-zero, rather than skipping and reporting done.
$python = $null
foreach ($cand in @(
    "C:\Users\tanki\AppData\Local\Python\pythoncore-3.14-64\python.exe",
    "C:\Program Files\Python313\python.exe",
    "C:\Program Files\Python312\python.exe")) {
    if (Test-Path $cand) { $python = $cand; break }
}
if (-not $python) {
    # WindowsApps' python.exe is a per-user Store alias, not an interpreter -- accept it only as a
    # last resort and only if it actually answers.
    $onPath = (Get-Command python -ErrorAction SilentlyContinue).Source
    if ($onPath) { try { & $onPath -c "import sys" 2>$null; if ($LASTEXITCODE -eq 0) { $python = $onPath } } catch {} }
}
if (-not $python) {
    Write-Output "FATAL: no usable python interpreter -- binance_oi_cache, premium_index_cache and mark_price_cache were NOT refreshed"
    Write-RefreshStatus "FAILED" "no usable python interpreter; vision + mark_price NOT refreshed"
    try { Stop-Transcript | Out-Null } catch {}
    exit 2
}
Write-Output "python: $python"

function Invoke-Py([string]$script, [string[]]$scriptArgs) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $python
    # Parenthesised deliberately: -join binds tighter than +, so without these the expression is
    # @($script) + ($scriptArgs -join ' ') -- an array that only happens to stringify correctly.
    $psi.Arguments = (@($script) + $scriptArgs) -join ' '
    $psi.WorkingDirectory = "C:\APEX"
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $proc = [System.Diagnostics.Process]::Start($psi)
    try { $proc.PriorityClass = [System.Diagnostics.ProcessPriorityClass]::BelowNormal } catch {}
    $so = $proc.StandardOutput.ReadToEnd()
    $se = $proc.StandardError.ReadToEnd()
    $proc.WaitForExit()
    if ($so) { $so.TrimEnd() -split "`n" | ForEach-Object { Write-Output ("    " + $_.TrimEnd()) } }
    if ($se) { $se.TrimEnd() -split "`n" | ForEach-Object { Write-Output ("    ERR " + $_.TrimEnd()) } }
    Write-Output "$script exit=$($proc.ExitCode)"
    # Exposed via script scope, NOT returned: every Write-Output above is already part of this
    # function's output stream, so `return $proc.ExitCode` would hand the caller the whole log.
    $script:LastPyExit = $proc.ExitCode
}

# open interest + premium index
Invoke-Py "ops\refresh_vision_caches.py" @()

# mark_price_cache -- the series the live catastrophe stop actually triggers on. It sat 331 hours
# stale until 2026-08-14 because its downloader SKIPPED every file that already existed, so re-running
# it was a no-op; --refresh-only now brings the symbols already on disk up to yesterday.
Invoke-Py "product\tools\download_mark_price_klines.py" @("--all", "--refresh-only")

# ── Cache integrity ────────────────────────────────────────────────────────────
#
# WIRED 2026-08-22. validate_data_caches.py opens with "Daily integrity check on the historical
# caches" and until today NOTHING RAN IT -- the only reference to it anywhere in the tree was a
# comment in another file crediting it with a past find. A check that runs when someone remembers
# is a check that reports nothing, which is the same defect as a floor that only trips when the work
# succeeds and a refresh that says OK while its own audit says STALE.
#
# It is the guard against the worst data defect this project has had: on 2026-08-06 funding_cache
# held three incompatible layouts and the loader silently kept 92 of 605 symbols -- no error, no
# warning -- so every research number for an unknown period was computed on 15% of the universe and
# looked entirely normal. Its headline check is LOADER vs DISK, which is exactly what nothing else
# asks. Currently 754 of 755 files load.
#
# Cheap enough that there is no argument against it: 46 seconds inside a 61-minute job. Runs BEFORE
# the summary page so the page reports on validated caches, and its verdict is folded into the
# status at the end rather than being allowed to abort the run -- a corrupt cache is the refresh
# producing bad output, not the refresh failing to execute, and the distinction is the whole point.
Invoke-Py "product\tools\validate_data_caches.py" @()
$cachesValid = ($script:LastPyExit -eq 0)
if (-not $cachesValid) {
    Write-Output "WARN: cache integrity check FAILED -- see storage\research\data_cache_validation.json"
}

# ── The daily summary ────────────────────────────────────────────────────────────────────────────
#
# Runs AFTER the refreshes so it reports what they actually achieved, not what they were asked to do.
# One page answering the three questions that went unasked for weeks at a time: is the data honest,
# does live still agree with the model, and is the significance budget being spent on the universe we
# trade. Each of those was previously found late by someone going to look.
Invoke-Py "ops\daily_summary.py" @()

# ── Log rotation ─────────────────────────────────────────────────────────────────────────────────
#
# Wired here rather than into its own task because it is the same daily cadence and it must never be
# the reason a data refresh is skipped -- so it runs LAST, after everything that matters. Audited
# 2026-08-15: runtime carried ~42 MB across four files with no rotation anywhere, and the telemetry
# capture had just started running at ~16 MB/day with no horizon at all.
& "C:\APEX\ops\rotate_logs.ps1"

# "ALL REFRESH STEPS EXECUTED" IS NOT THE SAME CLAIM AS "THE DATA IS FRESH", and for a while this
# line made only the first while meaning the second. On 2026-08-22 the status file read
# {"status":"OK","detail":"all refresh steps executed"} on a night daily_summary.py had just printed
# STALE against its own limit. A job whose success criterion is "I ran" cannot report that the thing
# it exists to guarantee is false -- the same defect as an audit instrument with a floor that only
# trips when the work succeeds, and a runtime gate that could only ever be yellow.
#
# daily_summary.py now writes runtime\logs\cache_freshness.json with a verdict over the caches THIS
# JOB OWNS. Unowned staleness (kline_cache _1h, see the coverage note at the top) is reported there
# and deliberately does not count here -- failing every night for a gap we decline to close on
# purpose is how a check earns being ignored.
$freshness = "C:\APEX\runtime\logs\cache_freshness.json"
$freshVerdict = $null
try {
    if (Test-Path $freshness) { $freshVerdict = (Get-Content $freshness -Raw | ConvertFrom-Json) }
} catch { $freshVerdict = $null }

if (-not $cachesValid) {
    # Integrity outranks freshness: fresh nonsense is worse than stale truth.
    Write-RefreshStatus "CACHE_INVALID" "steps executed but validate_data_caches.py reported FAIL"
} elseif ($null -eq $freshVerdict) {
    # The page did not leave a verdict. That is itself a failure to report, not a pass: the previous
    # behaviour -- assume OK when the evidence is missing -- is the permissive-on-unreadable default
    # this repo has paid for eight times.
    Write-RefreshStatus "UNVERIFIED" "steps executed; daily_summary.py left no freshness verdict"
    Write-Output "WARN: no cache freshness verdict at $freshness -- reporting UNVERIFIED, not OK"
} elseif ($freshVerdict.verdict -ne "FRESH") {
    $stale = ($freshVerdict.owned_stale -join ", ")
    Write-RefreshStatus "STALE_AFTER_REFRESH" "steps executed but still stale: $stale"
    Write-Output "WARN: caches this job owns are still stale after refreshing them: $stale"
} else {
    $note = "all refresh steps executed; every owned cache inside its limit"
    if ($freshVerdict.unowned_stale -and $freshVerdict.unowned_stale.Count -gt 0) {
        $note += " (unowned and known stale: " + ($freshVerdict.unowned_stale -join ", ") + ")"
    }
    Write-RefreshStatus "OK" $note
}
Write-Output "=== done $(Get-Date -Format o) ==="
try { Stop-Transcript | Out-Null } catch {}
