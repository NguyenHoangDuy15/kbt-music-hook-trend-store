# Bước 8: Từ điển style + sổ chi phí Claude

## Mục tiêu
- Biến kết quả phân tích hook ở Bước 7 thành **từ điển style** cho người làm video. Mỗi mục gồm: tên, định nghĩa, câu mẫu có chỗ trống `[..]`, 3 điều nên làm, 3 điều không nên, video ví dụ và nhạc hay đi kèm.
- Có **bản đồ hook**: mỗi câu hook là một chấm, câu giống nghĩa nằm gần nhau.
- Mỗi lần gọi Claude được **ghi sổ** (token, tiền, lỗi), xem tổng theo tháng ngay trên web.

## Luồng dữ liệu
```
analytics.video_analysis (Bước 7, mỗi video 1 kết quả)
        │
        ├─► analysis/cluster.py (uv, chạy trên máy, MIỄN PHÍ)
        │     câu hook → vector 384 số (bge-small) → UMAP 2D/10D → HDBSCAN
        │     └─► analytics.hook_embedding + hook_cluster(+member)  →  /dictionary/map
        │
        └─► chia nhóm theo NHÃN: kiểu hook / format / nhịp (≥ 3 video mỗi nhóm)
              ├─ video ví dụ = điểm tuần cao nhất
              ├─ nhạc gợi ý  = bài hot tuần này > có cờ thương mại > dùng nhiều (bỏ "original sound")
              └─ AI viết chữ (Claude Sonnet 5.5) CHỈ cho mục có bộ ví dụ mới
                    └─► analytics.style_dictionary_entry  →  /dictionary, /api/dictionary/export

Mọi lần gọi Claude (Bước 7 + 8) ──► raw.llm_call (sổ chi phí) ──► /api/llm/usage ──► trang Lịch sử chạy
```

Chuỗi hằng tuần (thứ 2) giờ là: … → phân loại hook → **dựng từ điển**.

## Vì sao làm như vậy
| Quyết định | Lý do |
|---|---|
| Mục từ điển theo **nhãn** (hook/format/nhịp), không theo cụm | Slug ổn định giữa các tuần (`hook-pov` tuần này = `hook-pov` tuần sau) nên so được "kiểu nào đang lên". Cụm do HDBSCAN tìm thì đổi số mỗi lần chạy. |
| Cụm dùng cho **bản đồ** | Thấy những câu hook giống nhau mà bộ nhãn chưa có tên (gợi ý nhãn mới cho hook-v2). |
| Python chỉ đọc stdin / in stdout | Python không cần chuỗi kết nối DB hay key. Thử tay được bằng `uv run … < input.json`. |
| `fastembed` thay `sentence-transformers` | Chạy bằng ONNX, không cần PyTorch (~1 GB). Model bge-small khoảng 70 MB, tải lần đầu. |
| AI chỉ viết mục có ví dụ mới (`example_key`) | Chạy lại khi không có gì đổi thì **$0**. Nút trên web báo trước số mục cần viết và số tiền. |
| Sổ chi phí ghi trong **scope DB riêng** | Phích AI là singleton. Job lỗi giữa chừng cũng không làm mất dòng sổ: tiền đã tiêu luôn được ghi. |

## Chạy
```bash
# 1) Môi trường Python (1 lần; uv tự tải Python 3.13 + thư viện)
cd analysis && uv sync && cd ..

# 2) Áp migration (bảng raw.llm_call + 3 cột mới của style_dictionary_entry)
cd backend && dotnet ef database update --project src/TrendHub.Infrastructure --startup-project src/TrendHub.Infrastructure

# 3) KHỞI ĐỘNG LẠI Worker (Ctrl+C rồi chạy lại) để nạp job DictionaryJob mới
dotnet run --project src/TrendHub.Worker
```
Trên web, vào **Từ điển style → Dựng lại từ điển**. Hộp thoại báo trước số mục AI cần viết và số tiền ước tính (khoảng $0,012/mục với Sonnet 5.5).

Thử riêng phần Python:
```bash
echo '{"items":[{"id":"a","text":"POV: you just woke up"},{"id":"b","text":"POV: you forgot"},{"id":"c","text":"3 things nobody tells you"}]}' \
  | uv run --project analysis python analysis/cluster.py | head -c 300
```

