# Bước 5: Giải thích code (từng file làm gì, vì sao)

Đọc kèm [05-diem-so-nhac-hot-api.md](05-diem-so-nhac-hot-api.md). Thứ tự tầng giống Bước 4: Domain → Application → Infrastructure → Api.

---

## 1. Domain

### `Analytics/Entities.cs`
- **`VideoScoreWeekly`** (mới): điểm của một video trong một tuần. Khoá là (tuần, video). Lưu lại số liệu đã dùng để tính (`Plays`, `Velocity`, `Engagement`…), nên xem lại được vì sao video có điểm đó.
- **`WeeklyHotSound`**: thêm `VideoPlays` (để phân hạng khi bằng điểm) và `IsNew`.

### Migration `20261211055528_WeeklyScoresAndHotSounds`
- Tạo bảng `analytics.video_score_weekly` với index (tuần, hạng) cho câu hỏi "top video tuần này".
- Thêm 2 cột vào `weekly_hot_sound`.
- **Có thêm dữ liệu, không chỉ cấu trúc:** một câu `INSERT … SELECT` lấy tên bài, tác giả và thời lượng từ JSON gốc trong `raw.vendor_payload` để điền `core.sound`.
  - `on conflict do nothing` giữ nguyên dữ liệu chart đã có, vì chart có nhiều thông tin hơn.
  - Đây là lợi ích của nguyên tắc "lưu raw trước": sửa thiếu sót mà không phải gọi lại Apify.

---

## 2. Application: hàm thuần, test không cần DB

### `Analytics/TrendWeek.cs`
- `Of(thời điểm)` → ngày thứ Hai của tuần theo giờ New York.
- `Range(tuần)` → khoảng [từ, đến) theo UTC để lọc cột `timestamptz`. Hai đầu được tính offset riêng, vì một tuần có thể chứa ngày đổi giờ.

### `Analytics/Scoring.cs`
- **`SoundWeekStats`**: số liệu một bài trong tuần: hạng chart tốt nhất, chart nào, có từ nút bấm không, số video, tổng view.
- **`Scoring.SoundScore`**: công thức điểm nhạc. Comment trong code giải thích từng hạng tử.
- **`Scoring.RankHotSounds`**: xếp và cắt top 150. Bằng điểm thì xét tổng view, rồi đến `music_id`, để mọi lần chạy cho cùng kết quả.
- **`Scoring.Sources`**: các nhãn giải thích vì sao bài vào danh sách.
- **`Snowball.Select`** + **`Snowball.GenericTags`**: luật chọn seed snowball.

---

## 3. Infrastructure

### `Analytics/AnalyticsOptions.cs`
Mục cấu hình `"Analytics"` trong `appsettings.json`: `HotSoundCount = 150`, `SnowballTopPercent = 10`, `SnowballMinTopVideos = 30`, `SnowballMinVideos = 3`, `SnowballMaxSeeds = 10`.

### `Analytics/VideoScoreService.cs`
Một transaction gồm `DELETE` điểm của tuần, rồi **một câu SQL** chia thành các bước nhỏ (CTE):

| CTE | Làm gì |
|---|---|
| `snap` | Snapshot **mới nhất** trong tuần của mỗi video (`distinct on`) |
| `prev` | Snapshot cũ hơn ≥ 12h (có thể ở tuần trước), để tính Δview |
| `base` | Tuổi video (tối thiểu 1h) và tốc độ Δ nếu có |
| `m` | `velocity`, `engagement`, `eligible` |
| `z` | Trung bình và độ lệch chuẩn **của cả tuần**, gắn vào từng dòng (window function) |
| `scored` | `score` = 0.6·z(velocity) + 0.4·z(engagement) |
| `insert` | Ghi kết quả; `row_number()` chỉ đánh hạng cho video eligible |

- `ExecuteSqlAsync($"…{week}…")`: EF biến `{week}` thành **tham số SQL**, không nối chuỗi, nên không có nguy cơ SQL injection.
- Lý do làm trong SQL thay vì C#: không phải kéo hàng chục nghìn dòng về app, và Postgres tính thống kê nhanh hơn.

### `Analytics/HotSoundService.cs`
1. **SQL** gom số liệu: `FULL JOIN` giữa "bài trong chart tuần này" và "bài được video sạch dùng tuần này". Bài chỉ có ở một phía vẫn là ứng viên. Đọc bằng ADO.NET (`DbDataReader`) vì kết quả không phải entity.
2. **C#** chấm điểm bằng `Scoring.RankHotSounds`, là hàm thuần đã có test.
3. Xoá danh sách cũ của tuần, rồi ghi 150 dòng mới trong một transaction.

### `Analytics/SnowballSeedService.cs`
Top 10% video → đếm hashtag → `Snowball.Select` → upsert `core.seed` (`Source = Snowball`) → tắt seed snowball cũ.
- Không lấy hashtag đã là seed đang bật của nguồn khác, và **không bao giờ** đụng seed tay, kể cả seed tay đã tắt. Người dùng đã tắt thì không tự bật lại.

