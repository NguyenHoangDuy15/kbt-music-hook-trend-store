-- =====================================================================
-- Tạo role + extension cho TrendHub.
-- Chạy bằng superuser (local: tự chạy khi container Postgres khởi tạo lần đầu;
-- server: chạy tay 1 lần bằng tài khoản admin của provider).
--
-- Cách chạy tay:
--   psql "$ADMIN_URL" -v owner_pw='...' -v app_pw='...' -v ro_pw='...' \
--        -v db=trendhub -f db/sql/roles.sql
-- =====================================================================

-- 1) Ba role, mỗi role một việc (nguyên tắc "quyền tối thiểu")
--    trendhub_owner : sở hữu schema/bảng, chạy migration và Hangfire
--    trendhub_app   : Api + Worker, chỉ SELECT/INSERT/UPDATE/DELETE dữ liệu
--    trendhub_ro    : Metabase, chỉ SELECT
SELECT format('CREATE ROLE trendhub_owner LOGIN PASSWORD %L', :'owner_pw')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'trendhub_owner') \gexec
SELECT format('CREATE ROLE trendhub_app LOGIN PASSWORD %L', :'app_pw')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'trendhub_app') \gexec
SELECT format('CREATE ROLE trendhub_ro LOGIN PASSWORD %L', :'ro_pw')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'trendhub_ro') \gexec

-- 2) Owner sở hữu database và schema public → được tạo schema mới (raw/core/analytics/hangfire)
SELECT format('ALTER DATABASE %I OWNER TO trendhub_owner', :'db') \gexec
\connect :db
ALTER SCHEMA public OWNER TO trendhub_owner;

-- 3) Extension cần quyền superuser → tạo sẵn ở đây
--    vector  : lưu embedding hook (pgvector)
--    pg_trgm : tìm kiếm gần đúng tên bài hát / caption
CREATE EXTENSION IF NOT EXISTS vector;
CREATE EXTENSION IF NOT EXISTS pg_trgm;

-- 4) Quyền mặc định: MỌI schema/bảng/sequence mà trendhub_owner tạo SAU NÀY
--    (qua EF migration) sẽ tự cấp quyền cho app và ro → không phải GRANT tay mỗi lần thêm bảng.
ALTER DEFAULT PRIVILEGES FOR ROLE trendhub_owner GRANT USAGE ON SCHEMAS TO trendhub_app, trendhub_ro;
ALTER DEFAULT PRIVILEGES FOR ROLE trendhub_owner GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO trendhub_app;
ALTER DEFAULT PRIVILEGES FOR ROLE trendhub_owner GRANT USAGE, SELECT, UPDATE ON SEQUENCES TO trendhub_app;
ALTER DEFAULT PRIVILEGES FOR ROLE trendhub_owner GRANT SELECT ON TABLES TO trendhub_ro;
GRANT USAGE ON SCHEMA public TO trendhub_app, trendhub_ro;

-- 5) Chặn app/ro tự tạo đối tượng (chỉ owner mới đổi cấu trúc DB)
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
