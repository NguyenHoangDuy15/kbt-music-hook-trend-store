# TrendHub: kho trend TikTok US (video hook + nhạc trend + từ điển style), chạy trên Apify

## 0. Context

**Vấn đề.** Cần một kho dữ liệu cập nhật **mỗi tuần**, gom về một chỗ:
1. Link video TikTok US đang hot, để học **hook** (3 giây đầu) theo nhiều kiểu.
2. **~150 bài nhạc/sound hot US mỗi tuần**, có hạng, có lịch sử, có cờ được dùng thương mại hay không.
3. Một **từ điển style/hook** (loại hook, mẫu câu điền chỗ trống, format, nhịp cắt, nhạc gợi ý, link ví dụ) để giao cho người làm video sau này.

**Ràng buộc đã chốt với người dùng:**
- **Nguồn dữ liệu: chỉ dùng Apify, gói Free $5/tháng.** TikTok Discovery API có thể không được duyệt, nên plan **không phụ thuộc** vào nó. Discovery chỉ là adapter tùy chọn, cắm thêm nếu sau này được duyệt (mục 3.5).
- **Mục tiêu:** ~3,000 video US giữ lại/tuần (thực tế với $5 dự kiến **~2,000–3,000**, phải đo trong tuần chạy thử) và **150 bài nhạc hot/tuần**.
- **Job chạy tự động mỗi tuần**, kèm **nút bấm trên giao diện** để lấy thêm nhạc hot mới (và lấy thêm video theo hashtag/sound) bất cứ lúc nào. Nút bấm có kiểm tra ngân sách và thời gian chờ giữa hai lần bấm.
- Phân tích **metadata cho mọi video, tải MP4 chỉ cho top ~10%**. LLM là **Claude API** (~$4–6/tháng, ngoài $5 Apify).
- Backend **C# (.NET 10)**. Frontend **Node.js (Vite + React)**. **PostgreSQL trong Docker trên máy**, chuyển lên server DB chỉ bằng đổi cấu hình.
- **Git: commit và PR không có `Co-Authored-By: Claude…` và không có "Generated with Claude Code"** (mục 10).

**Nguồn nghiên cứu (11/12/2026).** Có 4 bản ghi chú trong `~/.claude/plans/…-agent-*.md`. Khi code, chép chúng vào `docs/research/`. Các điểm đã xác minh:
- khadinakbar giá **từ $3.00/1,000 sound**, không phải $0.90. Actor này có `onlyNewSounds` (lọc bài mới) và `chartHistory` (`chartRankChange`, `chartIsNew`).
- nextgensda giá **$0.18/1,000 video**, `region` mặc định US (lọc theo danh mục, không phải theo nơi quay). Mới 45 người dùng, 96.6% lần chạy thành công.
- Gói Free của Apify **bị chặn khi hết $5**, không trả thêm theo mức dùng được.
- benthepythondev **$0.80/1,000 đến 21/12/2026**, sau đó $3.00.
- .NET 8/9 đã hết hỗ trợ, nên dùng **.NET 10 LTS**.

---

## 1. Kiến trúc tổng thể

```
┌──────────────────────────── APIFY (gói Free $5/tháng) ─────────────────────────────┐
│ khadinakbar/tiktok-sound-scraper  → Top 50 + Viral 50 US (hạng, cờ thương mại)     │
│ nextgensda/tiktok-scraper         → video US theo hashtag / từ khóa / sound         │
│ benthepythondev/tiktok-trending…  → Explore US (CHỈ tuần chạy thử, trước 21/12)    │
└───────────────▲───────────────────────────────────────────────────────────────────┘
                │ REST: start run → poll → lấy dataset (typed HttpClient)
┌───────────────┴────────────────────────────────────────────────────────────────────┐
│ TrendHub.Worker (.NET 10 + Hangfire)                                                │
│  Chuỗi hằng tuần (thứ 2):  SoundChart → SeedRefresh → VideoCollect → Normalize/Dedup│
│     → CoverCopy → Score → WeeklyHotSound → MediaDownload → Analyze (Claude Batch)   │
│  Thứ 4: Dictionary (Python cluster + Sonnet).  On-demand: RefreshSounds, CollectSeed│
│  BudgetGuard: chặn mọi run Apify nếu tổng tháng > $4.6                              │
└──────┬───────────────────────────┬───────────────────────────┬─────────────────────┘
       │ EF Core + Npgsql COPY     │ AWSSDK.S3                 │ Anthropic SDK (Batches)
┌──────▼──────────────┐  ┌─────────▼────────┐        ┌─────────▼──────────┐
│ PostgreSQL 17       │  │ MinIO (S3 local) │        │ Claude Haiku 5.5 / │
│ + pgvector, pg_trgm │  │ → R2/S3 sau này  │        │ Sonnet 5.5         │
└──────▲──────▲───────┘  └──────────────────┘        └────────────────────┘
       │      └── analysis/ (Python, uv): embedding local + UMAP + HDBSCAN (thứ 4)
┌──────┴─────────────────────┐   REST + OpenAPI   ┌──────────────────────────────────┐
│ TrendHub.Api (Minimal API, │◄───────────────────┤ frontend/ Vite + React 19 +      │
│ Scalar docs, enqueue job)  │  POST /refresh →   │ TanStack + shadcn/ui + ECharts   │
└────────────────────────────┘  Hangfire enqueue  │ nút "Lấy thêm nhạc hot mới"      │
                                                  └──────────────────────────────────┘
   Metabase (docker, user read-only): hỏi SQL tùy ý, xem nhanh "kho có gì"
```

**Nguyên tắc thiết kế (và lý do):**
1. **Mỗi actor là một adapter.** Mọi actor đều đổi output về `VideoRecord`/`SoundRecord` nội bộ. Khi actor hỏng hoặc tăng giá (như benthepythondev ngày 21/12), chỉ thay một class và một dòng cấu hình. Discovery API sau này cũng cắm vào theo cách này.
2. **Lưu raw trước, chuẩn hóa sau.** Dataset Apify lưu nguyên vào `raw.vendor_payload` (jsonb). Khi sửa parser, chạy lại từ raw mà không tốn credit.
3. **Mỗi dòng có `source`, `run_id`, `observed_at`.** Truy được nguồn gốc, đo chất lượng theo actor, xóa sạch được khi cần.
4. **Ngân sách là ràng buộc trong code.** Mọi lần gọi Apify đều đi qua `BudgetGuard`. Gói Free bị chặn khi hết $5, nên phải tự giữ để nút bấm không làm hỏng job hằng tuần.
5. **Metadata cho tất cả, media cho top ~10%.** Rẻ hơn và an toàn pháp lý hơn.
6. **Chỉ dùng extension `vector` + `pg_trgm`, không dùng TimescaleDB.** RDS, Azure, Neon và Supabase đều có hai extension này, nên chuyển server không phải sửa gì.

---

## 2. Chọn công nghệ: chọn gì, tại sao, tại sao không chọn cái khác

### 2.1 Hạ tầng local
| Hạng mục | Chọn | Tại sao | Không chọn |
|---|---|---|---|
| Container | **docker-compose** | Dễ học. DB sống độc lập với app. Lên server chỉ cần đổi connection string | **.NET Aspire 13**: tiện nhưng giấu hạ tầng sau code C#, DB gắn với vòng đời AppHost |
| DB | **`pgvector/pgvector:pg17`** | Postgres có sẵn pgvector. PG17 có trên mọi dịch vụ managed | PG18: vài provider chưa có |
| File | **MinIO** (API S3) | Code dùng `AWSSDK.S3`. Đổi endpoint là sang Cloudflare R2 ($0.015/GB, egress miễn phí) | Ổ đĩa thường: không lên cloud được. Kho key-value của Apify: tự xóa sau 7 ngày và đắt |
| Xem SQL | **Metabase** | Biểu đồ SQL tức thì | Superset: nặng. Grafana: dành cho giám sát hạ tầng |

