#!/usr/bin/env bash
# Chạy trên LAPTOP (macOS), ở thư mục gốc repo: gói toàn bộ dữ liệu để mang sang server.
#   ./deploy/scripts/export-from-laptop.sh
# Kết quả: transfer/trendhub-YYYYmmdd-HHMM.tar gồm
#   trendhub.dump  — pg_dump cả DB (dữ liệu + lịch/lịch sử job Hangfire + bảng migration)
#   media/         — mọi file trong bucket S3 (ảnh bìa, khung hình, MP4)
#   counts.txt     — số dòng các bảng chính, để so sau khi nạp vào server
set -euo pipefail
cd "$(dirname "$0")/../.."

if pgrep -f "TrendHub.Worker" >/dev/null; then
  echo "✘ Worker đang chạy trên laptop. Dừng Worker trước (Ctrl+C ở terminal của nó) để dữ liệu không đổi trong lúc chép."
  exit 1
fi
get() { grep -E "^$1=" .env | head -1 | cut -d= -f2- | sed 's/[[:space:]]*#.*$//'; }
S3_ACCESS_KEY=$(get S3_ACCESS_KEY); S3_SECRET_KEY=$(get S3_SECRET_KEY)
S3_BUCKET=$(get S3_BUCKET); S3_BUCKET=${S3_BUCKET:-trendhub-media}
DB=$(get POSTGRES_DB); DB=${DB:-trendhub}

name="trendhub-$(date +%Y%m%d-%H%M)"
out="transfer/$name"
mkdir -p "$out/media"

echo "1/4 pg_dump → $out/trendhub.dump"
docker compose exec -T postgres pg_dump -U postgres -Fc "$DB" > "$out/trendhub.dump"

echo "2/4 Đếm số dòng các bảng chính → counts.txt"
docker compose exec -T postgres psql -U postgres -d "$DB" -Atc "
  select 'core.video', count(*) from core.video union all
  select 'core.sound', count(*) from core.sound union all
  select 'core.video_snapshot', count(*) from core.video_snapshot union all
  select 'core.media_asset', count(*) from core.media_asset union all
  select 'analytics.video_analysis', count(*) from analytics.video_analysis union all
  select 'raw.ingest_run', count(*) from raw.ingest_run order by 1" > "$out/counts.txt"
cat "$out/counts.txt"

echo "3/4 Tải file từ bucket $S3_BUCKET → $out/media"
docker run --rm --network trendhub_default \
  -e AWS_ACCESS_KEY_ID="$S3_ACCESS_KEY" -e AWS_SECRET_ACCESS_KEY="$S3_SECRET_KEY" -e AWS_DEFAULT_REGION=us-east-1 \
  -v "$PWD/$out/media:/media" amazon/aws-cli:2.43.7 \
  --endpoint-url http://s3:9000 s3 sync "s3://$S3_BUCKET" /media --only-show-errors
echo "media,$(find "$out/media" -type f | wc -l | tr -d ' ')" >> "$out/counts.txt"

echo "4/4 Đóng gói → transfer/$name.tar"
tar -C transfer -cf "transfer/$name.tar" "$name"
rm -rf "$out"
ls -lh "transfer/$name.tar"
echo "✔ Xong. Chép file .tar này sang máy Windows (USB / thư mục chia sẻ), vd C:\\trendhub-transfer\\"
