# Bước 1: Hạ tầng local bằng Docker (Postgres + S3 + Metabase)

## Mục tiêu
Một lệnh `docker compose up -d` dựng đủ 3 dịch vụ mà app C# sẽ dùng:

| Dịch vụ | Image | Cổng (chỉ mở cho máy mình) | Vai trò |
|---|---|---|---|
| `postgres` | `pgvector/pgvector:pg17` | 5432 | Kho dữ liệu chính |
| `s3` | `rustfs/rustfs:1.0.7` | 9000 (API), 9001 (web) | Lưu ảnh bìa, MP4 top 10%, khung hình |
| `s3-init` | `amazon/aws-cli` | — | Chạy 1 lần để tạo bucket `trendhub-media`, rồi tự tắt |
| `metabase` | `metabase/metabase` | 3000 | Xem bảng và vẽ biểu đồ bằng SQL, không cần code |

```
              máy Mac của bạn (127.0.0.1)
 ┌───────────────────────────────────────────────────────┐
 │  dotnet Api/Worker (Bước 2+)      trình duyệt          │
 │        │  :5432          │ :9000        │ :3000  :9001 │
 │  ┌─────▼─────┐   ┌──────▼──────┐  ┌────▼─────┐        │
 │  │ postgres  │◄──┤  metabase   │  │   s3     │◄─ s3-init (tạo bucket)
 │  │ volume    │   │ (user ro)   │  │ volume   │        │
 │  │ pgdata    │   └─────────────┘  │ s3data   │        │
 │  └───────────┘                    └──────────┘        │
 └───────────────────────────────────────────────────────┘
```

## Khái niệm cần biết
- **Image và container.** *Image* là bản đóng gói phần mềm, chỉ đọc. *Container* là một lần chạy của image. Xóa container không mất image.
- **Named volume** (`pgdata`, `s3data`, `metabasedata`): ổ đĩa do Docker quản lý, **tách khỏi container**. Nhờ vậy `docker compose down` rồi `up` lại thì dữ liệu vẫn còn. Chỉ khi chạy `docker compose down -v` thì dữ liệu mới bị xóa thật.
- **`127.0.0.1:5432:5432`**: chỉ máy bạn kết nối được. Nếu viết `5432:5432` thì cả mạng LAN, ví dụ wifi quán cà phê, cũng thấy DB.
- **`healthcheck`**: Docker hỏi `pg_isready` mỗi 5 giây. Metabase có `depends_on: condition: service_healthy`, nên chỉ khởi động khi Postgres đã sẵn sàng thật.
- **`/docker-entrypoint-initdb.d`**: Postgres chạy các file trong thư mục này **đúng một lần**, khi volume còn trống. Sửa `roles.sql` sau khi đã khởi tạo thì **không** tự chạy lại (xem phần lỗi hay gặp).
- **`${BIEN:?thông báo}`** trong compose: nếu `.env` thiếu biến này, compose dừng ngay và báo lỗi, thay vì chạy với mật khẩu rỗng.

## Tại sao chọn vậy, và không chọn cái khác
| Quyết định | Lý do | Phương án bị loại |
|---|---|---|
| Docker Compose | Một file mô tả toàn bộ hạ tầng, đọc là hiểu, chạy giống nhau trên mọi máy | Cài Postgres thẳng bằng Homebrew: khó dọn, lệch phiên bản. .NET Aspire: giấu hạ tầng trong code C#, khó học hơn |
| `pgvector/pgvector:pg17` | Postgres chính thức cộng sẵn pgvector. PG17 có trên mọi dịch vụ managed (RDS, Azure, Neon, Supabase) | PG18: vài provider chưa hỗ trợ. Image `postgres` thường: phải tự build pgvector |
| **RustFS** thay MinIO | **MinIO đã ngừng phát hành image Docker miễn phí** (đã thử `docker pull minio/minio`, lỗi "repository does not exist"). RustFS: Apache-2.0, bản 1.0.7, API S3, có web console | SeaweedFS: ổn định nhưng phải tự viết file JSON để cấu hình user S3. Lưu file thẳng ra ổ đĩa: không chuyển lên cloud được |
| AWS CLI để tạo bucket | Đúng công cụ dùng với S3 hoặc R2 thật, nên học một lần dùng mọi nơi | `mc` của MinIO: gắn với MinIO |
| Metabase lưu cấu hình vào file H2 riêng | Dashboard của Metabase không lẫn vào dữ liệu trend | Lưu vào chính Postgres: phải tạo thêm DB và role |

