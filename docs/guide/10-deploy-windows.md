# Bước 10: Đưa TrendHub lên máy chủ Windows 10

## Mục tiêu
- Toàn bộ hệ thống (DB, file, Api, web, Worker) chạy trên **một máy Windows 10 vật lý**. Laptop tắt thì job thứ 2 vẫn chạy.
- Dữ liệu trên laptop (433 video, 438 bài nhạc, 754 file media) chuyển sang **đầy đủ**, có đối chiếu số dòng.
- **Hệ thống khác** trong mạng lấy được dữ liệu qua API có khóa và đồng bộ tăng dần: mỗi lần chỉ kéo phần mới.
- Máy khởi động lại (do Windows Update, mất điện) thì mọi thứ **tự chạy lại**, không cần ai đăng nhập.

## Bức tranh tổng thể
```
 Máy khác trong LAN ── http://<IP-Windows>:8080 ──┐
 (trình duyệt / hệ thống X                        │  Windows chuyển cổng (portproxy, đặt lại mỗi lần khởi động)
  gửi header X-Api-Key)                           ▼
┌──────────────────────── Windows 10 ─────────────────────────────────────────────────┐
│  Task Scheduler "TrendHub" (lúc khởi động) → start-trendhub.ps1 → giữ WSL luôn chạy │
│ ┌──────────────────── WSL2: Ubuntu 24.04 (máy ảo Linux nhẹ) ─────────────────────┐ │
│ │  systemd → Docker Engine → deploy/compose.yml                                   │ │
│ │   api :8080 (API + web React + /scalar + /hangfire, kiểm tra khóa)  ← mở ra LAN │ │
│ │   worker (Hangfire, ffmpeg, Whisper, uv/cluster.py)   ← ĐÚNG 1 worker           │ │
│ │   postgres 17 + pgvector   s3 (RustFS)   ← chỉ trong máy, không mở ra LAN       │ │
│ │   migrate (chạy rồi thoát)   backup (pg_dump 02:00 mỗi đêm)                     │ │
│ │   [tùy chọn] cloudflared → https://<tên-miền>   [tùy chọn] metabase             │ │
│ └─────────────────────────────────────────────────────────────────────────────────┘ │
└──────────────────────────────────────────────────────────────────────────────────────┘
            Gọi ra ngoài: Apify (≤ $5/tháng), Claude API, TikTok CDN (tải ảnh bìa / MP4)
```

## 1. Tại sao chọn cách này
| Lựa chọn | Chọn? | Lý do |
|---|---|---|
| **WSL2 + Ubuntu + Docker Engine** | ✅ | Chạy **đúng các container Linux** đã test trên Mac, nên không có khác biệt giữa máy dev và server. Docker Engine miễn phí cho mọi tổ chức. Chạy nền được khi chưa ai đăng nhập Windows. |
| Docker Desktop for Windows | ❌ | Công ty > 250 người hoặc doanh thu > $10 triệu/năm phải mua license. Chỉ chạy khi có người **đăng nhập** Windows. Thêm một lớp GUI không cần cho server. |
| Chạy .NET trực tiếp trên Windows (IIS / Windows Service) | ❌ | Phải tự cài Postgres, pgvector, ffmpeg, Python, uv cho Windows. Whisper và đường dẫn khác Mac. Mỗi lần cập nhật phải làm tay từng phần. |
| Windows containers | ❌ | Không có image pgvector hay RustFS cho Windows. Image to và chậm. |
| Mở API ra mạng bằng **LAN + portproxy** | ✅ (mặc định) | Đơn giản, không cần tên miền. Hệ thống khác cùng mạng công ty gọi thẳng được. |
| **Cloudflare Tunnel** | Tùy chọn (mục 8) | Khi hệ thống kia nằm **ngoài** mạng công ty: có HTTPS, không mở cổng router, không cần IP tĩnh. |

> ⚠️ **Windows 10 đã hết hạn hỗ trợ ngày 14/10/2025.** Máy không còn được vá bảo mật, trừ khi công ty mua gói ESU. Vì vậy:
> - không mở cổng của máy này thẳng ra Internet; muốn truy cập từ ngoài thì dùng Cloudflare Tunnel;
> - khi có thể, nâng lên Windows 11 hoặc Linux. Toàn bộ hướng dẫn từ mục 4 trở đi vẫn giữ nguyên.

