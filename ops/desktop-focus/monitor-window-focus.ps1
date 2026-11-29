Add-Type @"
using System;
using System.Runtime.InteropServices;
public class User32 {
    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    public static extern int GetWindowThreadProcessId(IntPtr hWnd, out int lpdwProcessId);
}
"@

$logFile = "$PSScriptRoot\focus_events.log"
Write-Host "=====================================================" -ForegroundColor Green
Write-Host " APEX FOCUS LOSS MONITOR (Монитор Сворачивания)" -ForegroundColor Yellow
Write-Host " Журнал записывается в: $logFile" -ForegroundColor Cyan
Write-Host " Оставьте это окно открытым на рабочем столе и играйте в CS2." -ForegroundColor White
Write-Host "=====================================================" -ForegroundColor Green
Write-Host ""

$lastPid = -1

while ($true) {
    try {
        $hwnd = [User32]::GetForegroundWindow()
        $pidOut = 0
        [User32]::GetWindowThreadProcessId($hwnd, [ref]$pidOut)
        
        if ($pidOut -ne $lastPid -and $pidOut -gt 0) {
            $lastPid = $pidOut
            $proc = Get-Process -Id $pidOut -ErrorAction SilentlyContinue
            $timeStr = (Get-Date).ToString("HH:mm:ss.fff")
            $pName = if ($proc) { $proc.ProcessName } else { "Unknown" }
            $title = if ($proc) { $proc.MainWindowTitle } else { "" }
            $path = if ($proc) { $proc.Path } else { "" }
            
            $msg = "[$timeStr] >>> ФОКУС ПЕРЕШЕЛ НА: $pName (PID: $pidOut) | Окно: '$title'"
            Write-Host $msg -ForegroundColor Red
            if ($path) { Write-Host "           Путь: $path" -ForegroundColor Gray }
            
            $logEntry = "[$timeStr] PID: $pidOut | Process: $pName | Title: '$title' | Path: $path"
            Add-Content -Path $logFile -Value $logEntry -Encoding utf8
        }
    } catch {}
    Start-Sleep -Milliseconds 100
}