### 2.2 Backend C#
| Hạng mục | Chọn | Tại sao | Không chọn |
|---|---|---|---|
| Runtime | **.NET 10 LTS** | Hỗ trợ đến 11/2028 | .NET 8/9 đã hết hỗ trợ 11/2026 |
| Cấu trúc | **Modular monolith**: Domain / Application / Infrastructure / Api / Worker | Api và Worker là 2 process riêng: crawler lỗi không làm sập web | Microservices: quá nặng cho 1 người |
| ORM | **EF Core 10 + Npgsql**, kèm **COPY thô** để ghi số lượng lớn | EF lo CRUD, migration, LINQ. COPY vào bảng tạm rồi `INSERT … ON CONFLICT (video_id)` để lọc trùng nhanh | Chỉ Dapper: tự viết migration. EFCore.BulkExtensions: lo ngại về license |
| Migration | **EF migrations bundle**, chạy như một bước riêng với user owner | Cùng file chạy được trên local và server. Không gọi `Migrate()` lúc app khởi động | DbUp: viết SQL tay song song |
| Job | **Hangfire 1.8 + Hangfire.PostgreSql** | Lưu job trong chính Postgres, tự retry, **có dashboard**. Có `BackgroundJob.Enqueue`, nên **nút bấm trên web chỉ cần đẩy job vào hàng đợi**. `ContinueJobWith` để nối chuỗi hằng tuần | Quartz.NET: không có dashboard. `BackgroundService`: không lưu trạng thái |
| HTTP | **Typed HttpClient + Microsoft.Extensions.Http.Resilience** | Retry và timeout chuẩn. **Tăng timeout lên 120s. KHÔNG retry lệnh POST bắt đầu run** (tốn credit 2 lần) | Polly tự cấu hình: dài dòng |
| Apify | REST **async: start → poll → dataset** | Endpoint sync cắt ở 300s và trả lỗi 408 | NuGet `Apify` chính thức: bản thử nghiệm |
| Claude | **NuGet `Anthropic` (≥ v13)** + **Message Batches** | SDK chính thức. Batch rẻ hơn 50%. Tự retry 2 lần | Thư viện cộng đồng |
| Vector | **Pgvector.EntityFrameworkCore**, HNSW cosine | Tìm "hook giống video này" ngay trong DB | Qdrant/Pinecone: thêm hệ thống phải vận hành |
| Media | **FFMpegCore** + **Whisper.net 1.9** (CoreML/Metal trên Mac) | Phân tích từng video hoàn toàn trong C#, miễn phí | Whisper API: tốn tiền |
| API | **Minimal APIs + Microsoft.AspNetCore.OpenApi + Scalar** | Ít code, có spec OpenAPI để sinh type cho frontend | Controllers: dài dòng |

### 2.3 Python (chỉ một job offline mỗi tuần)
`analysis/cluster.py` (quản lý bằng `uv`):
1. Embedding bằng model local `bge-small`/`nomic-embed` (miễn phí).
2. UMAP rồi HDBSCAN.
3. Ghi `hook_cluster` vào Postgres.

Tại sao dùng Python: .NET không có UMAP hay HDBSCAN tốt. C# và Python chỉ trao đổi qua bảng DB, không gọi nhau trực tiếp.

### 2.4 Frontend Node.js
| Hạng mục | Chọn | Tại sao | Không chọn |
|---|---|---|---|
| Framework | **Vite 8 + React 19 + TanStack Router** (SPA) | Công cụ nội bộ, không cần SSR. Build ra file tĩnh, không có server Node phải vận hành | **Next.js 16**: server component và cache khó học, lại không cần. React Router v8: đổi phiên bản liên tục |
| UI | **shadcn/ui + Tailwind v4** | Có sẵn khối Data Table, Chart, Button, Dialog, Toast | Mantine: lựa chọn thay thế. Ant Design: nặng |
| Bảng | **TanStack Table**, phân trang ở server | Dữ liệu sẽ lớn dần | AG Grid: chế độ server-side phải trả phí |
| Biểu đồ | **Apache ECharts 6** | Một thư viện lo đủ line có zoom, treemap, **heatmap**, scatter log, word cloud, bản đồ UMAP | Recharts/Tremor: không có heatmap |
| Data/type | **TanStack Query + openapi-typescript + openapi-fetch** | Type sinh từ spec của C#. Query tự poll trạng thái job sau khi bấm nút | Orval: chuyển sang khi muốn sinh sẵn hook |
| Xem video | **TikTok Embed Player** `https://www.tiktok.com/player/v1/{id}` | Chính thức, tua được tới giây hook | oEmbed/embed.js: sắp bị bỏ |
| Công cụ | **pnpm, Node 24 LTS, Biome, Vitest, Playwright** | Nhanh, ít cấu hình | ESLint + Prettier: 2 tool |

---

## 3. Lấy dữ liệu ở đâu: actor nào, endpoint nào, link nào

### 3.1 Tài khoản và API Apify
- Đăng ký: https://apify.com (gói Free, không cần thẻ). Bảng giá: https://apify.com/pricing
- Lấy token: Apify Console → Settings → **API & Integrations** → Personal API token. Lưu vào `dotnet user-secrets set "Apify:Token" "…"`.
- Tài liệu API v2: https://docs.apify.com/api/v2. Endpoint sync (chỉ để tham khảo): https://docs.apify.com/api/v2/act-run-sync-get-dataset-items-post
- **Ba lệnh REST mà backend dùng** (header `Authorization: Bearer <APIFY_TOKEN>`):
  1. Bắt đầu run (**không retry**): `POST https://api.apify.com/v2/acts/{user}~{actor}/runs?maxItems=N`. Body JSON là input của actor. Trả về `data.id` và `data.defaultDatasetId`. Lưu ý dấu `~`. Tài liệu đôi chỗ ghi `/v2/actors/`: thử cả hai khi viết client. `maxItems` giới hạn số kết quả bị tính tiền.
  2. Chờ xong: `GET https://api.apify.com/v2/actor-runs/{runId}?waitForFinish=60`. Lặp lại đến khi `status` là `SUCCEEDED` hoặc `FAILED`/`TIMED-OUT`. Lưu `usageTotalUsd` vào `ingest_run.cost_usd`.
  3. Lấy dữ liệu: `GET https://api.apify.com/v2/datasets/{datasetId}/items?format=json&clean=true&offset=0&limit=1000`
- Xem số dư tháng: `GET https://api.apify.com/v2/users/me/limits`, đối chiếu thêm với tổng `ingest_run.cost_usd`.

### 3.2 Actor nhạc: khadinakbar/tiktok-sound-scraper (nguồn chính cho 150 bài/tuần)
- Trang actor: https://apify.com/khadinakbar/tiktok-sound-scraper (tab *Input*, *Pricing*, *API*)
- Giá: **từ $3.00/1,000 sound**, mỗi dòng chart tính như một sound. Chart được cache tối đa 6h.
- **Run hằng tuần** (thứ 2), lấy toàn bộ 100 dòng chart US, ~$0.30:
  ```json
  {"trendingCharts":["top50","viral50"],"region":"US","outputMode":"sounds","chartHistory":true,"maxVideosPerSound":0}
  ```
- **Run khi bấm nút "Lấy thêm nhạc hot mới"**, chỉ trả bài chưa thấy, nên thường vài đến vài chục dòng (~$0.01–0.10):
  ```json
  {"trendingCharts":["top50","viral50"],"region":"US","outputMode":"sounds","chartHistory":true,"onlyNewSounds":true}
  ```
