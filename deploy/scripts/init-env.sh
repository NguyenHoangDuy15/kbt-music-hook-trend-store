#!/usr/bin/env bash
# Tạo deploy/.env với mật khẩu + khóa API ngẫu nhiên. Chạy 1 lần trên server (trong Ubuntu WSL).
# Đã có deploy/.env → không ghi đè (tránh làm mất mật khẩu DB đang dùng).
set -euo pipefail
cd "$(dirname "$0")/.."
if [[ -f .env ]]; then
  echo "deploy/.env đã có → giữ nguyên. Muốn tạo lại thì tự xóa trước (mật khẩu DB cũ sẽ không còn khớp!)."
  exit 1
fi
rnd() { openssl rand -hex "${1:-24}"; }
umask 077                                   # file mới tạo chỉ user hiện tại đọc được
sed -e "s/^POSTGRES_SUPERUSER_PASSWORD=$/POSTGRES_SUPERUSER_PASSWORD=$(rnd)/" \
    -e "s/^TRENDHUB_OWNER_PASSWORD=$/TRENDHUB_OWNER_PASSWORD=$(rnd)/" \
    -e "s/^TRENDHUB_APP_PASSWORD=$/TRENDHUB_APP_PASSWORD=$(rnd)/" \
    -e "s/^TRENDHUB_RO_PASSWORD=$/TRENDHUB_RO_PASSWORD=$(rnd)/" \
    -e "s/^S3_SECRET_KEY=$/S3_SECRET_KEY=$(rnd)/" \
    -e "s/^API_KEY_ADMIN=$/API_KEY_ADMIN=th_admin_$(rnd 20)/" \
    -e "s/^API_KEY_1=$/API_KEY_1=th_read_$(rnd 20)/" \
    .env.example > .env
chmod 600 .env
echo "✔ Đã tạo deploy/.env (quyền 600)."
echo "  Việc còn lại: nano deploy/.env → dán APIFY_TOKEN và ANTHROPIC_API_KEY."
echo "  Xem khóa admin để đăng nhập web:  grep ^API_KEY_ADMIN= deploy/.env"
