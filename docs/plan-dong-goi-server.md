# Kế hoạch: đóng gói TrendHub lên server và mở API cho tech lead

> Trạng thái (11/12/2026): **đã chốt chạy trên 1 máy Windows 10 vật lý trong công ty** (WSL2 + Docker Engine, mọi thứ trên cùng máy, mở API trong LAN, có thể thêm Cloudflare Tunnel). Cách làm từng bước: `docs/guide/10-deploy-windows.md`. Hệ thống khác lấy dữ liệu: `docs/api-tich-hop.md`. Phần dưới là bản nháp ban đầu (VPS / cloud), giữ lại để tham khảo. Mọi giá tiền là ước tính, cần kiểm tra lại lúc đăng ký.

## 1. Mục tiêu và khi nào coi là xong
- Dữ liệu (Postgres + file ảnh/khung hình/MP4) **không nằm trên laptop** nữa. Laptop tắt thì hệ thống vẫn chạy chuỗi hằng tuần.
- Tech lead lấy được dữ liệu qua **API có key**, từ máy của anh ấy, kèm tài liệu API.

**Xong khi:**
1. Chạy `curl -H "X-Api-Key: <key của tech lead>" https://<domain>/api/dictionary` từ máy tech lead và nhận được JSON.
2. Chuỗi thứ 2 (07:00 New York) tự chạy trên server, trang web xem được qua HTTPS.
3. Laptop không còn Worker nào chạy. **Hai Worker cùng lúc sẽ tranh job và có thể gọi Apify 2 lần, tức trả tiền 2 lần.**

## 2. Hiện trạng
| Thành phần | Đang ở đâu | Vấn đề khi đưa lên server |
|---|---|---|
| Postgres 17 + pgvector (22 MB, 433 video) | Docker trên laptop | Cần nơi chạy có `vector` + `pg_trgm` và có backup |
| File S3 (RustFS, 187 MB: ảnh bìa, khung hình, MP4 giữ 30 ngày) | Docker trên laptop | Chuyển sang dịch vụ S3 thật (R2 / S3) |
| Api (.NET 10, cổng 5080) | `dotnet run` trên laptop | **Chưa có đăng nhập / key**; dashboard Hangfire chỉ mở cho localhost |
| Worker (.NET 10 + ffmpeg + Whisper + Python/uv) | Terminal VS Code | Cần máy có ffmpeg, khoảng 2 GB RAM cho Whisper, job dài 10–60 phút |
| Frontend (Vite React) | `pnpm dev` | Build ra file tĩnh, phục vụ cùng domain với Api |
| Key Apify, Claude, mật khẩu DB | `dotnet user-secrets` trên laptop | Chuyển sang biến môi trường / kho bí mật của server |

Code đã chuẩn bị sẵn cho việc chuyển: chuỗi kết nối và S3 đọc từ biến môi trường (`ConnectionStrings__Trends`, `S3__ServiceUrl`…), DB chỉ dùng extension có trên mọi dịch vụ managed, đã có 3 role (`owner` / `app` / `ro`), migration đóng gói được bằng `efbundle`.

## 3. Kiến trúc đích
```
                 Internet (HTTPS)
                        │
             ┌──────────▼──────────┐   Caddy: tự lấy chứng chỉ HTTPS
             │  VM / VPS (Docker)  │
             │  ┌───────────────┐  │   Api: REST + web tĩnh + /scalar
tech lead ──►│  │ Caddy → Api   │  │   kiểm tra X-Api-Key
 (API key)   │  └───────┬───────┘  │
             │  ┌───────┴───────┐  │   Worker: Hangfire, ffmpeg, Whisper,
             │  │    Worker     │  │   uv + analysis/cluster.py
             │  └───────┬───────┘  │
             └──────────┼──────────┘
          ┌─────────────┴──────────────┐
   ┌──────▼──────┐              ┌──────▼──────┐
   │ Postgres 17 │              │ Object store│   ảnh bìa, khung hình,
   │ vector,trgm │              │ (R2 / S3)   │   MP4 (xóa sau 30 ngày),
   │ + backup    │              └─────────────┘   bản backup DB
   └─────────────┘
Bên ngoài: Apify (≤ $5/tháng), Claude API (~$1–3/tháng)
```

## 4. Lưu dữ liệu ở đâu: 3 phương án
Ước lượng dung lượng khi chạy đủ khoảng 3.000 video/tuần: DB khoảng **50 KB/video**, phần lớn là JSON gốc của Apify (tự xóa sau 90 ngày), nên đứng ở mức **2–3 GB**. File: khoảng 250 MP4/tuần × 5 MB, giữ 30 ngày, nên khoảng **5 GB**, cộng ảnh bìa nhỏ.

