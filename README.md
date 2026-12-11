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
