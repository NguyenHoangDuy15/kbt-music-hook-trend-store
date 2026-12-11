# Bước 3a: Chuẩn bị tài khoản Apify (bạn tự làm, khoảng 15 phút)

Đây là phần **phải làm bằng tay** trước khi code ở Bước 3 gọi được Apify thật. Làm theo đúng thứ tự.

## 1. Tạo tài khoản Apify Free
1. Mở https://apify.com → **Sign up** (dùng Google hoặc email). **Không cần thẻ.**
2. Sau khi vào **Apify Console** (https://console.apify.com), ở góc trái dưới phải thấy gói **Free** và hạn mức **$5.00** mỗi tháng.
3. Xem mức đã dùng: Console → **Billing → Usage** (hoặc https://console.apify.com/billing). Cuối Bước 3, đối chiếu số tiền ở đây với cột `cost_usd` trong bảng `raw.ingest_run`.

> ⚠️ Gói Free **dừng chạy khi hết $5**, không trừ thẻ. Không tạo nhiều tài khoản để cộng dồn, vì điều đó vi phạm điều khoản Apify.

## 2. Lấy API token
1. Console → **Settings** (bánh răng, góc trái dưới) → tab **API & Integrations**.
2. Ở mục **Personal API tokens**, bấm biểu tượng 📋 để chép token (dạng `apify_api_XXXXXXXX…`).
3. **Token này giống mật khẩu:**
   - ai có token là chạy actor được bằng tiền của bạn;
   - không dán vào chat, không ghi vào file trong repo;
   - nếu lỡ lộ, bấm **Regenerate** ở cùng trang để tạo token mới, token cũ mất hiệu lực ngay.

## 3. Nạp token vào user-secrets (ngoài repo)
Cần làm xong phần `~/.zshrc` ở Bước 0 trước (để lệnh `dotnet` chạy được).

**Không bao giờ gõ hoặc dán token vào Terminal hay vào khung chat.** Script dưới đây lấy token thẳng từ clipboard bằng `pbpaste`, nên token không hiện trên màn hình và không bị lưu vào lịch sử zsh.

1. Chạy script (copy câu lệnh này để dán cũng được):
   ```bash
   cd ~/Downloads/collect-music-hook-trend && ./scripts/set-apify-token.sh
   ```
2. Khi script dừng lại và báo `Copy xong thì quay lại đây nhấn Enter...`, mở Apify **Settings → API & Integrations** và bấm nút copy cạnh token.
3. Quay lại Terminal và nhấn Enter. Script sẽ kiểm tra token có bắt đầu bằng `apify_api_` không, lưu vào user-secrets, rồi xoá clipboard.

> **Tại sao phải để script chờ?** Nếu bạn copy token trước rồi mới copy câu lệnh để dán vào Terminal, thì câu lệnh sẽ ghi đè lên token trong clipboard.

Kiểm tra mà **không** in token ra màn hình:
```bash
dotnet user-secrets list --id trendhub-local | grep -c '^Apify:Token'   # in ra 1 là đã có
```
**Tại sao dùng user-secrets:** token được lưu ở `~/.microsoft/usersecrets/trendhub-local/secrets.json`, tức nằm **ngoài** thư mục repo, nên không bao giờ bị `git add` nhầm. Api, Worker và `dotnet ef` đều đọc được nhờ `UserSecretsId=trendhub-local` (xem Bước 2). Khi lên server, token được đặt bằng biến môi trường `Apify__Token`.

## 4. (Khuyến nghị) Chạy thử actor nhạc bằng tay để lấy file mẫu
Lần chạy này tốn khoảng **$0.02**. Mục đích là thấy dữ liệu thật trước khi code xử lý nó.
1. Mở https://apify.com/khadinakbar/tiktok-sound-scraper → bấm **Try for free** (hoặc **Open in Console**).
2. Ở tab **Input**, bấm nút **JSON** (góc phải khung nhập) và dán:
   ```json
   {
     "trendingCharts": ["top50"],
     "region": "US",
     "outputMode": "sounds",
     "chartHistory": true,
     "maxSounds": 5
   }
   ```
   Nếu ô nào báo lỗi tên trường (actor có thể đổi tên field), chuyển về chế độ form, chọn *Trending charts = Top 50*, *Region = US*, *Max sounds = 5*, rồi bấm lại nút JSON để xem tên trường thật. **Ghi lại các tên trường đó cho tôi.**
3. Bấm **Save & Start** (hoặc **Start**). Đợi trạng thái chuyển sang **Succeeded** (thường dưới 1 phút).
4. Tab **Output** → **Export results** → chọn **JSON** → **Download**.
5. Đổi tên file tải về thành `khadinakbar.json` và đặt vào:
   `~/Downloads/collect-music-hook-trend/docs/samples/khadinakbar.json`
6. Ở tab **Runs** của actor, xem cột **Cost** (hoặc *Usage*) của lần chạy vừa rồi. Ghi lại con số để so với ước tính $3/1,000 dòng.

**Tại sao nên làm bước này:** tên trường thật trong output có thể khác với mô tả trên trang actor. Code ở Bước 3 viết theo kiểu **"chịu được nhiều tên"** (ví dụ `clipId`, `musicId` hay `id` đều nhận), nhưng có file mẫu thật thì sẽ viết test khớp 100%.

## 5. Đặt trần chi tiêu phía Apify (tùy chọn, thêm một lớp an toàn)
Console → **Settings → Usage & billing** (nếu có mục *Usage limit*) → đặt ví dụ **$4.80**. Khi đó, kể cả code có lỗi thì Apify cũng tự chặn.

## Xong thì báo lại
Chỉ cần nhắn **"đã nạp token"** (và **"đã có file mẫu"** nếu làm mục 4). **Không gửi token.** Tôi sẽ:
1. chạy job nhạc thật lần đầu (khoảng $0.30, lấy 100 bài Top 50 + Viral 50 US);
2. cho bạn xem kết quả trong DB, trên Hangfire dashboard, và đối chiếu chi phí.
