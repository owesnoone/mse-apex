# Decrypt-Backup.ps1 - Utility to decrypt encrypted APEX backup files (.zip.enc)
# Usage:
#   powershell.exe -File Decrypt-Backup.ps1 -EncryptedFile "H:\My Drive\APEX_Backups\APEX_Backup_20260624_120000.zip.enc" -Password "1213" -OutFile "C:\APEX\Restored.zip"

param (
    [Parameter(Mandatory=$true)]
    [string]$EncryptedFile,
    
    [Parameter(Mandatory=$true)]
    [string]$Password,
    
    [Parameter(Mandatory=$true)]
    [string]$OutFile
)

$ErrorActionPreference = 'Stop'

try {
    if (-not (Test-Path $EncryptedFile)) {
        throw "Encrypted backup file not found at: $EncryptedFile"
    }

    Write-Host "Decrypting file: $EncryptedFile"
    Write-Host "Output ZIP: $OutFile"

    # Setup AES decryption
    $salt = [Text.Encoding]::UTF8.GetBytes("APEX_Backup_Salt")
    $iterations = 10000
    $pbkdf2 = New-Object System.Security.Cryptography.Rfc2898DeriveBytes($Password, $salt, $iterations)
    $key = $pbkdf2.GetBytes(32) # 256 bits
    $iv = $pbkdf2.GetBytes(16)  # 128 bits
    
    $aes = [System.Security.Cryptography.Aes]::Create()
    $aes.Key = $key
    $aes.IV = $iv
    $aes.Mode = [System.Security.Cryptography.CipherMode]::CBC
    
    $decryptor = $aes.CreateDecryptor()
    
    $inStream = [System.IO.File]::OpenRead($EncryptedFile)
    $outStream = [System.IO.File]::OpenWrite($OutFile)
    $cryptoStream = New-Object System.Security.Cryptography.CryptoStream($inStream, $decryptor, [System.Security.Cryptography.CryptoStreamMode]::Read)
    
    $buffer = New-Object byte[] 4096
    while (($bytesRead = $cryptoStream.Read($buffer, 0, $buffer.Length)) -gt 0) {
        $outStream.Write($buffer, 0, $bytesRead)
    }
    
    $outStream.Close()
    $cryptoStream.Close()
    $inStream.Close()
    $aes.Dispose()

    Write-Host "Decryption completed successfully! You can now extract: $OutFile"
} catch {
    Write-Host "Decryption failed: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
exit 0
