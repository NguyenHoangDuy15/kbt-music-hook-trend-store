# Bước 6: Giao diện web (Frontend)

> Giải thích từng file code: [06b-giai-thich-code.md](06b-giai-thich-code.md).

## Mục tiêu
- Một **trang web nội bộ** để xem kho và bấm nút, thay cho `curl` / Scalar.
- Mọi trang dùng **dữ liệu thật** từ API Bước 5. Xem trang không tốn tiền Apify; chỉ 2 nút bấm mới tốn tiền.
- **Kiểu dữ liệu sinh tự động** từ C#: API đổi mà frontend quên sửa thì `pnpm build` báo lỗi.
- **Ảnh bìa bền:** chép ảnh bìa TikTok về S3 (RustFS), vì link gốc hết hạn sau vài ngày.

## Chạy
```bash
# 1) Backend (2 cửa sổ terminal, từ thư mục backend/)
dotnet run --project src/TrendHub.Api       # http://localhost:5080
dotnet run --project src/TrendHub.Worker    # chạy job (nút bấm, chép ảnh bìa)

# 2) Frontend (từ thư mục frontend/)
pnpm install        # lần đầu
pnpm dev            # http://localhost:5173
```
Vite chuyển `/api/...` và `/hangfire` sang `localhost:5080` (xem [vite.config.ts](../../frontend/vite.config.ts)). Vì trình duyệt chỉ thấy 1 địa chỉ nên **không cần cấu hình CORS**.

## Các trang
| Đường dẫn | Nội dung |
|---|---|
| `/` Tổng quan | Ô số liệu, thanh chi phí "Apify $x / $5" (vạch đứng = trần an toàn $4.60), biểu đồ video mỗi tuần, tỉ lệ bài ảnh / quảng cáo / thương hiệu, seed đang dùng, lần chạy gần nhất |
| `/sounds` Nhạc | Tab **Hot 150 tuần này** (lọc nhanh, cờ thương mại, NEW, nguồn) và tab **Tất cả** (tìm theo tên / tác giả / music_id, phân trang ở server). Nút **Xuất CSV** và **Lấy thêm nhạc hot mới** |
| `/sounds/:id` | Hạng trên chart theo thời gian, các tuần lọt top 150, video dùng bài (xem ngay bằng trình phát TikTok), nút lấy thêm video cho bài này |
| `/videos` Video | Bộ lọc hashtag / sắp xếp / điểm tối thiểu / gồm quảng cáo. Scatter **lượt xem × tương tác** (bấm chấm → mở video). Bảng phân trang ở server. Nút **Lấy thêm video** |
| `/videos/:id` | Trình phát TikTok, điểm, lượt xem theo thời gian, "tìm thấy nhờ đâu", điểm từng tuần. Ô "Phân tích hook" để trống chờ Bước 7 |
| `/hashtags` | Treemap 40 hashtag đầu (to = nhiều video, đậm = điểm cao), **heatmap thứ × giờ đăng** (giờ New York), bảng đầy đủ |
| `/runs` | Lịch sử chạy Apify: kiểu (hằng tuần / nút bấm), trạng thái, số dòng, chi phí, lỗi |
| `/catalog` Kho có gì | Mọi bảng: số dòng, **độ tươi** (dữ liệu mới nhất lúc nào), các cột; nút mở Metabase |
| `/dictionary`, `/dictionary/map` | Chưa có dữ liệu: cần Bước 7–8 |

Bộ lọc nằm trên URL (vd `/videos?hashtag=grinch&sort=velocity`) → F5 hay gửi link cho người khác vẫn đúng chỗ đang xem.

## Hai nút tốn tiền hoạt động thế nào
```
Mở trang ──▶ GET /api/sounds/refresh (miễn phí, không chạy gì)
              {allowed, reason, nextAllowedAt, estimateUsd}
              allowed = false → nút xám "Chờ đến 19:12", rê chuột thấy lý do
Bấm nút ──▶ hộp thoại: "ước tính tối đa $0.10, tính vào trần $0.50/tháng"
Xác nhận ─▶ POST /api/sounds/refresh → 202 {jobId, hotSoundsJobId}
              hỏi GET /api/jobs/{id} mỗi 3 giây
              job xong → toast "Đã thêm N bài mới" → tải lại bảng, tô xanh bài mới thêm
              409 (bấm chen / vừa hết ngân sách) → toast lý do
```
Nút "Lấy thêm video" đi theo đúng quy trình đó (`GET /api/collect/check`, `POST /api/collect`). Sau job video, API tự nối thêm job **chấm điểm** (để video mới hiện trong bảng), **nhạc hot** và **ảnh bìa**. Cả ba đều miễn phí.

