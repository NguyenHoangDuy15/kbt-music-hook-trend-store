# Bước 4: Hashtag trend, video TikTok US và lọc trùng

> Bài này nói về **cách làm** và **kết quả chạy thật**. File nào làm gì, đọc từng file ra sao: xem [04b-giai-thich-code.md](04b-giai-thich-code.md).

## Mục tiêu
- Mỗi thứ Hai, chuỗi job chạy theo thứ tự **hashtag trend → nhạc → video**.
- **Hashtag trend:** tự lấy top 30 hashtag US của 7 ngày gần nhất từ TikTok Creative Center, khoảng $0.06/tuần, thay cho việc chép tay.
- **Video:** dùng actor `nextgensda~tiktok-scraper` ($0.18/1,000 dòng) để tìm video theo hashtag trend, nhạc hot và feed For You.
- Chạy lại bao nhiêu lần cũng **không nhân đôi** video. Mỗi lần thấy lại, video có thêm một *snapshot* số liệu để tính tốc độ tăng view.
- Gắn cờ (không xoá) cho quảng cáo, nội dung hợp tác thương hiệu và bài ảnh.

## Luồng dữ liệu
```
WeeklyPipelineJob (thứ 2, 7:00 New York)
  └─ HashtagTrendJob ──(xong hoặc lỗi)──▶ SoundChartJob ──(xong)──▶ VideoCollectJob
       │                                    │                          │
       │ Creative Center top 30 hashtag     │ Top 50 + Viral 50        │ VideoCollectPlanner: chọn seed
       ▼                                    ▼                          ▼
     core.seed (Hashtag, CreativeCenter)  core.sound_chart_entry     VideoIngestionService
                                                                       0. có run bị bỏ dở? → nối lại
                                                                       1. BudgetGuard
                                                                       2. raw.ingest_run (Running)
                                                                       3. bắt đầu run Apify, LƯU run id ngay
                                                                       4. chờ xong → raw.vendor_payload
                                                                       5. bỏ video > 14 ngày, gộp trùng
                                                                       6. core.author / video / video_hashtag /
                                                                          video_snapshot / video_source
```
- **Vì sao hashtag chạy trước:** video được tìm theo seed. Nếu seed được làm mới trước thì job video tuần này tìm theo trend của tuần này, không phải tuần trước.
- **Vì sao hashtag lỗi vẫn chạy tiếp:** dùng `JobContinuationOptions.OnAnyFinishedState`. Khi Creative Center lỗi, video vẫn được tìm theo seed tuần trước, thay vì cả tuần không có dữ liệu.

## Video được lấy theo những tiêu chí nào
Tất cả kênh gom vào **một run** của actor, nên chỉ trả phí khởi chạy một lần. Mỗi kênh có giới hạn riêng:

| # | Kênh (tiêu chí) | Xin actor tối đa | Lọc phía TikTok | Lấy seed từ đâu |
|---|---|---|---|---|
| 1 | **Tìm theo hashtag trend** | 20 seed × 80 = 1,600 | đăng trong 7 ngày, xếp theo lượt thích | `core.seed`: seed nhập tay trước, rồi đến Creative Center theo hạng |
| 2 | **Video của nhạc hot** | 10 bài × 90 = 900 | không lọc được | chart nhạc mới nhất, xen kẽ Viral 50 và Top 50 |
| 3 | **Feed For You US** | 600 | không lọc được | không cần seed |
| 4 | Hashtag theo mùa (tuỳ chọn, đang tắt) | 80 mỗi hashtag | không lọc được | `VideoActor:SeasonalHashtags` |

Sau đó code lọc thêm cho **mọi** kênh: video đăng cách đây hơn **14 ngày** không vào `core` (`raw` vẫn giữ).

### Thứ tự ưu tiên khi chọn hashtag trend làm seed
1. Bỏ hashtag được nhãn hàng trả tiền quảng bá (`is_promoted`) và hashtag thương mại (`#ad`, `#xyzpartner`, `#tiktokshop…`).
2. Xếp theo giai đoạn trend: **rising** (đang lên) → **peaking** (đỉnh) → không rõ → **fading** (đang giảm). Cùng giai đoạn thì xếp theo hạng gốc.
3. Lưu 30 hashtag. Job video lấy **20** hashtag đầu bảng (`VideoActor:KeywordSeeds`).
4. Hashtag Creative Center của tuần trước không còn trong bảng thì bị **tắt** (không xoá). Seed nhập tay không bao giờ bị tắt.

## Kết quả chạy thật (11/12/2026)
| Kênh | Xin | Actor trả về | Giữ (≤ 14 ngày) | Tỉ lệ giữ |
|---|---|---|---|---|
| Tìm theo hashtag trend (20 seed) | 1,600 | 285 (6–21 mỗi seed) | **285** | 100% |
| Nhạc hot (10 bài) | 900 | 551 (~55 mỗi bài) | **71** | 13% |
| Feed For You | 600 | **8** | 3 | 38% |
| **Tổng lần 1** | 3,110 | 844 | **359** | 43% |

- **Chi phí thật** thấp hơn ước tính nhiều, vì actor trả ít dòng hơn số xin: hashtag $0.060 + nhạc $0.090 + video $0.154 ≈ **$0.30 cho cả chuỗi**. Ước tính trước khi chạy là $0.72.
- **Kiểm tra chống trùng (lần 2):** actor trả 795 video, giữ 310, trong đó chỉ **74 video mới**. Sau 2 lần: `core.video` = **433** dòng, 433 id khác nhau, 669 snapshot, 236 video có 2 snapshot. Không có video nào bị nhân đôi.
- **Cờ:** 40 video có dấu hiệu hợp tác thương hiệu, 10 bài ảnh, 0 quảng cáo trả tiền.