| | A. Hạ tầng sẵn có của công ty (**đề xuất nếu có**) | B. Postgres managed + R2 + 1 VPS | C. Tất cả trên 1 VPS |
|---|---|---|---|
| DB | RDS / Cloud SQL / Azure PG có sẵn | Neon hoặc Supabase (có `vector`, `pg_trgm`) | Container `pgvector/pgvector:pg17` (giống máy local) |
| File | S3 / GCS / Blob của công ty | Cloudflare R2 (10 GB miễn phí, không tính phí tải ra) | R2 |
| Chạy Api + Worker | VM / ECS / Container Apps của công ty | VPS 4 vCPU / 8 GB (Hetzner, DO…) | Cùng VPS |
| Backup | Của dịch vụ (PITR) | Của dịch vụ (PITR) | Tự làm: `pg_dump` mỗi đêm lên R2 |
| Chi phí thêm / tháng (ước tính) | Gần 0 nếu dùng chung hạ tầng | ~$8 VPS + $19–25 DB | **~$8–10** |
| Vận hành | Theo quy trình công ty | Ít | Phải tự lo nâng cấp, backup |

**Đề xuất:** dùng **A** nếu công ty đã có tài khoản cloud. Nếu không, chọn **C** cho giai đoạn đầu vì rẻ nhất và giống hệt máy local (đổi chuỗi kết nối là chạy). Khi dữ liệu lớn hoặc cần nhiều người cùng dùng thì chuyển DB sang managed (B): cách chuyển vẫn là `pg_dump` → `pg_restore`.

Worker **không hợp với serverless** (Cloud Run, Lambda…): job chạy 10–60 phút, cần ffmpeg và model Whisper khoảng 140 MB, model nhúng khoảng 70 MB. Nên chạy Worker trên VM hoặc container chạy liên tục.

## 5. API cho tech lead
**Cách truy cập:**
- Header `X-Api-Key`. Key lưu trên server dạng biến môi trường, mỗi người 1 key để thu hồi riêng được.
  - Mức **read**: mọi `GET`. Dành cho tech lead và các hệ thống khác.
  - Mức **admin**: các nút tốn tiền (`POST /api/sounds/refresh`, `/api/collect`, `/api/analysis/classify`, `/api/dictionary/build`) và dashboard Hangfire.
- Web giao diện: đăng nhập bằng key admin (cookie), hoặc đặt sau Cloudflare Access / VPN công ty.
- Giới hạn tần suất (ASP.NET RateLimiter), ví dụ 60 request/phút mỗi key. CORS chỉ mở cho domain tech lead cần.
- Tài liệu: `https://<domain>/scalar` (thử API trực tiếp), `https://<domain>/openapi/v1.json` (sinh client tự động cho mọi ngôn ngữ).

**Dữ liệu tech lead lấy được (đã có sẵn):**
| Endpoint | Dữ liệu |
|---|---|
| `GET /api/dictionary`, `/api/dictionary/export?format=json\|md` | Từ điển style: kiểu hook, format, nhịp, câu mẫu, video ví dụ, nhạc gợi ý |
| `GET /api/sounds/hot?week=` | 150 bài hot của tuần |
| `GET /api/videos?week=&hookType=&format=&pacing=&sort=` | Video đã chấm điểm, có lọc, phân trang |
| `GET /api/videos/{id}` | Chi tiết 1 video: lịch sử số liệu, phân tích hook, nhãn tay |
| `GET /api/hashtags/top`, `/api/hooks/map` | Hashtag nổi, bản đồ câu hook |
| `GET /api/stats/overview`, `/api/runs`, `/api/llm/usage` | Tổng quan, lịch sử chạy Apify, chi phí Claude |

**Cần thêm nếu tech lead muốn lấy hàng loạt:** `GET /api/export/videos?week=&format=csv|jsonl` (cả tuần trong 1 file). Khoảng nửa ngày công.

**Phương án song song:** cấp role DB chỉ-đọc `trendhub_ro` (đã có sẵn) nếu tech lead muốn truy vấn SQL hoặc nối Metabase / BI trực tiếp. Chỉ mở cho IP của anh ấy.