## Backend thêm gì ở bước này
| Thay đổi | Vì sao |
|---|---|
| `CoverCopyJob` + `POST /api/media/covers/copy` + `GET /api/media/covers/{video\|sound}/{id}` | Link ảnh bìa TikTok có chữ ký `x-expires`, vài ngày là hết hạn → chép về S3, thu nhỏ còn JPEG 360px (~23 KB) |
| Chuỗi hằng tuần: video → **ảnh bìa** (song song với điểm) | Chép ngay khi link còn sống |
| `GET /api/sounds/refresh`, `GET /api/collect/check` | Biết nút bấm được không **trước khi** bấm |
| `GET /api/videos/heatmap` | Heatmap thứ × giờ: chỉ cần giờ đăng, không cần phân tích hook → làm luôn, không chờ Bước 8 |
| `weeks` trong `/api/stats/overview`, `lastUpdated` trong `/api/catalog` | Biểu đồ video/tuần, độ tươi của bảng |
| Khai báo kiểu trả về cho chi tiết video / nhạc / job / catalog; `NumberHandling = Strict` | OpenAPI đủ và gọn → type TypeScript chính xác (`number`, không phải `number \| string`) |
| Mapper video chọn `videoDynamicCover` khi `videoCover` là HEIC | ~95% ảnh bìa video là HEIC: Chrome/Firefox không xem được |
| Migration `BrowserFriendlyCovers` | Lấy lại link ảnh gốc từ `raw.vendor_payload` cho video cũ, xoá bản sao HEIC để chép lại |

## Kết quả chạy thật (11/12/2026)
- Lần chép đầu: 519/520 ảnh, nhưng **422 ảnh video là HEIC** → trình duyệt hiện ảnh vỡ. Thử đổi đuôi `.heic` → `.jpeg` thì bị **403** (link có chữ ký).
- Sau khi sửa: **516/520 ảnh** chép được thành JPEG, tổng 12,1 MB (~23 KB/ảnh). 4 ảnh lỗi = 3 video chỉ có HEIC + 1 link đã hết hạn.
- Tất cả các trang hiện dữ liệu tuần 07/12/2026: 433 video, 150 nhạc hot, 52 hashtag, heatmap, 11 lần chạy.
- `pnpm build`: không lỗi type. `pnpm test`: 7/7. Backend: 75/75 test.

## Khái niệm cần biết
- **SPA (Single Page App):** trình duyệt tải 1 file HTML + JavaScript; chuyển trang không tải lại cả trang. `pnpm build` ra file tĩnh trong `dist/`, không cần server Node khi chạy thật.
- **File-based routing:** mỗi file trong `src/routes/` là 1 trang. `sounds/$id.tsx` → `/sounds/123` (`$id` là tham số). Plugin TanStack Router tự sinh `routeTree.gen.ts`.
- **TanStack Query:** lo việc gọi API: cache, trạng thái đang tải / lỗi, tự hỏi lại (`refetchInterval`) để theo dõi job.
- **openapi-typescript + openapi-fetch:** đọc `backend/openapi.json` → sinh `src/api/schema.d.ts`. Gọi `api.GET('/api/videos/{id}', …)`: sai đường dẫn hoặc sai tham số → lỗi khi build.
- **Proxy của Vite:** `pnpm dev` nhận `/api/...` rồi chuyển sang API .NET.
- **Tree-shaking ECharts:** chỉ import các loại biểu đồ đang dùng → file JS nhỏ hơn.

## Tự kiểm tra
```bash
cd frontend
pnpm api      # sinh lại type sau khi đổi API (sau dotnet build)
pnpm test     # 7 test định dạng số / trạng thái job
pnpm lint     # oxlint
pnpm build    # kiểm tra type (tsc) + đóng gói
```
Mở http://localhost:5173 và đi qua từng trang trong menu. Bấm 1 hashtag trong bảng video → bảng lọc theo hashtag đó.

## Lỗi hay gặp
| Triệu chứng | Nguyên nhân / cách sửa |
|---|---|
| Trang báo "Không tải được dữ liệu" | Api chưa chạy (`dotnet run --project src/TrendHub.Api`) |
| Bấm nút xong toast quay mãi | Worker chưa chạy → job nằm trong hàng đợi. Xem `/hangfire` |
| `pnpm api` lỗi `createKeywordTypeNode` | openapi-typescript cần API JavaScript của TypeScript 5; TypeScript 7 (bản viết bằng Go) không có. Script đã ép dùng TS 5.9 qua `pnpm dlx` |
| Ảnh bìa vỡ | Chưa chép (`curl -X POST localhost:5080/api/media/covers/copy`) hoặc link gốc đã hết hạn: lần sau video được thấy lại sẽ có link mới |
| Type sai sau khi đổi API C# | `dotnet build` (ghi lại `backend/openapi.json`) rồi `pnpm api` |

Dọn ảnh bìa cũ trong S3 (đã làm 1 lần khi đổi sang JPEG):
```bash
docker compose run --rm --no-deps s3-init \
  'aws --endpoint-url http://s3:9000 s3 rm --recursive s3://trendhub-media/covers/'
```

## Bài tập
1. Thêm cột "Thời lượng" (`durationS`) vào bảng video.
2. Trên trang Tổng quan, bấm vào ô "Video tuần này" thì mở `/videos`.
3. Thêm lựa chọn "Điểm ≥ 3" vào bộ lọc điểm. Bao nhiêu video còn lại?
