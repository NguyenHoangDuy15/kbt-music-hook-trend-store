# Bước 7 (phần 1): Giải thích code

> Hướng dẫn chạy và kết quả: [07-phan-tich-video.md](07-phan-tich-video.md).

## 1. Luồng dữ liệu
```
core.video.play_url ──MediaDownloadJob──▶ S3 videos/2026/50/{id}.mp4  + core.media_asset (Mp4, xoá sau 30 ngày)
                                              │
                         MediaPrepareJob: ffmpeg (6 khung, đếm cắt) + Whisper (lời 5s đầu)
                                              ▼
                 S3 frames/{id}/00..05.jpg  +  analytics.video_media_feature (nhịp, transcript…)
                                              │
                 HookAnalyzeJob ──IHookAnalyzer (ổ cắm)──▶ analytics.video_analysis
                                              │ (chưa gắn AI → bỏ qua)
         Người gắn tay ──PUT /api/videos/{id}/label──▶ analytics.video_label ──▶ GET /api/analysis/accuracy
```

## 2. "Ổ cắm" AI: `Application/Analysis/`
| File | Vai trò |
|---|---|
| `IHookAnalyzer.cs` | Interface: `Name`, `Model`, `IsReady`, `AnalyzeAsync(HookInput) → HookResult`. `HookInput` = caption, hashtag, nhạc, transcript, nhịp, khung hình JPEG |
| `HookTaxonomy.cs` | Bộ nhãn dùng chung cho AI và người: 20 kiểu hook (12 lời nói, 6 hình ảnh, 2 âm thanh), 13 format, các trường phụ. `Normalize*`: nhãn lạ → `"other"` (hook/format) hoặc `null` (trường phụ) |
| `HookPrompt.cs` | Lời dặn (`System`), phần chữ mỗi video (`BuildUserText`), khuôn JSON (`JsonSchema`), cách đọc kết quả (`ParseResult`). **Phích nào cũng dùng đúng 4 thứ này** → kết quả các AI so sánh được |
| `HookAccuracy.cs` | So nhãn người với nhãn AI → % đúng, các cặp hay nhầm |
| `MediaContracts.cs` | `IMediaExtractor` (ffmpeg), `ITranscriber` (Whisper), `MediaMath` (nhịp, lọc lời hát `♪`, tỉ lệ có lời) |

Thêm 1 AI mới:
1. Tạo class `XxxHookAnalyzer : IHookAnalyzer` trong `Infrastructure/Analysis/`. Gửi `HookPrompt.System` + `BuildUserText` + ảnh, yêu cầu trả đúng `JsonSchema`, rồi đọc bằng `HookPrompt.ParseResult`.
2. Thêm 1 `case "xxx":` trong `AddHookAnalyzer` (`DependencyInjection.Ingestion.cs`).
3. Đặt `Analysis:Analyzer = "xxx"` và khoá API trong user-secrets.

## 3. Phần miễn phí: `Infrastructure/Analysis/`
- **`MediaDownloadService`**
  - Top `TopPercent`% video có hạng của tuần mới nhất, bỏ bài ảnh và video đã có MP4.
  - Tải song song 3, chỉ nhận `video/*`; `audio/*` đếm là "không phải video" (bài ảnh).
  - Ghi `media_asset` với `DeleteAfter` = +30 ngày.
- **`FfmpegExtractor`**: gọi `ffprobe`/`ffmpeg` bằng `Process` với `ArgumentList` (không qua shell).
  - `ffprobe -show_entries format=duration:stream=codec_type`: độ dài + có tiếng không.
  - `scale=160:-2,select='gt(scene,0.3)',showinfo`: đọc `pts_time:` trong stderr = thời điểm cắt cảnh.
  - `-t 3 -vf fps=2,scale=504:896:force_original_aspect_ratio=decrease -frames:v 6`: 6 khung.
  - `-t 5 -ac 1 -ar 16000 -c:a pcm_s16le`: WAV cho Whisper.
  - Đọc stdout và stderr song song (tránh kẹt bộ đệm), hết 2 phút thì kill.
- **`WhisperTranscriber`** (singleton):
  - Nạp model 1 lần (khoá `SemaphoreSlim`); thiếu file thì tải vào `.part` rồi đổi tên (đứt mạng không để lại model hỏng).
  - Mỗi file 1 processor.
- **`MediaPrepareService`**:
  - Kéo MP4 từ S3 về thư mục tạm → extractor → transcriber → `MediaMath.CleanSegments`.
  - Câu bắt đầu trước giây 3 → `transcript03s`.
  - Khung hình lên S3 (sống cùng MP4).
  - Ghi DB 1 lượt ở cuối (DbContext không an toàn đa luồng). Xoá thư mục tạm trong `finally`.
- **`HookAnalyzeService`**:
  - `IsReady = false` → trả ghi chú, không làm gì.
  - Nếu đã gắn AI: video có đặc trưng (sâu) + `MetadataMaxPerRun` video khác (chỉ chữ).
  - Lưu **từng video** ngay sau khi AI trả, nên AI lỗi giữa chừng không mất kết quả đã có. Lỗi thì `ChangeTracker.Clear()` rồi đi tiếp.