## 2. Chuẩn bị máy
| Hạng mục | Tối thiểu | Nên có | Kiểm tra |
|---|---|---|---|
| Windows | 10 bản **22H2** (build 19045) | | `Win + R` → `winver` |
| RAM | 8 GB | **16 GB** (Whisper khoảng 2 GB, Postgres, build image) | Task Manager → Performance |
| Ổ trống | 60 GB | 100 GB SSD | Image khoảng 5 GB, DB và file tăng khoảng 2–8 GB/tháng |
| Ảo hóa CPU | Bật | | Task Manager → Performance → CPU → **Virtualization: Enabled**. Nếu Disabled, vào BIOS bật Intel VT-x / AMD-V |
| Tài khoản Windows | **Có mật khẩu** | | Tác vụ tự khởi động cần mật khẩu để chạy khi chưa ai đăng nhập |
| IP LAN | **Cố định** | | Nhờ IT đặt DHCP reservation, hoặc đặt IP tĩnh. Hệ thống khác cần một địa chỉ không đổi |

## 3. Cài WSL2 + Ubuntu 24.04
Mở **PowerShell bằng quyền admin** (chuột phải Start → *Windows PowerShell (Admin)*):
```powershell
wsl --install -d Ubuntu-24.04     # bật WSL2 + tải Ubuntu. Xong thì KHỞI ĐỘNG LẠI máy
```
Sau khi khởi động lại, cửa sổ Ubuntu tự mở: đặt **username + mật khẩu Linux** (riêng, không liên quan mật khẩu Windows). Rồi trong PowerShell:
```powershell
wsl --update                      # WSL bản mới (cần cho systemd)
wsl -l -v                         # phải thấy: Ubuntu-24.04   Running   2   ← cột VERSION = 2
```
**Giới hạn RAM cho WSL.** Mặc định WSL lấy tới 50% RAM. Tạo file `C:\Users\<bạn>\.wslconfig` bằng Notepad, nội dung dưới đây là cho máy 16 GB:
```ini
[wsl2]
memory=10GB
processors=4
swap=4GB
```
Rồi chạy `wsl --shutdown` để áp dụng.

**Kiểm tra systemd** (trong Ubuntu): `systemctl is-system-running` in ra `running` hoặc `degraded` là được. Nếu báo lỗi, chạy `sudo nano /etc/wsl.conf`, thêm 2 dòng dưới đây, rồi `wsl --shutdown` từ PowerShell:
```ini
[boot]
systemd=true
```
Tại sao cần systemd: nhờ nó, Docker **tự bật** mỗi khi Ubuntu khởi động, không phải gõ lệnh.

## 4. Cài Docker Engine trong Ubuntu
Mở Ubuntu (Start → *Ubuntu 24.04*) và chạy từng khối, theo đúng hướng dẫn chính thức của Docker:
```bash
sudo apt-get update && sudo apt-get install -y ca-certificates curl git
sudo install -m 0755 -d /etc/apt/keyrings
sudo curl -fsSL https://download.docker.com/linux/ubuntu/gpg -o /etc/apt/keyrings/docker.asc
sudo chmod a+r /etc/apt/keyrings/docker.asc
echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.asc] https://download.docker.com/linux/ubuntu $(. /etc/os-release && echo "$VERSION_CODENAME") stable" \
  | sudo tee /etc/apt/sources.list.d/docker.list > /dev/null
sudo apt-get update
sudo apt-get install -y docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin
sudo systemctl enable --now docker
sudo usermod -aG docker $USER     # dùng docker không cần sudo
```
Gõ `exit`, rồi mở lại Ubuntu để nhóm `docker` có hiệu lực. Sau đó kiểm tra:
```bash
docker run --rm hello-world       # thấy "Hello from Docker!" là xong
docker compose version            # Docker Compose version v2.x
```