## 6. Đóng gói
| Phần | Cách | Ghi chú |
|---|---|---|
| Api | `dotnet publish /t:PublishContainer` (không cần Dockerfile) | Gói luôn frontend đã build vào `wwwroot`, nên cùng domain và không cần CORS cho web |
| Worker | Dockerfile riêng: `dotnet/runtime:10.0` + `ffmpeg` + `uv` + thư mục `analysis/` | Tải sẵn model Whisper và bge-small lúc build image để chạy lần đầu không phải chờ |
| Migration | `efbundle` chạy 1 lần trước mỗi lần deploy (user `trendhub_owner`) | Đã có từ Bước 2 |
| Chạy | `docker-compose.prod.yml`: caddy + api + worker (+ postgres nếu phương án C) | Đúng 1 Worker |
| CI/CD | GitHub Actions: test → build image → đẩy lên GHCR; server `docker compose pull && up -d` | Image để private |
| Bí mật | Biến môi trường từ file `.env` quyền 600 trên server, hoặc Secret Manager của cloud | Không commit; key Apify/Claude nên là **tài khoản công ty** |

**Code cần sửa trước khi deploy** (khoảng 1–1,5 ngày công):
1. Middleware kiểm tra `X-Api-Key`, phân 2 mức read / admin; ghi log key nào gọi gì (không ghi giá trị key).
2. Dashboard Hangfire: cho truy cập bằng key admin, thay vì chỉ localhost.
3. Api phục vụ file tĩnh của frontend; thêm `UseForwardedHeaders` (đứng sau Caddy).
4. Health check `/health` cho Docker / giám sát (đã có endpoint health, chỉ cần nối vào compose).
5. Worker: đường dẫn `uv`, `analysis/`, model Whisper lấy từ cấu hình (đã có `Dictionary:UvPath`, `Dictionary:AnalysisDir`, `Analysis:WhisperModelPath`).
6. Chuỗi kết nối dùng `SSL Mode=VerifyFull` khi DB nằm ngoài VPS.

## 7. Chuyển dữ liệu từ laptop (khoảng 1 giờ, dữ liệu nhỏ)
1. **Dừng Worker trên laptop** (để không ghi thêm trong lúc chuyển).
2. `pg_dump -Fc trendhub > trendhub.dump` (gồm cả schema `hangfire` để giữ lịch và lịch sử job), rồi `pg_restore` lên DB mới bằng user owner.
3. Đồng bộ file: `rclone sync rustfs:trendhub-media r2:trendhub-media`.
4. So số dòng các bảng chính và tổng dung lượng file ở 2 bên.
5. Bật Api + Worker trên server, bấm thử 1 nút miễn phí (Dựng lại từ điển, chế độ không AI), xem `/runs`.
6. Laptop: **không chạy Worker nữa**. Nếu cần làm dev, dùng DB local riêng, không trỏ vào DB server.

## 8. Bảo mật và pháp lý
- DB chỉ nhận kết nối từ server (và IP tech lead nếu dùng role read-only). Bật backup hằng ngày, giữ 7–14 bản.
- API không mở công khai khi không có key. Key xoay vòng được, mỗi người một key.
- Dữ liệu đến từ scraping TikTok (vùng xám về điều khoản, xem PLAN mục 7): **chỉ dùng nội bộ**. MP4 và khung hình tự xóa sau 30 ngày. Đưa lên hạ tầng công ty thì cần tech lead / pháp chế đồng ý.
- Chuyển Apify và Claude sang tài khoản công ty để hóa đơn và quyền không gắn vào cá nhân.

## 9. Thứ tự và thời gian
| # | Việc | Ai | Ước tính |
|---|---|---|---|
| 1 | Tech lead chốt các câu hỏi ở mục 10 | Tech lead | — |
| 2 | Sửa code mục 6 (API key, Hangfire, web tĩnh, Dockerfile Worker, compose prod, CI) + test | Dev | 1–1,5 ngày |
| 3 | Tạo hạ tầng: VM, DB, bucket, domain, bí mật | Dev + tech lead | 0,5 ngày |
| 4 | Chuyển dữ liệu (mục 7), chạy thử song song 1 ngày | Dev | 0,5 ngày |
| 5 | Bàn giao: URL + key + link `/scalar` cho tech lead | Dev | — |

Nên xong **trước tuần chạy thử (Bước 9, bắt đầu trước 21/12)**: chạy thử 1 tuần trên server thì laptop không phải bật cả tuần, và số đo phản ánh đúng môi trường thật.

## 10. Cần tech lead chốt
1. Dùng hạ tầng cloud có sẵn của công ty (phương án A) hay thuê riêng (C, khoảng $10/tháng)?
2. Domain / subdomain cho API, và có cần đặt sau VPN hay Cloudflare Access không?
3. Tech lead lấy dữ liệu bằng API (JSON), file xuất hàng loạt (CSV/JSONL), hay SQL chỉ-đọc? Cần những trường nào, bao lâu một lần?
4. Tài khoản Apify / Anthropic dùng tài khoản công ty hay giữ tài khoản hiện tại?
5. Dữ liệu scraping có được phép nằm trên hạ tầng công ty không (pháp chế)?
