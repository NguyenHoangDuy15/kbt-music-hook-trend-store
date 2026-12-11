# Bước 5: Điểm video, 150 nhạc hot, seed snowball và API

> Giải thích từng file code: [05b-giai-thich-code.md](05b-giai-thich-code.md).

## Mục tiêu
- **Chấm điểm** mọi video của tuần: video nào đang lên nhanh và được tương tác nhiều.
- **150 nhạc hot mỗi tuần**: gộp bảng xếp hạng TikTok với số video US đang dùng bài. Xuất được ra CSV.
- **Seed snowball:** hashtag của video điểm cao tuần này thành seed tìm video tuần sau. Không tốn tiền.
- **API** cho frontend (Bước 6): tổng quan, video, nhạc, hashtag, lịch sử chạy, và 2 nút bấm "Lấy thêm nhạc hot mới" và "Lấy thêm video".
- **Cấu hình mới theo số liệu Bước 4:** tắt feed For You (`FeedItems = 0`) và dùng 30 hashtag thay vì 20 (`KeywordSeeds = 30`).

## Luồng dữ liệu
```
WeeklyPipelineJob (thứ 2, 7:00 New York)
  hashtag trend → nhạc → video ──(xong hoặc lỗi)──▶ ScoreJob ──┬─▶ WeeklyHotSoundJob → analytics.weekly_hot_sound (150)
                                                               │
                                                               └─▶ SeedRefreshJob   → core.seed (Snowball, dùng tuần sau)
  ScoreJob: core.video_snapshot + core.video → analytics.video_score_weekly
```
Ba job mới **chỉ đọc/ghi Postgres**: không gọi Apify, không tốn tiền, chạy lại bao nhiêu lần cũng được. Mỗi lần chạy, job xoá kết quả của tuần đó rồi tính lại.

## "Tuần" là gì
Tuần chạy từ thứ Hai đến Chủ nhật **theo giờ New York**. Mã tuần là ngày thứ Hai, ví dụ `2026-12-07`.
- Lý do: thị trường là US, và job chạy 7:00 sáng thứ Hai giờ New York.
- Code xử lý cả trường hợp đổi giờ mùa hè/mùa đông ([TrendWeek.cs](../../backend/src/TrendHub.Application/Analytics/TrendWeek.cs)).

## Công thức điểm video
| Thành phần | Công thức | Ý nghĩa |
|---|---|---|
| `velocity` | Δview / Δgiờ, nếu có snapshot cũ hơn ≥ 12h. Không có thì view / tuổi video (giờ) | Video **đang** tăng nhanh cỡ nào |
| `engagement` | min(1, (like + 2·comment + 3·share + 3·save) / view) | Share và save nặng ký hơn like, vì là dấu hiệu nội dung đáng giữ |
| `score` | 0.6·z(ln(1+velocity)) + 0.4·z(engagement) | z = (giá trị − trung bình tuần) / độ lệch chuẩn tuần. 0 = trung bình, 2 = rất nổi bật |

- **Khác plan:** plan cộng `0.6·log(velocity) + 0.4·engagement` rồi mới chuẩn hoá. Nhưng `log(velocity)` nằm khoảng 5–12 còn `engagement` chỉ khoảng 0.05–0.3, nên engagement gần như mất tác dụng. Chuẩn hoá **từng phần** trước rồi mới cộng thì tỉ lệ 60/40 mới đúng nghĩa.
- **Có hạng** chỉ khi video không phải quảng cáo, không phải nội dung thương hiệu, và có hơn 0 view. Video còn lại vẫn có điểm nhưng không có hạng.
- Tuần đầu, mọi video chỉ có snapshot cách nhau vài phút, nên velocity = view / tuổi. Từ tuần sau sẽ có Δ thật.

