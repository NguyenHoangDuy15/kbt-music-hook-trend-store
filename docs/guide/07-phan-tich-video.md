# Bước 7 (phần 1): Phân tích video miễn phí + "ổ cắm" AI

> Giải thích từng file: [07b-giai-thich-code.md](07b-giai-thich-code.md).

## Mục tiêu
Hiểu **3 giây đầu** (hook) của các video đang lên. Bước 7 chia làm 2 phần:

| Phần | Công cụ | Chạy ở đâu | Tiền | Trạng thái |
|---|---|---|---|---|
| Tải MP4 top 10% của tuần | HttpClient | Máy bạn | Miễn phí | ✅ xong |
| Cắt 6 khung hình 0–3s, đếm cắt cảnh | **ffmpeg** (không phải AI) | Máy bạn | Miễn phí | ✅ xong |
| Nghe lời nói 5 giây đầu | **Whisper** (AI nhận giọng nói, mã nguồn mở) | Máy bạn | Miễn phí | ✅ xong |
| Phân loại kiểu hook, câu hook, mẫu câu, format | AI nhìn ảnh (Claude, Gemini…) | Máy chủ nhà cung cấp | Trả phí | ⏸ **chờ chọn AI**: mới làm "ổ cắm" |

**"Ổ cắm" là gì:** interface `IHookAnalyzer`. Phần còn lại của chương trình chỉ biết "đưa 6 ảnh + chữ vào, nhận về JSON đúng khuôn". Gắn AI nào thì viết 1 class "phích cắm" cho AI đó và đổi 1 dòng cấu hình `Analysis:Analyzer`. Đang để `"none"`: bước phân loại tự bỏ qua, không lỗi.

## Chạy
```bash
brew install ffmpeg                      # 1 lần (máy này đã có ffmpeg 9.0.2)
cd backend
dotnet ef database update --project src/TrendHub.Infrastructure \
      --startup-project src/TrendHub.Infrastructure --connection "<chuỗi Migrator>"   # migration MediaAnalysisFoundation
dotnet run --project src/TrendHub.Worker      # cửa sổ 1
dotnet run --project src/TrendHub.Api         # cửa sổ 2
curl -X POST localhost:5080/api/analysis/run  # hoặc bấm "Chạy phân tích" ở trang Lịch sử chạy
```
- Lần đầu Worker tự tải model Whisper `base.en` (~140 MB) về `~/.cache/trendhub/ggml-base.en.bin`.
- Chuỗi hằng tuần (thứ 2) tự chạy: … → điểm → **tải MP4 → cắt + nghe → phân loại (bỏ qua nếu chưa gắn AI)**.
- Mỗi ngày 03:30 (giờ New York) `RetentionJob` xoá MP4 + khung hình quá 30 ngày. Kết quả đo được giữ mãi.

## Xem kết quả trên web
- **Lịch sử chạy:** khối "Phân tích video": số MP4, số video đã cắt/nghe, nhịp nhanh/vừa/chậm, AI đang gắn, số nhãn tay, độ chính xác.
- **Chi tiết video** (video top 10%): 6 khung hình, nhịp cắt cảnh, % thời gian có lời, câu nói 3 giây đầu, ô "Nhãn của bạn".
- **Video:** lọc thêm theo **nhịp** (nhanh/vừa/chậm) và **kiểu hook** (khi đã có nhãn AI).

## Kết quả chạy thật (11/12/2026, tuần 07/12)
- 388 video có hạng → top 10% = 39 video → 38 có link MP4.
- **Tải:** 34/38 thành công, **162 MB** (~5 MB/video), 19 giây. 4 lỗi = link đã hết hạn (403/404).
- **Cắt + nghe:** 34/34 trong 47 giây (gồm cả tải model Whisper lần đầu).
- **Lời nói:** 20/34 video có lời trong 5 giây đầu. Ví dụ: *"Give me some money!"*, *"Okay, today we're going ice skating."*
- **Nhịp:** nhanh 8 · vừa 12 · chậm 14. ¼ số video **không cắt cảnh lần nào** (quay 1 cảnh liền).
- Thử link MP4 trên 20 video: `videoPlayUrl` ra video ở 18/20 (2 bài ảnh ra `audio/mp4`); `videoDownloadUrl` lỗi ở 9/20 → dùng `videoPlayUrl`.

