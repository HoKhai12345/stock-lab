# Cho backend chạy ở máy này dùng DATABASE TRÊN VPS (qua SSH tunnel) thay cho Postgres trong Docker local.
#
# Cần trước: tunnel cổng 5434 (máy này) -> 127.0.0.1:5433 (VPS) đang bật
#   (MobaXterm Tunneling, hoặc: ssh -N -L 5434:127.0.0.1:5433 root@103.178.235.51)
#
# Bật :  powershell -ExecutionPolicy Bypass -File C:\Project\StockAI\scripts\use-server-db.ps1
# Tắt :  powershell -ExecutionPolicy Bypass -File C:\Project\StockAI\scripts\use-server-db.ps1 -Off
#
# Mật khẩu DB (DB_PASSWORD trong /opt/stockai/.env trên VPS) chỉ lưu trong user-secrets của máy này, không vào git.
# Khi bật: backend local KHÔNG chạy worker nền (khớp lệnh, AI tự chơi, chốt phiên...) vì VPS đã chạy — tránh làm trùng.
param([switch]$Off, [int]$TunnelPort = 5434)
$ErrorActionPreference = 'Stop'
$proj = Join-Path $PSScriptRoot '..\backend\StockAI.Api'
$flag = Join-Path $PSScriptRoot '.server-db'

if ($Off) {
    dotnet user-secrets remove 'ConnectionStrings:Default' --project $proj | Out-Null
    dotnet user-secrets remove 'Workers:Enabled' --project $proj | Out-Null
    Remove-Item $flag -ErrorAction SilentlyContinue
    Write-Host 'Đã chuyển về DB local (Docker, cổng 5433). Khởi động lại backend để áp dụng.' -ForegroundColor Green
    return
}

$open = Test-NetConnection 127.0.0.1 -Port $TunnelPort -InformationLevel Quiet -WarningAction SilentlyContinue
if (-not $open) {
    Write-Host "Tunnel chưa mở: cổng $TunnelPort ở máy này không có gì lắng nghe." -ForegroundColor Yellow
    Write-Host 'Bật tunnel trong MobaXterm (5434 -> 127.0.0.1:5433) rồi chạy lại. Vẫn lưu cấu hình...' -ForegroundColor Yellow
}

$sec = Read-Host 'Nhập DB_PASSWORD (trong /opt/stockai/.env trên VPS)' -AsSecureString
$pw = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec))
if (-not $pw) { throw 'Chưa nhập mật khẩu' }

$cs = "Host=127.0.0.1;Port=$TunnelPort;Database=stockai;Username=stockai;Password=$pw;Timeout=15;Keepalive=30"
dotnet user-secrets set 'ConnectionStrings:Default' $cs --project $proj | Out-Null
dotnet user-secrets set 'Workers:Enabled' 'false' --project $proj | Out-Null
Set-Content $flag $TunnelPort
$pw = $null; $cs = $null

Write-Host 'Xong: backend local sẽ dùng DB trên VPS qua 127.0.0.1:'$TunnelPort -ForegroundColor Green
Write-Host 'Khởi động lại backend: stop-stockai.ps1 rồi start-stockai.ps1 (hoặc dotnet run).'
Write-Host 'Lưu ý: tunnel phải luôn bật khi chạy backend local; tắt chế độ này bằng tham số -Off.'