## Công thức 150 nhạc hot
`sound_score = 3·[vào chart] + 2·(101 − hạng tốt nhất)/100 + ln(1 + số video) + [bài mới vào chart]`
- **Ứng viên:** bài trong Top 50/Viral 50 của tuần, cộng bài được video "sạch" của tuần dùng.
- **Bằng điểm:** bài có tổng view lớn hơn đứng trước.
- Cột `sources` cho biết vì sao bài vào danh sách: `top50`, `viral50`, `manual_refresh`, `video_usage`.

## Seed snowball
1. Lấy top 10% video được xếp hạng của tuần (ít nhất 30 video).
2. Đếm hashtag trên các video đó. Hashtag có ở ≥ 3 video mới tính.
3. Bỏ hashtag chung chung (`fyp`, `viral`, `foryou`…), hashtag thương mại, và hashtag đã là seed của nguồn khác.
4. Lấy tối đa 10 hashtag thành seed `Snowball`. Seed snowball của tuần trước không còn được chọn thì bị tắt.

## Kết quả chạy thật (tuần 2026-12-07, dữ liệu Bước 4, không tốn tiền)
- **Điểm:** 433 video, **388 được xếp hạng** (45 video thương hiệu hoặc 0 view không có hạng).
- **Nhạc hot:** 381 ứng viên → **150 bài** (87 từ chart, 63 chỉ từ video). Top 3: *Burn This Shit Down* (Travis Scott; Top 50 hạng 5; 35 video), *All I Want For Christmas Is You*, *My Moon My Man*.
- **Snowball:** `grinch`, `edit`, `christmas`, `gta6`.
- **Bài nhạc có tên:** migration lấy lại tên bài từ JSON gốc (`raw.vendor_payload`), nên **346/346** bài mà video dùng giờ đều có tên. Trước đó chỉ 8/346.

## API mới
Mở `http://localhost:5080/scalar` để thử. File `backend/openapi.json` được sinh lại mỗi lần build.

| Endpoint | Dùng để |
|---|---|
| `GET /api/stats/overview` | Số video/nhạc/seed, tuần mới nhất, **chi phí Apify tháng này / $5**, tỉ lệ ảnh/quảng cáo/thương hiệu |
| `GET /api/runs` | Lịch sử các lần chạy Apify |
| `GET /api/videos?week=&hashtag=&musicId=&minScore=&sort=score\|plays\|velocity\|engagement\|recent` | Video đã chấm điểm. Mặc định ẩn quảng cáo và nội dung thương hiệu |
| `GET /api/videos/{id}` | Số liệu theo thời gian, tìm thấy nhờ seed/kênh nào, điểm từng tuần |
| `GET /api/sounds/hot?week=` · `/api/sounds/hot/export.csv` | 150 nhạc hot (JSON hoặc CSV mở được bằng Excel) |
| `GET /api/sounds?q=` · `/api/sounds/{id}` | Tìm bài; lịch sử hạng chart, video dùng bài |
| `GET /api/hashtags/top?week=` | Hashtag nổi bật: số video, số video trong top 10%, đã là seed chưa |
| `POST /api/sounds/refresh` | **Nút "Lấy thêm nhạc hot mới"** → `202 {jobId}`, hoặc `409 {reason, nextAllowedAt}` khi đang trong 6h chờ hoặc hết $0.50/tháng |
| `POST /api/collect` `{"kind":"hashtag","value":"grinch"}` | **Nút "Lấy thêm video"** (khoảng 100 video, trần $0.25/tháng) |
| `GET /api/jobs/{id}` | Trạng thái và kết quả job vừa bấm |
| `POST /api/analytics/recompute?week=` | Tính lại điểm, nhạc hot và snowball từ dữ liệu đã có (miễn phí) |

Chưa làm, vì chưa có dữ liệu: `/api/videos/{id}/similar`, lọc theo hook/format, `/api/dictionary`, `/api/hooks/map`, `/api/stats/heatmap`. Các endpoint này cần phân tích hook ở Bước 7–8.

