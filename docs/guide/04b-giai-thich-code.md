# Bước 4: Giải thích code (từng file làm gì, vì sao)

Đọc kèm [04-video.md](04-video.md). Code chia theo 4 tầng giống Bước 2–3:

```
Domain          entity + enum: KHÔNG biết DB, HTTP hay Apify
Application     hợp đồng (record, interface) + luật thuần, test không cần DB
Infrastructure  hiện thực: gọi Apify, ghi Postgres, job Hangfire
Api / Worker    Api: endpoint HTTP + dashboard Hangfire. Worker: chạy job
```
Quy tắc: tầng trên chỉ phụ thuộc tầng dưới. Muốn đổi actor Apify thì chỉ viết lại một class ở Infrastructure.

---

## 1. Domain: thêm cột và giá trị enum

### `Domain/Enums.cs`
| Thay đổi | Để làm gì |
|---|---|
| `VideoChannel { Feed, Search, Hashtag, Sound }` | Ghi lại video được tìm ra qua kênh nào. Từ đó đo kênh nào cho video tốt |
| `SeedSource.CreativeCenter` | Đánh dấu seed do job hashtag tự lấy, để tách với seed nhập tay (`Manual`) |

Enum lưu xuống DB dạng **chuỗi**, nên thêm giá trị mới **không** cần migration.

### `Domain/Core/Entities.cs`
- `Video.IsBranded`: cờ "nội dung hợp tác thương hiệu". Cờ `isAd` của TikTok chỉ bắt quảng cáo trả tiền, còn bài `#jcppartner` vẫn có `isAd = false`.
- `VideoSource.Channel`: kênh tìm ra video ở lần quan sát đó.

### Migration `20261211045234_VideoBrandedAndChannel`
Thêm 2 cột: `core.video.is_branded` (mặc định `false`) và `core.video_source.channel`. Lệnh tạo và áp migration giống Bước 2.

---

## 2. Application: hợp đồng và luật thuần

### `Ingestion/VideoContracts.cs`
- **`VideoRow`**: một video ở dạng *nội bộ*. Actor nào cũng phải đổi output về record này. Trường kiểu `?` có thể thiếu. Khi upsert, giá trị `null` **không** ghi đè dữ liệu cũ.
- **`VideoCollectQuery`**: yêu cầu cho **một** run: danh sách từ khoá, hashtag, sound, số video feed, giới hạn mỗi kênh, `MaxItems` và `MaxChargeUsd`.
- **`IVideoSource`**: "ổ cắm" cho mọi nguồn video:
  - `EstimateCostUsd(maxItems)`: ước tính chi phí để BudgetGuard quyết định **trước** khi tiêu tiền.
  - `ChargeCapUsd(estimate)`: trần tiền gửi cho Apify (nextgensda đòi tối thiểu $0.50).
  - `StartAsync(query)`: bắt đầu run và trả **ngay** run id.
  - `CollectAsync(runId)`: chờ run xong rồi đọc dataset. Gọi lại được cho run cũ, không tốn tiền.

  > Vì sao tách `StartAsync`/`CollectAsync`: lần chạy thật đầu tiên, Worker bị treo khi đang chờ, trong khi run trên Apify vẫn chạy xong và tính tiền. Tách ra để run id được lưu **trước** khi chờ.

### `Ingestion/HashtagTrendContracts.cs` (mới)
- **`HashtagTrendRow`**: một hashtag trend: tên đã chuẩn hoá, hạng, giai đoạn (`rising`/`peaking`/`fading`), số bài, lượt xem, có bị quảng bá không.
- **`ISeedSource`**: ổ cắm cho nguồn seed tự động. Sau này nếu TikTok duyệt Discovery API thì chỉ cần viết thêm một class.
- **`HashtagTrendSelector.Select`** (hàm thuần): bỏ hashtag quảng bá hoặc thương mại → bỏ trùng → xếp `rising` > `peaking` > không rõ > `fading`, rồi theo hạng gốc → đánh lại hạng 1..n.