## 5. Lấy code + tạo bí mật
```bash
cd ~ && git clone https://github.com/NguyenHoangDuy15/kbt-music-hook-trend-store.git trendhub
cd ~/trendhub
./deploy/scripts/init-env.sh      # tạo deploy/.env: mật khẩu DB, khóa S3, khóa API ngẫu nhiên (quyền 600)
nano deploy/.env                  # dán APIFY_TOKEN= và ANTHROPIC_API_KEY=  (Ctrl+O, Enter, Ctrl+X để lưu)
```
- **Để code trong `~/trendhub` (ổ Linux), không để trong `/mnt/c/...`.** Đọc và ghi file qua `/mnt/c` chậm hơn khoảng 5–10 lần, build image sẽ rất lâu.
- **Lấy token:** Apify Console → Settings → API & Integrations; Anthropic Console → API Keys. Không dán token vào chat hay vào file nào trong repo. `deploy/.env` đã bị `.gitignore` chặn.
- **Nên đổi `BACKUP_DIR` sang ổ Windows**, ví dụ `BACKUP_DIR=/mnt/d/trendhub-backups`. Backup nằm ngoài ổ đĩa ảo của WSL, nên lỡ hỏng WSL vẫn còn bản sao.

Tạo một alias cho đỡ gõ dài, dùng ở mọi mục sau:
```bash
echo "alias th='docker compose -f ~/trendhub/deploy/compose.yml'" >> ~/.bashrc && source ~/.bashrc
th build                          # build 2 image trendhub-api + trendhub-worker (lần đầu 10–20 phút)
```

## 6. Chuyển dữ liệu từ laptop sang
**Trên laptop (Mac):**
1. **Tắt Worker và Api** (Ctrl+C ở các terminal đang `dotnet run`). Script sẽ từ chối chạy nếu Worker còn bật.
2. Đóng gói dữ liệu:
   ```bash
   cd ~/Downloads/collect-music-hook-trend
   ./deploy/scripts/export-from-laptop.sh      # → transfer/trendhub-YYYYmmdd-HHMM.tar (~200 MB)
   ```
