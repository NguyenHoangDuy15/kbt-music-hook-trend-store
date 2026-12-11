#!/usr/bin/env bash
# Đọc mật khẩu trong ../.env và ghi connection string vào user-secrets "trendhub-local"
# (lưu ở ~/.microsoft/usersecrets/trendhub-local/secrets.json — NGOÀI repo, không bao giờ bị commit).
# Api, Worker và `dotnet ef` đều đọc chung kho này (UserSecretsId trong backend/Directory.Build.props).
#
# Chạy lại mỗi khi đổi mật khẩu trong .env:   ./scripts/dev-secrets.sh
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
set -a; . "$ROOT/.env"; set +a

ID=trendhub-local
PORT="${POSTGRES_PORT:-5432}"
DB="${POSTGRES_DB:-trendhub}"
base="Host=localhost;Port=$PORT;Database=$DB;SSL Mode=Disable"

s() { dotnet user-secrets set "$1" "$2" --id "$ID" >/dev/null && echo "  ✔ $1"; }

echo "Ghi user-secrets ($ID):"
s "ConnectionStrings:Trends"   "$base;Username=trendhub_app;Password=$TRENDHUB_APP_PASSWORD"
# Migrator: Pooling=false vì chỉ dùng cho migration/Hangfire lock, kết nối trực tiếp
s "ConnectionStrings:Migrator" "$base;Username=trendhub_owner;Password=$TRENDHUB_OWNER_PASSWORD;Pooling=false"
s "S3:ServiceUrl" "http://localhost:${S3_API_PORT:-9000}"
s "S3:AccessKey"  "$S3_ACCESS_KEY"
s "S3:SecretKey"  "$S3_SECRET_KEY"
s "S3:Bucket"     "${S3_BUCKET:-trendhub-media}"
echo "Xem lại: dotnet user-secrets list --id $ID"
