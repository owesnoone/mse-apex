# Backup-APEX.ps1 - Autonomous smart backup for C:\APEX
# Run as Administrator. Handles double-target storage, exclusions, AES-256 encryption, and rotation.
$ErrorActionPreference = 'Stop'

# Mutex configuration to prevent parallel runs
$mutexName = "Global\APEX-Backup-Mutex"
$createdNew = $false
$mutex = New-Object System.Threading.Mutex($true, $mutexName, [ref]$createdNew)
if (-not $createdNew) {
    Write-Warning "Another instance of APEX backup is already running. Exiting."
    exit 0
}

try {
    $rootDir = "C:\APEX"
    $profilesPath = Join-Path $rootDir "secrets\routing\routing.profiles.json"
    if (-not (Test-Path $profilesPath)) {
        $profilesPath = Join-Path $rootDir "secrets\routing\profiles.json"
    }
    $activeMode = "testnet"
    if (Test-Path $profilesPath) {
        try {
            $profilesContent = Get-Content $profilesPath -Raw
            if ($profilesContent -match '"executionMode"\s*:\s*"([^"]+)"') {
                $activeMode = $Matches[1].ToLower().Trim()
            }
        } catch {}
    }

    $subDir = "live\$activeMode"
    if ($env:APEX_VALIDATION -eq "1") {
        $subDir = "tmp\validation_live\$activeMode"
    }

    $runtimeLiveDir = Join-Path $rootDir "runtime\$subDir"
    $runtimeLogsDir = Join-Path $rootDir "runtime\logs"
    $runtimeTmpDir = Join-Path $rootDir "runtime\tmp"
    $backupLogFile = Join-Path $runtimeLogsDir "backup.log"
    $backupStatusFile = Join-Path $runtimeLiveDir "backup_status.json"
    $incidentsFile = Join-Path $runtimeLiveDir "SYSTEM_INCIDENTS.json"

    # Helper function to append to log
    function Log-Message([string]$message, [string]$level = "INFO") {
        $timestamp = (Get-Date).ToString("yyyy-MM-dd HH:mm:ss")
        $logLine = "[$timestamp] [$level] $message"
        Write-Host $logLine
        New-Item -ItemType Directory -Path $runtimeLogsDir -Force | Out-Null
        Add-Content -Path $backupLogFile -Value $logLine
    }

    Log-Message "APEX Backup cycle started."

    # Load Backup Policy
    $policyPath = Join-Path $rootDir "product\configuration\defaults\backup_policy.json"
    if (-not (Test-Path $policyPath)) {
        Log-Message "Backup policy file not found at $policyPath. Using defaults." "WARN"
        $policy = @{
            "LocalTarget" = "D:\APEX_Backups"
            "RemoteTarget" = "H:\My Drive\APEX_Backups"
            "EncryptRemote" = $true
            "RetentionDays" = 7
            "RetentionWeeks" = 4
            "RetentionMonths" = 12
        }
    } else {
        $policy = Get-Content $policyPath -Raw | ConvertFrom-Json
    }

    # Load Key for Encryption
    $keyPath = Join-Path $rootDir "secrets\backup_key.txt"
    if (-not (Test-Path $keyPath)) {
        Log-Message "Encryption key file not found at $keyPath. Generating default key '1213'." "WARN"
        New-Item -ItemType Directory -Path (Split-Path $keyPath) -Force | Out-Null
        Set-Content -Path $keyPath -Value "1213"
        $password = "1213"
    } else {
        $password = (Get-Content $keyPath -Raw).Trim()
    }

    # 1. Staging folder setup
    $stagingDir = Join-Path $runtimeTmpDir "backup_staging"
    if (Test-Path $stagingDir) {
        Remove-Item $stagingDir -Recurse -Force -ErrorAction SilentlyContinue
    }
    New-Item -ItemType Directory -Path $stagingDir -Force | Out-Null

    # 2. Copy using robocopy with exclusions to ensure 100% project recovery without clutter
    Log-Message "Copying project files to staging..."
    $robocopyArgs = @(
        $rootDir,
        $stagingDir,
        "/E",
        "/R:1",
        "/W:1",
        "/XD", ".git", ".vs", "bin", "obj", "staging", "tmp", "archives", ".vscode", ".tmp.driveupload", ".tmp.drivedownload",
        "/XF", "msbuild.log", "stdout*.txt", "stderr*.txt", "*.user", "*.suo", "val_output.txt", "val_result.txt", "validation_last*.log", "vs_output.txt"
    )
    
    # Run robocopy. Note: robocopy exit codes < 8 indicate success
    $process = Start-Process -FilePath "robocopy.exe" -ArgumentList $robocopyArgs -Wait -NoNewWindow -PassThru
    if ($process.ExitCode -ge 8) {
        throw "Robocopy failed with exit code $($process.ExitCode)"
    }
    Log-Message "Staging copy completed successfully."

    # 3. ZIP Archive Creation
    $timestamp = (Get-Date).ToString("yyyyMMdd_HHmmss")
    $zipName = "APEX_Backup_$timestamp.zip"
    $zipTempPath = Join-Path $runtimeTmpDir $zipName

    Log-Message "Compressing staging folder..."
    Compress-Archive -Path "$stagingDir\*" -DestinationPath $zipTempPath -Force
    Log-Message "ZIP archive created at $zipTempPath"

    # Clean up staging directory
    Remove-Item $stagingDir -Recurse -Force -ErrorAction SilentlyContinue

    $zipSize = (Get-Item $zipTempPath).Length
    $zipSizeMB = [Math]::Round($zipSize / 1MB, 2)
    Log-Message "Backup archive size: $zipSizeMB MB"

    # Helper function for AES-256 Encryption
    function Encrypt-File {
        param (
            [string]$inputFile,
            [string]$outputFile,
            [string]$password
        )
        
        $salt = [Text.Encoding]::UTF8.GetBytes("APEX_Backup_Salt")
        $iterations = 10000
        $pbkdf2 = New-Object System.Security.Cryptography.Rfc2898DeriveBytes($password, $salt, $iterations)
        $key = $pbkdf2.GetBytes(32) # 256-bit key
        $iv = $pbkdf2.GetBytes(16)  # 128-bit IV
        
        $aes = [System.Security.Cryptography.Aes]::Create()
        $aes.Key = $key
        $aes.IV = $iv
        $aes.Mode = [System.Security.Cryptography.CipherMode]::CBC
        
        $encryptor = $aes.CreateEncryptor()
        
        $inStream = [System.IO.File]::OpenRead($inputFile)
        $outStream = [System.IO.File]::OpenWrite($outputFile)
        $cryptoStream = New-Object System.Security.Cryptography.CryptoStream($outStream, $encryptor, [System.Security.Cryptography.CryptoStreamMode]::Write)
        
        $buffer = New-Object byte[] 4096
        while (($bytesRead = $inStream.Read($buffer, 0, $buffer.Length)) -gt 0) {
            $cryptoStream.Write($buffer, 0, $bytesRead)
        }
        
        $cryptoStream.Close()
        $outStream.Close()
        $inStream.Close()
        $aes.Dispose()
    }

    # 4. Copy to Target 1 (Local USB Drive)
    $localStatus = "SKIPPED"
    $localPath = $policy.LocalTarget
    if (-not [string]::IsNullOrEmpty($localPath)) {
        try {
            New-Item -ItemType Directory -Path $localPath -Force | Out-Null
            $localDest = Join-Path $localPath $zipName
            Copy-Item -Path $zipTempPath -Destination $localDest -Force
            Log-Message "Saved unencrypted backup to Local Target: $localDest"
            $localStatus = "SUCCESS"
        } catch {
            Log-Message "Failed to write to Local Target $($localPath): $($_.Exception.Message)" "WARN"
            $localStatus = "FAILED"
        }
    }

    # 5. Copy to Target 2 (Remote/External Backup Target)
    $remoteStatus = "SKIPPED"
    $remotePath = $policy.RemoteTarget
    if (-not [string]::IsNullOrEmpty($remotePath)) {
        try {
            New-Item -ItemType Directory -Path $remotePath -Force | Out-Null
            
            if ($policy.EncryptRemote) {
                $encZipName = $zipName + ".enc"
                $encTempPath = Join-Path $runtimeTmpDir $encZipName
                
                Log-Message "Encrypting backup archive for remote cloud storage..."
                Encrypt-File -inputFile $zipTempPath -outputFile $encTempPath -password $password
                
                $remoteDest = Join-Path $remotePath $encZipName
                Copy-Item -Path $encTempPath -Destination $remoteDest -Force
                Remove-Item $encTempPath -Force -ErrorAction SilentlyContinue
                
                Log-Message "Saved encrypted backup to Remote Target: $remoteDest"
            } else {
                $remoteDest = Join-Path $remotePath $zipName
                Copy-Item -Path $zipTempPath -Destination $remoteDest -Force
                Log-Message "Saved unencrypted backup to Remote Target: $remoteDest"
            }
            $remoteStatus = "SUCCESS"
        } catch {
            Log-Message "Failed to write to Remote Target $($remotePath): $($_.Exception.Message)" "WARN"
            $remoteStatus = "FAILED"
        }
    }

    # Remove temporary local ZIP file
    Remove-Item $zipTempPath -Force -ErrorAction SilentlyContinue

    # Throw error if both targets failed
    if ($localStatus -eq "FAILED" -and $remoteStatus -eq "FAILED") {
        throw "Both backup targets failed to write."
    }

    # 6. Retention Policy / Rotation (Grandfather-Father-Son)
    function Clean-OldBackups {
        param (
            [string]$targetDir,
            [string]$extensionFilter,
            [string]$protectName
        )

        if (-not (Test-Path $targetDir)) { return }
        
        $files = Get-ChildItem -Path $targetDir -Filter $extensionFilter -File | Where-Object {
            $_.Name -match 'APEX_Backup_(\d{8})_(\d{6})'
        }
        
        if ($files.Count -eq 0) { return }
        
        $now = Get-Date
        $keepList = New-Object System.Collections.Generic.HashSet[string]
        
        $backupFiles = $files | ForEach-Object {
            if ($_.Name -match 'APEX_Backup_(\d{4})(\d{2})(\d{2})_(\d{2})(\d{2})(\d{2})') {
                $year = $Matches[1]
                $month = $Matches[2]
                $day = $Matches[3]
                $hour = $Matches[4]
                $min = $Matches[5]
                $sec = $Matches[6]
                
                $date = [datetime]::new($year, $month, $day, $hour, $min, $sec)
                [PSCustomObject]@{
                    File = $_
                    Date = $date
                    AgeHours = ($now - $date).TotalHours
                    AgeDays = ($now - $date).TotalDays
                    DayKey = "$year-$month-$day"
                    WeekKey = "$year-" + [System.Globalization.CultureInfo]::InvariantCulture.Calendar.GetWeekOfYear($date, [System.Globalization.CalendarWeekRule]::FirstFourDayWeek, [DayOfWeek]::Monday)
                    MonthKey = "$year-$month"
                }
            }
        } | Sort-Object Date -Descending
        
        if ($policy.KeepCount -gt 0) {
            # Rule: Keep only the specified number of newest backups
            $keepCount = [int]$policy.KeepCount
            for ($i = 0; $i -lt $backupFiles.Count; $i++) {
                if ($i -lt $keepCount) {
                    [void]$keepList.Add($backupFiles[$i].File.FullName)
                }
            }
        } else {
            # Rule 1: Keep all files from the last 24 hours
            $last24h = $backupFiles | Where-Object { $_.AgeHours -le 24 }
            foreach ($b in $last24h) { [void]$keepList.Add($b.File.FullName) }
            
            # Rule 2: Keep the latest file for each day in the last 7 days
            $last7d = $backupFiles | Where-Object { $_.AgeDays -gt 1 -and $_.AgeDays -le 7 } | Group-Object DayKey
            foreach ($g in $last7d) { [void]$keepList.Add($g.Group[0].File.FullName) }
            
            # Rule 3: Keep the latest file for each week in the last 30 days
            $last30d = $backupFiles | Where-Object { $_.AgeDays -gt 7 -and $_.AgeDays -le 30 } | Group-Object WeekKey
            foreach ($g in $last30d) { [void]$keepList.Add($g.Group[0].File.FullName) }
            
            # Rule 4: Keep the latest file for each month in the last 365 days
            $last365d = $backupFiles | Where-Object { $_.AgeDays -gt 30 -and $_.AgeDays -le 365 } | Group-Object MonthKey
            foreach ($g in $last365d) { [void]$keepList.Add($g.Group[0].File.FullName) }
            
            # Rule 5: Keep the single oldest backup ever (ultimate recovery fail-safe)
            if ($backupFiles.Count -gt 0) {
                [void]$keepList.Add($backupFiles[-1].File.FullName)
            }
        }
        
        # Delete old files. HARD GUARD (added 2026-07-23): never rotate out the file this run just
        # created. Found live -- running rotation immediately after writing to the remote backup target
        # (H:\My Drive\APEX_Backups) deleted the fresh .enc it had just uploaded and emptied the cloud
        # folder, because enumeration of a cloud-synced virtual filesystem right after a write is not
        # reliable (stale/partial listing). Whatever the enumeration returns, the just-written backup is
        # protected by name, so a rotation quirk can never destroy the copy this run exists to make.
        foreach ($b in $backupFiles) {
            if ($protectName -and $b.File.Name -eq $protectName) { continue }
            if (-not $keepList.Contains($b.File.FullName)) {
                Remove-Item $b.File.FullName -Force -Confirm:$false -ErrorAction SilentlyContinue
                Log-Message "Rotated out old backup file: $($b.File.Name)"
            }
        }
    }

    Log-Message "Running backup rotation policy..."
    if ($localStatus -eq "SUCCESS") {
        Clean-OldBackups -targetDir $localPath -extensionFilter "*.zip" -protectName $zipName
    }
    if ($remoteStatus -eq "SUCCESS") {
        $filter = if ($policy.EncryptRemote) { "*.zip.enc" } else { "*.zip" }
        $remoteProtect = if ($policy.EncryptRemote) { $zipName + ".enc" } else { $zipName }
        Clean-OldBackups -targetDir $remotePath -extensionFilter $filter -protectName $remoteProtect
    }
    Log-Message "Rotation complete."

    # 7. Write Telemetry / Status JSON
    $statusObj = @{
        "last_successful_backup_utc" = [DateTime]::UtcNow.ToString("o")
        "local_status" = $localStatus
        "remote_status" = $remoteStatus
        "size_mb" = $zipSizeMB
        "message" = "Backup completed successfully"
    }
    $statusObj | ConvertTo-Json | Set-Content -Path $backupStatusFile -Force
    Log-Message "APEX Backup cycle completed successfully."

} catch {
    $err = $_.Exception.Message
    Log-Message "Backup failed: $err" "ERROR"
    
    # Register incident in SYSTEM_INCIDENTS.json
    try {
        $incident = @{
            "id" = "BACKUP_FAILURE_" + (Get-Date -Format "yyyyMMddHHmmss")
            "type" = "BACKUP_FAILED"
            "at_utc" = [DateTime]::UtcNow.ToString("o")
            "message" = "Autonomous backup failed: $err"
            "resolved" = $false
        }
        
        if (Test-Path $incidentsFile) {
            $existing = Get-Content $incidentsFile -Raw | ConvertFrom-Json
            $existing += $incident
            $existing | ConvertTo-Json | Set-Content $incidentsFile -Force
        } else {
            @($incident) | ConvertTo-Json | Set-Content $incidentsFile -Force
        }
    } catch {
        Log-Message "Failed to write incident: $($_.Exception.Message)" "ERROR"
    }
    
    # Re-throw or exit with code 1
    if ($mutex) {
        $mutex.ReleaseMutex()
        $mutex.Dispose()
    }
    exit 1
}

# Release mutex lock
if ($mutex) {
    $mutex.ReleaseMutex()
    $mutex.Dispose()
}
exit 0
