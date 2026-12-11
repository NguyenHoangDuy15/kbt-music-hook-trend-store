# Bước 2: Khung solution .NET và lược đồ DB (EF Core migration)

## Mục tiêu
- Có một solution C# chia lớp rõ ràng, build sạch, không có cảnh báo.
- Có 17 bảng trong 3 schema, tạo **hoàn toàn bằng migration**, chạy bằng role `trendhub_owner`.
- Connection string **không nằm trong code hay repo**. Đổi sang DB server chỉ là đổi chuỗi.
- Có Api trả `/health` và `/api/catalog` ("kho có gì"), kèm tài liệu Scalar.
- Có test tích hợp chứng minh migration dựng được trên một DB Postgres mới tinh.

## 1. Cấu trúc solution
```
backend/
├─ TrendHub.slnx                 ← file solution định dạng mới (XML gọn) của .NET 10
├─ Directory.Build.props         ← cấu hình chung cho MỌI project (net10.0, nullable, UserSecretsId)
├─ Directory.Packages.props      ← MỌI phiên bản NuGet ở 1 chỗ (Central Package Management)
├─ dotnet-tools.json             ← ghim dotnet-ef 10.0.16 (local tool: `dotnet ef ...`)
├─ src/
│  ├─ TrendHub.Domain            entity C# thuần (Video, Sound, Seed...) + enum
│  ├─ TrendHub.Application       (trống, Bước 3 thêm interface ISoundSource, IBudgetGuard...)
│  ├─ TrendHub.Infrastructure    EF Core DbContext, cấu hình bảng, migration, DI
│  ├─ TrendHub.Api               Minimal API: /health, /api/catalog, /openapi, /scalar
│  └─ TrendHub.Worker            process chạy nền (Bước 3 thêm Hangfire + job)
└─ tests/TrendHub.Tests          xUnit + Testcontainers
```

**Chiều phụ thuộc** (mũi tên = "biết đến"):
```
Api ─┐
     ├─► Infrastructure ─► Application ─► Domain
Worker┘
```
Domain không biết gì về Postgres hay Apify. Nhờ vậy:
- Đổi vendor (Apify sang nguồn khác) chỉ sửa Infrastructure.
- Đổi DB chỉ sửa cấu hình.
- Logic nghiệp vụ test được mà không cần DB.

**Tại sao Api và Worker là 2 process riêng:** Worker chạy job nặng và lâu (gọi Apify, ffmpeg, Whisper). Nếu nó bị treo hoặc hết RAM, trang web xem dữ liệu vẫn sống. Sau này có thể chạy nhiều Worker mà chỉ một Api.

## 2. Hai file cấu hình chung
### `Directory.Build.props`
MSBuild tự nạp file này cho mọi `.csproj` trong thư mục, nên mỗi `.csproj` chỉ còn vài dòng. Trong đó có `UserSecretsId = trendhub-local`, dùng chung cho Api, Worker và `dotnet ef`.

### `Directory.Packages.props` (Central Package Management)
Phiên bản chỉ khai báo ở đây. `.csproj` chỉ ghi `<PackageReference Include="..."/>`.
- **Ghim EF Core 10.x, không dùng 11.x.** .NET 11 đã ra (bản STS, hỗ trợ ngắn hạn). Dự án đi theo .NET 10 **LTS**, nên chọn EF Core cùng dòng.
- **Bài học thực tế: lỗi CS1705 khi build lần đầu.** `Npgsql.EntityFrameworkCore.PostgreSQL 10.0.4` kéo EF Core **10.0.15**, còn `EF Design 10.0.16` kéo **10.0.16**. Kết quả là Infrastructure được build với bản cao hơn bản mà Api thấy. Sửa bằng `CentralPackageTransitivePinningEnabled=true` cộng ghim `Microsoft.EntityFrameworkCore*` = 10.0.16: phiên bản ghi trong file trung tâm áp luôn cho gói kéo theo gián tiếp.

## 3. Domain và mô hình dữ liệu
3 schema, chia theo "độ tin cậy và vòng đời":

| Schema | Bảng | Đặc điểm |
|---|---|---|
| `raw` | `ingest_run`, `vendor_payload` | Dữ liệu gốc từ vendor, không bao giờ sửa. Dùng để chạy lại parser mà không tốn credit |
| `core` | `seed`, `author`, `sound`, `sound_chart_entry`, `video`, `video_hashtag`, `video_source`, `video_snapshot`, `media_asset` | Dữ liệu đã chuẩn hóa: **nguồn sự thật** |
| `analytics` | `weekly_hot_sound`, `video_analysis`, `hook_embedding`, `hook_cluster`, `hook_cluster_member`, `style_dictionary_entry` | Dữ liệu suy ra. Xóa đi vẫn tính lại được |

