#!/usr/bin/env bash
# Chạy trên VPS (deploy.ps1 tự gọi). Cài Docker nếu thiếu, tạo .env lần đầu, rồi khởi động lại StockAI.
set -euo pipefail
cd "$(dirname "$0")"

SUDO=""
if [ "$(id -u)" -ne 0 ]; then SUDO="sudo"; fi

if ! command -v docker >/dev/null 2>&1; then
  echo ">> Cài Docker..."
  curl -fsSL https://get.docker.com | $SUDO sh
fi
if ! $SUDO docker compose version >/dev/null 2>&1; then
  echo "!! Thiếu plugin docker compose. Cài: sudo apt-get install -y docker-compose-plugin" >&2
  exit 1
fi

if [ ! -f .env ]; then
  echo ">> Tạo .env lần đầu (mật khẩu DB + khóa JWT ngẫu nhiên)"
  umask 077
  cat > .env <<EOF
DB_PASSWORD=$(openssl rand -hex 24)
JWT_KEY=$(openssl rand -hex 48)
# Điền API key rồi chạy lại: docker compose up -d
GEMINI_KEY=
CHATGPT_KEY=
HTTP_PORT=80
EOF
fi

# Mở cổng web nếu ufw đang bật
if command -v ufw >/dev/null 2>&1 && $SUDO ufw status | grep -q "Status: active"; then
  PORT=$(grep -E '^HTTP_PORT=' .env | cut -d= -f2); PORT=${PORT:-80}
  $SUDO ufw allow "${PORT}/tcp" >/dev/null || true
fi

echo ">> Khởi động container..."
$SUDO docker compose up -d --build --remove-orphans
# Nginx chỉ đọc nginx.conf và phân giải IP của api/auth lúc khởi động: phải khởi động lại sau mỗi lần deploy
$SUDO docker compose restart web
$SUDO docker image prune -f >/dev/null || true

echo ">> Chờ API sẵn sàng..."
PORT=$(grep -E '^HTTP_PORT=' .env | cut -d= -f2); PORT=${PORT:-80}
for i in $(seq 1 40); do
  if curl -fsS "http://localhost:${PORT}/api/health" >/dev/null 2>&1 && curl -fsS "http://localhost:${PORT}/api/auth/health" >/dev/null 2>&1; then
    echo ">> OK: http://localhost:${PORT}/api/health + /api/auth/health"
    $SUDO docker compose ps
    exit 0
  fi
  sleep 3
done
echo "!! API/auth chưa lên sau 2 phút. Log:" >&2
$SUDO docker compose logs --tail 60 api auth >&2
exit 1