### `Jobs/AnalyticsJobs.cs`
`ScoreJob`, `WeeklyHotSoundJob`, `SeedRefreshJob`.
- `week = null` nghĩa là "tuần hiện tại lúc job chạy".
- **Không** đặt `AutomaticRetry(0)` như các job Apify: các job này không tốn tiền, nên để Hangfire tự thử lại khi DB lỗi tạm thời.

### `Jobs/WeeklyPipelineJob.cs`
Chuỗi mới: hashtag → nhạc → video → **điểm → (nhạc hot ‖ snowball)**.
- Điểm nối với video bằng `OnAnyFinishedState`: job video lỗi thì vẫn chấm được video đã có trong tuần.
- Nhạc hot và snowball cùng nối sau điểm, nên chạy song song.

### `Ingestion/VideoIngestionService.cs` + `Apify/Videos/NextgensdaMapper.cs`
- `VideoRow` có thêm `MusicAuthor`, `MusicDurationS`, `MusicOriginal`, có giá trị mặc định để code cũ không phải sửa.
- `UpsertSoundsAsync` ghi bài nhạc của video vào `core.sound`. Hàm chỉ **điền ô trống** (`??=`), không ghi đè dữ liệu chart.

### `Apify/ApifyOptions.cs` + `Worker/appsettings.json`
`KeywordSeeds = 30`, `FeedItems = 0`, và thêm mục `Analytics`.

---

## 4. Api

| File | Nội dung |
|---|---|
| `Endpoints/ApiWeek.cs` | Tuần mặc định = tuần **mới nhất đã có điểm** (không phải tuần hiện tại, vì có thể chưa chạy) |
| `Endpoints/StatsEndpoints.cs` | `overview` (chi phí tháng tính giống BudgetGuard: tổng `ingest_run.cost_usd`), `runs`, `analytics/recompute` |
| `Endpoints/VideoEndpoints.cs` | Danh sách có lọc, sắp xếp, phân trang (tối đa 100/trang); chi tiết video kèm snapshot, nguồn tìm thấy, điểm từng tuần |
| `Endpoints/SoundEndpoints.cs` | Nhạc hot (JSON/CSV), tìm bài (`ILIKE`), chi tiết bài, **nút refresh** |
| `Endpoints/HashtagEndpoints.cs` | Hashtag nổi bật của tuần, tính trực tiếp bằng `GROUP BY`, không cần bảng riêng |
| `Endpoints/HangfireJobs.cs` | `IsPending`: có job cùng loại đang chờ/chạy không. `Get`: trạng thái và kết quả job (đã bỏ `"$type"`) |
| `Endpoints/IngestEndpoints.cs` | Thêm `POST /api/collect` và `GET /api/jobs/{id}` |
| `Program.cs` | Đăng ký endpoint mới. Đặt chuỗi kết nối giả **chỉ** khi công cụ sinh `openapi.json` chạy |
| `TrendHub.Api.csproj` + `Directory.Packages.props` | Gói `Microsoft.Extensions.ApiDescription.Server` để mỗi lần build ghi `backend/openapi.json` |

### Nút bấm hoạt động thế nào (`POST /api/sounds/refresh`)
```
1. Có job lấy nhạc tay đang chờ/chạy trong Hangfire?  → 409 "Đang có một lần lấy nhạc chưa xong"
2. BudgetGuard (ngăn ManualSounds: trần $0.50/tháng, chờ 6h)  → không được: 409 {reason, nextAllowedAt}
3. Enqueue SoundChartJob(Manual, onlyNew = true), nối WeeklyHotSoundJob → 202 {jobId, estimateUsd}
4. Frontend hỏi GET /api/jobs/{jobId} cho tới khi Succeeded → hiện "có N bài mới, tốn $X"
```
Bước 1 cần thiết vì 6h chờ được tính từ dòng `ingest_run` mà job ghi **khi bắt đầu chạy**. Bấm hai lần trong vài giây đầu, lúc job còn nằm trong hàng đợi, thì dòng đó chưa có, nên phải hỏi thẳng Hangfire.

---

## 5. Test (70 test)
| File | Kiểm tra gì |
|---|---|
| `Analytics/ScoringTests.cs` | Tuần theo giờ New York (cả lúc đổi giờ); công thức điểm nhạc; thứ tự xếp hạng và cách phá hoà; nhãn nguồn; luật snowball |
| `Analytics/AnalyticsServiceTests.cs` (Postgres thật) | Video sạch được xếp hạng, quảng cáo thì không, chạy lại không nhân đôi; velocity dùng Δ khi có snapshot cũ; nhạc hot gộp chart và video, bỏ chart tuần trước; snowball bỏ `fyp` và seed đã có, tắt seed cũ |
| `Ingestion/VideoIngestionTests.cs` | Thêm: bài nhạc của video được ghi vào `core.sound` mà không ghi đè tên từ chart |
