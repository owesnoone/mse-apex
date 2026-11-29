$ErrorActionPreference = 'Stop'

$productRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$operator = Join-Path $productRoot 'publish\current\operator.exe'
$env:APEX_PRODUCT_ROOT = $productRoot
& $operator delete-forbidden-roots --execute
if ($LASTEXITCODE -ne 0) {
    throw 'Forbidden-root cleanup failed.'
}