### `Ingestion/BrandedContent.cs` (mới)
`Detect(hashtags, musicTitle)` trả `true` nếu video có dấu hiệu thương mại:
- hashtag khớp **chính xác**: `ad`, `sponsored`, `tiktokshop`, …;
- hashtag **kết thúc** bằng `partner`, `ambassador` hoặc `sponsored`, với ít nhất 2 ký tự đứng trước: `jcppartner` khớp. Không dùng đuôi `ad`, vì sẽ bắt nhầm `salad`;
- hashtag **bắt đầu** bằng `tiktokshop`: `tiktokshopholidayhaul`. Luật này được thêm sau khi thấy hashtag đó đứng hạng 1 trên Creative Center;
- tên nhạc là `"Promoted Music"`.

`NormalizeTag` chuyển về chữ thường và bỏ `#`. Hàm này dùng ở mọi nơi, để `#Christmas` và `christmas` là cùng một hashtag.

### `Ingestion/SeedCsv.cs` (mới)
Đọc văn bản người dùng dán vào `POST /api/seeds/import`. Chấp nhận CSV đủ cột `kind,value,source,rank` hoặc mỗi dòng một giá trị. Lỗi từng dòng được gom vào danh sách `Errors`, không làm hỏng cả lần nhập.

### `Budget/BudgetPolicy.cs`
Thêm ngăn `WeeklySeeds` cho job hashtag. Ngăn này không có trần riêng, chỉ chịu trần tháng $4.60.

---

## 3. Infrastructure: nói chuyện với Apify và Postgres

### `Apify/ApifyOptions.cs`
Có 3 nhóm cấu hình, mỗi nhóm cho một actor. Giá trị thật nằm trong `Worker/appsettings.json`:
- **`VideoActorOptions`**: actor, giá, `MinChargeCapUsd = 0.5`, `PostedWithinDays = 7`, `KeepMaxAgeDays = 14`, `SortBy = likes`, số seed/video mỗi kênh, `RunTimeoutMinutes = 90`. Run video lâu hơn 20 phút nên cần thời gian chờ riêng.
- **`HashtagActorOptions`** (mới): actor, giá $2/1,000, `Country = US`, `PeriodDays = 7`, `MaxHashtags = 30`, `RefreshMinHours = 144` (6 ngày).
- **`SoundActorOptions`**: giữ nguyên từ Bước 3.

### `Apify/ApifyClient.cs`
`WaitForFinishAsync` nhận thêm tham số `timeout`. Khi hết giờ, chỉ là **mình** thôi chờ. Run trên Apify vẫn chạy và vẫn tính tiền, nên phải lưu run id.

### `Apify/Videos/NextgensdaMapper.cs` (mới)
Đổi một dòng JSON của actor sang `VideoRow`. Tên trường lấy từ file mẫu **thật**. Mỗi trường thử nhiều tên, để actor đổi tên trường vẫn đọc được. Những điểm đáng nhớ:
- Dataset trộn nhiều loại dòng (`dataType = video | sound | profile`), mapper chỉ lấy `video`.
- `duration = null` **không** có nghĩa là bài ảnh, vì dòng feed thiếu trường này. Chỉ `duration = 0` mới là ảnh.
- Link được dựng lại thành `https://www.tiktok.com/@handle/video/id`, vì link gốc có tham số theo dõi.
- `discoveredBy` cho biết kênh. `searchQuery` hoặc `musicId` cho biết seed nào tìm ra video.

### `Apify/Videos/NextgensdaVideoSource.cs` (mới)
- `StartAsync`: dựng input (`region`, `postedWithinDays`, `sortBy`, `searches`, `sounds`, `feedItems`, `maxItems`, …) rồi gọi Apify với **hai lớp chặn**: `maxTotalChargeUsd` (tiền) và `maxItems` (số dòng).
- `CollectAsync`: chờ tối đa 90 phút, tải dataset theo trang 1,000 dòng, tách dòng video khỏi dòng khác, rồi map.

