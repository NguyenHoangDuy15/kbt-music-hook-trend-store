# kbt-music-hook-trend-store

Kho dữ liệu trend TikTok **US**, cập nhật hằng tuần:

- **Video hot** → học *hook* (3 giây đầu) đa dạng
- **~150 bài nhạc / sound hot** mỗi tuần (có hạng, lịch sử, cờ dùng thương mại)
- **Từ điển style / hook** (loại hook, mẫu câu, format, nhịp cắt, nhạc gợi ý, video ví dụ) cho người làm video

## Kiến trúc tóm tắt

| Lớp | Công nghệ |
|---|---|
| Nguồn dữ liệu | Apify (gói Free $5/tháng): `khadinakbar/tiktok-sound-scraper`, `nextgensda/tiktok-scraper` |
| Backend | C# .NET 10 – ASP.NET Core Minimal API + Worker Hangfire, EF Core + Npgsql |
| CSDL | PostgreSQL 17 + pgvector (Docker local → server bất kỳ chỉ bằng đổi connection string) |
| Lưu file | RustFS (S3-compatible, local) → Cloudflare R2/S3 sau này |
| Phân tích hook | ffmpeg + Whisper.net + Claude API (Haiku/Sonnet, Message Batches) |
| Gom cụm | Python (uv) – UMAP + HDBSCAN |
| Frontend | Node.js – Vite + React + TanStack + shadcn/ui + ECharts |
| Xem SQL nhanh | Metabase |

## Tài liệu

- Kế hoạch đầy đủ: [docs/PLAN.md](docs/PLAN.md)
- Hướng dẫn từng bước (vừa làm vừa học): [docs/guide/](docs/guide/)
- Ghi chú nghiên cứu (nguồn, giá, lý do chọn công nghệ): [docs/research/](docs/research/)
- **Đưa lên server Windows 10**: [docs/guide/10-deploy-windows.md](docs/guide/10-deploy-windows.md)
- **Cho hệ thống khác lấy dữ liệu qua API**: [docs/api-tich-hop.md](docs/api-tich-hop.md)

## Deploy lên server (Windows 10, WSL2 + Docker) — tóm tắt
Chi tiết, lý do và cách xử lý lỗi ở [guide 10](docs/guide/10-deploy-windows.md). Thứ tự:
1. **PowerShell (admin):** `wsl --install -d Ubuntu-24.04` → khởi động lại → `wsl --update` (mục 3).
2. **Trong Ubuntu:** cài Docker Engine (mục 4), rồi:
   ```bash
   git clone https://github.com/NguyenHoangDuy15/kbt-music-hook-trend-store.git ~/trendhub && cd ~/trendhub
   ./deploy/scripts/init-env.sh && nano deploy/.env        # dán APIFY_TOKEN, ANTHROPIC_API_KEY
   docker compose -f deploy/compose.yml build
   ./deploy/scripts/import-on-server.sh /mnt/c/trendhub-transfer/<gói-từ-laptop>.tar   # mục 6 (bỏ qua nếu bắt đầu DB trống)
   docker compose -f deploy/compose.yml up -d
   ```
3. **Tự chạy khi khởi động:** chép `deploy/windows/*.ps1` vào `C:\trendhub`, rồi chạy `install-autostart.ps1` bằng quyền admin (mục 7).
4. Mở `http://<IP-máy>:8080` và đăng nhập bằng khóa admin (`grep ^API_KEY_ADMIN= deploy/.env`).

## Chạy nhanh (sẽ hoàn thiện dần theo từng bước)

```bash
cp .env.example .env          # điền mật khẩu
docker compose up -d          # Postgres + RustFS (S3) + Metabase
./scripts/dev-secrets.sh      # nạp connection string vào user-secrets (ngoài repo)

cd backend
dotnet tool restore
dotnet ef migrations bundle --project src/TrendHub.Infrastructure --startup-project src/TrendHub.Infrastructure -o ./efbundle --force
./efbundle --connection "$(dotnet user-secrets list --id trendhub-local | sed -n 's/^ConnectionStrings:Migrator = //p')"
dotnet run --project src/TrendHub.Api      # http://localhost:5080/scalar
```

| Địa chỉ | Là gì |
|---|---|
| http://localhost:5080/scalar | Tài liệu + thử API |
| http://localhost:5080/api/catalog | "Kho có gì" (bảng, số dòng, cột) |
| http://localhost:9001/rustfs/console/ | Xem file trong S3 local |
| http://localhost:3000 | Metabase |
