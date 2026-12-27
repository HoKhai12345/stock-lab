# Tắt StockAI: dừng watchdog, backend và frontend (không tắt Docker/Postgres).
Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" |
    Where-Object { $_.CommandLine -like '*stockai-watchdog.ps1*' } |
    ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue; Write-Host "Đã dừng watchdog $($_.ProcessId)" }
Get-Process StockAI.Api, StockAI.Auth -ErrorAction SilentlyContinue | Stop-Process -Force
foreach ($port in 5193, 5100, 4200, 4201) {
    Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue |
        ForEach-Object { Stop-Process -Id $_.OwningProcess -Force -ErrorAction SilentlyContinue; Write-Host "Đã dừng tiến trình cổng $port" }
}
