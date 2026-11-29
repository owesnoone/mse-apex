$ErrorActionPreference = 'Stop'
$product = 'C:\APEX\product'
$launcher = Join-Path $product 'source\applications\Launcher\bin\Release'
$operator = Join-Path $product 'source\applications\Operator\bin\Release'
$dst = Join-Path $product 'publish\current'
$dlls = @('Apex.Contracts.dll','Apex.Domains.dll','Apex.Platform.dll','AuditConsole.dll','Doctor.dll','Maintenance.dll','ServiceHost.dll')
if (!(Test-Path $launcher)) { throw 'Launcher Release output missing.' }
if (!(Test-Path $operator)) { throw 'Operator Release output missing.' }
foreach ($name in @('APEX.exe') + $dlls) {
    $path = Join-Path $launcher $name
    if (!(Test-Path $path)) { throw "Missing Release artifact: $path" }
}
$operatorExe = Join-Path $operator 'operator.exe'
if (!(Test-Path $operatorExe)) { throw "Missing Release artifact: $operatorExe" }
net stop APEX-LIVE
net stop APEX-PROD
if (!(Test-Path $dst)) { New-Item -ItemType Directory -Path $dst | Out-Null }
Get-ChildItem $dst -File | Remove-Item -Force
foreach ($name in @('APEX.exe') + $dlls) {
    Copy-Item (Join-Path $launcher $name) (Join-Path $dst $name) -Force
}
Copy-Item $operatorExe (Join-Path $dst 'operator.exe') -Force
$utf8 = [System.Text.Encoding]::UTF8
[System.IO.File]::WriteAllText((Join-Path $dst 'APEX.root_hint.txt'), $product, $utf8)
[System.IO.File]::WriteAllText((Join-Path $dst 'APEX.runtimeconfig.json'), '{"Value":"net48","Summary":"framework manifest","Reasons":[]}', $utf8)
[System.IO.File]::WriteAllText((Join-Path $dst 'operator.runtimeconfig.json'), '{"Value":"net48","Summary":"framework manifest","Reasons":[]}', $utf8)
$libs = ($dlls | ForEach-Object { '"' + $_ + '"' }) -join ','
[System.IO.File]::WriteAllText((Join-Path $dst 'APEX.deps.json'), '{"libraries":[' + $libs + ']}', $utf8)
[System.IO.File]::WriteAllText((Join-Path $dst 'operator.deps.json'), '{"libraries":[' + $libs + ']}', $utf8)
foreach ($name in @('APEX.exe','operator.exe')) {
    $hash = (Get-FileHash (Join-Path $dst $name) -Algorithm SHA256).Hash.ToLowerInvariant()
    [System.IO.File]::WriteAllText((Join-Path $dst ($name + '.sha256')), $hash, $utf8)
}
$published = Get-ChildItem $dst -File
$pdb = Get-ChildItem $dst -Filter *.pdb -File -Recurse
if ($published.Count -ne 16) { throw ('Publish file count expected 16, got ' + $published.Count) }
if ($pdb.Count -ne 0) { throw ('Publish PDB count expected 0, got ' + $pdb.Count) }
net start APEX-PROD
net start APEX-LIVE
Write-Host 'DEPLOY_DONE'
Write-Host ('publish_file_count=' + $published.Count)
Write-Host ('publish_pdb_count=' + $pdb.Count)