3. Chép file `.tar` sang máy Windows (USB, hoặc thư mục chia sẻ trong LAN), để vào `C:\trendhub-transfer\`.

**Trên server (Ubuntu):**
```bash
cd ~/trendhub
./deploy/scripts/import-on-server.sh /mnt/c/trendhub-transfer/trendhub-YYYYmmdd-HHMM.tar
```
Script làm 5 việc:
1. Giải nén gói dữ liệu.
2. Bật **chỉ** Postgres và S3.
3. Kiểm tra DB còn **trống**. Nếu DB đã có dữ liệu, script dừng để không đè lên.
4. Chạy `pg_restore` (giữ nguyên chủ sở hữu và phân quyền 3 role), rồi đẩy file media lên bucket.
5. In bảng so sánh laptop | server. Kết quả lần chạy thử:
```
analytics.video_analysis|34|analytics.video_analysis|34
core.media_asset|668|core.media_asset|668
core.sound|438|core.sound|438
core.video|433|core.video|433
...
media,754|media,754
✔ Khớp hoàn toàn. Bật toàn bộ: docker compose -f deploy/compose.yml up -d
```
Khớp rồi thì bật toàn bộ hệ thống:
```bash
th up -d
th ps                             # migrate: Exited (0); api, worker, postgres, s3, backup: Up
th logs worker | tail             # "Worker sẵn sàng. DB đã cập nhật schema. video=433, sound=438"
```
`migrate` sẽ báo *No migrations were applied. The database is already up to date.* vì dump đã có đủ 6 migration.

### ⚠️ Sau khi chuyển: laptop KHÔNG được chạy Worker có token thật
Cả hai máy đều đăng ký lịch "thứ 2, 07:00". Nếu Worker laptop còn token, **Apify sẽ chạy 2 lần và bị tính tiền 2 lần**, mà gói Free chỉ có $5. Trên laptop, chạy:
```bash
dotnet user-secrets remove "Apify:Token" --id trendhub-local
dotnet user-secrets remove "Anthropic:ApiKey" --id trendhub-local
```
Laptop vẫn dùng để code. Thiếu token, mọi job tốn tiền sẽ báo "chưa có token" thay vì tiêu tiền.

## 7. Tự chạy khi Windows khởi động
**Vì sao cần:** WSL chỉ chạy khi có người mở nó, và tự tắt vài giây sau khi đóng cửa sổ cuối cùng. Thêm nữa, trên Windows 10, **IP của WSL đổi sau mỗi lần khởi động**, nên đường chuyển cổng từ LAN vào WSL phải đặt lại mỗi lần.

1. Chép 2 script sang ổ C (lúc máy vừa khởi động, WSL chưa chạy nên Windows chưa đọc được file bên trong Ubuntu):
   ```bash
   mkdir -p /mnt/c/trendhub && cp ~/trendhub/deploy/windows/*.ps1 /mnt/c/trendhub/
   ```
2. PowerShell **admin**:
   ```powershell
   powershell -ExecutionPolicy Bypass -File C:\trendhub\install-autostart.ps1
   Start-ScheduledTask -TaskName TrendHub          # chạy thử ngay, khỏi đợi khởi động lại
   Get-Content C:\trendhub\start-trendhub.log      # "Chuyển cổng 0.0.0.0:8080 → 172.x.x.x:8080"
   netsh interface portproxy show all
   ```
   `install-autostart.ps1` làm 3 việc:
   - đăng ký tác vụ **TrendHub** chạy lúc khởi động, kể cả khi chưa đăng nhập (vì vậy hỏi mật khẩu Windows);
   - mở firewall cổng 8080 cho mạng Domain/Private;
   - tắt chế độ ngủ khi cắm điện.
3. **Thử thật:** khởi động lại máy, **không đăng nhập**. Đợi khoảng 2 phút, rồi từ máy khác mở `http://<IP-Windows>:8080`.

> Mạng của máy Windows phải ở chế độ **Private** hoặc **Domain** (Settings → Network → Properties). Ở chế độ Public, rule firewall không có hiệu lực.

## 8. Truy cập
| Ai | Địa chỉ | Cách vào |
|---|---|---|
| Bạn (quản trị) | `http://<IP>:8080` | Dán khóa admin (`grep ^API_KEY_ADMIN= deploy/.env`). Trình duyệt nhớ 30 ngày |
| Bạn | `http://<IP>:8080/hangfire` | Sau khi đăng nhập web bằng khóa admin |
| Hệ thống khác | `http://<IP>:8080/api/...` | Header `X-Api-Key: <API_KEY_1>`. Xem `docs/api-tich-hop.md` |
| Tài liệu API | `http://<IP>:8080/scalar`, `/openapi/v1.json` | Mở công khai (chỉ mô tả API, không có dữ liệu) |
| DB, S3, Metabase | `127.0.0.1` **trong** máy server | Không mở ra LAN. Cần xem DB thì dùng extension PostgreSQL của VS Code qua *Remote – WSL* |

**Cloudflare Tunnel** (khi hệ thống kia ở ngoài mạng công ty; cần 1 tên miền đã trỏ về Cloudflare):
1. Cloudflare dashboard → Zero Trust → Networks → **Tunnels** → Create tunnel → *Cloudflared* → đặt tên → **copy token**.
2. Trong `deploy/.env`: `CLOUDFLARE_TUNNEL_TOKEN=<token>`, `AUTH_SECURE_COOKIE=true`, `COMPOSE_PROFILES=tunnel`. Rồi `th up -d`.
3. Ở tab *Public Hostname* của tunnel: thêm `trendhub.<tên-miền>` → Service **HTTP** `api:8080`.
4. Kiểm tra: `curl https://trendhub.<tên-miền>/health`. Muốn web chỉ cho người trong công ty vào thì bật thêm **Cloudflare Access**. Khóa API vẫn được kiểm tra như cũ.

## 9. Cho hệ thống khác lấy dữ liệu: các cách và khuyến nghị
| Cách | Khi nào dùng | Trạng thái |
|---|---|---|
| **REST + khóa read + đồng bộ tăng dần** (`/api/export/videos`, `/analyses`, `/sounds`) | Hệ thống kia muốn **sao chép dữ liệu về DB của họ** theo lịch (mỗi giờ hoặc mỗi ngày) | ✅ Có sẵn. **Khuyến nghị** |
| REST tra cứu (`/api/videos?…`, `/api/sounds/hot`, `/api/dictionary`) | Gọi khi cần, hiển thị trực tiếp, không lưu | ✅ Có sẵn |
| File xuất (`/api/dictionary/export?format=json\|md`, `/api/sounds/hot/export.csv`) | Người hoặc hệ thống chỉ cần 1 file mỗi tuần | ✅ Có sẵn |
| OpenAPI → sinh client tự động (C#, Java, TS, Python…) | Đỡ viết tay model và hàm gọi | ✅ `/openapi/v1.json` |
| SQL chỉ-đọc (role `trendhub_ro`) | Hệ thống BI muốn truy vấn tự do | ⏸ Chưa mở. Phải mở cổng 5432 ra LAN, rủi ro cao hơn. Chỉ làm khi thật cần, và giới hạn IP |
| Webhook (TrendHub tự gọi sang hệ thống kia khi chuỗi thứ 2 xong) | Hệ thống kia muốn được báo ngay | 💡 Làm sau nếu cần (khoảng nửa ngày công) |

**Vì sao đồng bộ tăng dần dùng con trỏ `(since, afterId)` mà không dùng `page=`:**
- dữ liệu mới chen vào trong lúc đang kéo thì trang không bị lệch, nên không mất và không trùng dòng;
- trang thứ 1.000 nhanh như trang 1;
- lần sau đi tiếp từ con trỏ đã lưu, chỉ nhận phần mới.

Đã kiểm chứng: kéo hết 433 video qua 5 trang thì có 0 dòng trùng; gọi lại từ con trỏ cuối thì nhận 0 video.

**Cấp và thu hồi khóa:** mỗi hệ thống một khóa (`API_KEY_1`, `API_KEY_2`; đặt tên ở `API_KEY_1_NAME`). Log ghi **tên** khóa, không ghi giá trị khóa.
```bash
openssl rand -hex 20                 # tạo khóa mới → dán vào deploy/.env
th up -d api                         # tạo lại container api với khóa mới (khoảng 5 giây). Khóa cũ hết hiệu lực ngay
```

## 10. Vận hành hằng ngày
| Việc | Lệnh (trong Ubuntu) |
|---|---|
| Xem trạng thái | `th ps` |
| Xem log | `th logs -f worker` / `th logs --since 1h api` |
| Khởi động lại 1 phần | `th restart worker` |
| **Cập nhật phiên bản mới** | `th exec backup sh /backup.sh once && cd ~/trendhub && git pull && th up -d --build` (migrate tự chạy trước Api/Worker) |
| Backup ngay | `th exec backup sh /backup.sh once` |
| Khôi phục từ backup | `th stop api worker && th exec backup pg_restore -h postgres -U postgres -d trendhub --clean --if-exists /backups/<file>.dump && th start api worker` |
| Dung lượng | `docker system df`, `du -sh /mnt/d/trendhub-backups` |
| Dọn image cũ sau nhiều lần build | `docker image prune -f` |
| Tắt hẳn (giữ dữ liệu) | `th down` (**không** thêm `-v`: `-v` xóa luôn DB và file) |

Giờ chạy job vẫn theo **giờ New York**: thứ 2 07:00 ET, tức khoảng 19:00 thứ 2 giờ Việt Nam. Hangfire tự tính, không phụ thuộc múi giờ của máy Windows.

## 11. Tự kiểm tra
- [ ] Từ máy khác: `curl http://<IP>:8080/health` trả `{"status":"ok",...}`.
- [ ] `curl http://<IP>:8080/api/videos` trả **401**. Thêm `-H "X-Api-Key: <API_KEY_1>"` thì trả dữ liệu.
- [ ] Khóa read gửi `POST /api/collect` thì nhận **403**. `/hangfire` bằng khóa read cũng **403**.
- [ ] Web: màn đăng nhập → dán khóa admin → thấy trang Tổng quan với 433 video.
- [ ] `/hangfire` → tab **Servers** chỉ có **1** server tên `trendhub-worker-…`. Có 2 server nghĩa là laptop vẫn đang chạy Worker.
- [ ] Khởi động lại Windows, không đăng nhập: sau khoảng 2 phút, web vẫn vào được từ máy khác.
- [ ] Sáng hôm sau có file `trendhub-YYYYmmdd-0200xx.dump` trong thư mục backup.

## 12. Lỗi hay gặp
| Triệu chứng | Nguyên nhân | Cách sửa |
|---|---|---|
| `wsl --install` báo `0x80370102` | Ảo hóa CPU đang tắt | Bật VT-x / AMD-V trong BIOS |
| `permission denied ... docker.sock` | Chưa mở lại Ubuntu sau `usermod` | `exit`, mở lại Ubuntu |
| Máy khác không vào được `:8080`, trong máy server thì được | Chưa chuyển cổng, IP WSL đã đổi, hoặc mạng đang ở chế độ Public | `Start-ScheduledTask TrendHub`, xem `start-trendhub.log`, đổi mạng sang Private |
| `migrate` Exited (1): `password authentication failed` | Đã xóa và tạo lại `deploy/.env` **sau khi** DB khởi tạo. Mật khẩu cũ vẫn nằm trong DB | Khôi phục `.env` cũ. Hoặc DB chưa có gì quý thì `th down -v` rồi làm lại từ mục 6 |
| Worker bị tắt khi phân tích video | Hết RAM (Whisper) | Tăng `memory=` trong `.wslconfig`, rồi `wsl --shutdown` |
| Apify bị trừ tiền gấp đôi | 2 Worker cùng chạy | Mục 6 ⚠️: gỡ token trên laptop. Kiểm tra tab Servers |
| Web liên tục bắt đăng nhập lại | Khóa admin vừa đổi, hoặc `AUTH_SECURE_COOKIE=true` mà đang vào bằng `http://` | Đăng nhập lại. Chỉ đặt `true` khi đi qua HTTPS |
| `import-on-server.sh` báo "DB server đã có N bảng" | Đã `up -d` (migrate tạo bảng trống) trước khi nạp dữ liệu | `th down -v` (DB còn trống, chưa có gì để mất) rồi chạy lại mục 6 |

## 13. Code đã thêm ở bước này
| File | Làm gì |
|---|---|
| `backend/src/TrendHub.Api/Security/ApiKeyAuth.cs` | Middleware khóa API: header `X-Api-Key` hoặc cookie. Có 2 mức read/admin, so khóa bằng hash với thời gian cố định |
| `Api/Endpoints/AuthEndpoints.cs` | `/api/auth/login`, `/logout`, `/me` cho web (cookie HttpOnly, SameSite=Strict) |
| `Api/Endpoints/ExportEndpoints.cs` | `/api/export/videos`, `/analyses`, `/sounds`: đồng bộ tăng dần bằng keyset pagination |
| `Api/Program.cs` | Rate limit theo khóa (120 request/phút), forwarded headers, phục vụ web tĩnh và đường React, dashboard Hangfire cho khóa admin |
| `frontend/src/components/auth.tsx`, `main.tsx` | Màn đăng nhập. Gặp 401 thì tự quay về màn đăng nhập. Không lặp lại request khi bị 401/403 |
| `deploy/api.Dockerfile`, `deploy/worker.Dockerfile` | Build nhiều tầng (multi-stage). Image chạy không có SDK hay mã nguồn, chạy bằng user `app` (không phải root) |
| `deploy/compose.yml` | Toàn bộ hệ thống server. `migrate` phải xong thì Api/Worker mới khởi động |
| `deploy/scripts/*.sh` | Tạo bí mật, backup, xuất dữ liệu (laptop), nạp dữ liệu (server) |
| `deploy/windows/*.ps1` | Tự khởi động và chuyển cổng trên Windows 10 |
| `tests/.../Api/*Tests.cs` | 10 test: phân quyền khóa, cookie, đồng bộ tăng dần (không mất, không trùng, tiếp tục từ con trỏ) |

## 14. Bài tập
1. Tạo khóa thứ 2 tên `bi-team` bằng `API_KEY_2`. Thử gọi bằng khóa đó, rồi xóa khóa và xác nhận nó nhận **401**.
2. Viết một script nhỏ (Python hoặc C#) kéo `/api/export/videos` theo con trỏ, lưu con trỏ vào file và chạy 2 lần. Lần 2 phải nhận 0 dòng.
3. Chạy `th exec backup sh /backup.sh once`. Rồi thử khôi phục bản đó vào một DB phụ: `createdb -h postgres -U postgres thu_khoi_phuc` + `pg_restore … -d thu_khoi_phuc`. So số dòng `core.video`.
4. Tắt máy Windows, bật lại, không đăng nhập. Đo xem sau bao lâu thì `/health` trả lời.
