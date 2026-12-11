# Bước 3: ApifyClient, BudgetGuard, nguồn nhạc và Hangfire

> Việc cần làm bằng tay (tài khoản, token, file mẫu) nằm ở **[03a-chuan-bi-apify.md](03a-chuan-bi-apify.md)**. Làm phần đó trước khi chạy thật.

## Mục tiêu
Chạy được luồng **"lấy Top 50 + Viral 50 TikTok US"** từ đầu đến cuối:
```
Hangfire (lịch thứ 2 07:00 NY  hoặc  bấm "Trigger now")
   └─► SoundChartJob
         └─► SoundChartIngestionService
               ├─ 1. ước tính chi phí ──► BudgetGuard ──► BudgetPolicy (luật thuần)
               │                              └─ đọc: DB (raw.ingest_run) + Apify /users/me/limits
               ├─ 2. ghi raw.ingest_run (Running)          ← "ghi sổ trước khi tiêu tiền"
               ├─ 3. KhadinakbarSoundSource ──► ApifyClient ──► Apify API v2
               │        start run (+maxTotalChargeUsd) → chờ xong → đọc dataset
               ├─ 4. raw.vendor_payload  (JSON gốc từng item)
               ├─ 5. core.sound (upsert) + core.sound_chart_entry (thêm dòng lịch sử hạng)
               └─ 6. cập nhật ingest_run: Succeeded/Failed, số dòng, chi phí thật
```

## 1. File mới và vai trò
| File | Lớp | Vai trò |
|---|---|---|
| `Application/Ingestion/SoundChartContracts.cs` | Application | `SoundChartRow` (dạng nội bộ), `ISoundChartSource` (cổng cho mọi nguồn nhạc) |
| `Application/Budget/BudgetPolicy.cs` | Application | **Luật ngân sách**, viết dạng hàm thuần |
| `Infrastructure/Apify/ApifyClient.cs` | Infrastructure | Gọi REST Apify: start, chờ, dataset, usage |
| `Infrastructure/Apify/Sounds/KhadinakbarMapper.cs` | Infrastructure | JSON của vendor → `SoundChartRow` |
| `Infrastructure/Apify/Sounds/KhadinakbarSoundSource.cs` | Infrastructure | Dựng input cho actor, gọi client, trả kết quả |
| `Infrastructure/Json/JsonRead.cs` | Infrastructure | Đọc JSON "chịu lỗi" (nhiều tên trường, số dạng chuỗi) |
| `Infrastructure/Budget/BudgetGuard.cs` | Infrastructure | Gom số liệu chi tiêu → hỏi `BudgetPolicy` |
| `Infrastructure/Ingestion/SoundChartIngestionService.cs` | Infrastructure | Luồng 6 bước ở trên |
| `Infrastructure/Jobs/SoundChartJob.cs`, `WeeklyPipelineJob.cs` | Infrastructure | Job Hangfire |
| `Infrastructure/DependencyInjection.Ingestion.cs` | Infrastructure | Đăng ký DI, HttpClient có resilience, Hangfire |

**Tại sao job nằm ở Infrastructure, không ở Worker (khác plan):** ở Bước 5, Api cần **đẩy** job vào hàng đợi (nút bấm), còn Worker **chạy** job. Cả hai phải thấy được kiểu `SoundChartJob`, mà Api không tham chiếu Worker. Infrastructure là nơi chung mà cả hai cùng tham chiếu.

## 2. ApifyClient: 3 lệnh REST và 4 chi tiết quan trọng
| Lệnh | URL |
|---|---|
| Bắt đầu run | `POST /v2/actors/khadinakbar~tiktok-sound-scraper/runs?maxTotalChargeUsd=0.47&maxItems=120` |
| Chờ xong | `GET /v2/actor-runs/{runId}?waitForFinish=60` (lặp lại đến khi gặp SUCCEEDED, FAILED, TIMED-OUT hoặc ABORTED) |
| Lấy kết quả | `GET /v2/datasets/{datasetId}/items?format=json&clean=true&offset=0&limit=1000` |
| Chi tiêu tháng | `GET /v2/users/me/limits` → `data.current.monthlyUsageUsd` |

1. **Dấu `~` trong actor ID:** `khadinakbar~tiktok-sound-scraper`. Dùng `/` thì sai đường dẫn và nhận lỗi 404.
2. **Token ở header `Authorization: Bearer …`, không ở URL.** URL hay bị ghi vào log, còn header thì không.
3. **`maxTotalChargeUsd`:** **Apify tự dừng actor** khi chạm trần này. Đây là lớp bảo vệ thứ hai, phòng khi code ước tính sai. Trần đặt bằng ước tính × 1.5.
4. **Đọc chi phí 2 lần:** tài liệu Apify nói chi phí ngay khi run vừa xong có thể là số tạm, nên client đợi 10 giây rồi đọc lại `usageTotalUsd`.

