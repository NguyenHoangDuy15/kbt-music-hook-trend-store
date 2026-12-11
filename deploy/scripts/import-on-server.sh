#!/usr/bin/env bash
# Chạy trên SERVER (Ubuntu WSL), ở thư mục gốc repo: nạp gói dữ liệu từ laptop vào DB + S3 của server.
#   ./deploy/scripts/import-on-server.sh /mnt/c/trendhub-transfer/trendhub-20261211-1730.tar
# Chỉ nạp vào DB TRỐNG (lần đầu dựng server) → không bao giờ đè dữ liệu đang chạy.
set -euo pipefail
cd "$(dirname "$0")/../.."
tarfile="${1:?Cần đường dẫn file .tar, vd /mnt/c/trendhub-transfer/trendhub-....tar}"
dc() { docker compose -f deploy/compose.yml "$@"; }
get() { grep -E "^$1=" deploy/.env | head -1 | cut -d= -f2-; }
DB=$(get POSTGRES_DB); DB=${DB:-trendhub}
BUCKET=$(get S3_BUCKET); BUCKET=${BUCKET:-trendhub-media}
TRANSFER=$(get TRANSFER_DIR); TRANSFER=${TRANSFER:-./transfer}
case "$TRANSFER" in /*) ;; *) TRANSFER="deploy/${TRANSFER#./}" ;; esac   # đường dẫn tương đối tính từ deploy/

echo "1/5 Giải nén vào $TRANSFER"
mkdir -p "$TRANSFER"
name=$(tar -tf "$tarfile" | head -1 | cut -d/ -f1)
tar -C "$TRANSFER" -xf "$tarfile"

echo "2/5 Bật Postgres + S3 (Api/Worker phải TẮT trong lúc nạp)"
dc stop api worker 2>/dev/null || true
dc up -d postgres s3 s3-init
until dc exec -T postgres pg_isready -U postgres -d "$DB" >/dev/null 2>&1; do sleep 2; done

exists=$(dc exec -T postgres psql -U postgres -d "$DB" -Atc "select count(*) from pg_tables where schemaname in ('core','raw','analytics','hangfire')")
if [[ "$exists" != "0" ]]; then
  echo "✘ DB server đã có $exists bảng → dừng để không đè dữ liệu."
  echo "  Nếu chắc chắn muốn nạp lại từ đầu: docker compose -f deploy/compose.yml down -v (XÓA SẠCH DB + file) rồi chạy lại."
  exit 1
fi

echo "3/5 pg_restore (giữ chủ sở hữu trendhub_owner + quyền của app/ro như trên laptop)"
# Lỗi "already exists" của schema public / extension là bình thường (init script đã tạo sẵn) → lọc khỏi màn hình
dc exec -T postgres pg_restore -U postgres -d "$DB" "/transfer/$name/trendhub.dump" 2>&1 \
  | grep -vE 'already exists|errors ignored on restore|^pg_restore: (from|while|error: could not execute query: ERROR:  (schema|extension))|^Command was:|^$' || true

echo "4/5 Đẩy file media lên bucket $BUCKET"
dc run --rm --no-deps --entrypoint aws s3-init --endpoint-url http://s3:9000 \
  s3 sync "/transfer/$name/media" "s3://$BUCKET" --only-show-errors

echo "5/5 So số dòng với laptop"
dc exec -T postgres psql -U postgres -d "$DB" -Atc "
  select 'core.video', count(*) from core.video union all
  select 'core.sound', count(*) from core.sound union all
  select 'core.video_snapshot', count(*) from core.video_snapshot union all
  select 'core.media_asset', count(*) from core.media_asset union all
  select 'analytics.video_analysis', count(*) from analytics.video_analysis union all
  select 'raw.ingest_run', count(*) from raw.ingest_run order by 1" > /tmp/server-counts.txt
files=$(dc run --rm --no-deps --entrypoint aws s3-init --endpoint-url http://s3:9000 s3 ls "s3://$BUCKET" --recursive | wc -l | tr -d " ")
echo "media,$files" >> /tmp/server-counts.txt
echo "laptop | server"
paste -d'|' "$TRANSFER/$name/counts.txt" /tmp/server-counts.txt
if diff -q "$TRANSFER/$name/counts.txt" /tmp/server-counts.txt >/dev/null; then
  echo "✔ Khớp hoàn toàn. Bật toàn bộ: docker compose -f deploy/compose.yml up -d"
else
  echo "✘ Có chỗ lệch — xem bảng trên trước khi bật Api/Worker."
  exit 1
fi
