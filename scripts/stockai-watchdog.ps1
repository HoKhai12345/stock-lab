# Giữ một thành phần StockAI luôn chạy (gọi bởi start-stockai.ps1, chạy ẩn).
#   -Part api : đảm bảo Docker Desktop + Postgres (stockai-postgres) sẵn sàng, rồi chạy backend (http://localhost:5193)
#   -Part auth    : microservice xác thực StockAI.Auth (http://localhost:5100)
#   -Part web     : frontend shell Angular (http://localhost:4200)
#   -Part authweb : microfrontend auth (http://localhost:4201, shell nạp qua Native Federation)
# Thoát vì bất kỳ lý do gì → tự chạy lại; lỗi liên tiếp thì chờ lâu dần (10s → tối đa 5 phút).
# Log: <thư mục dự án>\logs\api.log, web.log (quá 20 MB tự cắt còn phần cuối).
param([ValidateSet('api', 'auth', 'web', 'authweb')][string]$Part = 'api')

$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $PSScriptRoot
$logs = Join-Path $root 'logs'
New-Item -ItemType Directory -Force $logs | Out-Null
$log = Join-Path $logs "$Part.log"

function Write-Log([string]$msg) { [IO.File]::AppendAllText($log, "=== $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $msg ===`r`n") }

function Limit-Log {
    if ((Test-Path $log) -and (Get-Item $log).Length -gt 20MB) {
        $tail = Get-Content $log -Tail 2000 -Encoding UTF8
        [IO.File]::WriteAllLines($log, $tail)
    }
}

function Wait-Database {
    # Đang dùng DB trên VPS (use-server-db.ps1): chỉ cần tunnel SSH mở, không cần Docker local
    $serverDb = Join-Path $PSScriptRoot ".server-db"
    if (Test-Path $serverDb) {
        $port = [int](Get-Content $serverDb -TotalCount 1)
        for ($i = 1; $i -le 60; $i++) {
            if (Test-NetConnection 127.0.0.1 -Port $port -InformationLevel Quiet -WarningAction SilentlyContinue) { return $true }
            if ($i -eq 1) { Write-Log "Chờ tunnel DB server ở cổng $port (bật tunnel trong MobaXterm)" }
            Start-Sleep -Seconds 5
        }
        return $false
    }
    $dockerExe = 'C:\Program Files\Docker\Docker\Docker Desktop.exe'
    for ($i = 1; $i -le 60; $i++) {
        docker exec stockai-postgres pg_isready -U stockai *> $null
        if ($LASTEXITCODE -eq 0) { return $true }
        docker info *> $null
        if ($LASTEXITCODE -ne 0) {
            if ($i -eq 1 -and (Test-Path $dockerExe)) { Write-Log 'Docker chưa chạy → bật Docker Desktop'; Start-Process $dockerExe }
        } else {
            # Container chưa có thì tạo từ docker-compose.yml, có rồi thì start
            docker start stockai-postgres *> $null
            if ($LASTEXITCODE -ne 0) { Push-Location $root; docker compose up -d *> $null; Pop-Location }
        }
        Start-Sleep -Seconds 5
    }
    return $false
}

$fails = 0
while ($true) {
    Limit-Log
    if ($Part -in 'api', 'auth') {
        if (-not (Wait-Database)) { Write-Log 'Postgres chưa sẵn sàng sau 5 phút, vẫn thử chạy' }
        $dir = if ($Part -eq 'api') { 'backend\StockAI.Api' } else { 'backend\StockAI.Auth' }
        Write-Log "start $Part"
        $started = Get-Date
        Push-Location (Join-Path $root $dir)
        & cmd.exe /c "dotnet run --launch-profile http >> `"$log`" 2>&1"
        $code = $LASTEXITCODE
        Pop-Location
    } else {
        $dir = if ($Part -eq 'web') { 'frontend' } else { 'frontend-auth' }
        $port = if ($Part -eq 'web') { 4200 } else { 4201 }
        Write-Log "start $Part"
        $started = Get-Date
        Push-Location (Join-Path $root $dir)
        # authweb: build watch + server tĩnh (ng serve của Native Federation không phục vụ module expose)
        $cmd = if ($Part -eq 'web') { "npx ng serve --port $port" } else { "node scripts\dev.js $port" }
        & cmd.exe /c "$cmd >> `"$log`" 2>&1"
        $code = $LASTEXITCODE
        Pop-Location
    }
    # Chạy được trên 5 phút thì coi như ổn định → reset bộ đếm lỗi
    if (((Get-Date) - $started).TotalSeconds -gt 300) { $fails = 0 } else { $fails++ }
    $wait = [Math]::Min(300, 10 * [Math]::Pow(2, [Math]::Min($fails, 5)))
    Write-Log "exited code $code, chạy lại sau $wait giây"
    Start-Sleep -Seconds $wait
}