### `Apify/Hashtags/KhadinakbarHashtagMapper.cs` + `KhadinakbarHashtagSource.cs` (mới)
- Actor `khadinakbar~tiktok-trending-hashtags-scraper` đọc bảng Trending hashtags của Creative Center.
- `fullRankings = true` là bắt buộc. Thiếu nó, trang công khai chỉ cho 3 hashtag.
- Mapper đọc `hashtag_name`, `rank`, `trend_stage`, `post_count`, `video_views`, `is_promoted`, `hashtag_industries[0]`. Trường `industry_name` là tên *danh sách* đang đọc, không phải ngành của hashtag.

### `Ingestion/VideoCollectPlanner.cs` (mới)
Quyết định tuần này tìm video theo những gì. Bước này **chưa tiêu tiền**:
1. **Từ khoá:** lấy 20 seed Keyword/Hashtag đang bật: seed nhập tay trước, rồi theo hạng, rồi seed lâu chưa dùng. Hashtag được tìm **như từ khoá**, vì feed hashtag của actor chỉ trả video cũ. Cập nhật `last_used`.
2. **Nhạc hot:** lấy 10 bài của lần lấy chart mới nhất, xen kẽ Viral 1, Top 1, Viral 2, … Mỗi bài được ghi thành seed `Sound` để `video_source` nối về được.
3. **Feed:** số lượng cố định.
4. `MaxItems` = tổng các kênh. Mỗi sound được cộng thêm 1 dòng, vì actor trả kèm một dòng thông tin bài hát.

Ngoài ra có:
- `BuildManualAsync(kind, value)`: kế hoạch cho một seed, dành cho nút "Lấy thêm video" ở Bước 5.
- `BuildSeedLookupAsync()`: chỉ dựng bảng tra seed, dùng khi nhập lại run cũ.

### `Ingestion/VideoIngestionService.cs` (mới)
Trái tim của Bước 4. `RunAsync` chạy các bước sau:

| Bước | Làm gì | Vì sao |
|---|---|---|
| 0 | Có `ingest_run` "Running" đã có `apify_run_id` trong 24h qua? → **nối lại** run đó | Hangfire tự chạy lại job dở khi Worker khởi động lại. Nối lại thì không trả tiền lần hai |
| 1 | Kế hoạch rỗng → Skipped. Hỏi BudgetGuard → không đủ tiền thì Skipped | Không gọi Apify khi không cần hoặc không đủ tiền |
| 2 | Ghi `raw.ingest_run` (Running) | Ghi sổ **trước** khi tiêu tiền |
| 3 | `StartAsync` → lưu `apify_run_id` → `CollectAsync` | Worker chết lúc đang chờ vẫn còn run id để nhập lại |
| 4 | Mọi dòng → `raw.vendor_payload` | Nguyên tắc "lưu raw trước": sửa parser sau không tốn tiền |
| 5 | Bỏ video > 14 ngày (`CreatedAt = null` thì giữ). Gộp video trùng trong cùng run | Kênh nhạc và feed không lọc ngày được ở phía TikTok |
| 6 | Upsert `author` và `video` theo lô 1,000. Thêm `video_hashtag` còn thiếu. Thêm **1 snapshot** và **1 video_source** cho mỗi video | Một video chỉ có một dòng. Mỗi lần thấy lại thì có thêm số liệu theo thời gian |
| 7 | Cập nhật run: Succeeded/Failed, số dòng, **chi phí thật** | BudgetGuard cộng cột `cost_usd` để tính chi tiêu tháng |

- **Cờ chỉ bật thêm** (`IsAd |= …`): một lần thấy video là quảng cáo thì cờ giữ nguyên mãi.
- **`ImportAsync(apifyRunId, ingestRunId)`**: nhập lại một run Apify đã chạy. Hàm xoá dữ liệu dở dang của `ingest_run` đó trước khi nạp, và từ chối nếu run đã Succeeded, để không nhân đôi snapshot.
- **Khi lỗi:** bỏ thay đổi dở dang, đánh dấu Failed nhưng **giữ** `apify_run_id`, rồi ném lỗi ra để Hangfire hiện màu đỏ.

