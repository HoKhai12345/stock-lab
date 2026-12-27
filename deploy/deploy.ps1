# Đưa StockAI lên VPS: build trên máy này, gửi gói lên VPS rồi chạy server-setup.sh.
#
#   Deploy tất cả:           .\deploy.ps1
#   Chỉ giao diện (Angular): .\deploy.ps1 -Only web     (nhanh nhất, không khởi động lại backend)
#   Chỉ backend (C#):        .\deploy.ps1 -Only api      (API chính + service auth)
#   Chỉ service auth:        .\deploy.ps1 -Only auth
#   Cài SSH key (1 lần):     .\deploy.ps1 -SetupKey      (từ đó không phải gõ mật khẩu VPS nữa)
#
# Chạy từ PowerShell bất kỳ:  powershell -ExecutionPolicy Bypass -File C:\Project\StockAI\deploy\deploy.ps1 [-Only web]
param(
  [string]$Server = "103.178.235.51",
  [string]$User = "root",
  [int]$Port = 22,
  [string]$RemoteDir = "/opt/stockai",
  [ValidateSet("all", "web", "api", "auth")][string]$Only = "all",
  [switch]$SetupKey,
  [switch]$BuildOnly                 # chỉ build + đóng gói, không gửi lên VPS
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot          # C:\Project\StockAI
$deploy = $PSScriptRoot
$out = Join-Path $deploy "build"
$target = "$User@$Server"
$sw = [Diagnostics.Stopwatch]::StartNew()

function Invoke-Step($msg, [scriptblock]$block) {
  Write-Host (">> {0}  [{1:mm\:ss}]" -f $msg, $sw.Elapsed) -ForegroundColor Cyan
  & $block
  if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) { throw "Lỗi ở bước: $msg (exit $LASTEXITCODE)" }
}

# ---- Cài SSH key: tạo key trên máy này (nếu chưa có) và thêm vào VPS. Hỏi mật khẩu VPS lần cuối. ----
if ($SetupKey) {
  $key = Join-Path $HOME ".ssh\id_ed25519"
  if (-not (Test-Path $key)) {
    New-Item -ItemType Directory -Force (Split-Path $key) | Out-Null
    Invoke-Step "Tạo SSH key $key" { ssh-keygen -t ed25519 -N '""' -f $key -C "stockai-deploy" }
  }
  $pub = (Get-Content "$key.pub" -Raw).Trim()
  Invoke-Step "Thêm key vào VPS (gõ mật khẩu VPS lần cuối)" {
    ssh -p $Port $target "mkdir -p ~/.ssh && chmod 700 ~/.ssh && touch ~/.ssh/authorized_keys && chmod 600 ~/.ssh/authorized_keys && (grep -qF '$pub' ~/.ssh/authorized_keys || echo '$pub' >> ~/.ssh/authorized_keys) && echo KEY_OK"
  }
  Invoke-Step "Thử đăng nhập bằng key (không được hỏi mật khẩu)" {
    ssh -p $Port -o BatchMode=yes $target "echo Đăng nhập bằng key OK"
  }
  return
}

$doApi = $Only -in "all", "api"
$doAuth = $Only -in "all", "api", "auth"
$doWeb = $Only -in "all", "web"

if (Test-Path $out) { Remove-Item -Recurse -Force $out }
New-Item -ItemType Directory -Force $out | Out-Null

if ($doApi) {
  New-Item -ItemType Directory -Force "$out\api\app" | Out-Null
  Invoke-Step "Build backend (.NET publish)" {
    dotnet publish "$root\backend\StockAI.Api\StockAI.Api.csproj" -c Release -o "$out\api\app" --nologo -v q
  }
  Remove-Item -Force -ErrorAction SilentlyContinue "$out\api\app\appsettings.Development.json", "$out\api\app\*.pdb"
  # appsettings.json ở máy local có thể đang trỏ DB server qua tunnel + tắt worker (use-server-db / sửa tay):
  # bản gửi lên VPS luôn dùng chuỗi kết nối mặc định (VPS dùng DATABASE_URL), bật worker, không mang mật khẩu theo
  $cfg = "$out\api\app\appsettings.json"
  $json = [IO.File]::ReadAllText($cfg)
  $json = $json -replace '("ConnectionStrings"\s*:\s*\{\s*"Default"\s*:\s*)"[^"]*"', '${1}"Host=localhost;Port=5433;Database=stockai;Username=stockai;Password=stockai_dev"'
  $json = $json -replace '("Workers"\s*:\s*\{\s*"Enabled"\s*:\s*)false', '${1}true'
  [IO.File]::WriteAllText($cfg, $json, (New-Object System.Text.UTF8Encoding($false)))
  Copy-Item "$deploy\api\Dockerfile" "$out\api"
}

