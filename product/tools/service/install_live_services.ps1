$ErrorActionPreference = 'Stop'

$productRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
& (Join-Path $productRoot 'tools\build\build_release.ps1')
$operator = Join-Path $productRoot 'source\applications\Operator\bin\Release\operator.exe'

if (!(Test-Path $operator)) {
    throw 'Release operator is missing.'
}

$env:APEX_PRODUCT_ROOT = $productRoot
& $operator install-live-services --execute
if ($LASTEXITCODE -ne 0) {
    throw 'Service install failed.'
}