### `Ingestion/HashtagTrendIngestionService.cs` (mới)
1. Đã lấy thành công trong 6 ngày → bỏ qua, không ghi `ingest_run`, không tốn tiền.
2. Kiểm tra BudgetGuard (ngăn `WeeklySeeds`), rồi ghi `ingest_run`.
3. Gọi actor với trần = max($0.10, ước tính × 1.5) và `maxItems = 30`.
4. Lưu raw, chọn hashtag bằng `HashtagTrendSelector`, rồi upsert `core.seed`:
   - seed mới: `Source = CreativeCenter`, hạng 1..30;
   - seed đã có: nếu là seed tay thì **giữ** nguồn và hạng, chỉ bật lại;
   - seed Creative Center tuần trước không còn trong bảng → tắt.
5. Run lỗi hoặc rỗng → **không** đụng seed. Giữ seed cũ vẫn tốt hơn là tắt hết.

### `Jobs/`
| File | Việc |
|---|---|
| `HashtagTrendJob.cs` (mới) | Gọi `HashtagTrendIngestionService`. Có `AutomaticRetry(0)` (chạy lại là tốn tiền) và `DisableConcurrentExecution` |
| `VideoCollectJob.cs` (mới) | `RunWeeklyAsync` (hằng tuần), `RunManualAsync` (nút bấm, Bước 5), `ImportAsync` (nhập lại run cũ) |
| `WeeklyPipelineJob.cs` | Xếp chuỗi **hashtag → nhạc → video**. Hashtag nối với nhạc bằng `OnAnyFinishedState` |

### `DependencyInjection.Ingestion.cs`
Đăng ký `ISeedSource → KhadinakbarHashtagSource`, `IVideoSource → NextgensdaVideoSource`, cùng planner, service và job. Đổi actor chỉ cần sửa một dòng ở đây.

---

## 4. Api: endpoint mới

| Endpoint | File | Để làm gì |
|---|---|---|
| `GET /api/seeds` | `SeedEndpoints.cs` | Danh sách seed kèm số video **khác nhau** mỗi seed đã tìm ra |
| `POST /api/seeds/import?replace=true` | `SeedEndpoints.cs` | Thêm seed tay. `replace` chỉ tắt seed tay cũ |
| `POST /api/ingest/videos/import?apifyRunId=&ingestRunId=` | `IngestEndpoints.cs` (mới) | Đẩy job "nhập lại run" vào hàng đợi. Worker chạy, không tốn tiền |

Api **không** tự chạy job: nó chỉ đẩy job vào Hangfire, còn Worker nhặt job ra chạy.

---

## 5. Test (59 test, chạy `dotnet test`, không tốn 1 cent Apify)
| File | Kiểm tra gì |
|---|---|
| `Apify/NextgensdaMapperTests.cs` | Map file mẫu tổng hợp; file mẫu thật (nếu có) map được hết |
| `Apify/KhadinakbarHashtagMapperTests.cs` | Trường snake_case và camelCase, số dạng chuỗi, item thiếu tên → null |
| `Ingestion/BrandedAndSeedCsvTests.cs` | Bắt đúng `#ad`, `#jcppartner`, `#tiktokshop…`; **không** bắt `salad` hay `dad`. Đọc CSV và danh sách |
| `Ingestion/HashtagTrendTests.cs` | Thứ tự rising → fading; bỏ quảng bá/thương mại/trùng; seed tay được giữ; seed cũ bị tắt; cooldown không gọi Apify; run lỗi giữ seed |
| `Ingestion/VideoIngestionTests.cs` | Chạy 2 lần không nhân đôi; lọc video cũ; kế hoạch rỗng → Skipped; ngăn ngân sách tay; hết giờ chờ vẫn giữ run id; **nhập lại không tạo run mới**; **khởi động lại sau sự cố thì nối lại run cũ**; từ chối nhập lại run đã Succeeded |

Test dùng **Postgres thật** (Testcontainers) với nguồn và BudgetGuard **giả**. Nhờ vậy kiểm tra được SQL thật mà không gọi Apify.