### Các quyết định thiết kế đáng chú ý
1. **Chống trùng ngay bằng khóa chính.** `video.video_id` và `sound.music_id` là PK, nên một video thấy 5 lần vẫn chỉ có 1 dòng. Mỗi lần thấy được ghi vào `video_source` (nguồn gốc) và `video_snapshot` (số liệu tại thời điểm đó).
2. **Tham chiếu mềm** (`video.music_id`, `video.author_id` không có khóa ngoại). Lúc nạp hàng loạt, video có thể về **trước** khi bài nhạc kịp có trong bảng `sound`. Nếu có khóa ngoại, phải nạp đúng thứ tự, hoặc cả lô bị từ chối chỉ vì một bài thiếu. Code ingest (Bước 4) sẽ upsert `sound` từ chính dữ liệu video. Các bảng "con" thật sự như `video_hashtag` và `video_snapshot` thì **có** khóa ngoại với `ON DELETE CASCADE`.
3. **Enum lưu dạng chuỗi** (`"Weekly"`, `"Medium"`). Mở Metabase là đọc hiểu ngay, và thêm giá trị mới không làm lệch dữ liệu cũ. Còn `hook_type`, `format` thì để **text tự do**, vì taxonomy sẽ thay đổi theo thời gian.
4. **Tiền dùng `numeric(12,6)`.** nextgensda tính $0.00018 mỗi video, nên `float` sẽ sai số khi cộng hàng nghìn lần.
5. **snake_case** (`EFCore.NamingConventions`): C# viết `VideoId`, Postgres có cột `video_id`. Đây là chuẩn của Postgres, nên viết SQL tay không phải đặt `"VideoId"` trong ngoặc kép.
6. **Index đặc biệt:**
   - `gin_trgm_ops` trên `sound.title` và `video.caption`: tìm gần đúng ("espresso" khớp "Espresso (sped up)").
   - `hnsw` + `vector_cosine_ops` trên `hook_embedding`: tìm "10 hook giống nhất" nhanh, kể cả khi có hàng trăm nghìn vector.
7. **Đổi so với plan: CHƯA chia partition** cho `video_snapshot` và `sound_chart_entry`. Với 3,000 video và 150 bài mỗi tuần, một năm chỉ khoảng 150 nghìn dòng snapshot. Postgres xử lý mức này bằng index thường rất dễ. Partition thêm độ phức tạp (EF không tự tạo, phải viết SQL tay) mà chưa có lợi. Ngưỡng nên cân nhắc lại là vài chục triệu dòng.

### Fluent API thay vì attribute
Cấu hình bảng nằm trong `Infrastructure/Persistence/Configurations/*.cs` (`IEntityTypeConfiguration<T>`), không gắn `[Table]`, `[Key]` vào entity. Nhờ vậy Domain sạch, không phụ thuộc EF.

## 4. Connection string: điểm duy nhất cần đổi khi lên server
| Tên | User | Dùng cho |
|---|---|---|
| `ConnectionStrings:Trends` | `trendhub_app` | Api, Worker |
| `ConnectionStrings:Migrator` | `trendhub_owner`, `Pooling=false` | `dotnet ef`, efbundle, Hangfire (Bước 3) |

Thứ tự .NET đọc cấu hình (cái sau ghi đè cái trước): `appsettings.json` → `appsettings.{Env}.json` → **user-secrets** (chỉ khi Development) → **biến môi trường** → tham số dòng lệnh.

- **Local:** `./scripts/dev-secrets.sh` đọc `.env` rồi ghi vào `~/.microsoft/usersecrets/trendhub-local/secrets.json`. File này **ở ngoài repo**.
- **Server:** đặt biến môi trường `ConnectionStrings__Trends=Host=…;SSL Mode=VerifyFull;…` (hai dấu `_` thay cho `:`). **Không sửa dòng code nào.**

`DependencyInjection.AddTrendHubPersistence` tạo một `NpgsqlDataSource` dùng chung (pool kết nối, có `UseVector()`), cho cả EF Core lẫn SQL thô (`/api/catalog`) và COPY hàng loạt (Bước 4).

## 5. Migration: từ code thành bảng
```bash
cd backend
dotnet tool restore                          # cài dotnet-ef theo dotnet-tools.json
# 1) Sinh migration từ model C# (KHÔNG cần DB):
dotnet ef migrations add Init --project src/TrendHub.Infrastructure \
      --startup-project src/TrendHub.Infrastructure --output-dir Persistence/Migrations
# 2) Đóng gói mọi migration thành 1 file chạy được:
dotnet ef migrations bundle --project src/TrendHub.Infrastructure \
      --startup-project src/TrendHub.Infrastructure --output ./efbundle --force
# 3) Áp lên DB bằng user OWNER:
./efbundle --connection "<chuỗi Migrator>"
# (tùy chọn) Xuất SQL idempotent cho DBA xem trước khi áp lên server:
dotnet ef migrations script --idempotent ... -o ../db/migrations/trendhub-idempotent.sql
```
| Cách áp migration | Ưu | Nhược | Chọn? |
|---|---|---|---|
| **efbundle** | Một file, không cần mã nguồn hay SDK trên server. Có khóa chống chạy song song | Phải build lại khi có migration mới | ✅ |
| Script SQL idempotent | DBA đọc và duyệt được từng lệnh | Phải chạy bằng psql | ✅ dùng kèm để xem lại |
| `db.Database.Migrate()` lúc app khởi động | Tiện | Chạy bằng user app (không có quyền tạo bảng). Nhiều instance cùng migrate dễ tranh nhau. Microsoft khuyên tránh | ❌ |