- **`RetentionService`**: xoá file S3 trước, dòng DB sau. Lỗi giữa chừng thì lần sau thử lại. Ảnh bìa (`DeleteAfter = null`) không bao giờ bị xoá.
- **`NoHookAnalyzer`**: phích "trống", mặc định.

## 4. Job, chuỗi, cấu hình
- `Jobs/AnalysisJobs.cs`:
  - 4 job: `MediaDownloadJob`, `MediaPrepareJob`, `HookAnalyzeJob` (không tự retry, vì AI trả phí), `RetentionJob` (hằng ngày).
  - `AnalysisChain.Enqueue(jobs, after)` xếp tải → cắt → phân loại, nối bằng `OnAnyFinishedState`.
- `WeeklyPipelineJob`: `AnalysisChain.Enqueue(jobs, score)`. Tải MP4 cần hạng tuần nên chạy sau điểm, và chạy ngay vì link hết hạn.
- `appsettings.json` của Worker, mục `"Analysis"`: `TopPercent`, `MaxDownloadsPerRun`, `KeepMediaDays`, `FrameCount`, `SceneThreshold`, ngưỡng nhịp, `Analyzer`, `AnalyzeMaxPerRun`, `MetadataMaxPerRun`.

## 5. Dữ liệu (migration `MediaAnalysisFoundation`)
- `core.video.play_url`: điền cho video cũ từ JSON gốc mới nhất (`videoPlayUrl`, thiếu thì `videoDownloadUrl`).
- `analytics.video_media_feature` (khoá `video_id`): `cut_count`, `cuts_per_sec`, `pacing`, `has_audio`, `transcript`, `transcript03s`, `speech_ratio`, `frame_keys text[]`, `extractor_version`.
- `analytics.video_label` (khoá `video_id`): `hook_type_primary`, `format`, `note`.
- `analytics.video_analysis` có từ Bước 2: khoá duy nhất (video, độ sâu, prompt version).

## 6. API
| Endpoint | Việc |
|---|---|
| `GET /api/analysis/status` | Số MP4, đã cắt, nhịp, AI đang gắn, số nhãn tay |
| `POST /api/analysis/run` | Xếp chuỗi tải → cắt → phân loại, trả 3 id job |
| `GET /api/analysis/taxonomy` | Bộ nhãn + lời dặn + khuôn JSON (để xem AI được dặn gì) |
| `GET /api/analysis/accuracy` | % đúng so với nhãn tay |
| `PUT/DELETE /api/videos/{id}/label` | Gắn/xoá nhãn tay (nhãn lạ → 400) |
| `GET /api/media/frames/{id}/{n}` | Khung hình thứ n |
| `GET /api/videos?pacing=Fast&hookType=…&format=…` | Lọc thêm theo nhịp / nhãn AI |
| `GET /api/videos/{id}` | Thêm `media`, `analysis`, `label` |

`pacing` nhận chuỗi chứ không khai kiểu enum, vì OpenAPI sẽ mô tả enum là **số** và frontend phải gửi `0/1/2`.

## 7. Frontend
- `components/analysis.tsx`:
  - `HookPanel`: khung hình, số đo, câu nói 3 giây đầu, kết quả AI hoặc "Chưa có nhãn AI", ô gắn nhãn.
  - `AnalysisSection`: khối ở trang Lịch sử chạy, có nút chạy và độ chính xác.
- `api/queries.ts`: `useAnalysisStatus`, `useTaxonomy` (`staleTime: Infinity`), `useAccuracy`, `useSaveLabel` (`useMutation`, lưu xong thì `invalidateQueries` để tải lại).
- `lib/labels.ts`: tên tiếng Việt của nhịp (để riêng vì luật lint "file component chỉ export component").
- `routes/videos/index.tsx`: thêm bộ lọc nhịp + kiểu hook vào URL (`?pacing=Fast&hook=pov`).

## 8. Test (25 test mới, tổng 100)
- `AnalysisUnitTests`: chuẩn hoá nhãn, khuôn JSON chặt, đọc JSON lỗi trường, ngưỡng nhịp, lọc `[Music]`/`♪`, % đúng.
- `FfmpegExtractorTests`: dựng clip 4 cảnh × 1s bằng ffmpeg → phải ra 3 lần cắt ở giây 1/2/3, 6 khung, WAV. Clip không tiếng → không có WAV. Máy không có ffmpeg → bỏ qua.
- `MediaAnalysisPipelineTests` (Postgres thật):
  - CDN giả gồm link tốt, bài ảnh và link hết hạn; S3 trong bộ nhớ; ffmpeg/Whisper/AI giả.
  - Kiểm tra: chọn đúng top 10%, không tải lại, chuẩn hoá nhãn AI, AI lỗi 1 video vẫn đi tiếp và lần sau gửi lại đúng video đó, dọn file hết hạn nhưng giữ ảnh bìa + kết quả.
- `NextgensdaMapperTests`: chọn `videoPlayUrl` trước `videoDownloadUrl`.