### Resilience: retry thì có, nhưng không cho POST
`AddStandardResilienceHandler()` tự retry khi mạng chập chờn hoặc gặp lỗi 5xx/429. Có 2 chỉnh sửa bắt buộc:
- **`Retry.DisableForUnsafeHttpMethods()`:** không retry POST. Nếu POST "bắt đầu run" bị timeout nhưng Apify **đã nhận**, retry sẽ chạy actor thêm lần nữa và **trả tiền 2 lần**.
- **Timeout 90 giây mỗi lần gọi** (mặc định chỉ 10 giây). Long-poll `waitForFinish=60` có thể giữ kết nối tới 60 giây.

## 3. BudgetGuard và BudgetPolicy: tách "luật" khỏi "lấy số liệu"
- **`BudgetPolicy.Decide(...)`** là **hàm thuần**: nhận số liệu, trả quyết định, không gọi DB hay HTTP. Nhờ vậy 10 test chạy trong vài mili-giây.
- **`BudgetGuard`** đi lấy số liệu:
  - chi tiêu tháng = **MAX**(tổng `cost_usd` trong DB, số Apify báo). Lấy MAX để tính cả các run bạn bấm tay trên Apify Console;
  - nếu Apify không trả lời thì dùng số trong DB.

| Luật | Áp cho | Cấu hình (`appsettings.json` → `Budget:Apify`) |
|---|---|---|
| Tổng tháng + ước tính ≤ trần | Mọi lần chạy | `MonthlyUsd: 4.6` (để dư $0.40 so với $5) |
| Trần riêng cho nút bấm | Nút nhạc, nút video | `ManualSoundsMonthlyUsd: 0.5`, `ManualVideosMonthlyUsd: 0.25` |
| Thời gian chờ giữa 2 lần bấm | Nút nhạc | `SoundRefreshCooldownHours: 6` (chart được cache khoảng 6h, bấm sớm hơn chỉ tốn tiền) |

Bị từ chối thì vẫn **ghi một dòng `ingest_run` trạng thái `Skipped` kèm lý do**. Nhờ vậy luôn biết vì sao một lần chạy không xảy ra.

## 4. Mapper "chịu lỗi"
Actor có thể đổi tên trường bất kỳ lúc nào. `JsonRead` thử lần lượt nhiều tên:
```csharp
var musicId = Str(item, "clipId", "musicId", "music_id", "soundId", "id");
```
và chấp nhận `"8800"` (chuỗi) cũng như `8800` (số). Item thiếu 3 thứ tối thiểu (music id, chart, rank) thì **không đoán bừa**: nó bị đếm vào `unmapped`, ghi cảnh báo vào log và vào `ingest_run.error`. JSON gốc **luôn được lưu** vào `raw.vendor_payload`, nên sửa mapper xong là xử lý lại được mà không tốn tiền.

## 5. Upsert nhạc: 2 quy tắc
1. **Không ghi đè bằng null:** `s.Title = r.Title ?? s.Title`. Lần này nguồn thiếu tên bài thì vẫn giữ tên cũ.
2. **Chart là lịch sử, chỉ thêm, không sửa:** mỗi lần chạy thêm dòng mới vào `sound_chart_entry`. Nhờ vậy vẽ được biểu đồ hạng của một bài theo thời gian (Bước 6).

## 6. Hangfire
| Thành phần | Ở đâu | Làm gì |
|---|---|---|
| Storage | Postgres, schema `hangfire` (12 bảng, Hangfire tự tạo) | Hàng đợi, lịch, lịch sử job |
| Server | **Worker** (`AddHangfireServer`, 2 luồng) | Chạy job |
| Client + Dashboard | **Api** (`/hangfire`) | Đẩy job (Bước 5), xem và bấm chạy |
| Lịch | Worker đăng ký lúc khởi động: `weekly-pipeline`, cron `0 7 * * 1`, múi giờ `America/New_York` | Thứ 2, 07:00 giờ New York |

- **`[AutomaticRetry(Attempts = 0)]`** trên `SoundChartJob`: Hangfire mặc định retry 10 lần, nhưng mỗi lần là **một run Apify mới, tốn tiền**. Lỗi sẽ hiện đỏ trên dashboard để bạn tự quyết định có chạy lại không.
- **`[DisableConcurrentExecution]`:** không cho job tuần và nút bấm lấy nhạc chạy chồng lên nhau.
- **Continuation:** `WeeklyPipelineJob` sẽ nối các job bằng `ContinueJobWith` (job sau chỉ chạy khi job trước thành công). Bước 4 nối thêm phần video.

**Tại sao Hangfire dùng connection `Migrator` (owner):** lúc khởi động, Hangfire tự tạo hoặc nâng cấp bảng của nó (`PrepareSchemaIfNecessary`), nên cần quyền tạo bảng.

## 7. Bảo mật package
Lần build đầu NuGet cảnh báo `NU1903`: Hangfire kéo theo **Newtonsoft.Json 11.0.1**, có lỗ hổng mức cao (GHSA-5crp-9r3c-p9vr). Sửa bằng cách ghim `Newtonsoft.Json 13.0.4` trong `Directory.Packages.props`, nhờ transitive pinning đã bật ở Bước 2. Tự kiểm tra:
```bash
dotnet list TrendHub.slnx package --vulnerable --include-transitive
```

