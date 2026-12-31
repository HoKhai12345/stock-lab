#!/usr/bin/env bash
# Tách stock-lab thành 5 thư mục repo độc lập (4 project + hạ tầng). Chỉ lấy file ĐÃ COMMIT.
# Không mang theo lịch sử git, vì lịch sử cũ có mật khẩu DB. Không đẩy gì lên GitHub.
#   bash scripts/split-repos.sh [thư-mục-đích]      (mặc định: ../stock-split)
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"
out="${1:-../stock-split}"
[ -e "$out" ] && { echo "Đã có $out, xoá hoặc chọn thư mục khác." >&2; exit 1; }
[ -z "$(git status --porcelain -- frontend frontend-auth backend infra)" ] || { echo "Còn thay đổi chưa commit." >&2; exit 1; }

for pair in "frontend:stock-fe-shell" "frontend-auth:stock-fe-auth" "backend/StockAI.Api:stock-be-api" "backend/StockAI.Auth:stock-be-auth" "infra:stock-infra"; do
  src="${pair%%:*}"; name="${pair##*:}"; dst="$out/$name"
  mkdir -p "$dst"
  git archive "HEAD:$src" | tar -x -C "$dst"
  rm -f "$dst/.github/workflows/deploy-pages.yml"
  case "$name" in stock-be-*) printf 'bin/\nobj/\nkeys/\n*.user\n' >> "$dst/.gitignore" ;; esac
  git -C "$dst" init -q -b main
  git -C "$dst" add -A
  git -C "$dst" commit -q -m "Tách từ stock-lab"
  echo "OK  $dst"
done
