$ErrorActionPreference = 'Stop'

$productRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$operator = Join-Path $productRoot 'publish\current\operator.exe'
$env:APEX_PRODUCT_ROOT = $productRoot
& $operator run-owner-court
if ($LASTEXITCODE -ne 0) {
    throw 'Owner court failed.'
}