Worker có `StartupCheck`: lúc khởi động, nếu còn migration chưa áp dụng thì **báo lỗi rõ ràng**, không tự migrate.

## 6. Api
- `GET /health`: trả DB, user đang dùng (phải là `trendhub_app`), phiên bản Postgres và danh sách extension.
- `GET /api/catalog`: mọi bảng trong 3 schema, kèm **số dòng thật**, mô tả, cột và kiểu dữ liệu. Đọc từ `information_schema`, nên thêm bảng mới là tự hiện. Đây là nền cho trang "Kho có gì" ở frontend.
- `GET /openapi/v1.json` (OpenAPI 3.1.1): frontend sẽ sinh type TypeScript từ đây. `GET /scalar`: giao diện để thử API.

**Minimal API thay vì Controller:** ít code hơn, mỗi nhóm endpoint là một file `Endpoints/*.cs` với hàm `Map…Endpoints()`.

## 7. Kết quả kiểm tra thật
```
dotnet build TrendHub.slnx            → Build succeeded, 0 warning
dotnet test                           → Passed 1/1 (Testcontainers: pgvector/pgvector:pg17 mới tinh)
./efbundle --connection $Migrator     → Applying migration '…_Init'. Done.
GET /health  → {"user":"trendhub_app","serverVersion":"17.12…","extensions":["pg_trgm 1.6","plpgsql 1.0","vector 1.0.0"]}
GET /api/catalog → 17 bảng (raw 2, core 9, analytics 6), rows=0
Worker       → "Worker sẵn sàng. DB đã cập nhật schema. video=0, sound=0"
```
Quyền tự nhận (nhờ `ALTER DEFAULT PRIVILEGES` ở Bước 1): `trendhub_app` có SELECT/INSERT/UPDATE/DELETE, `trendhub_ro` chỉ có SELECT, trên mọi bảng mới mà không phải GRANT tay.

### Bài học từ test: tham số hóa vector
Viết `OrderBy(e => e.Embedding.CosineDistance(Vec(0.9f, 0.1f)))` gây lỗi `42601 syntax error at or near "["`: EF chèn vector thẳng vào SQL dưới dạng literal. Cách đúng là **gán vào biến trước** (`var q = Vec(...)`), để EF gửi nó như tham số `$1`. Quy tắc chung: giá trị lấy từ bên ngoài luôn đi qua biến hoặc tham số.

## 8. Tự chạy lại
```bash
docker compose up -d                       # (Bước 1)
./scripts/dev-secrets.sh                   # nạp connection string
cd backend && dotnet tool restore && dotnet build TrendHub.slnx
dotnet ef migrations bundle --project src/TrendHub.Infrastructure --startup-project src/TrendHub.Infrastructure -o ./efbundle --force
./efbundle --connection "$(dotnet user-secrets list --id trendhub-local | sed -n 's/^ConnectionStrings:Migrator = //p')"
dotnet run --project src/TrendHub.Api      # mở http://localhost:5080/scalar
dotnet test                                # cần Docker đang chạy
```

## Lỗi hay gặp
| Triệu chứng | Nguyên nhân | Cách sửa |
|---|---|---|
| `Thiếu ConnectionStrings:Trends` | Chưa nạp secrets | `./scripts/dev-secrets.sh` |
| `permission denied for schema public` khi chạy efbundle | Đang dùng chuỗi `Trends` (user app) | Dùng chuỗi `Migrator` |
| Worker báo "còn N migration chưa áp dụng" | Thêm migration mới nhưng chưa chạy bundle | Build lại bundle rồi chạy |
| `CS1705 … higher version than referenced` | Lệch phiên bản gói gián tiếp | Ghim trong `Directory.Packages.props` (đã bật transitive pinning) |
| Test lỗi `Docker is either not running…` | Testcontainers cần Docker | Mở Docker Desktop |

## Bài tập
1. Thêm cột `bpm` (int, nullable) vào `Sound`, rồi chạy `dotnet ef migrations add AddSoundBpm …`. Đọc file migration sinh ra, tạo lại bundle và chạy. Gọi `/api/catalog` để thấy cột mới. Xong thì xóa bằng `dotnet ef migrations remove` trước khi áp, hoặc tạo migration ngược lại.
2. Vào Metabase (user `trendhub_ro`), chọn *Sync database schema now*, và xem 17 bảng hiện ra.
3. Trả lời: vì sao `video_hashtag` có khóa ngoại tới `video`, còn `video.music_id` thì không?
