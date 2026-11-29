param(
    [string]$Archive = (Join-Path $env:LOCALAPPDATA 'APEX-Recovery/2026-11-20/private-drive-recovery.zip.dpapi'),
    [string]$Output = (Join-Path $env:LOCALAPPDATA 'APEX-Recovery/TradeReview/APEX Trade Review.html')
)

$ErrorActionPreference = 'Stop'
$OutputEncoding = [Text.UTF8Encoding]::new($false)
Add-Type -AssemblyName System.Security
Add-Type -AssemblyName System.IO.Compression

function Read-ArchiveText($Zip, [string]$Name, [switch]$Required) {
    $entry = $Zip.GetEntry($Name)
    if ($null -eq $entry) {
        if ($Required) { throw "Archive member is missing: $Name" }
        return $null
    }
    $reader = [IO.StreamReader]::new($entry.Open(), [Text.UTF8Encoding]::new($false, $true), $false)
    try { $reader.ReadToEnd() } finally { $reader.Dispose() }
}

$encrypted = [IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $Archive).Path)
$raw = [Security.Cryptography.ProtectedData]::Unprotect(
    $encrypted, $null, [Security.Cryptography.DataProtectionScope]::CurrentUser
)
try {
    $stream = [IO.MemoryStream]::new($raw, $false)
    try {
        $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Read)
        try {
            @{
                ledger = Read-ArchiveText $zip 'APEX/runtime/live/mainnet/closed_trades.jsonl' -Required
                income = Read-ArchiveText $zip 'APEX/storage/research/exchange_income.json'
            } | ConvertTo-Json -Compress | py -3 (Join-Path $PSScriptRoot 'build_trade_review.py') --output $Output
            if ($LASTEXITCODE -ne 0) { throw 'Trade viewer build failed.' }
        } finally { $zip.Dispose() }
    } finally { $stream.Dispose() }
} finally { [Array]::Clear($raw, 0, $raw.Length) }