## Khái niệm cần biết
- **z-score:** đưa các đại lượng khác thang đo về cùng thang "cách trung bình bao nhiêu độ lệch chuẩn", rồi mới cộng.
- **Window function** (`avg(...) over ()`): Postgres tính trung bình của cả tuần rồi gắn vào từng dòng, trong một câu SQL.
- **Idempotent:** chạy lại cho cùng kết quả, không nhân đôi. Có được nhờ "xoá tuần, rồi chèn lại" trong một transaction.
- **`202 Accepted` / `409 Conflict`:** 202 = "đã nhận, đang làm nền, theo dõi ở `/api/jobs/{id}`". 409 = "không làm được lúc này" kèm lý do.
- **Vì sao không dùng materialized view như plan:** `REFRESH MATERIALIZED VIEW` chỉ chủ sở hữu view chạy được, trong khi app chạy bằng role `trendhub_app`. Dùng bảng thường thì app ghi được, và giữ được lịch sử từng tuần.

## Tự kiểm tra
```bash
curl -X POST http://localhost:5080/api/analytics/recompute         # miễn phí
curl http://localhost:5080/api/sounds/hot/export.csv -o hot.csv    # mở bằng Excel
curl -X POST http://localhost:5080/api/sounds/refresh              # lần 1: 202 (tốn ~$0.01–0.10)
curl -X POST http://localhost:5080/api/sounds/refresh              # lần 2: 409 (đang chờ)
```
```sql
select week, count(*), count(rank) from analytics.video_score_weekly group by 1;
select rank, music_id, sound_score, sources from analytics.weekly_hot_sound where week = '2026-12-07' order by rank limit 20;
select value, rank, is_active from core.seed where source = 'Snowball';
```

**Kết quả bấm nút thật (11/12/2026):**
- Lần 1 trả `202 {jobId: 26, hotSoundsJobId: 27, estimateUsd: 0.10}`.
- Lần 2 (bấm ngay sau) trả `409 "Đang có một lần lấy nhạc chưa xong"`.
- Job 26 lấy 87 dòng chart, tốn **$0.078**. Job 27 tính lại 150 bài.
- Bấm lần 3 sau khi job xong trả `409 "Đang trong thời gian chờ, bấm lại sau 12:12 UTC"`, kèm `nextAllowedAt`.
- Chi phí tháng: $0.886 / trần $4.60.

## Lỗi hay gặp
| Triệu chứng | Nguyên nhân | Cách sửa |
|---|---|---|
| CSV có số kiểu `8,5035` làm lệch cột | Máy đặt locale tiếng Việt (dấu phẩy thập phân) | Định dạng số bằng `CultureInfo.InvariantCulture` (đã sửa) |
| Build báo "Thiếu ConnectionStrings:Trends" ở bước sinh `openapi.json` | Công cụ sinh tài liệu khởi động Api mà không có user-secrets | `Program.cs` đặt chuỗi kết nối giả **chỉ** cho công cụ đó (`GetDocument.Insider`) |
| Nhạc của tài khoản bán hàng lọt top 150 | Đếm cả video thương hiệu | Chỉ đếm video `eligible` (đã sửa) |
| API trả `[]` / `week: null` | Chưa chạy ScoreJob lần nào | `POST /api/analytics/recompute` |
| Kết quả job có `"$type"` | Hangfire lưu tên class .NET để tự đọc lại | `/api/jobs/{id}` bỏ trường này (đã sửa) |

## Bài tập
1. Đổi trọng số thành 0.5/0.5 trong `VideoScoreService.cs`, gọi `recompute`, rồi so top 10 video trước và sau.
2. Thêm `"edit"` vào `Snowball.GenericTags`, viết test trong `ScoringTests.cs`, rồi chạy `dotnet test`.
3. Viết câu SQL tìm các bài **không** vào chart nhưng có ≥ 3 video trong top 10% của tuần. Đây là ứng viên "sắp hot".
