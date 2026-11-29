$ErrorActionPreference = 'Stop'

$productRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$operator = Join-Path $productRoot 'publish\current\operator.exe'
$env:APEX_PRODUCT_ROOT = $productRoot
& $operator run-rotated-search
if ($LASTEXITCODE -ne 0) {
    throw 'Rotated search failed.'
}