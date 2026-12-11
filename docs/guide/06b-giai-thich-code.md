# Bước 6: Giải thích code

> Hướng dẫn chạy và kết quả: [06-frontend.md](06-frontend.md).

## 1. Frontend: cấu trúc thư mục
```
frontend/
  vite.config.ts        plugin router + React + Tailwind; alias "@" = src; proxy /api, /hangfire → :5080
  components.json       cấu hình shadcn/ui (nơi đặt component, kiểu giao diện)
  .oxlintrc.json        luật lint; tắt "only-export-components" cho src/routes (file route export Route)
  src/
    main.tsx            tạo QueryClient + Router, gắn vào #root
    routeTree.gen.ts    DO PLUGIN SINH từ src/routes (đừng sửa tay)
    index.css           Tailwind + màu/biến của shadcn
    api/
      schema.d.ts       DO `pnpm api` SINH từ backend/openapi.json
      client.ts         openapi-fetch client, ApiError, unwrap()
      queries.ts        mỗi endpoint 1 hook TanStack Query
    lib/
      format.ts         định dạng số / tiền / ngày / "Chờ đến HH:mm"
      jobs.ts           job Hangfire đã xong chưa, đọc số trong kết quả job
      chart-theme.ts    màu biểu đồ + kiểu chữ/lưới chung
      format.test.ts    7 test Vitest
    components/
      ui/               component shadcn (sinh bằng `pnpm dlx shadcn add …`, sửa được)
      EChart.tsx        khung ECharts cho React
      DataTable.tsx     bảng TanStack Table + phân trang server
      actions.tsx       2 nút tốn tiền (nhạc, video)
      media.tsx         ảnh bìa, trình phát TikTok
      badges.tsx        cờ thương mại, cờ video
      page.tsx          tiêu đề trang, khung, ô số liệu, đang tải, lỗi, trống
    routes/             mỗi file = 1 trang (xem bảng trang ở 06-frontend.md)
```

## 2. Gọi API có kiểu: `api/client.ts`, `api/queries.ts`
- `createClient<paths>()` lấy kiểu `paths` từ `schema.d.ts`. Viết `api.GET('/api/videos/{id}', { params: { path: { id } } })`: đường dẫn, tham số và kết quả đều được TypeScript kiểm tra.
- `unwrap()` đổi `{data, error, response}` thành "trả data hoặc ném `ApiError`". TanStack Query cần hàm ném lỗi để biết là lỗi.
- `ApiError` giữ `status` và `body`. Nút bấm đọc `body.reason` và `body.nextAllowedAt` của 409.
- Hook trong `queries.ts`:
  - `queryKey` là tên dữ liệu trong cache. Ví dụ `['videos', {hashtag, page…}]`: đổi bộ lọc thì key khác nên gọi API mới.
  - `placeholderData: keepPreviousData` giữ trang cũ trong lúc tải trang mới, bảng không nhấp nháy.
  - `useJob(id)` có `refetchInterval` hỏi lại mỗi 3 giây và tự dừng khi job `Succeeded` / `Failed`.
  - `useRefreshCheck` hỏi lại mỗi phút, nên nút tự mở khoá khi hết giờ chờ.
- Script `pnpm api` chạy `openapi-typescript` qua `pnpm dlx` với TypeScript 5.9. Lý do: TypeScript 7 (bản viết bằng Go) không còn API JavaScript mà công cụ này cần. Dự án vẫn kiểm tra type bằng TS 7.

## 3. Trang và tham số URL: `routes/`
- `createFileRoute('/videos/')` khai báo trang. Plugin đọc đường dẫn file để sinh `routeTree.gen.ts`.
- `validateSearch` đọc `?hashtag=…&sort=…` và chuẩn hoá thành kiểu `Search`, bỏ giá trị lạ. Giá trị mặc định ghi `undefined` để URL gọn.
- `navigate({ search: prev => ({...prev, ...patch, page: undefined}) })`: đổi bộ lọc thì quay về trang 1.
- Ô nhập hashtag dùng debounce 400ms, nên không gọi API mỗi lần gõ phím.
- `<Filters key={search.hashtag}>`: bấm `#tag` trong bảng sẽ tạo lại bộ lọc với ô nhập mới. Cách này tránh phải dùng effect để chép prop vào state.
- Dùng `<Link to="/sounds/$id" params={{ id }}>`, viết sai đường dẫn thì lỗi khi build (nhờ `declare module … Register` trong `main.tsx`).

