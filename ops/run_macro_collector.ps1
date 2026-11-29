# Scheduled entrypoint for standalone stablecoin and macro telemetry collection.
# Invoked hidden via run_hidden.vbs from APEX-MacroCollector when a local collector script is configured.
param(
    [string]$CollectorScript = ""
)

$ErrorActionPreference = "Stop"
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path

if ([string]::IsNullOrWhiteSpace($CollectorScript)) {
    $CollectorScript = Join-Path $RepoRoot "ops\daily_summary.py"
}

if (-not (Test-Path $CollectorScript)) {
    throw "Collector script not found: $CollectorScript"
}

Push-Location $RepoRoot
try {
    python $CollectorScript
    if ($LASTEXITCODE -ne 0) {
        throw "Collector exited with code $LASTEXITCODE"
    }
}
finally {
    Pop-Location
}
