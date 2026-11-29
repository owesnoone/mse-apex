# Run-DailyConvergence.ps1 - Convergence Daemon (Phase 2D): daily operator converge run.
# Compares live paper-trading telemetry against the latest benchmark report and appends
# the verdict to a rolling daily log, per architecture design docs
$ErrorActionPreference = 'Stop'

$operatorExe = "C:\APEX\product\source\applications\Operator\bin\Release\operator.exe"
$ledgerPath = "C:\APEX\runtime\live\mainnet_paper\realized_slippage.json"
$reportPath = "C:\APEX\storage\csharp_benchmark_report.md"
$outputPath = "C:\APEX\runtime\live\mainnet_paper\convergence_daily.md"
$logDir = "C:\APEX\runtime\logs\convergence"

if (-not (Test-Path $logDir)) {
    New-Item -ItemType Directory -Path $logDir -Force | Out-Null
}

if (-not (Test-Path $operatorExe)) {
    Write-Error "operator.exe not found at $operatorExe"
    exit 1
}

$timestamp = Get-Date -Format "yyyyMMdd_HHmmss"
$runLog = Join-Path $logDir "convergence_$timestamp.log"

& $operatorExe converge $ledgerPath $reportPath $outputPath *> $runLog

if (Test-Path $outputPath) {
    Copy-Item -Path $outputPath -Destination (Join-Path $logDir "convergence_daily_$timestamp.md") -Force
    Write-Host "Convergence report written to $outputPath (archived: convergence_daily_$timestamp.md)"
} else {
    Write-Warning "Convergence report was not produced -- see $runLog"
}

exit 0
