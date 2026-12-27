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

$ports = @{ api = 5193; auth = 5100; web = 4200; authweb = 4201 }
foreach ($part in 'api', 'auth', 'web', 'authweb') {
    if (Test-Running $part) { Write-Host "[$part] watchdog đã chạy — bỏ qua"; continue }
    # Watchdog không chạy mà backend/web cũ vẫn giữ cổng (tiến trình mồ côi) → dọn trước, tránh đụng cổng
    if ($part -eq 'api') { Get-Process StockAI.Api -ErrorAction SilentlyContinue | Stop-Process -Force }
    if ($part -eq 'auth') { Get-Process StockAI.Auth -ErrorAction SilentlyContinue | Stop-Process -Force }
    $port = $ports[$part]
    Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue |
        ForEach-Object { Stop-Process -Id $_.OwningProcess -Force -ErrorAction SilentlyContinue }
    Start-Process powershell.exe -WindowStyle Hidden -ArgumentList @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$watchdog`"", '-Part', $part)
    Write-Host "[$part] đã bật watchdog"
}
Write-Host ''
Write-Host 'Backend : http://localhost:5193/api/health  (khởi động ~30 giây, lâu hơn nếu Docker vừa bật)'
Write-Host 'Auth    : http://localhost:5100/api/auth/health'
Write-Host 'Web     : http://localhost:4200  (module tài khoản: http://localhost:4201)'
Write-Host "Log     : $(Join-Path (Split-Path -Parent $PSScriptRoot) 'logs')"
