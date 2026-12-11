# Bước 0: Chuẩn bị repo, công cụ và tài khoản

## Mục tiêu
- Có repo Git nối với GitHub, và có `.gitignore` chặn bí mật cùng dữ liệu nặng.
- Có đủ công cụ trên máy: Docker, .NET 10 SDK, Node + pnpm, ffmpeg, uv.
- Có tài khoản Apify và Anthropic để các bước sau gọi API.

## 1. Repo Git
Các lệnh đã chạy:
```bash
echo "# kbt-music-hook-trend-store" >> README.md
git init                       # tạo thư mục .git, nơi lưu lịch sử
git add README.md              # đưa file vào "staging", tức danh sách sẽ commit
git commit -m "first commit"   # chụp lại trạng thái hiện tại
git branch -M main             # đổi tên nhánh thành main
git remote add origin https://github.com/NguyenHoangDuy15/kbt-music-hook-trend-store.git
git push -u origin main        # đẩy lên GitHub; -u để lần sau chỉ cần gõ `git push`
```

**Quy ước của dự án:**
- Mỗi bước trong `docs/PLAN.md` là một commit, dạng `step-NN: mô tả`.
- Commit không ghi Claude là đồng tác giả.

### `.gitignore`: tại sao quan trọng
Git sẽ lưu **mãi mãi** mọi thứ bạn đã commit, kể cả khi sau đó bạn xóa file. Vì vậy phải chặn ngay từ đầu:

| Nhóm | Ví dụ | Lý do |
|---|---|---|
| Bí mật | `.env`, `appsettings.*.local.json` | Chứa mật khẩu DB, token Apify và Anthropic. Lộ lên GitHub là bị dùng trộm credit |
| Dữ liệu | `pgdata/`, `minio-data/`, `*.mp4` | Nặng (GB), và là dữ liệu chứ không phải mã nguồn |
| File build | `bin/`, `obj/`, `node_modules/`, `dist/` | Sinh lại được bằng lệnh build |

Riêng `.env.example` thì **được** commit: file này chỉ liệt kê tên biến, không chứa giá trị thật.

## 2. Công cụ
| Công cụ | Dùng làm gì | Cách cài | Kiểm tra |
|---|---|---|---|
| Docker Desktop | Chạy Postgres, MinIO, Metabase trong container | https://www.docker.com/products/docker-desktop | `docker version` (phải thấy cả Server) |
| .NET 10 SDK | Build và chạy backend C# | `curl -sSL https://dot.net/v1/dotnet-install.sh \| bash -s -- --channel 10.0` (cài vào `~/.dotnet`, không cần sudo) | `dotnet --version` → `10.0.x` |
| Node 24+ và pnpm | Frontend | Node đã có. pnpm: `npm i -g pnpm` | `pnpm -v` |
| ffmpeg | Cắt 3s hook, tách khung hình và audio | `brew install ffmpeg` | `ffmpeg -version` |
| uv | Quản lý Python cho job gom cụm | `brew install uv` | `uv --version` |

**Để lệnh `dotnet` dùng được trong mọi terminal**, dán nguyên khối này vào Terminal **một lần**. Khối lệnh sẽ ghi thêm 3 dòng vào cuối `~/.zshrc`, rồi nạp lại file đó:
```bash
cat >> ~/.zshrc <<'EOF'

# .NET SDK (cài bằng dotnet-install.sh)
export DOTNET_ROOT="$HOME/.dotnet"
export PATH="$DOTNET_ROOT:$DOTNET_ROOT/tools:$PATH"
setopt interactivecomments
EOF
source ~/.zshrc
```
Tại sao cần:
- Script `dotnet-install.sh` cài vào thư mục riêng của user, không tự thêm vào PATH như bản cài `.pkg`. Lợi ích là không cần quyền admin, và gỡ đi chỉ cần xóa `~/.dotnet`.
- `setopt interactivecomments`: mặc định zsh **không** coi `# ...` là chú thích khi bạn gõ lệnh trực tiếp. Phần sau dấu `#` vì thế bị truyền vào lệnh như tham số bình thường. Ví dụ `export PATH=... # thêm vào ~/.zshrc` sẽ báo lỗi `export: not valid in this context: /Users/<bạn>/.zshrc`. Bật tuỳ chọn này thì các chú thích cuối dòng trong hướng dẫn dán vào sẽ chạy đúng.

**Không cài `psql` riêng.** Ta sẽ dùng `docker compose exec postgres psql …`, tức `psql` có sẵn bên trong container.

## 3. Tài khoản (bạn tự làm)
1. **Apify** (https://apify.com → Sign up, gói Free):
   - Console → **Settings → API & Integrations** → chép *Personal API token*.
   - **Chưa dán token vào đâu cả.** Ở Bước 3 ta sẽ lưu nó bằng `dotnet user-secrets`, nằm ngoài repo.
2. **Chạy thử bằng tay 2 actor** để biết output thật (mỗi lần tốn vài cent):
   - https://apify.com/khadinakbar/tiktok-sound-scraper → tab *Input* → dán:
     ```json
     {"trendingCharts":["top50"],"region":"US","outputMode":"sounds","chartHistory":true,"maxSounds":5}
     ```
     → **Start** → tab *Output* → **Export JSON** → lưu thành `docs/samples/khadinakbar.json`.
   - https://apify.com/nextgensda/tiktok-scraper → Input:
     ```json
     {"hashtags":["skincare"],"region":"US","postedWithinDays":7,"maxItems":10}
     ```
     → Start → Export JSON → lưu thành `docs/samples/nextgensda.json`.

   Tại sao làm việc này: tên trường trên trang actor có thể khác với output thật. Mapper C# ở Bước 3–4 sẽ viết **dựa trên file mẫu thật**, và test tự động cũng đọc chính các file này.
3. **Anthropic** (https://console.anthropic.com): tạo API key và đặt *spend limit* khoảng $10/tháng. Chưa cần dùng ngay, đến Bước 7 mới cần.

## Lỗi hay gặp
- `docker: Cannot connect to the Docker daemon`: Docker Desktop chưa mở. Mở app, đợi biểu tượng cá voi đứng yên.
- `dotnet: command not found` trong terminal mới: chưa thêm PATH vào `~/.zshrc` như hướng dẫn ở trên.
- `git push` bị hỏi mật khẩu: chạy `gh auth login` (GitHub không còn nhận mật khẩu thường).

## Bài tập
- Chạy `git log --oneline` để xem lịch sử commit.
- Thử tạo file `.env` có nội dung bất kỳ, rồi chạy `git status`. File đó **không** hiện ra, nghĩa là `.gitignore` đang hoạt động.
