# Build and validate WITHOUT stopping the trading system.
#
# The problem this solves. The live services continuously spawn operator.exe, which holds
# Operator\bin\Release\*.dll open, so an ordinary solution build fails its copy step with MSB3021
# while APEX-PROD/APEX-LIVE are up. Until 2026-08-07 the only way to compile and test a change was a
# full deploy, which stops trading. That made verification expensive exactly where it should be
# cheap, and it is the root cause behind a ten-minute live outage: a deploy was used as a build tool,
# it hung mid-stop, and the trading system sat down with 15 open positions.
#
# Two pieces make it work:
#
#   /p:OutDir=<staging>   every project writes to ONE staging directory instead of its own
#                         bin\Release, so nothing touches the files the running services hold.
#   APEX_PRODUCT_ROOT     the staged ValidationSuite.exe cannot infer the product root from its own
#                         location (RootResolver resolves from AppDomain.BaseDirectory), so it is
#                         given explicitly. Without it the suite dies with 0xE0434352 before the
#                         first test.
#
#   APEX_VALIDATION=1     redirects RuntimeLiveRoot/RuntimeProofsRoot into runtime\tmp\validation_*
#                         so the suite writes to a scratch root instead of the live one.
#
# Verified 2026-08-07: 85/85 pass with both services running and trading real money, zero downtime.
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File C:\APEX\run_tests.ps1            # build + test
#   powershell -ExecutionPolicy Bypass -File C:\APEX\run_tests.ps1 -NoBuild   # test only
param(
    [switch]$NoBuild,
    [string]$Staging = 'C:\APEX\build\staging'
)

$ErrorActionPreference = 'Stop'
$msbuild = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe'
$suite = Join-Path $Staging 'ValidationSuite.exe'

if (-not $NoBuild) {
    New-Item -ItemType Directory -Force -Path $Staging | Out-Null
    Write-Host "Building to $Staging (services stay up)..."
    # Framework MSBuild deliberately: `dotnet build` accepts C#7+ syntax this toolchain rejects, so
    # verifying with anything else can pass a change the real deploy will refuse.
    & $msbuild 'C:\APEX\product\workspace\APEX.sln' /t:Build /p:Configuration=Release `
        "/p:OutDir=$Staging\" /v:minimal /nologo /m:1 /nodeReuse:false
    if ($LASTEXITCODE -ne 0) { throw 'Build failed -- not running tests.' }
}

if (-not (Test-Path $suite)) { throw "ValidationSuite not built: $suite" }

$env:APEX_VALIDATION = '1'
$env:APEX_PRODUCT_ROOT = 'C:\APEX\product'
Set-Location C:\APEX
$output = & $suite 2>&1
$code = $LASTEXITCODE
$env:APEX_VALIDATION = ''
$env:APEX_PRODUCT_ROOT = ''

$pass = ($output | Select-String ': PASS \(').Count
$fail = ($output | Select-String ': FAIL').Count

if ($fail -gt 0) {
    Write-Host ''
    Write-Host 'FAILURES:' -ForegroundColor Red
    $output | Select-String ': FAIL' | ForEach-Object { '  ' + $_.Line.Trim() }
}
if ($pass -eq 0 -and $fail -eq 0) {
    Write-Host ''
    Write-Host 'No test results parsed -- the suite likely crashed. Tail:' -ForegroundColor Red
    $output | Select-Object -Last 8 | ForEach-Object { '  ' + $_.ToString().Trim() }
}

$svc = Get-Service APEX-PROD, APEX-LIVE -ErrorAction SilentlyContinue |
       ForEach-Object { "$($_.Name)=$($_.Status)" }
Write-Host ''
Write-Host ("RESULT  pass={0}  fail={1}  exit={2}  |  services: {3}" -f $pass, $fail, $code, ($svc -join ' '))
exit $code