Hai điều chỉnh sau lần chạy đầu:
1. **Whisper ghi cả lời bài hát** dạng `♪ … ♪` (video nhép theo nhạc). Đó là nhạc, không phải câu hook creator nói → bỏ khỏi transcript. Nhận ra "nhép theo nhạc" là việc của AI phân loại.
2. **Ngưỡng nhịp đoán trước (0,25 / 0,6 lần cắt/giây) xếp 22/34 video vào "chậm".** Số thật: trung vị 0,17, 75% ≤ 0,38 → đổi thành **chậm < 0,15 ≤ vừa < 0,4 ≤ nhanh**.

## Khái niệm cần biết
- **ffmpeg:** phần mềm cắt ghép video/âm thanh bằng dòng lệnh. Không phải AI.
  - `fps=2` lấy 2 khung/giây.
  - `select='gt(scene,0.3)'` chọn khung khác khung trước > 30% → coi là 1 lần cắt cảnh.
- **Whisper:** model nhận giọng nói của OpenAI, mã nguồn mở. **Whisper.net** chạy nó ngay trong C#, không gọi mạng.
- **Ổ cắm / phích cắm (adapter pattern):** giống `IVideoSource` ở Bước 4. Một interface, nhiều cách cài đặt.
- **Prompt version (`hook-v1`):** đổi bộ nhãn hoặc lời dặn AI → tăng version → kết quả cũ vẫn giữ, chạy lại theo version mới để so.
- **Extractor version (`ff-v2`):** tương tự, cho cách cắt/nghe. Tăng version → video đã cắt được làm lại.
- **Nhãn tay (ground truth):** người xem video và chọn nhãn. So với nhãn AI ra **% đúng**: tiêu chí khách quan để chọn AI.

## Tự kiểm tra
```bash
cd backend && dotnet test        # 100 test: có ffmpeg thật trên clip tự dựng + cả chuỗi với CDN/AI giả
curl localhost:5080/api/analysis/status
curl localhost:5080/api/analysis/taxonomy | jq '.hooks | length'   # 20 kiểu hook
```
Mở 1 video top 10% trên web, chọn nhãn rồi bấm "Lưu nhãn". Số "Nhãn tay" ở trang Lịch sử chạy tăng lên 1.

## Lỗi hay gặp
| Triệu chứng | Nguyên nhân / cách sửa |
|---|---|
| Job "Cắt khung hình" lỗi `Không chạy được ffmpeg` | Chưa cài: `brew install ffmpeg` (server Linux: `apt install ffmpeg`) |
| Tải MP4: nhiều `Failed` | Link hết hạn. Chuỗi hằng tuần tải ngay sau khi lấy video; chạy tay muộn vài ngày thì lỗi nhiều |
| Trang video ghi "Chưa tải video về" | Video không thuộc top 10% của tuần, hoặc link đã hết hạn |
| Lần đầu cắt rất lâu | Đang tải model Whisper ~140 MB (xem log Worker) |
| Transcript sai chữ | `base.en` nhỏ và chỉ nghe tiếng Anh. Đổi model lớn hơn (`small.en`) trong `WhisperTranscriber` nếu cần |
| `Analysis:Analyzer = "x" chưa có phích cắm` | Giá trị hợp lệ: `"none"`, `"claude"` |
| Ô "AI đang gắn" ghi "thiếu Anthropic:ApiKey" | Chưa nạp key (xem phần Claude bên dưới). Nạp xong phải **khởi động lại Api + Worker** |
| AI báo `Claude API 400: (không có nội dung)` | Key bị dán sai (dán nhiều lần, dính ký tự lạ). Nạp lại, **dán đúng 1 lần** rồi Enter |
| AI báo `Claude API 401` | Key không hợp lệ: tạo key mới ở console.anthropic.com → API Keys |
| AI báo `Claude API 400 ... credit balance is too low` | Tài khoản API chưa nạp tiền (Billing) |
| Đã sửa code mà thông báo vẫn như cũ | Đang chạy **2 Worker** (job rơi vào Worker cũ). Chỉ giữ 1 cửa sổ Worker |

