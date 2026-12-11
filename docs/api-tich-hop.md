# TrendHub API: hướng dẫn tích hợp

TrendHub là kho dữ liệu video TikTok US đang hot (hook 3 giây đầu), 150 bài nhạc hot mỗi tuần và từ điển style làm video. Tài liệu này dành cho hệ thống cần **lấy dữ liệu** đó.

## 1. Kết nối
| | |
|---|---|
| Địa chỉ gốc | `http://<IP-máy-chủ>:8080`, hoặc `https://<tên-miền>` nếu đi qua Cloudflare Tunnel |
| Xác thực | Header `X-Api-Key: <khóa>` ở **mọi** request `/api/*`. Khóa do quản trị TrendHub cấp, mỗi hệ thống một khóa |
| Quyền | Khóa **read**: chỉ `GET` |
| Giới hạn | **120 request/phút** cho mỗi khóa. Vượt thì nhận `429`: đợi đến đầu phút sau rồi gọi lại |
| Định dạng | JSON, tên trường kiểu camelCase. Thời gian theo ISO-8601, có múi giờ (UTC) |
| Tài liệu sống | `/scalar` (thử API trên trình duyệt), `/openapi/v1.json` (sinh client tự động bằng NSwag, openapi-generator…) |

Mã lỗi:
| Mã | Nghĩa |
|---|---|
| `401` | Thiếu khóa, hoặc khóa sai hay đã bị thu hồi |
| `403` | Khóa read gọi thao tác ghi |
| `404` | Sai đường dẫn |
| `429` | Gọi quá nhanh |
| `5xx` | Lỗi phía TrendHub: thử lại sau, có giãn cách (backoff) |

```bash
curl -H "X-Api-Key: $TRENDHUB_KEY" "http://<IP>:8080/api/export/videos?limit=2"
```

## 2. Đồng bộ tăng dần (khuyến nghị)
Có 3 nguồn. Mỗi nguồn giữ một con trỏ riêng:

| Endpoint | Một dòng là | Sắp theo | Có lại khi |
|---|---|---|---|
| `GET /api/export/videos` | 1 video | `lastSeenAt`, rồi `videoId` | Video mới, hoặc video được thấy lại (số liệu view/like mới) |
| `GET /api/export/analyses` | 1 lần AI phân tích hook của 1 video | `id` tăng dần | Có phân tích mới. Một video có thể có nhiều dòng: lấy dòng `id` lớn nhất |
| `GET /api/export/sounds` | 1 bài nhạc | `lastSeen`, rồi `musicId` | Bài mới, hoặc bài vừa xuất hiện lại trên chart hay trong video |

Tham số: `limit` (1–1000, mặc định 500). Với `videos` và `sounds` còn có `since` + `afterId`. Với `analyses` chỉ có `afterId` (là id dạng số).

Kết quả trả về:
```json
{ "items": [ ... ], "hasMore": true, "next": { "since": "2026-12-11T05:37:58.084355+00:00", "afterId": "7714802688826952999" } }
```

**Thuật toán:**
1. Đọc con trỏ đã lưu. Lần đầu chưa có thì gọi không kèm `since`/`afterId`.
2. Gọi endpoint, ghi `items` vào hệ thống của bạn theo kiểu **upsert**, khóa là `videoId` / `musicId` / `id`.
3. Nếu `next` khác `null` thì lưu `next` làm con trỏ mới. `next = null` nghĩa là trang rỗng: giữ con trỏ cũ.
4. `hasMore = true` thì gọi tiếp với con trỏ mới. `false` thì dừng, lần đồng bộ sau bắt đầu từ con trỏ đã lưu.

Lưu ý:
- Gửi `since` **nguyên văn** như chuỗi nhận được, và phải URL-encode, vì dấu `+` trong `+00:00` sẽ thành khoảng trắng nếu không encode.
- Upsert theo khóa, vì một video được thấy lại sẽ xuất hiện lần nữa với số liệu mới.

```python
import json, pathlib, urllib.parse, urllib.request

BASE, KEY = "http://<IP>:8080", "<khóa read>"
state = pathlib.Path("trendhub_cursor.json")
cursor = json.loads(state.read_text()) if state.exists() else None

while True:
    q = {"limit": 500, **({"since": cursor["since"], "afterId": cursor["afterId"]} if cursor else {})}
    req = urllib.request.Request(f"{BASE}/api/export/videos?{urllib.parse.urlencode(q)}", headers={"X-Api-Key": KEY})
    with urllib.request.urlopen(req) as r:
        page = json.load(r)
    for v in page["items"]:
        upsert_video(v)                      # hàm của hệ thống bạn
    if page["next"]:
        cursor = page["next"]
        state.write_text(json.dumps(cursor))  # lưu SAU khi đã ghi xong trang
    if not page["hasMore"]:
        break
```

