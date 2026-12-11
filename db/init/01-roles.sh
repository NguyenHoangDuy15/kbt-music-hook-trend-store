#!/bin/sh
# Postgres image tự chạy mọi file *.sh / *.sql trong /docker-entrypoint-initdb.d
# ĐÚNG MỘT LẦN, khi volume dữ liệu còn trống (lần khởi tạo đầu tiên).
# Script này chỉ chuyển mật khẩu từ biến môi trường vào db/sql/roles.sql.
set -eu

psql -v ON_ERROR_STOP=1 \
     --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" \
     -v owner_pw="$TRENDHUB_OWNER_PASSWORD" \
     -v app_pw="$TRENDHUB_APP_PASSWORD" \
     -v ro_pw="$TRENDHUB_RO_PASSWORD" \
     -v db="$POSTGRES_DB" \
     -f /sql/roles.sql

echo "TrendHub: đã tạo role trendhub_owner / trendhub_app / trendhub_ro và extension vector, pg_trgm"
