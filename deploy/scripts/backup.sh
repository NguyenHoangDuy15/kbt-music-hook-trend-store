#!/bin/sh
# Backup Postgres bằng pg_dump (định dạng custom -Fc: nén sẵn, khôi phục chọn lọc được bằng pg_restore).
#   sh backup.sh once   → backup ngay 1 lần
#   sh backup.sh loop   → chạy mãi: mỗi ngày lúc $BACKUP_AT (giờ $TZ), xóa bản cũ hơn $BACKUP_KEEP_DAYS ngày
set -eu
DB="${POSTGRES_DB:-trendhub}"
KEEP="${BACKUP_KEEP_DAYS:-14}"
AT="${BACKUP_AT:-02:00}"

once() {
  f="/backups/trendhub-$(date +%Y%m%d-%H%M%S).dump"
  # Ghi ra .partial rồi mới đổi tên → không bao giờ có file backup "dở dang" trông như bản tốt
  if pg_dump -h postgres -U postgres -Fc -f "$f.partial" "$DB"; then
    mv "$f.partial" "$f"
    echo "$(date '+%F %T') backup OK: $f ($(du -h "$f" | cut -f1))"
  else
    rm -f "$f.partial"
    echo "$(date '+%F %T') backup LỖI" >&2
    return 1
  fi
  find /backups -name 'trendhub-*.dump' -mtime +"$KEEP" -print -delete
}

case "${1:-once}" in
  once) once ;;
  loop)
    echo "Backup mỗi ngày lúc $AT ($TZ), giữ $KEEP ngày, thư mục /backups"
    while true; do
      now=$(date +%s)
      next=$(date -d "today $AT" +%s)
      [ "$next" -le "$now" ] && next=$(date -d "tomorrow $AT" +%s)
      sleep $((next - now))
      once || true           # lỗi 1 đêm không làm dừng vòng lặp
    done ;;
  *) echo "dùng: backup.sh once|loop" >&2; exit 2 ;;
esac