if ($doAuth) {
  New-Item -ItemType Directory -Force "$out\auth\app" | Out-Null
  Invoke-Step "Build microservice auth (.NET publish)" {
    dotnet publish "$root\backend\StockAI.Auth\StockAI.Auth.csproj" -c Release -o "$out\auth\app" --nologo -v q
  }
  Remove-Item -Force -Recurse -ErrorAction SilentlyContinue "$out\auth\app\appsettings.Development.json", "$out\auth\app\*.pdb", "$out\auth\app\keys"
  Copy-Item "$deploy\auth\Dockerfile" "$out\auth"
}

if ($doWeb) {
  New-Item -ItemType Directory -Force "$out\web\auth" | Out-Null
  Invoke-Step "Build frontend shell (Angular + Native Federation, cấu hình vps)" {
    Push-Location "$root\frontend"
    try { npx ng build --configuration vps } finally { Pop-Location }
  }
  Copy-Item -Recurse "$root\frontend\dist\frontend\browser\*" "$out\web"
  Invoke-Step "Build microfrontend auth (cấu hình vps)" {
    Push-Location "$root\frontend-auth"
    try {
      if (-not (Test-Path node_modules)) { npm ci --no-audit --no-fund }
      npx ng build --configuration vps
    } finally { Pop-Location }
  }
  Copy-Item -Recurse "$root\frontend-auth\dist\frontend-auth\browser\*" "$out\web\auth"
}

Copy-Item "$deploy\docker-compose.yml", "$deploy\nginx.conf", "$deploy\server-setup.sh" $out

$tgz = Join-Path $deploy "stockai.tgz"
Invoke-Step "Đóng gói" { tar -czf $tgz -C $out . }
Write-Host ("   gói: {0:N1} MB" -f ((Get-Item $tgz).Length / 1MB))

if ($BuildOnly) { Write-Host "Đã đóng gói: $tgz"; return }

# Có SSH key thì không hỏi mật khẩu; chưa có thì hỏi 2 lần (gửi file + cài đặt)
$ErrorActionPreference = "Continue"   # PowerShell 5.1: chuyển stderr của lệnh ngoài vào $null khi "Stop" sẽ bị coi là lỗi
ssh -p $Port -o BatchMode=yes -o ConnectTimeout=8 $target "true" 2>$null
$hasKey = $LASTEXITCODE -eq 0
$ErrorActionPreference = "Stop"
if (-not $hasKey) {
  Write-Host "   (Chưa cài SSH key nên sẽ hỏi mật khẩu 2 lần. Chạy 1 lần: .\deploy.ps1 -SetupKey để khỏi hỏi.)" -ForegroundColor Yellow
}

Invoke-Step "Gửi lên $target" {
  scp -P $Port -q $tgz "${target}:/tmp/stockai.tgz"
}

# Chỉ xoá phần được gửi lên (deploy -Only web thì giữ nguyên api và ngược lại).
# web: xoá nội dung chứ không xoá thư mục, vì Nginx đang gắn (mount) thẳng thư mục này.
$clean = "true"
if ($doApi) { $clean += " && rm -rf api" }
if ($doAuth) { $clean += " && rm -rf auth" }
if ($doWeb) { $clean += " && mkdir -p web && find web -mindepth 1 -delete" }
$remote = "mkdir -p $RemoteDir && cd $RemoteDir && $clean && tar -xzf /tmp/stockai.tgz -C $RemoteDir && rm -f /tmp/stockai.tgz && bash server-setup.sh"

Invoke-Step "Cài đặt và chạy trên VPS" {
  ssh -t -p $Port $target $remote
}

Write-Host ""
Write-Host ("Xong sau {0:mm\:ss}. Mở: http://$Server/  (nhấn Ctrl+F5 để tải giao diện mới)" -f $sw.Elapsed) -ForegroundColor Green