**Tần suất gợi ý:** mỗi ngày một lần là đủ. Dữ liệu mới chủ yếu đến sau chuỗi xử lý thứ 2 lúc 07:00 giờ New York, tức khoảng 19:00–21:00 thứ 2 giờ Việt Nam. Ngoài ra có thêm dữ liệu khi quản trị bấm lấy thêm bằng tay.

## 3. Các trường chính
**Video** (`/api/export/videos`):

| Trường | Ý nghĩa |
|---|---|
| `videoId`, `url` | ID và link TikTok |
| `caption`, `hashtags[]`, `createdAt`, `durationS`, `language` | Nội dung bài đăng |
| `authorId`, `authorHandle` | Tác giả (`@handle`) |
| `musicId`, `musicTitle` | Nhạc dùng trong video (nối với `/api/export/sounds`) |
| `plays`, `likes`, `comments`, `shares`, `saves`, `statsAt` | Số liệu ở lần thấy gần nhất |
| `isAd` | Quảng cáo trả tiền |
| `isBranded` | Hợp tác thương hiệu |
| `isPhoto` | Bài dạng ảnh, không phải video |
| `usConfidence` | Độ chắc là nội dung US: `Low` / `Medium` / `High` |
| `firstSeenAt`, `lastSeenAt` | Lần đầu và lần gần nhất TrendHub thấy video |

**Phân tích hook** (`/api/export/analyses`):

| Trường | Ý nghĩa |
|---|---|
| `videoId`, `depth` | Mức phân tích: `Full` (xem khung hình + nghe lời thoại) hoặc `Metadata` |
| `model`, `promptVersion` | Model AI và phiên bản bộ nhãn đã dùng |
| `hookTypePrimary`, `hookTypesSecondary[]` | Kiểu hook, ví dụ `pov`, `question`, `pattern_interrupt` |
| `hookText` | Câu hook |
| `hookTemplate` | Câu mẫu có chỗ trống `[..]` |
| `hookModality` | Hook nằm ở lời nói, chữ trên màn hình hay hình ảnh |
| `format`, `shotScale`, `pov`, `musicRole`, `emotion` | Phong cách quay và dựng |
| `ctaType`, `productCategory` | Lời kêu gọi hành động, ngành hàng |
| `onScreenText` | Chữ trên màn hình |
| `transcript03s` | Lời nói 3 giây đầu |
| `cutsPerSec` | Nhịp cắt cảnh |
| `confidence`, `analyzedAt` | Độ tự tin của AI, thời điểm phân tích |

**Nhạc** (`/api/export/sounds`):

| Trường | Ý nghĩa |
|---|---|
| `musicId`, `title`, `authorName`, `durationS` | Thông tin bài |
| `isOriginal` | Sound gốc của creator |
| `isCommerceMusic`, `hasCommerceRight` | Thuộc thư viện nhạc thương mại / được dùng cho nội dung quảng cáo |
| `spotifyId`, `appleId` | ID bài trên Spotify / Apple Music |
| `firstSeen`, `lastSeen` | Lần đầu và lần gần nhất TrendHub thấy bài |

## 4. Endpoint tra cứu khác (không cần đồng bộ)
| Endpoint | Dữ liệu |
|---|---|
| `GET /api/sounds/hot?week=YYYY-MM-DD` | 150 bài hot của tuần (thứ 2 đầu tuần). Bỏ `week` thì lấy tuần mới nhất |
| `GET /api/sounds/hot/export.csv` | Như trên, dạng CSV |
| `GET /api/videos?week=&hashtag=&hookType=&format=&sort=score&page=&pageSize=` | Video đã chấm điểm trong tuần, có lọc |
| `GET /api/dictionary`, `/api/dictionary/export?format=json\|md` | Từ điển style: kiểu hook, câu mẫu, video ví dụ, nhạc gợi ý |
| `GET /api/hashtags/top?week=` | Hashtag nổi trong tuần |

## 5. Lưu ý sử dụng
- Dữ liệu được thu thập tự động từ TikTok. Chỉ dùng **nội bộ** để nghiên cứu xu hướng, không công khai lại nội dung của người khác.
- Link `url` mở video trên TikTok. TrendHub **không** cung cấp file video.
- Cần thêm trường, thêm định dạng (CSV/JSONL), hoặc muốn được gọi webhook khi có dữ liệu mới: liên hệ quản trị TrendHub.
