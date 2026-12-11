#!/usr/bin/env bash
# Lưu Apify token vào user-secrets "trendhub-local" bằng cách đọc clipboard (macOS pbpaste).
# Token không bao giờ được gõ, in ra màn hình hay lưu vào lịch sử shell.
#
# Chạy:   ./scripts/set-apify-token.sh
# Script sẽ chờ bạn copy token trên Apify rồi mới đọc clipboard.
set -euo pipefail

ID=trendhub-local
if ! command -v dotnet >/dev/null 2>&1; then
  export DOTNET_ROOT="$HOME/.dotnet"; export PATH="$DOTNET_ROOT:$PATH"
fi

for attempt in 1 2 3; do
  echo
  echo "Mở Apify → Settings → API & Integrations, bấm nút copy cạnh token."
  read -r -p "Copy xong thì quay lại đây nhấn Enter... " _

  token="$(pbpaste | tr -d '[:space:]')"
  if [[ "$token" == apify_api_* ]]; then
    dotnet user-secrets set "Apify:Token" "$token" --id "$ID" >/dev/null
    unset token
    pbcopy < /dev/null
    echo "  ✔ Đã lưu Apify:Token vào user-secrets ($ID) và xoá clipboard."
    exit 0
  fi

  echo "  ✘ Clipboard (${#token} ký tự) không bắt đầu bằng apify_api_ (lần $attempt/3)."
  unset token
done

echo "Không đọc được token. Kiểm tra lại bạn đã bấm copy đúng ô token chưa."
exit 1