## Phích cắm Claude (phần 2)
"Ổ cắm" AI giờ có phích `claude` (`ClaudeHookAnalyzer.cs`, SDK chính thức `Anthropic` 13.20.0):
- Model **Claude Haiku 5.5** (`claude-haiku-5-5`), effort `low`.
- Mỗi video gửi 6 khung hình JPEG + lời nói 5s + caption/hashtag/nhạc.
- **Structured outputs** (`output_config.format`): API buộc câu trả lời đúng khuôn `HookPrompt.JsonSchema` → không phải đoán/cắt JSON. Trường có thể null viết bằng `anyOf [..., {"type":"null"}]`.
- Mỗi lần gọi đọc `usage` → cộng token + tiền vào kết quả job (`InputTokens`, `OutputTokens`, `CostUsd`).
- Lỗi API ghi rõ mã + lời giải thích của Anthropic; lỗi đầu tiên hiện ngay trên thông báo của web.

### Nạp key (chỉ làm 1 lần, trong terminal của bạn)
```bash
cd backend
printf "Dán Claude key rồi Enter: "; read -rs K; echo; dotnet user-secrets set "Anthropic:ApiKey" "$K" --project src/TrendHub.Worker; unset K
```
Dán **1 lần** (màn hình không hiện gì là bình thường) → Enter → khởi động lại Api + Worker.
Worker phải chạy trong **terminal của bạn**: môi trường sandbox của trợ lý AI chặn mọi yêu cầu mang key thật.

### Chạy
Trang **Lịch sử chạy** → nút đen **"Chạy AI phân loại"** → chọn 5 / 20 / tất cả → **"Chạy (tốn tiền)"**.
API: `POST /api/analysis/classify?limit=5` (409 nếu chưa có key hoặc không còn video chờ).
Khi đã bật `claude`, nút "Chạy phân tích" và chuỗi hằng tuần cũng tự phân loại (trần `AnalyzeMaxPerRun` = 300 video).

### Kết quả thật (11/12/2026)
| | |
|---|---|
| Video phân loại | 34/34 (thử 5, rồi 5, rồi 24), 0 lỗi |
| Token trung bình / video | ~6.200 vào, ~250 ra |
| Tiền | **$0,0169** cho 34 video ≈ **$0,0005/video** (~$0,15 cho 300 video/tuần) |
| Thời gian | ~2,5 giây / video |
| So với 7 nhãn tay | Format đúng 4/7, kiểu hook đúng 0/7 (3/7 nhãn tay là "Khác"; còn lại nhầm cặp gần nghĩa: question ↔ curiosity_gap, callout_stop_scroll ↔ bold_claim) |

## Còn lại của Bước 7
1. Gắn tay đủ 34 video (video chọn "Khác" thì ghi rõ hook thật vào Ghi chú).
2. Đọc bảng nhầm lẫn → sửa định nghĩa nhãn (prompt `hook-v2`) → chạy lại 34 video (~$0,02) → so v1 với v2.

## Bài tập
1. Đổi `FrameCount` thành 9 trong `appsettings.json` của Worker, tăng `FfmpegExtractor.Version` thành `ff-v3`, chạy lại phân tích. Trang video hiện mấy khung hình?
2. Gắn tay 5 video. Dùng Metabase đếm `analytics.video_label` theo `hook_type_primary`.
3. Lọc trang Video theo "Nhịp nhanh". Các video đó có điểm trung bình cao hơn video nhịp chậm không?