## Kết quả chạy thật (11/12/2026, phần miễn phí, chưa gọi Claude)
- 34 video đã phân loại → **15 mục**, mỗi mục ≥ 3 video: 6 kiểu hook, 6 format, 3 nhịp. **Đạt ✅ của PLAN** (≥ 15 mục, mỗi mục ≥ 3 ví dụ).
- 29 câu hook (5 video không có câu hook) → 3 cụm: "Chỉ chữ trên màn hình" (18), "Kể chuyện" (8), "Kể chuyện" (3).
- Gom cụm mất khoảng 50 giây lần đầu (tải model), khoảng 8 giây các lần sau.
- Phần chữ hiện dùng định nghĩa tiếng Anh của bộ nhãn, đánh dấu "chưa viết". Sau khi bấm nút với Worker đã có key, Claude viết lại bằng tiếng Việt.
- Sổ chi phí: đã ghi bù 54 lần gọi của Bước 7 từ kết quả job Hangfire (34 thành công, 20 lỗi 400) = **$0,016912**, khớp số đã báo.

## Khái niệm cần biết
- **Embedding (vector nhúng):** biến một câu thành dãy số; hai câu cùng nghĩa cho hai dãy gần nhau (đo bằng cosine). Lưu trong cột `vector(384)` của pgvector. Chỉ mục HNSW giúp tìm "10 hook giống nhất" nhanh.
- **UMAP:** nén 384 chiều xuống 2 chiều để vẽ (và khoảng 10 chiều để gom cụm) mà vẫn giữ "ai gần ai". Trục không có đơn vị, nên bản đồ ẩn số trên trục.
- **HDBSCAN:** tự tìm số cụm (khác k-means phải đoán k), điểm lạc loài để là `-1`. `min_cluster_size = 3`.
- **Medoid:** điểm thật gần tâm cụm nhất, dùng làm "câu tiêu biểu" (tâm cụm là điểm ảo, không phải câu nào).
- **Fingerprint (`example_key`):** SHA-256 của "phiên bản lời dặn + model + slug + danh sách video ví dụ". Khác dấu vân tay nghĩa là ví dụ đã đổi, cần viết lại.
- **Sổ chi phí (ledger):** 1 dòng cho mỗi sự kiện tốn tiền, không sửa, không xóa. Tổng tháng = `SUM(cost_usd)`. Giống `raw.ingest_run` của Apify.

## Tự kiểm tra
```sql
-- Từ điển: mỗi mục ≥ 3 ví dụ
select kind, slug, video_count, cardinality(example_video_ids) ex, written_by from analytics.style_dictionary_entry order by kind, video_count desc;
-- Bản đồ tuần mới nhất
select label, size from analytics.hook_cluster where week = (select max(week) from analytics.hook_cluster) order by size desc;
-- Chi phí Claude theo tháng
select date_trunc('month', at) m, purpose, model, count(*), sum(cost_usd) from raw.llm_call group by 1,2,3 order by 1 desc;
```
API: `GET /api/dictionary`, `/api/dictionary/status`, `/api/dictionary/export?format=md`, `/api/hooks/map`, `/api/llm/usage`.

## Lỗi hay gặp
| Triệu chứng | Nguyên nhân | Cách sửa |
|---|---|---|
| Bấm "Dựng lại từ điển", job lỗi "Could not load type DictionaryJob" | Worker đang chạy code cũ | Ctrl+C Worker rồi `dotnet run` lại |
| Ghi chú "Gom cụm lỗi: … uv" | Worker không thấy `uv` | Cài uv (`curl -LsSf https://astral.sh/uv/install.sh \| sh`) hoặc đặt `Dictionary:UvPath` |
| "Không tìm thấy analysis/cluster.py" | Worker chạy từ thư mục khác | Đặt `Dictionary:AnalysisDir` |
| Mục vẫn "chưa viết" sau khi bấm | Worker không có `Anthropic:ApiKey`, hoặc chạy trong sandbox | Kiểm tra user-secrets; chạy Worker trong terminal của bạn |
| Test lỗi "53300 too many clients" | Mỗi test tạo pool kết nối riêng | Đã sửa: `PostgresFixture.DataSource` dùng chung 1 pool |
| Gợi ý nhạc toàn "original sound" | Cờ `is_original` của nhiều bài bị null | Đã lọc thêm theo tên bài (`IsOriginalTitle`) |

## Bài tập
1. Đổi `Dictionary:MinExamples` thành 5 rồi dựng lại (bản miễn phí, Writer = none): còn bao nhiêu mục?
2. Viết câu SQL tìm 5 câu hook giống câu của video X nhất: `order by embedding <=> (select embedding from analytics.hook_embedding where video_id = 'X') limit 5`.
3. Mở `/api/llm/usage`: tính giá trung bình 1 lần phân loại hook (tiền / số lần gọi thành công).