## Mô hình 3 role trong Postgres (`db/sql/roles.sql`)
| Role | Được làm | Ai dùng |
|---|---|---|
| `postgres` (superuser) | Mọi thứ | **Chỉ** dùng để khởi tạo. App không bao giờ dùng |
| `trendhub_owner` | Sở hữu DB, tạo và sửa bảng | EF migration (Bước 2), Hangfire |
| `trendhub_app` | SELECT/INSERT/UPDATE/DELETE, **không** tạo hay xóa bảng | Api, Worker |
| `trendhub_ro` | Chỉ SELECT | Metabase |

**Mẹo quan trọng: `ALTER DEFAULT PRIVILEGES FOR ROLE trendhub_owner …`.** Lệnh này nghĩa là: mọi bảng mà owner tạo **sau này** sẽ tự động cấp quyền cho app và ro. Nhờ vậy, khi thêm bảng mới bằng migration, không phải nhớ chạy `GRANT`.

**Tại sao không dùng một user duy nhất:** nếu app bị lỗi hoặc bị tấn công (SQL injection), nó cũng không thể `DROP TABLE`. Metabase, công cụ mà nhiều người có thể bấm vào, không thể xóa dữ liệu. Khi lên server, chạy lại đúng file `roles.sql` là có cùng mô hình.

### Kết quả kiểm tra thật (đã chạy)
```
[trendhub_owner] owner tạo bảng OK
[trendhub_app]   app ghi OK, id=1
[trendhub_app]   ERROR: permission denied for schema demo      ← app không tạo được bảng ✔
[trendhub_ro]    ro đọc OK: hello
[trendhub_ro]    ERROR: permission denied for table t          ← ro không xóa được ✔
```

## Lệnh đã chạy
```bash
cp .env.example .env            # (đã tạo sẵn với mật khẩu ngẫu nhiên: openssl rand -hex 16)
docker compose up -d
docker compose ps               # xem trạng thái
docker compose exec postgres psql -U postgres -d trendhub -c "\dx"   # xem extension
```

## Tự kiểm tra
1. `docker compose ps`: `postgres` phải ở trạng thái `healthy`. `s3-init` đã chạy xong và thoát, nên không hiện.
2. Mở **http://localhost:9001/rustfs/console/** → đăng nhập bằng `S3_ACCESS_KEY` và `S3_SECRET_KEY` trong `.env` → thấy bucket `trendhub-media`.
3. Mở **http://localhost:3000** → tạo tài khoản admin Metabase → *Add a database*:
   - loại PostgreSQL;
   - **Host `postgres`** (tên service trong mạng Docker, **không** phải `localhost`), Port `5432`;
   - DB `trendhub`, user `trendhub_ro`, mật khẩu `TRENDHUB_RO_PASSWORD`.

   Hiện DB còn trống. Từ Bước 2 sẽ có bảng.
4. Kết nối bằng DBeaver/TablePlus (nếu có): `localhost:5432`, user `trendhub_ro`.

## Lỗi hay gặp
| Triệu chứng | Nguyên nhân | Cách sửa |
|---|---|---|
| `required variable … is missing` | Chưa tạo `.env` | `cp .env.example .env` rồi điền mật khẩu |
| Sửa mật khẩu trong `.env` nhưng không đăng nhập được | Role được tạo **lần đầu** với mật khẩu cũ | `docker compose down -v && docker compose up -d` (**xóa sạch dữ liệu**). Hoặc đổi bằng `ALTER ROLE … PASSWORD` |
| `port is already allocated` | Máy đã có Postgres khác chạy ở 5432 | Đổi `POSTGRES_PORT=5433` trong `.env` |
| Metabase báo "connection refused" tới `localhost` | Bên trong container, `localhost` là chính container Metabase | Dùng host `postgres` |
| Console S3 trả 403 | Mở nhầm `http://localhost:9001/` | Dùng `/rustfs/console/` |

## Bài tập
1. Chạy `docker compose down`, rồi `docker compose up -d`. Kiểm tra lại `\dx`: extension vẫn còn, vì volume không bị xóa.
2. Upload một ảnh vào bucket qua web console, rồi liệt kê bằng CLI:
   `docker compose run --rm s3-init "aws --endpoint-url http://s3:9000 s3 ls s3://trendhub-media"`
3. Đọc `db/sql/roles.sql` và trả lời: nếu bỏ dòng `GRANT USAGE ON SCHEMAS` thì `trendhub_app` sẽ gặp lỗi gì? (Gợi ý: xem kết quả `permission denied for schema` ở trên.)