## 8. Test (26 test, không tốn tiền Apify)
| Nhóm | Cách test | Kiểm tra gì |
|---|---|---|
| `BudgetPolicyTests` (10) | Hàm thuần | Trần tháng, trần nút bấm, thời gian chờ, ánh xạ trigger → ngăn ngân sách |
| `ApifyClientTests` (5) | **HttpMessageHandler giả** | URL có `~`, header Bearer, `maxTotalChargeUsd`, poll đến khi xong, đọc lại chi phí, phân trang 1,000, thông báo lỗi 401/402/thiếu token |
| `KhadinakbarMapperTests` (6) | File mẫu tổng hợp `Fixtures/khadinakbar.synthetic.json` | Map đủ trường, số dạng chuỗi, "Viral 50", item hỏng bị loại. **Có file thật `docs/samples/khadinakbar.json` thì tự kiểm tra thêm** (≥90% item phải map được) |
| `SoundChartIngestionTests` (4) | **Postgres thật** (Testcontainers) + nguồn và budget giả | Lần đầu tạo đủ dữ liệu; lần 2 không nhân đôi bài và không ghi đè null; bị từ chối ngân sách thì `Skipped` và không gọi nguồn; nguồn lỗi thì `Failed` |
| `MigrationTests` (1) | Postgres thật | Schema dựng từ migration, pgvector chạy |

Các test DB dùng chung **một container** (`PostgresFixture`) và xóa dữ liệu giữa các test, nên toàn bộ chạy khoảng 4 giây.

## 9. Kết quả kiểm tra (chưa có token)
```
dotnet build  → 0 warning, 0 error
dotnet test   → Passed 26/26
Worker        → "Starting Hangfire Server ... Schema: hangfire" · "Worker sẵn sàng"
/hangfire     → HTTP 200; tab Recurring: weekly-pipeline · 0 7 * * 1 · America/New_York
```

## 10. Chạy thật (sau khi làm 03a)
```bash
# Terminal 1
cd backend && dotnet run --project src/TrendHub.Worker
# Terminal 2
cd backend && dotnet run --project src/TrendHub.Api
```
1. Mở **http://localhost:5080/hangfire** → **Recurring jobs** → tick `weekly-pipeline` → **Trigger now**.
2. Tab **Jobs → Processing/Succeeded**: thấy "Chuỗi hằng tuần", sau đó là "Lấy chart nhạc US (Weekly, onlyNew=False)". Bấm vào để xem kết quả (`Rows`, `NewSounds`, `CostUsd`).
3. Kiểm tra DB:
   ```bash
   docker compose exec postgres psql -U postgres -d trendhub -c "
     select id, trigger, status, item_count, cost_usd, error from raw.ingest_run order by id desc limit 5;" -c "
     select e.chart, e.rank, s.title, s.author_name, s.is_commerce_music, e.rank_change, e.is_new
     from core.sound_chart_entry e join core.sound s using (music_id)
     order by e.observed_at desc, e.chart, e.rank limit 20;"
   ```
4. So `cost_usd` với **Apify Console → Billing/Usage**.
5. Mở **http://localhost:5080/api/catalog**: `core.sound` khoảng 100 dòng.

## Lỗi hay gặp
| Triệu chứng | Nguyên nhân | Cách sửa |
|---|---|---|
| Job đỏ: `Chưa có Apify token` | Chưa nạp token | Xem 03a mục 3 |
| `Apify HTTP 401 (token sai…)` | Token sai hoặc đã regenerate | Nạp lại token |
| `Apify HTTP 402 (hết hạn mức…)` | Hết $5 tháng này | Đợi chu kỳ mới (xem Billing) |
| `Apify HTTP 404 (sai actorId?)` | Viết `/` thay vì `~`, hoặc actor đổi tên | Sửa `Apify:SoundActor:ActorId` |
| `ingest_run.status = Skipped` | BudgetGuard từ chối | Đọc cột `error`, ví dụ đang trong thời gian chờ |
| `N item không map được` | Actor đổi tên trường | `select payload_json from raw.vendor_payload order by id desc limit 1;` → thêm tên mới vào `KhadinakbarMapper` |
| Dashboard `/hangfire` trả 401 khi mở từ máy khác | Dashboard mặc định chỉ cho localhost | Chủ ý như vậy. Khi lên server sẽ thêm đăng nhập |

## Bài tập
1. Đổi `SoundRefreshCooldownHours` thành `0.01`, chạy `dotnet test --filter BudgetPolicy`. Test nào đỏ, và vì sao? (Gợi ý: test dùng options riêng, nên **không đỏ**. Hãy giải thích tại sao test không đọc `appsettings.json`.)
2. Mở `tests/.../Fixtures/khadinakbar.synthetic.json`, đổi `"chart": "top50"` thành `"chart": "TOP-50"`. Test còn qua không? Đọc `ParseChart` để giải thích.
3. Trên dashboard, xem tab **Servers**: tên server có chứa tên máy bạn. Chạy 2 Worker cùng lúc thì chuyện gì xảy ra với một job?
