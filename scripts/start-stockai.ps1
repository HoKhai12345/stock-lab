# Bật StockAI (backend + frontend) chạy ẩn, tự khởi động lại khi lỗi.
# Chạy:  powershell -ExecutionPolicy Bypass -File C:\Project\StockAI\scripts\start-stockai.ps1
# Đã chạy rồi thì không bật thêm bản thứ hai.
$ErrorActionPreference = 'Stop'
$watchdog = Join-Path $PSScriptRoot 'stockai-watchdog.ps1'

function Test-Running([string]$part) {
    $p = Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" |
        Where-Object { $_.CommandLine -like "*stockai-watchdog.ps1*-Part $part*" }
    return [bool]$p
}

foreach ($part in 'api', 'web') {
    if (Test-Running $part) { Write-Host "[$part] watchdog đã chạy — bỏ qua"; continue }
    # Watchdog không chạy mà backend/web cũ vẫn giữ cổng (tiến trình mồ côi) → dọn trước, tránh đụng cổng
    if ($part -eq 'api') { Get-Process StockAI.Api -ErrorAction SilentlyContinue | Stop-Process -Force }
    $port = if ($part -eq 'api') { 5193 } else { 4200 }
    Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue |
        ForEach-Object { Stop-Process -Id $_.OwningProcess -Force -ErrorAction SilentlyContinue }
    Start-Process powershell.exe -WindowStyle Hidden -ArgumentList @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$watchdog`"", '-Part', $part)
    Write-Host "[$part] đã bật watchdog"
}
Write-Host ''
Write-Host 'Backend : http://localhost:5193/api/health  (khởi động ~30 giây, lâu hơn nếu Docker vừa bật)'
Write-Host 'Web     : http://localhost:4200'
Write-Host "Log     : $(Join-Path (Split-Path -Parent $PSScriptRoot) 'logs')"