## 4. Bảng: `components/DataTable.tsx`
- TanStack Table lo phần logic (cột, sắp xếp); shadcn `Table` lo giao diện.
- Có `paging` thì phân trang ở **server** (API trả `total`, bảng chỉ giữ 1 trang). Không có `paging` thì sắp xếp ngay trong trình duyệt bằng cách bấm tiêu đề cột.
- `meta.className` trên từng cột dùng để căn phải cột số (`tabular-nums` cho các chữ số thẳng hàng).

## 5. Biểu đồ: `components/EChart.tsx`, `lib/chart-theme.ts`
- `echarts.use([...])` chỉ nạp 5 loại biểu đồ đang dùng (tree-shaking).
- Vòng đời: `init` 1 lần khi gắn vào trang, `ResizeObserver` co giãn theo khung, `dispose` khi rời trang. Đổi `option` thì gọi `setOption(…, true)` để thay hẳn option cũ.
- Màu lấy từ bảng màu tham chiếu đã kiểm tra mù màu:
  - `SERIES` là 3 màu cho các chuỗi khác nhau (xanh dương, cam, xanh ngọc), dùng đúng thứ tự.
  - `SEQ` là một tông xanh từ nhạt đến đậm, cho độ lớn (heatmap, treemap).
  - Chữ, trục và lưới dùng màu xám (`INK`), không lấy màu của chuỗi.
- Không có biểu đồ 2 trục. Đường có cả chú thích và nhãn tên ở cuối đường. Mọi biểu đồ có `aria-label`.
- Scatter dùng **trục log** cho lượt xem, vì view trải từ vài nghìn tới hàng chục triệu. Trục thường sẽ dồn hết điểm về một góc.
- Tooltip của ECharts hiển thị HTML. Chú thích video là chữ do người khác viết, nên phải `escapeHtml` trước khi đưa vào tooltip.

## 6. Nút tốn tiền: `components/actions.tsx`
- `GuardedButton`:
  - Khi `check.allowed = false`, nút xám và hiện "Chờ đến HH:mm".
  - Rê chuột thấy lý do qua Tooltip. Nút disabled không nhận sự kiện chuột, nên phải bọc trong `<span>`.
- `RefreshSoundsButton`:
  1. `POST` trả `jobId` (lấy nhạc) và `hotSoundsJobId` (tính lại 150 bài, chạy SAU job lấy nhạc).
  2. Hai `useJob` theo dõi song song. Khi **cả hai** xong mới báo kết quả và tải lại bảng. Nếu tải lại sớm hơn, danh sách 150 bài chưa được tính lại.
  3. Toast đọc `NewSounds`, `Rows`, `CostUsd` trong kết quả job.
- Hangfire bỏ các trường có giá trị mặc định (0, null) khỏi kết quả, nên `resultNumber()` coi trường thiếu là 0.
- `Status` trong kết quả: 1 = xong, 2 = lỗi, 3 = bỏ qua (vì ngân sách hoặc giờ chờ).
- Tô xanh "Mới thêm": trang Nhạc chụp lại danh sách `musicId` **trước** khi tải lại (`markBefore`). Bài không có trong danh sách cũ được tô xanh.
- `CollectVideosButton`: job video lỗi thì job chấm điểm (nối kiểu "chỉ chạy khi thành công") sẽ không bao giờ chạy. Vì vậy khi lỗi chỉ cần chờ job video; khi thành công mới chờ thêm job chấm điểm.

## 7. Backend

### `Application/Media/IMediaStore.cs`
Interface kho file: `PutAsync` và `GetAsync`. Tách riêng để test dùng kho giả trong bộ nhớ.

### `Infrastructure/Media/S3MediaStore.cs`
- Dùng AWS SDK v4 với `ForcePathStyle` (RustFS/R2 dùng dạng `host/bucket/key`).
- Đặt checksum `WHEN_REQUIRED`: SDK v4 mặc định gửi kiểu checksum mới mà nhiều dịch vụ "giống S3" chưa hỗ trợ.
- Khoá S3 đọc từ user-secrets `S3:*`.