**Điều rút ra cho Bước 5** (chưa đổi cấu hình, cần bạn quyết):
- Tìm theo hashtag cho video **mới 100%** nhưng mỗi seed chỉ ra khoảng 14 video, kém xa con số 80. Có thể tăng số seed (30 thay vì 20) hoặc tăng `SearchVariants`.
- Nhạc hot ra nhiều video nhưng 87% là video cũ. Có thể giảm `ItemsPerSound` để bớt tiền trả cho video bị bỏ.
- Feed For You gần như không có tác dụng (8/600). Nên giảm `FeedItems` hoặc tắt hẳn.

## Khái niệm cần biết
- **Upsert:** có rồi thì cập nhật, chưa có thì thêm. Khoá là `video_id`, nên một video chỉ có một dòng.
- **Snapshot:** số liệu tại một thời điểm. Hai snapshot cách nhau một tuần cho ra tốc độ tăng view (Bước 5).
- **Provenance (`video_source`):** video được tìm thấy ở run nào, từ seed nào, qua kênh nào. Bảng này dùng để đo seed nào cho video tốt.
- **Hangfire continuation:** `ContinueJobWith` chỉ chạy job sau khi job trước *thành công*. Thêm `OnAnyFinishedState` thì job sau chạy kể cả khi job trước lỗi.
- **Cooldown hashtag:** đã lấy thành công trong 6 ngày thì bỏ qua và không tốn tiền. Chạy lại chuỗi để kiểm tra cũng không trả tiền hashtag lần hai.
- **Lưu run id trước khi chờ:** Apify run vẫn chạy và vẫn tính tiền dù Worker đã thôi chờ. Có run id trong `raw.ingest_run` thì luôn nhập lại được.

## Seed nhập tay (tuỳ chọn)
Hashtag trend giờ đã được lấy tự động. Bạn chỉ cần nhập tay khi muốn **thêm** chủ đề riêng, ví dụ `"skincare routine"`. Seed nhập tay luôn được ưu tiên trước hashtag trend.
```bash
printf '#skincare\nmorning routine\n' > seeds.txt
curl -X POST "http://localhost:5080/api/seeds/import?replace=true" \
     -H "Content-Type: text/plain" --data-binary @seeds.txt
curl http://localhost:5080/api/seeds        # danh sách seed + số video mỗi seed tìm ra
```
- Dòng bắt đầu bằng `#` được lưu thành Hashtag, các dòng khác thành Keyword. Hạng của seed theo thứ tự dòng.
- `replace=true` chỉ tắt các seed **nhập tay** cũ, không động vào seed Creative Center.

## Tự kiểm tra
```sql
-- Chạy chuỗi 2 lần: số video KHÔNG gấp đôi, số snapshot thì tăng
select count(*), count(distinct video_id) from core.video;
select run_id, count(*) from core.video_snapshot group by 1;
-- Video đến từ kênh nào
select channel, count(distinct video_id) from core.video_source group by 1;
-- Mỗi seed tìm ra bao nhiêu video
select s.rank, s.value, s.source, count(distinct vs.video_id)
from core.seed s left join core.video_source vs on vs.seed_id = s.id
where s.kind = 'Hashtag' group by 1,2,3 order by 1;
-- Cờ
select count(*) filter (where is_ad) ads, count(*) filter (where is_branded) branded,
       count(*) filter (where is_photo) photos from core.video;
```

## Lỗi hay gặp
| Triệu chứng | Nguyên nhân | Cách sửa |
|---|---|---|
| `Maximum cost per run is less than the allowed minimum of $0.50` | Trần tiền thấp hơn mức actor yêu cầu | `VideoActor:MinChargeCapUsd` ≥ 0.5 |
| Job video lỗi "chưa xong sau N phút", nhưng trên Apify run đã SUCCEEDED | Worker thôi chờ (hết giờ, máy ngủ, Worker bị tắt) | `POST /api/ingest/videos/import?apifyRunId=<id>&ingestRunId=<id>`: nhập lại, **không tốn tiền**. Lấy id trong `raw.ingest_run` |
| Khởi động lại Worker thì job video tự chạy lại | Hangfire chạy lại job đang dở khi server tắt. `AutomaticRetry(0)` không chặn được | Đã xử lý: job thấy `ingest_run` "Running" có `apify_run_id` thì **nối lại** run đó, không mở run mới |
| Log Worker đứng im rất lâu | macOS cho máy ngủ hoặc hãm process nền | Cắm sạc và tắt chế độ ngủ khi chạy thử. Run trên Apify vẫn chạy, nhập lại sau được |
| Run "Skipped: Không có seed, nhạc hot hay feed" | Chưa có seed, chưa có chart, và `FeedItems = 0` | Chạy job nhạc/hashtag trước, hoặc nhập seed |
| "Hashtag trend đã lấy lúc … → dùng lại seed hiện có" | Cooldown 6 ngày (`HashtagActor:RefreshMinHours`) | Bình thường. Muốn ép lấy lại thì giảm số giờ này |
| Đổi code mà Worker vẫn chạy code cũ | `dotnet test` không build lại Worker/Api | `dotnet build` cả solution trước khi `dotnet run --no-build` |

## Bài tập
1. Đặt `VideoActor:FeedItems = 0` trong `appsettings.Development.json` của Worker, rồi xem `maxItems` trong `raw.ingest_run.params_json` giảm bao nhiêu.
2. Viết câu SQL tìm 10 hashtag xuất hiện nhiều nhất trong các video có hơn 1 triệu view.
3. Seed nào cho nhiều video *mới* nhất? Gợi ý: nối `core.video_source` với `core.video` và lọc `first_seen_at`.
