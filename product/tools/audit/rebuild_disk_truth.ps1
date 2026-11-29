$ErrorActionPreference = 'Stop'

$productRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$operator = Join-Path $productRoot 'publish\current\operator.exe'
$env:APEX_PRODUCT_ROOT = $productRoot
& $operator rebuild-disk-truth
if ($LASTEXITCODE -ne 0) {
    throw 'Disk truth rebuild failed.'
}