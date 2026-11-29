$ErrorActionPreference = 'Stop'

$productRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$operator = Join-Path $productRoot 'publish\current\operator.exe'
$env:APEX_PRODUCT_ROOT = $productRoot
& $operator run-capital-gate
if ($LASTEXITCODE -ne 0) {
    throw 'Capital gate failed.'
}