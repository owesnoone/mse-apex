# Prove a guard can fail. Break the production code, watch the test go red, put it back.
#
# WHY THIS IS A TOOL AND NOT A RITUAL. This project deleted 85 test cases on 2026-08-06 for asserting
# the SHAPE of source code rather than its behaviour -- one "covered" the circuit-breaker gate by
# checking two strings sat within 200 characters of each other in a file. A green test is not evidence
# until someone has broken the thing it guards and seen it go red.
#
# Doing that by hand takes six careful steps and gets skipped exactly when it matters. This makes it
# one command, so the standard is cheaper to follow than to skip.
#
# SAFETY. The file is backed up as BYTES and restored as bytes, then compared by hash -- a guard check
# that leaves the money path modified would be worse than no check at all. The tree is rebuilt green
# before the script returns, whatever happened in between, including on a build failure or a crash.
#
# Usage:
#   ops\mutation_check.ps1 -File product\source\domains\DecisionKernel\EdgeLibrary.cs `
#                          -Find 'decimal shrink = allowed / heavy;' `
#                          -Replace 'decimal shrink = 1m;' `
#                          -Category EdgeLibraryRiskEngineTZ -Label 'neutrality by dollar-balance'

param(
    [Parameter(Mandatory = $true)][string]$File,
    [Parameter(Mandatory = $true)][string]$Find,
    [Parameter(Mandatory = $true)][string]$Replace,
    [Parameter(Mandatory = $true)][string]$Category,
    [string]$Label = ""
)

$ErrorActionPreference = 'Continue'
$root = "C:\APEX"
$msbuild = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe"
$suite = "$root\product\tests\EndgameTests\bin\Release\ValidationSuite.exe"
$full = Join-Path $root $File

if (-not (Test-Path $full)) { Write-Output "FATAL: $full not found"; exit 2 }

# TRY THE REAL WRITE, DO NOT PREDICT IT. A source file held in a user-mapped section can be OPENED
# for exclusive read-write and still refuse to be written, because what the mapping pins is the
# SIZE -- and every write here changes it. A pre-flight check with FileMode.Open therefore returns
# "writable" moments before the write throws, which is exactly what happened on 2026-08-16 while a
# second toolchain had the repository open.
#
# And do not "test" it with FileMode.Truncate. That is not a question, it is the action: run as a
# probe on 2026-08-16 it emptied EdgeLibrary.cs -- a money-path file carrying another party's
# uncommitted work. It was recoverable only because that work had been saved as a patch first.
#
# So: attempt the actual write, retry while it is refused, and report BLOCKED if it never lands.
function Try-Write([string]$path, [byte[]]$bytes, [string]$textContent, [int]$timeoutSec = 90) {
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $deadline) {
        try {
            if ($null -ne $bytes) { [System.IO.File]::WriteAllBytes($path, $bytes) }
            else { [System.IO.File]::WriteAllText($path, $textContent) }
            return $true
        }
        catch { Start-Sleep -Milliseconds 750 }
    }
    return $false
}

function Build-Tree {
    & $msbuild "$root\product\workspace\APEX.sln" /t:Build /p:Configuration=Release /nr:false /v:quiet | Out-Null
    return $LASTEXITCODE
}

$original = [System.IO.File]::ReadAllBytes($full)
$hashBefore = (Get-FileHash $full -Algorithm SHA256).Hash
$text = [System.IO.File]::ReadAllText($full)

if ($text.IndexOf($Find) -lt 0) {
    Write-Output "FATAL: anchor not found in $File -- nothing mutated, nothing to restore"
    Write-Output "  anchor: $Find"
    exit 2
}

$verdict = "UNKNOWN"
$message = ""