### `Infrastructure/Media/Thumbnail.cs`
- SkiaSharp (giấy phép MIT) đọc JPEG/PNG/WebP, thu nhỏ về rộng 360px (bộ lọc Mitchell) rồi ghi JPEG chất lượng 80.
- Dùng `SKCodec.Create` trước, vì nó trả `null` khi gặp định dạng lạ (như HEIC). `SKBitmap.Decode` thì ném lỗi. Đây là lỗi thật trong test.

### `Infrastructure/Media/CoverCopyService.cs`
1. Lấy tối đa 1.500 video và nhạc có `cover_url` mà chưa có `cover_key`, ưu tiên mới thấy gần nhất.
2. Tải song song 4 luồng, thu nhỏ, rồi ghi `covers/video/{id}.jpg` hoặc `covers/sound/{id}.jpg`.
3. `DbContext` không an toàn đa luồng, nên chỉ gom kết quả rồi cập nhật DB **một lượt** ở cuối.
4. Video thì thêm dòng `core.media_asset` (kích thước, sha256, giữ mãi). Nhạc chỉ ghi `sound.cover_key`, vì `media_asset` có khoá ngoại tới video.
5. Link hết hạn (403), HEIC, file quá lớn đều tính là lỗi và bỏ qua. Lần sau video được thấy lại sẽ có link mới.

### `Jobs/CoverCopyJob.cs` + `WeeklyPipelineJob`
- Nối sau job video, chạy song song với job chấm điểm (`OnAnyFinishedState`: video lỗi vẫn chép ảnh của các lần trước).
- Không tốn tiền, nên để Hangfire tự retry như mặc định.

### `Apify/Videos/NextgensdaMapper.PickCover`
`videoCover` là HEIC thì lấy `videoDynamicCover` (ảnh gốc JPEG/WebP/PNG). Có 4 test cho các trường hợp.

### Migration `BrowserFriendlyCovers`
- Chỉ sửa dữ liệu:
  - lấy lại link ảnh gốc từ JSON mới nhất trong `raw.vendor_payload`;
  - xoá `media_asset` ảnh bìa;
  - đặt lại `cover_key = null` để chép lại.
- Down không làm gì.

### Api
- **`MediaEndpoints`:**
  - `GET /api/media/covers/{kind}/{id}`: có bản sao trong S3 thì trả file (cache 7 ngày); chưa có thì chuyển hướng tới link TikTok.
  - `POST /api/media/covers/copy`: chạy tay job chép ảnh bìa.
- **`SoundEndpoints.CheckRefreshAsync`, `IngestEndpoints.CheckCollectAsync`:** 1 hàm kiểm tra dùng chung cho GET (xem trước) và POST (bấm thật). Logic khoá nút nằm ở một chỗ duy nhất.
- **`VideoEndpoints`:** `/heatmap` gom video sạch của tuần theo (thứ, giờ New York). `(DayOfWeek + 6) % 7` đổi Chủ nhật = 0 thành thứ Hai = 0.
- **`CatalogEndpoints`:**
  - Mỗi bảng chọn cột thời gian đầu tiên khớp danh sách ưu tiên (`observed_at`, `last_seen_at`, …) rồi chạy `max()`.
  - Tên bảng/cột lấy từ catalog của Postgres, không phải từ người dùng, nên không có nguy cơ SQL injection.
- **`StatsEndpoints`:** thêm `weeks`, số video / video sạch / nhạc hot của 26 tuần gần nhất.
- **`Program.cs`:** `NumberHandling = Strict`. Mặc định ASP.NET nhận cả `"12"`, khiến OpenAPI ghi `number | string`.

## 8. Test
- **Backend 75 test** (+5 so với Bước 5):
  - `CoverCopyTests` dùng S3 giả, CDN giả và Postgres thật. Kiểm tra: chép và thu nhỏ đúng 360×480, bỏ link hết hạn, bỏ HEIC, lần 2 chỉ thử lại ảnh lỗi.
  - `NextgensdaMapperTests.Picks_browser_friendly_cover`: 4 trường hợp.
- **Frontend 7 test** (Vitest): định dạng số kiểu Việt Nam, tiền, tuần không lệch múi giờ, "x phút trước", "Chờ đến HH:mm", job đã xong, đọc kết quả job.
