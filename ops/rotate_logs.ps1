# Log rotation for runtime/logs and the live telemetry capture.
#
# WHY. Audited 2026-08-15: runtime carried ~42 MB across four files with no rotation anywhere --
# realized_cost_errors.log at 19 MB (last written 2026-07-06, i.e. dead), aesa.log at 9.8 MB,
# kline_fetch_errors.log at 7.5 MB and still growing, plus a 5.5 MB telemetry capture per day. None
# of it is in git (runtime/ is ignored), so nothing was watching the size at all.
#
# WHAT IT DOES NOT DO. It does not delete on the first pass. A file over the threshold is MOVED to
# <name>.1 and a fresh empty one takes its place, so one full generation always survives; only the
# second rotation of the same file drops anything, which is what rotation means. Diagnostic history
# that has never been read is still history, and throwing it away silently is how a project loses the
# one log that would have explained an incident.
#
# OPEN FILES. APEX-LIVE and APEX-PROD hold some of these open. On Windows a move of an open file
# fails rather than corrupting it, so a failure here is reported and skipped -- never forced. A log
# that cannot be rotated while the service runs gets rotated on the next pass after a deploy.

# TWO POLICIES, because these are two different problems.
#
#   runtime\logs\*.log            single files that grow without end -> ROTATE at a size threshold
#   telemetry_capture\*.jsonl     already one file per DAY -> RETENTION by age, never rotation
#
# Rotating a dated capture would be nonsense: it self-rotates by name. What it needs is a horizon.
# Measured 2026-08-15: the capture started 08-14 and is running at ~16 MB/day, so it reaches roughly
# half a gigabyte a month with nothing watching it. Nothing is old enough to delete yet, which is the
# right time to decide the policy rather than during a disk-full incident.
param(
    [int]$ThresholdMB = 10,
    [int]$RetentionDays = 21,
    [switch]$WhatIf
)

$ErrorActionPreference = 'Continue'

$targets = @('C:\APEX\runtime\logs')
$captureDir = 'C:\APEX\runtime\live\mainnet\telemetry_capture'

Write-Output "=== APEX log rotation $(Get-Date -Format o)  threshold ${ThresholdMB}MB ==="

$rotated = 0
$skipped = 0
$failed = 0

foreach ($dir in $targets) {
    if (-not (Test-Path $dir)) { Write-Output "  $dir -- absent, skipped"; continue }
    Get-ChildItem $dir -File -Include *.log, *.jsonl -Recurse -ErrorAction SilentlyContinue | ForEach-Object {
        $f = $_
        # .1 files are the previous generation; never rotate a rotation.
        if ($f.Name -like '*.1') { return }
        $mb = [math]::Round($f.Length / 1MB, 1)
        if ($f.Length -lt ($ThresholdMB * 1MB)) { return }

        $dest = "$($f.FullName).1"
        if ($WhatIf) {
            Write-Output ("  WOULD ROTATE {0,-42} {1,7} MB -> .1" -f $f.Name, $mb)
            $script:rotated++
            return
        }
        try {
            if (Test-Path $dest) { Remove-Item $dest -Force -ErrorAction Stop }
            Move-Item -LiteralPath $f.FullName -Destination $dest -Force -ErrorAction Stop
            # Recreate empty so an appending writer keeps working without needing a restart.
            New-Item -ItemType File -Path $f.FullName -ErrorAction SilentlyContinue | Out-Null
            Write-Output ("  rotated {0,-42} {1,7} MB" -f $f.Name, $mb)
            $script:rotated++
        }
        catch {
            # Almost always "file in use by another process" -- a running service holds it open. That
            # is not an error worth failing the refresh over, but it must be VISIBLE, or a log that
            # never rotates looks identical to one that does not need to.
            Write-Output ("  LOCKED  {0,-42} {1,7} MB -- {2}" -f $f.Name, $mb, $_.Exception.GetType().Name)
            $script:failed++
        }
    }
}

# ---- RETENTION on the dated telemetry capture ---------------------------------------------------
$purged = 0
if (Test-Path $captureDir) {
    $cutoff = (Get-Date).Date.AddDays(-$RetentionDays)
    $today = (Get-Date).ToString('yyyy-MM-dd')
    Get-ChildItem $captureDir -File -Filter *.jsonl -ErrorAction SilentlyContinue | ForEach-Object {
        $f = $_
        # Never touch today's file: it is open and it is the one anyone debugging right now wants.
        if ($f.BaseName -eq $today) { return }
        $d = [datetime]::MinValue
        if (-not [datetime]::TryParseExact($f.BaseName, 'yyyy-MM-dd', $null, 'None', [ref]$d)) { return }
        if ($d -ge $cutoff) { return }
        $mb = [math]::Round($f.Length / 1MB, 1)
        if ($WhatIf) {
            Write-Output ("  WOULD PURGE {0,-42} {1,7} MB  (older than {2}d)" -f $f.Name, $mb, $RetentionDays)
            $script:purged++
            return
        }
        try {
            Remove-Item -LiteralPath $f.FullName -Force -ErrorAction Stop
            Write-Output ("  purged  {0,-42} {1,7} MB" -f $f.Name, $mb)
            $script:purged++
        }
        catch {
            Write-Output ("  LOCKED  {0,-42} {1,7} MB -- {2}" -f $f.Name, $mb, $_.Exception.GetType().Name)
            $script:failed++
        }
    }
}

Write-Output "=== rotated $rotated, purged $purged (>${RetentionDays}d), locked/failed $failed ==="
if ($failed -gt 0) { Write-Output "NOTE: locked files rotate on the next pass after a deploy restarts the services." }