try {
    # Two-argument Replace on purpose: the StringComparison overload is .NET Core 2.0+, and this
    # codebase compiles against Framework 4.8 -- the same trap that has cost this project a deploy
    # cycle before with inline `out var`. String.Replace is ordinal here anyway.
    #
    # A LOCKED FILE IS A DIAGNOSIS, NOT A CRASH. Another tool holding a source file in a user-mapped
    # section (an editor, another agent) makes the mutation impossible, and reporting that as UNKNOWN
    # invites the reader to assume the guard is weak when nothing was ever tested. Observed live on
    # 2026-08-16: EdgeLibrary.cs was mapped by a second toolchain working in the same repository.
    if (-not (Try-Write $full $null $text.Replace($Find, $Replace))) {
        $verdict = "BLOCKED"
        $message = "the file refused writes for 90s (user-mapped section held by another process) -- nothing was mutated"
        throw "locked"
    }

    if ((Build-Tree) -ne 0) {
        # A mutation that will not compile proves nothing about the test -- it proves the compiler
        # works. Say so plainly rather than reporting a red suite as evidence.
        $verdict = "INCONCLUSIVE"
        $message = "the mutation does not compile; choose one that produces valid but wrong behaviour"
    }
    else {
        $env:APEX_ROOT_HINT = $root
        $out = & $suite --category $Category
        $suiteExit = $LASTEXITCODE

        # DID THE CATEGORY ACTUALLY RUN? (added 2026-08-18, after this reported a false NOT PROVEN.)
        #
        # A -Category that matches no test makes the suite run nothing and exit 0, and the branch below
        # then printed "the suite still passes with the behaviour broken -- this guard is not evidence".
        # That reads as "your guard is weak" when the truth is "your test never ran", and the two are
        # indistinguishable in the output. It cost a real guard a false NOT PROVEN today: the realism
        # scorer lives inside PermanentAutonomyTZBatch, not a category called Enhancements.
        #
        # An instrument that cannot tell "checked and found nothing" from "did not check" is the defect
        # this whole script exists to prevent, so it must not contain one.
        $ran = $out | Select-String -Pattern ([regex]::Escape($Category)) | Select-Object -First 1
        if (-not $ran) {
            $verdict = "NO SUCH CATEGORY"
            $message = "the suite printed no line mentioning '$Category', so nothing was run and this " +
                       "is NOT a statement about the guard. Check the batch name in Program.cs."
        }
        elseif ($suiteExit -eq 0) {
            $verdict = "NOT PROVEN"
            $message = "the suite still passes with the behaviour broken -- this guard is not evidence"
        }
        else {
            $verdict = "PROVEN"
            $line = $out | Select-String -Pattern "Exception in test" | Select-Object -First 1
            $message = if ($line) { ($line.Line -replace '.*total batch check - ', '').Trim() } else { "(failed, message not captured)" }
        }
    }
}
finally {
    # RETRY THE RESTORE. MSBuild keeps a user-mapped section open on source files for a moment after
    # a build, and a single WriteAllBytes into that window throws "cannot be performed on a file with
    # a user-mapped section open". Failing to restore the money path because of a transient lock is
    # the one outcome this script must never have, so it retries rather than reports.
    # The restore gets a longer deadline than the mutation. Leaving the money path modified is the
    # one outcome this script must never produce, so it keeps trying well past the point where it
    # would have given up on starting.
    if (-not (Try-Write $full $original $null 300)) {
        Write-Output "!! RESTORE FAILED after 300s -- run: git checkout -- $File   AND re-apply any preserved patch"
    }
    $hashAfter = (Get-FileHash $full -Algorithm SHA256).Hash
    $restored = ($hashAfter -eq $hashBefore)
    $rebuilt = (Build-Tree) -eq 0
    if (-not $restored) { Write-Output "!! SOURCE NOT RESTORED -- hash differs. Check $File immediately." }
    if (-not $rebuilt)  { Write-Output "!! TREE DOES NOT BUILD after restore. Check $File immediately." }
}

Write-Output ""
Write-Output ("=" * 92)
Write-Output ("GUARD: " + $(if ($Label) { $Label } else { $Category }))
Write-Output ("  file      " + $File)
Write-Output ("  mutation  " + $Find + "   ->   " + $Replace)
Write-Output ("  VERDICT   " + $verdict)
Write-Output ("  failure   " + $message)
Write-Output ("  restored  " + $restored + "   tree builds: " + $rebuilt)
Write-Output ("=" * 92)

if ($verdict -eq "PROVEN") { exit 0 } else { exit 1 }