- Trường dùng: `clipId` (→ `music_id`), `title`, `author`, `userCount`, `durationSeconds`, `coverUrl`, `isCommerceMusic`, `hasCommerceRight`, `isOriginal`, `chart`, `chartRank`, `chartPrevRank`, `chartRankChange`, `chartIsNew`, `chartFirstSeen`, `chartUsageGain`, ID Spotify/Apple.
- **Tại sao chọn:** chart US thật, có lịch sử hạng và cờ thương mại. Rẻ khi chạy mỗi tuần.
- **Không chọn:**
  - memo23 (https://apify.com/memo23/tiktok-music-scraper): rẻ hơn ($1.60/1,000) nhưng **tự lùi về chart toàn cầu khi chart quốc gia lỗi**, nên có nguy cơ lẫn bài không phải US. Giữ làm **phương án dự phòng** trong cấu hình.
  - kizukidata: đắt (~$7 mỗi lần chạy đủ danh mục).
  - trendingtiktoksongs: $3 cho 1,000 dòng mà không có thêm trường nào.

**Cách đủ 150 bài/tuần.** Chart chỉ có ~100 vị trí, nên `WeeklyHotSoundJob` gộp 3 nguồn:
1. 100 dòng chart của run thứ 2.
2. Bài mới từ các lần bấm nút trong tuần.
3. **Sound ứng viên từ kho video**: các `music_id` xuất hiện trong ≥3 video US của tuần. Nguồn này miễn phí vì đi kèm dữ liệu video.

Xếp theo `sound_score` rồi lấy **top 150** vào `weekly_hot_sound`. Bài nào có trong chart được thêm điểm. Bài chỉ đến từ kho video có nhãn `source=video_usage`.

### 3.3 Actor video: nextgensda/tiktok-scraper (nguồn chính cho video)
- Trang actor: https://apify.com/nextgensda/tiktok-scraper
- Giá: **$0.18/1,000 video** + $0.001 mỗi lần chạy. Trả ~110–120 video mỗi từ khóa.
- Input có: `hashtags`, `searches`, `sounds`, `region` (mặc định US), `postedWithinDays` (0/1/7/30/90/180), `sortBy`, `maxItems`, `outputFormat` (`native|clockworks|apidojo`).
- **Run hằng tuần** (sau khi có seed), chia ngân sách:
  - **~70% theo hashtag/từ khóa** (~20 seed):
    ```json
    {"hashtags":["fyp…"],"searches":["…"],"region":"US","postedWithinDays":7,"sortBy":"popular","maxItems":2200,"outputFormat":"native"}
    ```
  - **~30% theo sound hot** (top 10 bài của tuần → video US đang dùng bài đó). Vừa có video trend, vừa nối được video với nhạc:
    ```json
    {"sounds":["<music_id/url>"],"region":"US","postedWithinDays":7,"maxItems":900}
    ```
- **Nút bấm "Lấy thêm video"** (theo một hashtag, từ khóa hoặc sound) dùng cùng input với `maxItems=100`, ~$0.02 mỗi lần.
- **Lưu ý:**
  - **Không có số follower và không có trường region của từng video.** Nên `us_confidence` chỉ ở mức trung bình (theo bộ lọc danh mục US), và điểm số không dùng `creator_lift`.
  - Actor còn ít người dùng. Kiểm tra kỹ trong tuần chạy thử. Thử `outputFormat=clockworks` để xem có thêm trường nào không.
- **Không chọn:**
  - apidojo (https://apify.com/apidojo/tiktok-scraper-api): chất lượng tốt (5.0 sao, có follower), nhưng **gói Free chỉ là bản demo: 5 run/tháng, 10 kết quả/run**.
  - clockworks: $3.70/1,000 trên gói Free, gấp 20 lần nextgensda.
  - benthepythondev sau 21/12: $3/1,000.

### 3.4 Actor chỉ dùng cho tuần chạy thử: benthepythondev/tiktok-trending-videos-scraper
- Trang actor: https://apify.com/benthepythondev/tiktok-trending-videos-scraper
- Đọc **feed Explore US** qua IP US. Có `is_ad`, `music_id`, `author_followers`, `engagement_rate`, cùng bản ghi `TRENDS` liệt kê sound, hashtag và creator lặp lại nhiều.
- Giá **$0.80/1,000 đến 21/12/2026**, sau đó $3.00.
- Input:
  ```json
  {"countries":["US"],"categories":["All"],"maxVideosPerFeed":150}
  ```
- Dùng để (1) so tỉ lệ US và chất lượng hook với nextgensda, (2) lấy seed ban đầu từ bản ghi `TRENDS`. **Tắt sau 21/12.**

### 3.5 Seed (hashtag/từ khóa) khi không có Discovery API
1. **Hashtag trend Creative Center, TỰ ĐỘNG (từ Bước 4):** `HashtagTrendJob` gọi actor `khadinakbar~tiktok-trending-hashtags-scraper` (`fullRankings=true`, US, 7 ngày, 30 hashtag, ~$0.06/tuần), chạy đầu chuỗi hằng tuần → `seed` (Source=CreativeCenter). Trang gốc: https://ads.tiktok.com/business/creativecenter/inspiration/popular/hashtag/pc/en. Nhập tay (`POST /api/seeds/import`) vẫn dùng được để THÊM chủ đề riêng; seed tay luôn ưu tiên.
2. **Seed từ bản ghi `TRENDS`** của benthepythondev (chỉ trong tuần thử).
3. **Seed tự sinh (snowball)** mỗi tuần: hashtag xuất hiện nhiều nhất trong 10% video điểm cao nhất, cộng hashtag có số video tăng nhanh tuần này so với tuần trước.
4. **Seed từ nhạc:** top 10 bài của `weekly_hot_sound` → input `sounds` của nextgensda.
5. *(Tùy chọn)* Nếu sau này TikTok Discovery API được duyệt (https://business-api.tiktok.com/portal/docs/discovery-api-overview/v1.3), viết thêm `DiscoverySeedSource` theo đúng interface `ISeedSource`. Không phải sửa chỗ nào khác.

### 3.6 Claude API (phân tích hook) và Embed Player
- Anthropic Console: https://console.anthropic.com. Tài liệu: https://docs.anthropic.com. Gọi `POST /v1/messages/batches` qua NuGet `Anthropic`. Model `claude-haiku-5-5` để phân loại, `claude-sonnet-5-5` để đặt tên cụm. Đặt giới hạn chi tiêu trong Console.
- TikTok Embed Player: https://developers.tiktok.com/docs/en/embed-player (iframe `https://www.tiktok.com/player/v1/{video_id}`).

### 3.7 Ngân sách $5/tháng: phân bổ và BudgetGuard
| Khoản | Khối lượng | $/tháng (ước tính) |
|---|---|---|
| khadinakbar chart hằng tuần | 4.33 × 100 dòng × $0.003 | **$1.30** |
| Nút "Lấy thêm nhạc hot mới" (`onlyNewSounds`) | ~10–20 lần × ~$0.03 | **≤ $0.50** (trần cứng) |
| nextgensda video hằng tuần | 4.33 × ~3,100 video × $0.00018 + phí run | **~$2.45** |
| Nút "Lấy thêm video" | ~10 lần × 100 video | **≤ $0.25** (trần cứng) |
| Dự phòng | | ~$0.50 |
| **Tổng Apify** | | **≤ $5.00** |
| *(Tháng 12)* benthepythondev tuần thử | ~2,500 video × $0.0008 | ~$2.00, nên trong tháng 12 giảm nextgensda tương ứng |
| Claude Haiku batch: phân tích sâu | ~250 video/tuần | ~$0.50 |
| Claude Haiku batch: metadata | ~2,500 video/tuần | ~$1.10 |
| Claude Sonnet: từ điển | 1 lần/tuần | ~$2–4 |

**Sản lượng dự kiến (ước tính, cần đo):**
- ~3,100 video thô/tuần. Sau khi lọc trùng, bài ảnh và quảng cáo còn **~2,000–2,800 video giữ lại/tuần**.
- **150 nhạc hot/tuần.**
- Nếu tuần thử cho thấy thiếu so với 3,000, có 3 cách:
  - (a) giảm số lần bấm nút để dồn tiền cho video;
  - (b) thêm EnsembleData free (50 unit/ngày, `country=us`) làm adapter thứ hai, $0;
  - (c) lên Apify Starter.

**BudgetGuard** (cấu hình trong `appsettings.json`):
```json
"Budget": { "Apify": { "MonthlyUsd": 4.6, "ReserveForWeeklyUsd": 3.9,
            "OnDemandSoundsMonthlyUsd": 0.5, "OnDemandVideosMonthlyUsd": 0.25,
            "SoundRefreshCooldownHours": 6 },
            "Anthropic": { "MonthlyUsd": 8 } }
```
- Trước mỗi run: `spent = SUM(ingest_run.cost_usd)` của tháng, tính thêm chi phí ước tính `maxItems × giá`.
- **Job từ nút bấm** bị từ chối (trả HTTP 409 kèm lý do) nếu vượt trần riêng hoặc chưa hết thời gian chờ. Thời gian chờ 6h, vì chart được cache 6h nên bấm sớm hơn không ra bài mới.
- **Job hằng tuần** luôn được giữ phần dự trữ.

**Tín hiệu US (`us_confidence`):** chart US của khadinakbar: cao. Explore US: trung bình–cao. nextgensda `region=US`: trung bình. Sound chỉ đến từ kho video: theo trung bình các video dùng nó.

---

## 4. Mô hình dữ liệu (PostgreSQL)

Gồm 3 schema. Tên bảng dạng snake_case (`EFCore.NamingConventions`).

**`raw`**
- `ingest_run(id, source, actor, trigger[weekly|manual|pilot], params jsonb, apify_run_id, dataset_id, started_at, finished_at, status, item_count, cost_usd, error, requested_by)`
- `vendor_payload(id, run_id, source, payload jsonb, observed_at)`: giữ 90 ngày.

**`core`**
- `seed(id, kind[hashtag|keyword|sound], value, source[manual|trends|snowball|hot_sound|discovery], rank, first_seen, last_used, is_active)`
- `author(id, unique_id, nickname, follower_count NULL, verified, updated_at)`
- `sound(music_id PK, title, author_name, is_original, is_commerce_music, has_commerce_right, duration_s, cover_key, spotify_id, apple_id, first_seen, last_seen)`
- `sound_chart_entry(chart[top50|viral50], observed_at, rank, prev_rank, rank_change, is_new, usage_count, usage_gain, music_id, run_id)`: partition theo tháng.
- `video(video_id PK, url, author_id, caption, duration_s, created_at_tiktok, music_id, is_ad, is_photo, us_confidence, cover_key, first_seen_at, last_seen_at)`
- `video_hashtag(video_id, tag)`, `video_source(video_id, source, seed_id, run_id, observed_at)`
- `video_snapshot(video_id, observed_at, plays, likes, comments, shares, saves, run_id)`: partition theo tháng.
- `media_asset(id, video_id, kind[mp4|audio|frame|cover], storage_key, bytes, sha256, created_at, delete_after)`

**`analytics`**
- `weekly_hot_sound(week, rank, music_id, sound_score, sources text[], best_chart_rank, us_video_count, is_commerce_music)`: **150 dòng mỗi tuần.**
- `video_analysis`, gồm:
  - định danh: `video_id`, `depth[metadata|full]`, `model`, `prompt_version`;
  - hook: `hook_type_primary`, `hook_types_secondary text[]`, `hook_text`, `hook_template`, `hook_modality`;
  - style: `format`, `shot_scale`, `pov`, `music_role`, `emotion`;
  - CTA và nội dung: `cta_type`, `product_category`;
  - đặc trưng tính được: `on_screen_text`, `transcript_0_3s`, `cuts_per_sec`, `speech_ratio`;
  - `confidence`, `raw_json jsonb`, `analyzed_at`.
- `hook_embedding(video_id, model, embedding vector(384))` + HNSW
- `hook_cluster(id, week, label, description, template, size, trend_score, umap_x, umap_y)`, `hook_cluster_member`
- `style_dictionary_entry(id, kind[hook|format|pacing|sound_pairing], slug, name, definition_vi, template, do_list, dont_list, example_video_ids text[], suggested_music_ids text[], trend_score, updated_at)`: **sản phẩm cho người làm video.**
- Materialized view: `mv_video_score_weekly`, `mv_sound_usage_weekly`, `mv_hashtag_weekly`.

**Công thức điểm** (đề xuất, chỉnh theo số liệu thật):
- `velocity = plays / giờ_tuổi` lúc thu. Nếu video được thấy lại ở tuần sau thì dùng `Δplays/Δgiờ`.
- `engagement = (likes + 2·comments + 3·shares + 3·saves) / plays`
- `video_score` = z-score trong nhóm cùng tuần của `0.6·log(velocity) + 0.4·engagement`. Không dùng `creator_lift` vì nextgensda không có follower.
- `sound_score = 3·[có trong chart] + 2·(101 − best_rank)/100 + log(1 + us_video_count) + [is_new]`

---

## 5. Lịch job (Hangfire), giờ US Eastern

**Chuỗi hằng tuần, thứ 2 07:00.** Recurring job `WeeklyPipeline` dùng `ContinueJobWith` để nối các bước:

| # | Job | Làm gì |
|---|---|---|
| 0 | `HashtagTrendJob` | Creative Center top 30 hashtag US 7 ngày → `seed` (bỏ qua nếu đã lấy trong 6 ngày) |
| 1 | `SoundChartJob` | khadinakbar run hằng tuần → `sound`, `sound_chart_entry` |
| 2 | `SeedRefreshJob` | (Bước 5) snowball: hashtag của video điểm cao → seed. Việc chọn ~20 seed + 10 sound hiện do `VideoCollectPlanner` làm |
| 3 | `VideoCollectJob` | nextgensda (1 run gộp mọi kênh) → raw → chuẩn hóa → upsert theo lô, lọc trùng → `video_source`, `video_snapshot` |
| 4 | `CoverCopyJob` | Chép ảnh bìa về MinIO ngay, trước khi link `x-expires` hết hạn |
| 5 | `ScoreJob` | `REFRESH MATERIALIZED VIEW CONCURRENTLY …` |
| 6 | `WeeklyHotSoundJob` | Chart + bài mới từ nút bấm + sound từ kho video → **top 150** vào `weekly_hot_sound` |
| 7 | `MediaDownloadJob` | ~250 video top 10% → tải MP4 **ngay** từ link trong output (miễn phí; link hết hạn ≤48h, cần header). Lỗi thì bỏ qua và đánh dấu, không trả thêm tiền |
| 8 | `AnalyzeFullJob` + `AnalyzeMetadataJob` | ffmpeg + Whisper → gửi Claude Batch (top 10% đủ sâu; 90% còn lại chỉ metadata) |

**Job khác:**
- `BatchPollJob`: mỗi 15 phút, lấy kết quả batch Claude.
- `DictionaryJob`: thứ 4 08:00 (khi batch đã xong). Chạy `analysis/cluster.py` → Sonnet viết mục từ điển.
- `RetentionJob`: hằng ngày. Xóa MP4 quá 30 ngày, xóa raw quá 90 ngày.

**Job theo yêu cầu (nút bấm, `BackgroundJob.Enqueue`):**
- `RefreshHotSoundsJob`: khadinakbar `onlyNewSounds=true` → upsert → tính lại phần `weekly_hot_sound` của tuần hiện tại → trả về danh sách bài mới.
- `CollectSeedJob(kind, value)`: nextgensda `maxItems=100` cho 1 hashtag, từ khóa hoặc sound.
- `RunWeeklyNow`: chạy cả chuỗi ngay (chỉ admin, có hộp xác nhận chi phí).

---

## 6. Kế hoạch từng bước (mỗi bước: làm gì → tại sao → kiểm tra)

### Bước 0: Chuẩn bị (hôm nay)
1. Đăng ký **Apify Free** và **Anthropic Console**. Đặt giới hạn chi tiêu trên Anthropic.
2. Vào trang 3 actor (mục 3.2–3.4) → tab *Input* → bấm **Start** thử bằng tay với `maxItems` nhỏ (10–20) để xem output thật. Tốn vài cent. Lưu JSON mẫu vào `docs/samples/`. **Đây là cách hiểu actor nhanh nhất** trước khi viết code.
3. Cài: Docker Desktop, .NET 10 SDK, Node 24 + pnpm (`corepack enable`), `brew install ffmpeg`, `uv`, `dotnet tool install -g dotnet-ef`.
4. **Repo GitHub của dự án:** https://github.com/NguyenHoangDuy15/kbt-music-hook-trend-store (nhánh `main`). Chạy trong `/Users/hoangduy/Downloads/collect-music-hook-trend`, theo đúng lệnh người dùng đưa:
   ```bash
   echo "# kbt-music-hook-trend-store" >> README.md
   git init
   git add README.md
   git commit -m "first commit"
   git branch -M main
   git remote add origin https://github.com/NguyenHoangDuy15/kbt-music-hook-trend-store.git
   git push -u origin main
   ```
   Commit không có dòng Claude. Nếu `git push` hỏi đăng nhập, người dùng tự xác thực (`gh auth login` hoặc token).
   Tiếp theo, thêm `.gitignore` chặn `.env`, `**/appsettings.*.local.json`, `pgdata/`, `minio-data/`, `*.mp4`, `bin/`, `obj/`, `node_modules/`, `.venv/`.

### Bước 1: Hạ tầng Docker
`docker-compose.yml`:
- `postgres` (`pgvector/pgvector:pg17`, volume, healthcheck);
- `minio` + `minio/mc` (tạo bucket `trendhub-media`);
- `metabase`.

`db/init/01-extensions.sql`:
- `CREATE EXTENSION vector; CREATE EXTENSION pg_trgm;`
- 3 role: `trendhub_owner` (migration), `trendhub_app` (app), `trendhub_ro` (Metabase).

`.env.example`.

Tại sao tách role: lên server giữ nguyên mô hình phân quyền, và Metabase không xóa được dữ liệu.

✅ `docker compose up -d` → `psql -c "\dx"` thấy `vector`; vào được `localhost:9001` (MinIO) và `localhost:3000` (Metabase).

### Bước 2: Khung solution .NET
```
backend/TrendHub.sln
  src/TrendHub.Domain          entity + enum (HookType, VideoFormat, SoundChart…)
  src/TrendHub.Application     interface: ISoundSource, IVideoSource, ISeedSource, IMediaStore,
                               IHookAnalyzer, IBudgetGuard; DTO VideoRecord/SoundRecord; use case
  src/TrendHub.Infrastructure  Persistence/ (DbContext, migrations, BulkUpsert)
                               Apify/ (ApifyClient + KhadinakbarSoundSource, NextgensdaVideoSource,
                                       BenthepythondevVideoSource) ; Budget/ ; Storage/S3MediaStore
                               Analysis/ (FfmpegExtractor, WhisperTranscriber, ClaudeHookAnalyzer)
  src/TrendHub.Worker          Hangfire server + Jobs/ + dashboard /hangfire
  src/TrendHub.Api             Minimal API + OpenAPI + Scalar /scalar (+ Hangfire client để enqueue)
  tests/TrendHub.Tests         xUnit + Testcontainers.PostgreSql + mapper test từ docs/samples/*.json
```
**Cấu hình để đổi DB:**
- `ConnectionStrings__Trends` (user `trendhub_app`) và `ConnectionStrings__Migrator` (user owner, kết nối trực tiếp, dùng cho cả Hangfire).
- Local: `SSL Mode=Disable`. Server: `SSL Mode=VerifyFull;Root Certificate=…`. Qua PgBouncer: `No Reset On Close=true`.
- Dùng `NpgsqlDataSourceBuilder().UseVector()`.

✅ `dotnet build`; `dotnet ef migrations add Init`; `dotnet ef migrations bundle` → `./efbundle --connection "$Migrator"` → các bảng xuất hiện.

### Bước 3: ApifyClient + BudgetGuard + nguồn nhạc (chạy từ đầu đến cuối)
1. `ApifyClient`: `StartRunAsync(actorId, input, maxItems)` (không retry), `WaitAsync(runId)` (poll `waitForFinish=60`), `GetItemsAsync<T>(datasetId)` (phân trang 1,000), `GetRunCostAsync`.
2. `BudgetGuard.EnsureCanSpend(trigger, estimateUsd)`. Kiểm thử bằng unit test.
3. `KhadinakbarSoundSource` → `SoundRecord` → upsert `sound` + insert `sound_chart_entry`.
4. `SoundChartJob` → đăng ký recurring.

Tại sao bắt đầu từ nhạc: rẻ nhất (~$0.30), output nhỏ, nên kiểm tra được cả pipeline (raw → chuẩn hóa → DB → chi phí) nhanh nhất.

✅ Bấm *Trigger now* trên `/hangfire` → `sound_chart_entry` có ~100 dòng → `ingest_run.cost_usd` ≈ $0.30, khớp với Apify Console.

### Bước 4: Nguồn video + lọc trùng
1. `NextgensdaVideoSource` (mapper viết theo `docs/samples/nextgensda.json`).
2. `BulkUpsert`: COPY vào `tmp_video` → `INSERT … ON CONFLICT (video_id) DO UPDATE SET last_seen_at = …` → ghi snapshot.
3. Loại `is_photo` và `is_ad` (gắn cờ, không xóa).
4. `SeedRefreshJob`, `VideoCollectJob`, `CoverCopyJob`, nối chuỗi `WeeklyPipeline`.

✅ Chạy chuỗi 2 lần liên tiếp → số dòng `core.video` không tăng gấp đôi. `SELECT source, count(*) FROM core.video_source GROUP BY 1` có số liệu đúng.

### Bước 5: Điểm số, 150 nhạc hot, API
- Materialized view + `ScoreJob` + `WeeklyHotSoundJob`.
- Endpoint:
  - `/api/stats/overview`: số video, nhạc, seed; ngày chạy gần nhất; **chi phí Apify tháng này / $5**; tỉ lệ ảnh, quảng cáo.
  - `/api/catalog`: các bảng, số dòng, cột, độ tươi, tức "kho có gì".
  - `/api/videos?…` (lọc tuần, hashtag, hook_type, format, music_id, min_score), `/api/videos/{id}`, `/api/videos/{id}/similar`
  - `/api/sounds/hot?week=` (150 bài), `/api/sounds?…`, `/api/sounds/{id}` (lịch sử hạng, video dùng bài), `/api/sounds/hot/export.csv`
  - **`POST /api/sounds/refresh`** → BudgetGuard và cooldown → `BackgroundJob.Enqueue<RefreshHotSoundsJob>` → `202 {jobId, estimateUsd}` hoặc `409 {reason, nextAllowedAt}`
  - **`POST /api/collect`** `{kind, value}` → enqueue `CollectSeedJob`
  - `GET /api/jobs/{jobId}` → trạng thái và kết quả (ví dụ `{newSounds: 7, costUsd: 0.02}`)
  - `/api/hashtags/top`, `/api/stats/heatmap`, `/api/dictionary`, `/api/dictionary/{slug}`, `/api/hooks/map`, `/api/runs`, `POST /api/seeds/import`
- Sinh `backend/openapi.json` khi build.

✅ Gọi thử trên `/scalar`. Bấm `POST /api/sounds/refresh` 2 lần liền → lần 2 trả `409` (đang trong thời gian chờ).

### Bước 6: Frontend
```
frontend/src/routes/
  index.tsx            Tổng quan: KPI, thanh "Apify $x.xx / $5", line video/tuần, tỉ lệ US
  catalog.tsx          "Kho có gì": bảng, cột, số dòng, độ tươi, link Metabase
  sounds/index.tsx     Tab "Hot 150 tuần này" (mặc định) | "Tất cả"; cờ thương mại;
                       NÚT "Lấy thêm nhạc hot mới" → dialog hiện chi phí ước tính → poll job →
                       toast "Đã thêm N bài mới" + đánh dấu NEW; xuất CSV
  sounds/$id.tsx       Line hạng theo tuần, số video US dùng bài, video mẫu (embed)
  videos/index.tsx     Bảng video (server-side), bộ lọc, scatter view×engagement
                       + NÚT "Lấy thêm video" (nhập hashtag/từ khóa/chọn sound)
  videos/$id.tsx       Embed Player, thẻ phân tích hook, video tương tự
  hashtags.tsx         Treemap, heatmap giờ×thứ
  dictionary/index.tsx Thẻ hook/format: template, ví dụ, nhạc gợi ý, trend_score; word cloud
  dictionary/map.tsx   Bản đồ UMAP các hook (scatter theo cụm, click mở video)
  runs.tsx             Lịch sử run: trigger (weekly/manual), số dòng, chi phí, lỗi
```
Nút bị vô hiệu kèm tooltip "Chờ đến HH:mm" khi API trả `409`. Vite proxy `/api` → `localhost:5080`.

✅ `pnpm dev` → mọi trang có dữ liệu thật. Bấm nút nhạc → thấy toast và bài mới trong bảng. `pnpm build` không lỗi type.

### Bước 7: Phân tích media + hook
1. `MediaDownloadJob` → MinIO `videos/{yyyy}/{ww}/{id}.mp4`.
2. `FfmpegExtractor`: 6 khung hình trong 0–3s (scale 504×896), audio 16kHz, `scdet` để đếm cắt cảnh → nhóm chậm/vừa/nhanh.
3. `WhisperTranscriber` (Whisper.net `base.en`, CoreML).
4. `ClaudeHookAnalyzer`:
   - system prompt chứa **taxonomy** (định nghĩa + ví dụ + "other"), đánh dấu prompt caching;
   - ảnh trước, rồi transcript, caption, hashtag, sound, cờ original;
   - ép output theo JSON schema (tool use) → Message Batches → lưu `prompt_version`.
5. Claude vision tự đọc chữ trên màn hình, nên không cần OCR riêng.

**Taxonomy khởi đầu:**
- **Hook lời nói:** question, bold_claim, curiosity_gap, callout_stop_scroll, pov, how_to_promise, list_number, storytime, result_first, consequence_reveal, myth_bust, challenge_test.
- **Hook hình ảnh:** before_after, pattern_interrupt, product_reveal, asmr_closeup, reaction_face, text_overlay_only.
- **Hook âm thanh:** trend_sound_lipsync, duet_stitch.
- **Format:** talking_head, voiceover_broll, green_screen, duet, stitch, slideshow, skit, asmr, tutorial_demo, vlog, screen_record, lipsync_dance, interview_street.

✅ Chạy 20 video → đọc tay JSON → chỉnh prompt. Tự gắn nhãn 50 video để đo độ chính xác. Chi phí trong Console khoảng $0.43/1,000.

### Bước 8: Từ điển style
1. `cluster.py`: embed `hook_text + template` → UMAP (2D để vẽ, ~10D để gom cụm) → HDBSCAN → `hook_cluster`.
2. `DictionaryJob`: gửi mỗi cụm (10 ví dụ + số liệu) cho Sonnet → `name`, `definition_vi`, `template [..]`, do/don't.
3. Ghép nhạc gợi ý từ `weekly_hot_sound` dùng nhiều trong cụm, **ưu tiên `has_commerce_right`** (xem mục 7).
4. `GET /api/dictionary/export?format=json|md`.

✅ `/dictionary` có ≥15 mục, mỗi mục ≥3 ví dụ xem được.

### Bước 9: Tuần chạy thử (bắt đầu **trước 21/12/2026**)
- Chạy benthepythondev (~2,500 video Explore US, ~$2) **song song** với chuỗi hằng tuần thu nhỏ (nextgensda ~1,500 video + khadinakbar).
- Dashboard "Pilot" trên Metabase (`docs/pilot-metrics.sql`) đo:
  1. Số video không trùng mỗi seed của nextgensda.
  2. Tỉ lệ giữ lại thật.
  3. Tỉ lệ US: so sánh Explore với nextgensda bằng ngôn ngữ caption và cờ US.
  4. Tỉ lệ bài ảnh và quảng cáo.
  5. Số bài mới mỗi lần bấm `onlyNewSounds`.
  6. Số sound đủ ≥3 video US mỗi tuần.
  7. Tỉ lệ tải MP4 trực tiếp thành công.
  8. Số MB trung bình mỗi MP4.
- → Chỉnh `maxItems`, số seed và trần ngân sách nút bấm cho tháng 1.

### Bước 10: Chuyển lên server DB
1. Tạo Postgres 17 managed → bật `vector`, `pg_trgm` → tạo 3 role.
2. `pg_dump -Fc` → `pg_restore` (hoặc chạy `efbundle` nếu DB trống).
3. Đổi `ConnectionStrings__*` (VerifyFull) và `S3__ServiceUrl` (R2). Không sửa code.
4. `dotnet publish /t:PublishContainer` cho Api/Worker. Frontend build tĩnh.

✅ Chạy `dotnet test` với connection string của server.

---

## 7. Pháp lý: những gì thiết kế đã tính tới
- Điều khoản TikTok US (15/7/2026) cấm trích xuất tự động khi chưa có chấp thuận bằng văn bản. Mọi actor Apify đều là scraping, tức vùng xám. Trách nhiệm tuân thủ được vendor đẩy về khách hàng. **Cần cố vấn pháp lý xem lại trước khi dùng cho thương mại.**
- MP4, khung hình, transcript chỉ để **phân tích nội bộ**, tự xóa sau 30 ngày. Giao diện xem video qua **Embed Player chính thức**.
- Nhạc: từ điển chỉ *gợi ý tên bài*, ưu tiên `has_commerce_right`. **Lưu ý từ dữ liệu thật (11/12/2026):** `is_commerce_music=true` có ở cả Mariah Carey, Kanye West và Travis Scott. Vì vậy nhiều khả năng cờ này chỉ nghĩa là "bản thu âm thương mại có bản quyền", **không** phải "được phép dùng cho quảng cáo". Cờ đáng tin hơn là `has_commerce_right` (8/87 bài, chủ yếu của nghệ sĩ nhỏ). Cả hai cờ đều chưa được xác minh: phải tìm lại bài trong thư viện CML trước khi dùng. Khi làm video thương mại, chọn bài trong app (thư viện CML). Không ghép file audio đã tải vào video. Original sound không có giấy phép thương mại.
- Không nối tài khoản TikTok của công ty vào scraper. **Không mở nhiều tài khoản Apify để cộng dồn $5 miễn phí** (vi phạm điều khoản).

## 8. File quan trọng
- `docker-compose.yml`, `.env.example`, `db/init/01-extensions.sql`, `seeds.csv`
- `backend/src/TrendHub.Infrastructure/Apify/{ApifyClient,KhadinakbarSoundSource,NextgensdaVideoSource,BenthepythondevVideoSource}.cs`
- `backend/src/TrendHub.Infrastructure/Budget/BudgetGuard.cs`, `…/Persistence/{TrendHubDbContext,BulkUpsert}.cs`
- `backend/src/TrendHub.Infrastructure/Analysis/{FfmpegExtractor,WhisperTranscriber,ClaudeHookAnalyzer}.cs`
- `backend/src/TrendHub.Worker/Jobs/{WeeklyPipeline,SoundChartJob,VideoCollectJob,WeeklyHotSoundJob,RefreshHotSoundsJob,CollectSeedJob,…}.cs`
- `backend/src/TrendHub.Api/Endpoints/{Sounds,Videos,Collect,Jobs,Catalog,Dictionary}Endpoints.cs`
- `analysis/cluster.py`, `frontend/src/routes/**`, `docs/research/*.md`, `docs/samples/*.json`, `docs/pilot-metrics.sql`

## 9. Kiểm thử end-to-end
1. `docker compose up -d` → các container healthy → `./efbundle` → có schema.
2. `dotnet run` Worker → *Trigger* `WeeklyPipeline` trên `/hangfire` → cả chuỗi xanh.
3. SQL:
   - `weekly_hot_sound` có 150 dòng tuần này;
   - `core.video` có hàng nghìn dòng, không trùng;
   - `SUM(cost_usd)` của tháng ≤ $5 và khớp Apify Console.
4. `dotnet run` Api → `/scalar` OK. `POST /api/sounds/refresh` → 202, rồi bấm lại → 409.
5. `pnpm dev` → trang Nhạc: bấm "Lấy thêm nhạc hot mới" → toast + dòng NEW. Trang Video, Từ điển, Bản đồ có dữ liệu. Embed phát được.
6. `AnalyzeFullJob` với 20 video → JSON hợp lệ.
7. `dotnet test` (Testcontainers + mapper test bằng mẫu JSON thật), `pnpm test`, 1 Playwright smoke test bấm nút nhạc (mock API).

## 10. Quy tắc Git cho repo này
- Commit message và mô tả PR **không** chứa `Co-Authored-By: Claude …` và **không** chứa "🤖 Generated with Claude Code". Commit chỉ đứng tên người dùng.
- Claude chỉ commit/push khi người dùng yêu cầu. Trước khi commit, kiểm tra `.gitignore` (secret, dữ liệu, MP4).
- Khi bắt đầu triển khai, lưu quy tắc này vào bộ nhớ của Claude cho các phiên sau.

## 12. Cách triển khai: vừa làm vừa hướng dẫn
Người dùng muốn hiểu sâu từng phần, nên mỗi bước ở mục 6 làm theo đúng một vòng sau:
1. **Giải thích trước khi làm** (trong chat): bước này giải quyết việc gì, đặt ở đâu trong kiến trúc, dùng công cụ gì và tại sao (dẫn lại bảng ở mục 2).
2. **Làm theo từng phần nhỏ.** Sau mỗi file hoặc nhóm file quan trọng, giải thích từng khối code: nó làm gì và nếu bỏ đi thì chuyện gì xảy ra.
3. **Ghi lại thành tài liệu học** trong repo: `docs/guide/NN-ten-buoc.md` (ví dụ `01-docker-postgres.md`, `02-dotnet-solution.md`, `03-apify-client-budget.md`…), gồm:
   - mục tiêu;
   - khái niệm cần biết (ví dụ: Docker volume, EF migration, Hangfire continuation, dấu `~` trong actor ID của Apify);
   - lệnh đã chạy;
   - sơ đồ luồng dữ liệu của bước;
   - cách tự kiểm tra;
   - lỗi hay gặp và cách sửa;
   - bài tập nhỏ để người dùng tự thử.
4. **Chạy kiểm tra** (✅ của bước) và cho người dùng xem kết quả thật: output lệnh, câu SQL, ảnh màn hình trang.
5. **Commit theo bước.** Message dạng `step-NN: …`, không có dòng Claude. **Dừng lại để người dùng xem**, rồi mới push và sang bước tiếp theo. Push lên GitHub là việc đưa ra ngoài, nên chỉ push khi người dùng đồng ý.

Thứ tự thực hiện: Bước 0 (repo + công cụ) → 1 (Docker) → 2 (.NET skeleton + DB) → 3 (Apify + BudgetGuard + nhạc) → 4 (video) → 5 (điểm số + API + nút bấm) → 6 (frontend) → 7 (phân tích hook) → 8 (từ điển) → 9 (tuần chạy thử) → 10 (server DB, khi cần).

Những bước cần người dùng tự làm (Claude hướng dẫn, không tự làm): tạo tài khoản Apify/Anthropic, dán token vào `dotnet user-secrets`, đăng nhập GitHub khi push, bấm Start actor thử ở Bước 0.

## 11. Điểm chưa xác minh (đo trong tuần chạy thử)
- Tên chính xác của các trường output và định dạng input `sounds` của nextgensda (chạy thử tay ở Bước 0).
- `onlyNewSounds` của khadinakbar tính phí thế nào (trang actor ghi là "free monitor").
- ~~Output của nextgensda có link tải MP4 không~~: có (`videoPlayUrl`, 11/12/2026). Còn chưa rõ link sống được bao lâu: link ~2 giờ tuổi vẫn tải được.
- Đường dẫn REST là `/v2/acts/` hay `/v2/actors/` (thử cả hai).
- ~~API lấy word timestamp của Whisper.net~~: không cần; nghe 5 giây đầu và dùng mốc thời gian của từng đoạn.

---

## Nhật ký thay đổi khi triển khai
| Bước | Thay đổi so với plan | Lý do |
|---|---|---|
| 1 | MinIO → **RustFS 1.0.7** | MinIO ngừng phát hành image Docker (`docker pull minio/minio` lỗi). RustFS: Apache-2.0, API S3 |
| 2 | `TrendHub.sln` → `TrendHub.slnx` | Định dạng solution mặc định của .NET 10 |
| 2 | Chưa chia partition `video_snapshot`/`sound_chart_entry` | ~150k dòng/năm, index thường đủ; partition khi lên hàng chục triệu dòng |
| 2 | Ghim EF Core 10.0.16 + transitive pinning | Tránh lệch phiên bản gián tiếp (lỗi CS1705) |
| 3 | Job Hangfire đặt ở `Infrastructure/Jobs` (không ở Worker) | Api cần enqueue job theo kiểu (nút bấm), Worker chạy — cả 2 cùng tham chiếu Infrastructure |
| 3 | Đường dẫn Apify `/v2/actors/{user~actor}/runs` + `maxTotalChargeUsd` | Theo tài liệu API v2; trần chi phí phía Apify là lớp bảo vệ thứ 2 |
| 3 | Bỏ `ReserveForWeeklyUsd` | Trần riêng của nút bấm ($0.5 + $0.25) đã ngầm giữ phần cho job tuần |
| 3 | Ghim Newtonsoft.Json 13.0.4 | Hangfire kéo 11.0.1 có lỗ hổng High (GHSA-5crp-9r3c-p9vr) |
| 3 | Gửi `maxSounds` + **1 run mỗi chart** (Top 50, Viral 50) | Mặc định actor 25 bài; trong 1 run actor bỏ trùng bài giữa 2 chart → mất hạng Viral 50 của 13 bài |
| 3 | Giá chart thật ≈ $0.0009/dòng (~$0.09/tuần) | Vẫn ước tính $3/1,000 cho BudgetGuard để dư an toàn |
| 4 | Hashtag **tìm như từ khóa**, không dùng feed hashtag | Feed hashtag của nextgensda là "top mọi thời đại" (#fyp: video 2022, #outfit: 2020) |
| 4 | Chia video: ~50% từ khóa · ~20% feed For You US (`feedItems`) · ~30% nhạc hot | Thay 70% hashtag / 30% sound; `feedItems` có trong input schema thật |
| 4 | `sortBy` = `likes` (không có `popular`); `maxItemsPerSearch` / `maxItemsPerSound` | Theo input schema thật của actor |
| 4 | Lọc ngày trong code (`KeepMaxAgeDays` = 14) | `postedWithinDays` chỉ áp cho tìm từ khóa |
| 4 | Thêm cờ `video.is_branded`, cột `video_source.channel` | `isAd` không bắt video hợp tác (#jcppartner); đo kênh nào cho video tốt |
| 4 | Trần Apify tối thiểu $0.50/run với nextgensda | Lỗi thật khi chạy mẫu; chi phí thật giới hạn bằng `maxItems` |
| 4 | Upsert bằng EF theo lô 1,000 id thay vì COPY + tmp table | ~3,100 video/tuần: EF đủ nhanh, code đơn giản hơn; chuyển COPY khi lên hàng chục nghìn/tuần |
| 4 | `SeedRefreshJob` (snowball) và `CoverCopyJob` dời sang Bước 5 / 6 | Snowball cần điểm video (Bước 5); ảnh bìa chỉ cần khi có frontend (Bước 6) |
| 4 | Thêm `HashtagTrendJob` (khadinakbar trending hashtags, `fullRankings`) đầu chuỗi, nối bằng `OnAnyFinishedState` | Thay việc chép tay Creative Center mỗi tuần; ~$0.06/tuần; lỗi không chặn job video |
| 4 | Seed hashtag xếp rising → peaking → fading; bỏ `is_promoted` và hashtag thương mại (`tiktokshop*`) | Bắt trend sớm; #tiktokshopholidayhaul đứng hạng 1 bảng thật 11/12 |
| 4 | Video: `StartAsync` lưu `apify_run_id` trước khi chờ; chờ tối đa 90 phút; `POST /api/ingest/videos/import` nhập lại run | Lần chạy thật: Worker treo khi chờ, run Apify vẫn xong và tính tiền |
| 4 | Job video gặp `ingest_run` "Running" có `apify_run_id` → nối lại, không mở run mới | Hangfire tự chạy lại job dở khi Worker khởi động lại (`AutomaticRetry(0)` không chặn) → đã tốn 1 run $0.14 ngoài kế hoạch |
| 4 | Số thật tuần đầu: 844 dòng/run, giữ 359 (từ khóa 285 · nhạc 71/551 · feed 3/8), $0.15/run | Ước tính $0.57 dựa trên số xin tối đa; feed và nhạc cần chỉnh ở Bước 5 |
| 5 | `FeedItems` = 0 (tắt feed For You), `KeywordSeeds` = 30 | Số thật Bước 4: feed 600 → 8 video; mỗi hashtag chỉ ~14 video |
| 5 | Bảng thường `analytics.video_score_weekly` thay cho `mv_video_score_weekly`; bỏ `mv_sound_usage_weekly` / `mv_hashtag_weekly` (tính trực tiếp trong API) | Role app không REFRESH được materialized view của owner; bảng giữ lịch sử từng tuần, test được |
| 5 | Điểm video = 0.6·z(ln(1+velocity)) + 0.4·z(engagement); velocity Δ chỉ khi snapshot cũ cách ≥ 12h; engagement chặn ở 1 | Công thức gốc làm engagement gần như vô tác dụng (khác thang đo); 2 lần chạy cách vài phút cho Δ vô nghĩa |
| 5 | Nhạc hot chỉ đếm video `eligible` (không quảng cáo, không thương hiệu) | Lần chạy thật: nhạc của tài khoản TikTok Shop lọt top 150 |
| 5 | Job video ghi luôn bài nhạc vào `core.sound`; migration lấy lại tên bài từ raw | Trước đó 338/346 bài video dùng không có tên |
| 5 | Snowball: top 10% (≥ 30 video), hashtag ở ≥ 3 video, tối đa 10 seed, bỏ hashtag chung chung | Lần chạy thật: grinch, edit, christmas, gta6 |
| 5 | Endpoint similar / hook / dictionary / heatmap / hooks map dời sang Bước 7–8 | Cần dữ liệu phân tích hook |
| 5 | Thêm `POST /api/analytics/recompute`, `GET /api/runs` dùng cho vận hành | Tính lại điểm miễn phí khi đổi công thức |
| 6 | Lint bằng **oxlint** (mặc định của template Vite 8) thay cho Biome | Ít cấu hình hơn, đủ luật React |
| 6 | `openapi-typescript` chạy qua `pnpm dlx` với TypeScript 5.9 | TypeScript 7 (bản Go) không còn API JavaScript mà công cụ cần; dự án vẫn kiểm tra type bằng TS 7 |
| 6 | `NumberHandling = Strict` cho JSON của API | Mặc định OpenAPI ghi số là `number \| string` |
| 6 | Thêm `GET /api/sounds/refresh`, `GET /api/collect/check` (xem trước nút bấm) | Khóa nút + hiện chi phí ước tính trước khi bấm |
| 6 | Ảnh bìa: chọn `videoDynamicCover` khi `videoCover` là HEIC; thu nhỏ JPEG 360px bằng SkiaSharp | Lần chạy thật: 422/433 ảnh bìa là HEIC, Chrome không xem được; đổi đuôi link → 403 |
| 6 | Heatmap thứ × giờ làm ngay ở Bước 6 (`GET /api/videos/heatmap`) | Chỉ cần giờ đăng, không cần phân tích hook |
| 6 | Nút "Lấy thêm video" nối thêm job chấm điểm + nhạc hot + ảnh bìa | Bảng video đọc từ điểm tuần → không chấm thì video mới không hiện |
| 6 | Chưa làm Playwright, chưa có "tỉ lệ US" trên Tổng quan | Playwright để Bước 9; chưa có dữ liệu `us_confidence` |
| 7 | Bước 7 chia 2 phần: làm trước phần miễn phí (tải MP4, ffmpeg, Whisper) + "ổ cắm" `IHookAnalyzer`; AI phân loại chờ chọn nhà cung cấp | Claude API cần nạp credit trả trước (~$5); đang cân nhắc AI khác (Gemini…) với leader |
| 7 | Lời dặn, khuôn JSON, bộ nhãn dùng chung (`HookPrompt`, `HookTaxonomy`) cho mọi AI; structured outputs thay cho ép tool use | Đổi AI không đổi kết quả mong đợi → so độ chính xác được; model mới không cho ép `tool_choice` |
| 7 | Link MP4 = `videoPlayUrl` (lưu `core.video.play_url`), không phải `videoDownloadUrl` | Thử 20 video: play 18/20 ra video, download 9/20 lỗi |
| 7 | Gọi ffmpeg trực tiếp bằng `Process` thay cho FFMpegCore | 4 lệnh cố định, không cần thêm thư viện |
| 7 | Whisper nghe 5 giây đầu, `transcript03s` = câu bắt đầu trước giây 3; bỏ lời hát `♪` | Không cần timestamp từng từ; video nhép nhạc cho lời bài hát, không phải câu hook |
| 7 | Bảng mới `analytics.video_media_feature` (đặc trưng đo được), `analytics.video_label` (nhãn tay) | Kết quả miễn phí dùng được ngay khi chưa có AI; nhãn tay để đo % đúng |
| 7 | Ngưỡng nhịp: chậm < 0,15 ≤ vừa < 0,4 ≤ nhanh (lần cắt/giây) | 34 video thật: trung vị 0,17, 75% ≤ 0,38; ngưỡng đoán trước xếp 22/34 vào "chậm" |
| 7 | `RetentionJob` hằng ngày xoá MP4 + khung hình sau 30 ngày | 34 MP4 = 162 MB/tuần |
| 7 | Phích AI đầu tiên: Claude Haiku 5.5 (SDK `Anthropic`), structured outputs, effort low | Chạy thật 34 video: $0,0005/video, 0 lỗi; rẻ hơn ước tính 4 lần |
| 7 | Nút "Chạy AI phân loại" (`POST /api/analysis/classify?limit=N`) tách khỏi chuỗi tải/cắt | Thử từng ít video, thấy trước chi phí, thấy lý do lỗi ngay trên web |
| 8 | Mục từ điển chia theo **nhãn** (kiểu hook / format / nhịp, ≥ 3 video), không theo cụm HDBSCAN. Cụm chỉ dùng cho bản đồ hook | Slug ổn định giữa các tuần → so được kiểu nào đang lên; 34 video thật chỉ cho 3 cụm (quá thô để làm mục) |
| 8 | Embedding bằng `fastembed` (ONNX, bge-small-en-v1.5) thay `sentence-transformers`; Python chỉ đọc stdin / in stdout, không đụng DB | Không cần PyTorch ~1 GB; Python không cần chuỗi kết nối hay key |
| 8 | DictionaryJob nối ngay sau phân loại hook trong chuỗi thứ 2 (không phải job riêng thứ 4 08:00) | Chưa dùng Message Batches nên phân loại xong ngay; AI chỉ viết mục có bộ ví dụ mới (`example_key`) → chạy lại $0 |
| 8 | Thêm sổ chi phí AI `raw.llm_call` (1 dòng / lần gọi Claude, kể cả lỗi) + `/api/llm/usage` + khối "Chi phí Claude API" ở trang Lịch sử chạy; ghi bù 54 lần gọi Bước 7 ($0,016912) | Người dùng yêu cầu thống kê và lưu lịch sử dùng Claude |
