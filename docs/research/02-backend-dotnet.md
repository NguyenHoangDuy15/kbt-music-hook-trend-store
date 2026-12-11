# C#/.NET backend architecture for a TikTok-trend ingestion + API service (as of Dec 2026)

> NOTE: Written while the session was in plan mode, so it was saved here rather than to the requested scratchpad path. Intended destination: /private/tmp/claude-501/s/908911137211/scratchpad/research_notes/Kiến trúc kho trend TikTok US/backend_dotnet.md

## Q1. Which .NET version, and how should the solution be laid out?

### Takeaway
Use **.NET 10 (LTS, released Nov 11 2025, supported until Nov 14 2028)**. As of Dec 11 2026, .NET 9 (STS) and .NET 8 both reached end of support on **Nov 10 2026**, so do not start on .NET 9. Use a modular monolith with Api, Worker, Domain/Application, Infrastructure and AppHost (Aspire) projects. Run Api and Worker as separate processes from day one, because they share code but not runtime.

### Cited Findings
- LTS releases get 3 years of free support. The policy page lists .NET 10 as released Nov 11 2025 with end of support Nov 14 2028 — [.NET Support Policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)
- In Sept 2025 Microsoft extended STS support from 18 to 24 months. As a result, **.NET 8 and .NET 9 reach end of support on the same day, Nov 10 2026** — [.NET Blog: STS releases supported for 24 months](https://devblogs.microsoft.com/dotnet/dotnet-sts-releases-supported-for-24-months/)
- Search snapshots of the policy page from earlier in 2026 show .NET 9 still in "active/maintenance", while the newest snapshot shows EOS Nov 10 2026. The difference comes from caching, not a contradiction — [.NET Support Policy](https://dotnet.microsoft.com/platform/support/policy/dotnet-core)
- The ecosystem is already on 10.x: Npgsql EF provider 10.0.x is stable (10.0.3 on NuGet) and 11.0 previews are listed. Pgvector.EntityFrameworkCore supports EF Core 9, 10 and 11 — [NuGet Npgsql.EntityFrameworkCore.PostgreSQL](https://www.nuget.org/packages/Npgsql.EntityFrameworkCore.PostgreSQL); [pgvector-dotnet](https://github.com/pgvector/pgvector-dotnet)

### Inferences
- Recommended layout (single repo, one `.sln`/`.slnx`):
  - `src/Trends.Domain`: entities (Video, Sound, Hashtag, Creator, Snapshot), value objects, no dependencies.
  - `src/Trends.Application`: use cases, ports (`ITrendSource`, `IObjectStore`, `IEmbeddingService`), DTOs.
  - `src/Trends.Infrastructure`: EF Core DbContext and migrations, Npgsql COPY/upsert repositories, typed HttpClients (Apify, EnsembleData, TikTok Business), S3 store, Anthropic client.
  - `src/Trends.Api`: ASP.NET Core Minimal APIs and OpenAPI, read-only queries for the Node frontend.
  - `src/Trends.Worker`: Generic Host with the scheduler (Hangfire server or TickerQ), ingestion pipelines and media processing.
  - `src/Trends.AppHost` plus `src/Trends.ServiceDefaults` (Aspire): local orchestration, OpenTelemetry and health-check defaults.
  - `tools/Trends.MediaWorker` (optional, Python): Whisper/PySceneDetect if done outside .NET.
- Split the Worker from the Api immediately, because the two need different scaling and failure isolation. Long scrapes and ffmpeg/Whisper runs are CPU-heavy, have bursty memory use and can crash; none of that should take down the API. Both can share Infrastructure and the same DB. "Modular monolith" here means one codebase and one DB with two or three deployables. Avoid microservices for a solo or small team.
- Avoid heavy Clean Architecture ceremony (MediatR plus repository-per-entity). For a small team, vertical-slice folders inside Application/Api keep velocity.

### Gaps
- I did not verify a .NET 11 GA date. .NET 11 would be STS (odd-numbered) and is expected Nov 2026, but I found no confirmation that it shipped. In any case, LTS .NET 10 is the safer baseline.

---

## Q2. Data access: EF Core vs Dapper, migrations, jsonb and bulk upsert

### Takeaway
Use **EF Core 10 with Npgsql.EntityFrameworkCore.PostgreSQL 10.0.x** for the schema, migrations and most queries. For hot ingestion paths, drop down to **raw Npgsql** (binary COPY into a staging table, then `INSERT … ON CONFLICT DO UPDATE`). Add Dapper only if you want a micro-ORM for read-heavy analytics SQL; it is optional. Ship migrations as an **EF migrations bundle** (or an idempotent SQL script) run as a one-shot job, not `Migrate()` on startup across replicas.

### Cited Findings
- Npgsql EF provider 10.0 adds full support for mapping .NET types as **JSON complex types** (EF 10), fixing problems with the earlier owned-entity JSON mapping. It also supports PG18 virtual generated columns — [Npgsql EF Core 10.0 release notes](https://www.npgsql.org/efcore/release-notes/10.0.html)
- Npgsql 10.0 driver changes: drops .NET 6; **DateOnly/TimeOnly** returned by default for date/time (a breaking change); **GSSAPI session encryption on by default**, which can raise `Cannot load library libgssapi_krb5.so.2` on some Linux images; TLS validation with a supplied root CA now uses **only that CA**, not the system store — [Npgsql 10.0 release notes](https://www.npgsql.org/doc/release-notes/10.0.html)
- Microsoft guidance: "For automated deployment, use a **migration bundle**… can be generated in CI and executed later without the .NET SDK, EF tools, or source code". Use a SQL script "when the SQL must be reviewed… or handed to a DBA" — [EF Core: Applying Migrations](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)
- Bundle usage: `dotnet ef migrations bundle --self-contained --target-runtime linux-x64 --output artifacts/efbundle`, then `ASPNETCORE_ENVIRONMENT=Production ./efbundle --connection "$DEPLOYMENT_CONNECTION_STRING"`. Setting the environment explicitly prevents the bundle from loading dev user-secrets — [EF Core: Applying Migrations](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)
- EF Core 9+ takes a **database-wide migration lock**, and `Migrate()` throws if there are pending model changes. Use `dotnet ef migrations has-pending-model-changes` in CI. Container advice: "run it as a one-shot deployment job… don't make every application replica run migrations from its entrypoint". Use a separate schema-privileged deployment identity — [EF Core: Applying Migrations](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)
- Aspire integration: `AddEFMigrations` handles local runs; `PublishAsMigrationBundle` / `PublishAsMigrationScript` produce bundles or scripts for Docker Compose, Kubernetes and ACA — [EF Core: Applying Migrations](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)

### Inferences
- **Raw vendor payloads:** keep a `raw_payloads` table (`id bigserial`, `source text`, `actor/run id`, `fetched_at timestamptz`, `payload jsonb`) and parse into normalized tables. Map `payload` as `JsonDocument` or `string` with `HasColumnType("jsonb")`; JSON complex types are for typed sub-objects. jsonb works identically on every managed Postgres, so it does not hurt portability.
- **Dedup by video id:** a natural unique key `(platform, video_id)`. Pattern per batch:
  1. `CREATE TEMP TABLE stg (LIKE videos INCLUDING DEFAULTS) ON COMMIT DROP;`
  2. `await using var w = await conn.BeginBinaryImportAsync("COPY stg (video_id, …) FROM STDIN (FORMAT BINARY)");` then write rows and `await w.CompleteAsync();`
  3. `INSERT INTO videos SELECT … FROM stg ON CONFLICT (platform, video_id) DO UPDATE SET play_count = EXCLUDED.play_count, last_seen_at = EXCLUDED.last_seen_at WHERE videos.* IS DISTINCT FROM …;`
  
  This needs no extra library and works on RDS, Azure, Supabase and Neon. For small batches (under ~1k rows), a single multi-row `INSERT … ON CONFLICT` via `ExecuteSqlRaw`/Dapper is enough.
- **EFCore.BulkExtensions:** rejected as the default. It adds a dependency and licensing questions; my unverified recollection is that recent versions moved to a dual or commercial license for larger companies. Plain Npgsql COPY plus ON CONFLICT is portable, fast and free.
- **DbUp/FluentMigrator:** reasonable only if you want SQL-first migrations without EF. Since EF is already the ORM, bundles plus idempotent scripts cover moving to a server DB. Hand-written SQL for partitions, materialized views and HNSW can live inside EF migrations via `migrationBuilder.Sql(...)`.

### Gaps
- I did not fetch Npgsql COPY docs or EFCore.BulkExtensions license terms this session. The COPY API names (`BeginBinaryImportAsync`, `CompleteAsync`) come from known Npgsql API, and the BulkExtensions license claim is unverified.

---

## Q3. Scheduling and background jobs: Hangfire vs Quartz.NET vs BackgroundService vs TickerQ

### Takeaway
For a solo or small team that wants a dashboard, retries and Postgres persistence with the fewest surprises, use **Hangfire 1.8.x with Hangfire.PostgreSql 1.21.x**. **TickerQ** (EF Core-backed, PostgreSQL supported, built-in dashboard) is a credible modern alternative, but it is younger and most comparative claims are vendor-authored. Use plain `BackgroundService` only for trivial loops (for example a queue consumer), and Quartz.NET only if you need complex calendars or triggers. Its dashboard story is weaker.

### Cited Findings
- Hangfire.PostgreSql latest is **1.21.1** (Feb 2026), the community PostgreSQL storage for Hangfire (core targets SQL Server) — [NuGet Hangfire.PostgreSql](https://www.nuget.org/packages/Hangfire.PostgreSql)
- Hangfire.Core on NuGet: **1.8.23** — [NuGet Hangfire.Core](https://www.nuget.org/packages/hangfire.core)
- Hangfire's global `AutomaticRetry` filter retries **10 times by default** with exponential back-off. Override per job with `[AutomaticRetry(Attempts = 0)]` or replace the global filter — [Hangfire docs: Dealing with exceptions](https://docs.hangfire.io/en/latest/background-processing/dealing-with-exceptions.html). Since 1.8 the global filter uses `AttemptsExceededAction.Delete` by default — [Hangfire 1.8.0-rc2 notes](https://www.nuget.org/packages/Hangfire/1.8.0-rc2). Disabling retries does not guarantee single execution (re-queue on shutdown) — [Hangfire API ref](https://api.hangfire.io/html/T_Hangfire_AutomaticRetryAttribute.htm)
- TickerQ.EntityFrameworkCore **11.5.1**: scheduler host DBs include **PostgreSQL**, SQL Server, SQLite, MySQL and others; per-job retries with explicit intervals (e.g. 60s, 300s); dashboard via `options.AddDashboard(basePath: "/tickerq-dashboard")` with optional basic auth and live trigger/cancel/edit; distributed locking in EF mode; completed tickers are **kept until deleted** or an opt-in retention policy removes them — [NuGet TickerQ.EntityFrameworkCore](https://www.nuget.org/packages/TickerQ.EntityFrameworkCore)
- TickerQ uses source generators instead of reflection — [Anton DevTips: TickerQ](https://antondevtips.com/blog/tickerq-the-modern-dotnet-job-scheduler-that-beats-quartz-and-hangfire). The TickerQ comparison page that rates it best is vendor-authored — [TickerQ comparison](https://tickerq.arcenox.com/comparison/comparison-other-libraries.html), which I could not fetch (TLS cert error).
- Community benchmark (unverified methodology) at 10k jobs: Quartz.NET ~109 MB vs Hangfire ~750 MB memory — [DEV: WJb vs Quartz vs Hangfire](https://dev.to/ukrguru/wjb-vs-quartz-vs-hangfire-benchmarks-2ohi)
- Quartz.NET is described as strong for scheduling but more complex to set up — [Code Maze: Quartz vs Hangfire](https://code-maze.com/chsarp-the-differences-between-quartz-net-and-hangfire/)

### Inferences
- Pattern: Hangfire **server runs only in Worker**. The Api can host the dashboard read-only (`app.UseHangfireDashboard("/jobs", new DashboardOptions { Authorization = [...], IsReadOnlyFunc = _ => true })`) or the Worker can expose it. Recurring jobs:
  `RecurringJob.AddOrUpdate<ApifyTrendIngest>("apify-trending-us", j => j.RunAsync(CancellationToken.None), "0 */2 * * *");`
  Use `[DisableConcurrentExecution(600)]` to avoid overlapping scrapes, and put Hangfire tables in their own schema (`new PostgreSqlStorageOptions { SchemaName = "hangfire" }`), using the same connection string.
- Keep each job idempotent (upsert by video_id), because both Hangfire and TickerQ are at-least-once.
- Choose TickerQ if you prefer EF-native tables in your own DbContext and strongly-typed cron functions, and accept a younger ecosystem. Choose Hangfire for maturity and the most documentation and StackOverflow answers.
- Large memory use is irrelevant at this scale (tens to hundreds of jobs per day).

### Gaps
- I did not verify current Hangfire Pro pricing or the Quartz.NET 3.x/4.x version and dashboard options as of Dec 2026.

---

## Q4. HTTP resilience, typed clients, rate limiting, and calling Apify

### Takeaway
Use one typed `HttpClient` per vendor via `IHttpClientFactory`, with **Microsoft.Extensions.Http.Resilience** (Polly v8 underneath). Apply `AddStandardResilienceHandler` with *tuned* timeouts for scraper APIs, because the defaults (10s attempt, 30s total) are far too short for Apify sync runs. For Apify, prefer **async run, then poll or webhook, then fetch dataset items**. `run-sync-get-dataset-items` is capped at **300s** and returns 408 on overrun.

### Cited Findings
- Standard handler pipeline (outer to inner) and defaults: **Rate limiter** (permit 1000, queue 0), then **Total timeout 30s**, then **Retry** (3 retries, exponential, jitter, 2s base), then **Circuit breaker** (10% failure ratio, min throughput 100, 30s sampling, 5s break), then **Attempt timeout 10s**. Retries and the breaker handle 5xx, 408, 429, `HttpRequestException` and `TimeoutRejectedException` — [MS Learn: HTTP resilience](https://learn.microsoft.com/en-us/dotnet/core/resilience/http-resilience)
- "You should only add one resilience handler and avoid stacking handlers". Use `AddResilienceHandler("name", builder => …)` for a custom pipeline, `RemoveAllResilienceHandlers()` to override defaults set by `ConfigureHttpClientDefaults`, and `options.Retry.DisableForUnsafeHttpMethods()` to avoid retrying POSTs — [MS Learn: HTTP resilience](https://learn.microsoft.com/en-us/dotnet/core/resilience/http-resilience)
- Apify sync endpoint: `POST https://api.apify.com/v2/actors/:actorId/run-sync-get-dataset-items` (`actorId` can be `username~actor-name`, body = actor input). If the run exceeds **300 seconds** it returns **408** `run-timeout-exceeded`, and on a broken connection you get no run info. Query params: `timeout`, `memory`, `format`, `limit`, `offset`, `fields`, `clean`. For long runs, use the async Run Actor endpoint (supports `webhooks`) — [Apify API: run-sync-get-dataset-items](https://docs.apify.com/api/v2/act-run-sync-get-dataset-items-post)

### Inferences
- Config sketch:
  ```csharp
  builder.Services.AddHttpClient<ApifyClient>(c => {
      c.BaseAddress = new("https://api.apify.com/v2/");
      c.DefaultRequestHeaders.Authorization = new("Bearer", cfg["Apify:Token"]);
      c.Timeout = Timeout.InfiniteTimeSpan; // let Polly own timeouts
  }).AddStandardResilienceHandler(o => {
      o.AttemptTimeout.Timeout = TimeSpan.FromSeconds(330);   // > Apify 300s sync cap
      o.TotalRequestTimeout.Timeout = TimeSpan.FromMinutes(12);
      o.CircuitBreaker.SamplingDuration = TimeSpan.FromMinutes(11); // must be >= 2x attempt timeout (validation rule)
      o.Retry.DisableForUnsafeHttpMethods(); // POST starts a paid run, don't auto-retry
  });
  ```
  For EnsembleData and TikTok Business API, use separate typed clients with their own `RateLimiter` (e.g. `AddResilienceHandler` with `AddRateLimiter(new SlidingWindowRateLimiter(...))`) sized to each vendor's quota, and a per-day unit budget in DB.
- Do not auto-retry POSTs that start paid Apify runs. Instead, store the `runId`, and let the scheduler job poll `GET /actor-runs/{id}` and then `GET /datasets/{datasetId}/items?clean=true&format=json`. This makes retries idempotent and cheap.
- Apify also publishes an official API client for JS and Python. For C#, plain HttpClient with typed records is simplest; I found no official Apify .NET SDK (unverified).
- The Apify token in the `Authorization: Bearer` header (rather than `?token=`) keeps secrets out of logs. The Apify page I fetched did not state the auth mechanism, so verify it.

### Gaps
- EnsembleData and TikTok Business Discovery API rate limits and quotas were not researched here; they belong to other researchers' scope.
- The constraint that the circuit-breaker sampling duration must be ≥ 2× attempt timeout comes from my knowledge of the options validation, not from the fetched page.

---

## Q5. pgvector with .NET (hook text and frame embeddings)

### Takeaway
Use **Pgvector.EntityFrameworkCore** (supports EF Core 9/10/11) with `UseVector()`, a `vector(N)` column and an **HNSW index with `vector_cosine_ops`**. pgvector is available on all target managed providers (RDS/Aurora, Azure Flexible Server, Supabase, Neon), so it is portable. Locally, use the `pgvector/pgvector` Docker image (Aspire's Postgres resource can point at it).

### Cited Findings
- Packages: `Pgvector.EntityFrameworkCore` (EF Core 9, 10, 11; use 0.2.2 for EF 8), `Pgvector` (Npgsql), `Pgvector.Dapper`. Setup: `modelBuilder.HasPostgresExtension("vector")`; `UseNpgsql(conn, o => o.UseVector())`; with an external data source, `dataSourceBuilder.UseVector()` *and* `o.UseVector()`; column `[Column(TypeName = "vector(3)")] public Vector? Embedding`; after `CREATE EXTENSION` call `conn.ReloadTypes()`. Dapper needs `SqlMapper.AddTypeHandler(new VectorTypeHandler())` and supports `HalfVector` and `SparseVector` — [pgvector-dotnet](https://github.com/pgvector/pgvector-dotnet)
- HNSW index via EF: `.HasIndex(i => i.Embedding).HasMethod("hnsw").HasOperators("vector_cosine_ops").HasStorageParameter("m", 16).HasStorageParameter("ef_construction", 64)`. Query: `.OrderBy(x => x.Embedding!.CosineDistance(q)).Take(5)` — [pgvector-dotnet](https://github.com/pgvector/pgvector-dotnet)
- Amazon RDS for PostgreSQL supports pgvector with HNSW since 0.5.0 (Oct 2023) and **0.8.0 since Nov 2024**; Aurora also supports HNSW — [AWS What's New: RDS pgvector 0.8.0](https://aws.amazon.com/about-aws/whats-new/2024/11/amazon-rds-for-postgresql-pgvector-080); [AWS What's New: RDS HNSW](https://aws.amazon.com/about-aws/whats-new/2023/10/amazon-rds-postgresql-pgvector-hnsw-indexing)
- Azure Database for PostgreSQL: pgvector GA (0.5.1 announcement) — [Azure Updates](https://azure.microsoft.com/updates/general-availability-pgvector-051-extension/)
- Neon supports pgvector with HNSW and IVFFlat — [Neon changelog](https://neon.com/docs/changelog/2023-08-29); [Neon FAQ](https://neon.com/faqs/best-postgres-services-retrieval-augmented-generation)
- pgvector reached 0.8.2 in late 2025 and is included on most hosted services (RDS, Supabase, Neon, Azure) — [Bytebase pgvector overview](https://www.bytebase.com/blog/pgvector/) (secondary source)

### Inferences
- Use `halfvec` for large frame or image embeddings to halve storage (pgvector supports HalfVector via the .NET libs). Keep one table per embedding kind (`hook_text_embeddings(video_id, model, dim, embedding)`) so models can change without migrations of the main table.
- Docker: `pgvector/pgvector:pg17` (most broadly matched by managed providers today) or `:pg18`. Aspire 13.4+ defaults to PG18 (see Q8). Pin the major version to match the target managed provider so dumps and restores and extension versions line up. Apple Silicon is fine; the official images are multi-arch (unverified this session).
- Portability rule: use only extensions present on all targets (pgvector, pg_trgm, pgcrypto). Avoid TimescaleDB-specific features (see Q6).

### Gaps
- Exact pgvector versions currently offered on Azure, Supabase and Neon in Dec 2026 were not verified, nor were `pgvector/pgvector:pg18` image tags.

---

## Q6. Time-series rank and view snapshots: partitioned tables vs TimescaleDB

### Takeaway
Use **plain PostgreSQL declarative range partitioning by month (or week) on `captured_at`**, plus **materialized views** (or rollup tables refreshed by a scheduled job) for daily aggregates. **Avoid TimescaleDB** because it breaks the "swap only config" requirement: Supabase deprecated it on PG17, Neon lacks it, and RDS/Azure support is absent or unclear.

### Cited Findings
- Supabase: "The timescaledb extension is **deprecated on Postgres 17** projects… supported in projects using Postgres 15, but will need to be dropped before… upgrade to Postgres 17" — [Supabase docs: timescaledb](https://supabase.com/docs/guides/database/extensions/timescaledb)
- Neon: supports 70+ extensions including pgvector and PostGIS, but **TimescaleDB and pg_cron are not available** — [DEV: Best PostgreSQL hosting 2026](https://dev.to/philip_mcclarence_2ef9475/best-postgresql-hosting-in-2026-rds-vs-supabase-vs-neon-vs-self-hosted-5fkp) (secondary)
- AWS RDS: sources conflict. One says TimescaleDB was removed from RDS allow-lists (~2020, TSL license); another lists it as "Limited" — [Estuary: Managed PostgreSQL hosting 2026](https://estuary.dev/blog/managed-postgresql-hosting/); [1bench time-series extensions](https://1bench.dev/extensions/postgresql/time-series) (secondary, conflicting)
- Alternatives cited: Timescale Cloud, self-hosting, or **pg_partman with native partitioning** — [Supascale: TimescaleDB for self-hosted Supabase](https://www.supascale.app/blog/timescaledb-for-selfhosted-supabase-time-series-data-guide)

### Inferences
- Schema sketch:
  ```sql
  CREATE TABLE video_snapshots (
    video_id text NOT NULL, captured_at timestamptz NOT NULL,
    rank int, play_count bigint, like_count bigint, share_count bigint, comment_count bigint,
    source text NOT NULL, PRIMARY KEY (video_id, captured_at)
  ) PARTITION BY RANGE (captured_at);
  CREATE TABLE video_snapshots_2026_12 PARTITION OF video_snapshots
    FOR VALUES FROM ('2026-12-01') TO ('2027-01-01');
  CREATE INDEX ON video_snapshots (captured_at DESC);  -- propagates to partitions
  ```
  Create future partitions from a scheduled Hangfire/TickerQ job (portable), rather than relying on pg_cron or pg_partman, which aren't available everywhere (Neon lacks pg_cron per the source above). Add a `DEFAULT` partition as a safety net, and drop or detach old partitions for retention.
- EF Core does not model partitioning. Create the parent table via `migrationBuilder.Sql(...)` and map the entity to it normally (EF reads and writes the parent).
- Daily aggregates: `CREATE MATERIALIZED VIEW video_daily AS SELECT video_id, date_trunc('day', captured_at) d, max(play_count) … GROUP BY 1,2;` with a unique index, then `REFRESH MATERIALIZED VIEW CONCURRENTLY video_daily` from the scheduler. At larger scale, switch to an incremental rollup table updated by `INSERT … ON CONFLICT` for only the last N days, because a full MV refresh recomputes everything.
- Volume reality check: even 100k videos × 24 snapshots/day ≈ 2.4M rows/day, which monthly partitions in vanilla PG handle comfortably.

### Gaps
- No authoritative Microsoft or AWS doc was fetched on TimescaleDB availability (Azure Flexible Server reportedly offers only the Apache-licensed edition; unverified).

---

## Q7. Object storage abstraction (covers, MP4, audio)

### Takeaway
Define an `IObjectStore` port and implement it with **AWSSDK.S3** against **MinIO locally**, then **Cloudflare R2 or AWS S3 later**, switching only `ServiceURL`, credentials and the path-style flag. Store only the object key in Postgres, never full URLs.

### Cited Findings
- No sources fetched this session (search budget exhausted). See Gaps.

### Inferences
- Config pattern:
  ```json
  "ObjectStore": { "ServiceUrl": "http://localhost:9000", "Bucket": "tiktok-media",
                   "AccessKey": "...", "SecretKey": "...", "ForcePathStyle": true, "Region": "us-east-1" }
  ```
  ```csharp
  services.AddSingleton<IAmazonS3>(_ => new AmazonS3Client(
      new BasicAWSCredentials(o.AccessKey, o.SecretKey),
      new AmazonS3Config { ServiceURL = o.ServiceUrl, ForcePathStyle = o.ForcePathStyle,
                           AuthenticationRegion = o.Region }));
  ```
  For R2, `ServiceURL = https://<accountid>.r2.cloudflarestorage.com` and region `auto`. For AWS S3, omit ServiceURL and set `RegionEndpoint`.
- Known gotcha (from experience, unverified this session): recent AWSSDK.S3 v4 versions enable default request/response checksums (CRC32) that some S3-compatible stores (older MinIO, R2 at times) reject. Set `RequestChecksumCalculation = WHEN_REQUIRED` / `ResponseChecksumValidation = WHEN_REQUIRED` if uploads fail.
- Use pre-signed GET URLs from the API for the Node frontend instead of proxying bytes.
- Locally, run MinIO via Aspire (community toolkit integration) or docker-compose (`minio/minio`, ports 9000/9001).

### Gaps
- Not verified: AWSSDK.S3 version and checksum behaviour, R2 compatibility notes, the MinIO license or community-edition status in 2026 (MinIO changed its distribution/console policies in 2025, so check before relying on it), or the existence of an official Aspire MinIO integration (searches found none in the official Aspire posts).

---

## Q8. API style, OpenAPI and TypeScript client generation

### Takeaway
Use **ASP.NET Core 10 Minimal APIs** (route groups, `TypedResults`) with the built-in **Microsoft.AspNetCore.OpenApi** generator (OpenAPI **3.1** default in .NET 10) and **Scalar.AspNetCore** for the UI. Generate the TypeScript client for the Node frontend from `/openapi/v1.json` in CI.

### Cited Findings
- .NET 10 generates **OpenAPI 3.1** documents (full JSON Schema 2020-12), and 3.1 is now the default. The upgrade moved to **OpenAPI.NET 2.0**, which has breaking changes — [MS Learn: What's new in ASP.NET Core 10](https://learn.microsoft.com/en-us/aspnet/core/release-notes/aspnetcore-10.0); [Telerik: APIs in .NET 10](https://www.telerik.com/blogs/whats-new-apis-net-10-real-improvements)
- The generated document can also be served as **YAML** (route ending `.yaml`/`.yml`) — [MS Learn: What's new in ASP.NET Core 10](https://learn.microsoft.com/aspnet/core/release-notes/aspnetcore-10.0)
- Since .NET 9, Microsoft.AspNetCore.OpenApi is the default generator, replacing Swashbuckle in templates. Swashbuckle 10.x still supports .NET 10 with opt-in 3.1 — [codewithmukesh: Swagger alternatives](https://codewithmukesh.com/blog/dotnet-swagger-alternatives-openapi)
- Scalar UI via the `Scalar.AspNetCore` package, paired with Microsoft.AspNetCore.OpenApi — [ServiceStack: .NET 10 OpenAPI Scalar + Swagger UIs](https://servicestack.net/posts/openapi-net10)
- Asp.Versioning v10 is the first version to officially support .NET 10 and the built-in OpenAPI library — [codewithmukesh](https://codewithmukesh.com/blog/dotnet-swagger-alternatives-openapi)

### Inferences
- Program.cs:
  ```csharp
  builder.Services.AddOpenApi();
  app.MapOpenApi();                 // /openapi/v1.json
  app.MapScalarApiReference();      // /scalar
  var trends = app.MapGroup("/api/trends").WithTags("Trends");
  trends.MapGet("/sounds", async (TrendQueries q, [AsParameters] SoundFilter f, CancellationToken ct)
      => TypedResults.Ok(await q.TopSounds(f, ct)));
  ```
- Minimal APIs fit a thin, read-mostly query API consumed by a Node/TS frontend. Controllers add nothing here. Microsoft's docs recommend Minimal APIs for new projects (recollection; not re-verified this session).
- TS client options: **openapi-typescript + openapi-fetch** (types only, smallest), **Orval** (React Query/SWR hooks), **Kiota** (Microsoft, heavier), or NSwag (older). For a Node/Next frontend, the simplest is `npx openapi-typescript http://localhost:5000/openapi/v1.json -o src/api/schema.d.ts`. Optionally emit the doc at build time with `Microsoft.Extensions.ApiDescription.Server` so CI doesn't need a running server.

### Gaps
- I did not verify the current versions of Scalar.AspNetCore, openapi-typescript or Orval, nor their OpenAPI 3.1 handling.

---

## Q9. Observability, configuration, and Aspire vs docker-compose

### Takeaway
Use **Aspire 13.x** (AppHost plus ServiceDefaults) for local dev orchestration of Postgres (pgvector image), MinIO and the Api/Worker. It gives you the dashboard, OTLP telemetry, connection-string injection and EF migration coordination for free. Keep a plain `docker-compose.yml` (or Aspire's Compose publisher) for non-.NET teammates and servers. Use **OpenTelemetry** for traces and metrics (wired by ServiceDefaults); Serilog is optional, as a structured-logging sink on top of `ILogger`.

### Cited Findings
- Aspire 13 launched Nov 11 2025 and introduced `aspire do` pipelines for build, publish and deploy, including multi-stage Dockerfile generation (Node apps detected via .nvmrc/package.json) — [Aspire blog: Aspire 13](https://devblogs.microsoft.com/aspire/aspire13/); [aspire.dev: What's new in Aspire 13](https://aspire.dev/whats-new/aspire-13/)
- Aspire 13.5 shipped Aug 18 2026 — [Aspire blog: What's new in Aspire 13.5](https://devblogs.microsoft.com/aspire/whats-new-aspire-13-5/)
- `Aspire.Hosting.PostgreSQL` is at **13.6.5** on NuGet. It supports a durable data volume and an MCP sidecar (`WithPostgresMcp()`) — [NuGet Aspire.Hosting.PostgreSQL](https://www.nuget.org/packages/Aspire.Hosting.PostgreSQL)
- Aspire 13.4 notes a **PostgreSQL 18 data-layout change**: old volumes must be removed so Aspire creates a fresh PG18 volume — [Aspire blog](https://devblogs.microsoft.com/aspire/?p=501) (via search summary)
- Docker Compose publishing comes from the `Aspire.Hosting.Docker` package (preview since 9.2); 13.2 added a `PullPolicy` setting for Compose environments — [Aspire blog (9.2 publishers)](https://devblogs.microsoft.com/dotnet/?p=56410); [Aspire blog](https://devblogs.microsoft.com/aspire/?p=385)
- EF + Aspire: `AddEFMigrations` handles local migration runs; `PublishAsMigrationBundle` / `PublishAsMigrationScript` handle publishing — [EF Core: Applying Migrations](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)
- The Anthropic C# SDK emits OTel spans when you `AddSource("com.anthropic.sdk.csharp*")` — [Claude Docs: C# SDK](https://platform.claude.com/docs/en/api/sdks/csharp)

### Inferences
- AppHost sketch:
  ```csharp
  var pg = builder.AddPostgres("pg").WithImage("pgvector/pgvector", "pg17")
                  .WithDataVolume().WithPgAdmin();
  var db = pg.AddDatabase("trends");
  var minio = builder.AddContainer("minio", "minio/minio").WithArgs("server","/data","--console-address",":9001")
                     .WithHttpEndpoint(9000, 9000, "api").WithHttpEndpoint(9001, 9001, "console");
  builder.AddProject<Projects.Trends_Worker>("worker").WithReference(db).WaitFor(db);
  builder.AddProject<Projects.Trends_Api>("api").WithReference(db).WaitFor(db).WithExternalHttpEndpoints();
  ```
  Aspire injects `ConnectionStrings__trends`. In prod you set that same env var to RDS/Azure/Neon/Supabase, which is exactly the "config-only swap".
- Is Aspire a good fit? Yes for a .NET-centric solo or small team on macOS/Docker Desktop: one F5 starts everything, with traces and logs in the dashboard. Aspire is **dev-time orchestration, not a hosting requirement**: the services are still plain containers. docker-compose remains fine if the team is mostly Node or Python, or if the Python media worker is managed separately. You can have both, since the AppHost can also run the Python worker or a Node app.
- Pin the Postgres image tag explicitly so you are not surprised by Aspire's PG18 default (13.4+) when the target managed DB is PG16 or PG17.
- Serilog: the ServiceDefaults OTel exporter already ships logs to the Aspire dashboard or any OTLP backend (Grafana, Honeycomb, Seq, Azure Monitor). Add Serilog only if you want sinks like files or Seq with enrichers. Avoid double-logging pipelines.

### Gaps
- I did not verify an official Aspire MinIO hosting integration (the CommunityToolkit has one per my recollection; unverified). I also did not verify Aspire 14 or any December 2026 release status.

---

## Q10. Calling ffmpeg, Whisper and PySceneDetect from C#

### Takeaway
Use **FFMpegCore** (an ffmpeg CLI wrapper) in the .NET Worker for audio extraction and thumbnails, and **Whisper.net 1.9.x** (whisper.cpp bindings, with **CoreML/Metal runtimes for Apple Silicon**) for in-process transcription. PySceneDetect has no .NET equivalent, so run it in a **separate Python worker** that pulls jobs from a Postgres-backed queue (or a Hangfire job that shells out). Avoid ad-hoc `Process.Start` calls into Python from the API.

### Cited Findings
- Whisper.net is the core package without runtimes. Runtime packages: `Whisper.net.Runtime` (CPU, 1.9.1), `Whisper.net.Runtime.Metal` (1.9.0), `Whisper.net.Runtime.CoreML` (macOS x64/ARM64 and iOS), and `Whisper.net.AllRuntimes` (1.9.1). CoreML needs an extra `.mlmodelc` next to the ggml model. Runtime selection order is configurable via `RuntimeOptions.RuntimeLibraryOrder` — [NuGet Whisper.net.Runtime](https://www.nuget.org/packages/whisper.net.runtime); [NuGet Whisper.net.Runtime.CoreML](https://packages.nuget.org/packages/Whisper.net.Runtime.CoreML); [GitHub sandrohanea/whisper.net](https://github.com/sandrohanea/whisper.net)

### Inferences
- Production gotcha: Metal and CoreML only help on the Mac dev box. In a Linux container (on a Mac, Docker Desktop runs Linux VMs without GPU passthrough) Whisper.net will use the CPU runtime. Choose a small or quantized model (base.en/small.en q5) for hooks, which are only the first ~3–5 seconds of audio, or use a hosted STT API.
- Decision matrix:
  - In-process (Whisper.net + FFMpegCore): fewest moving parts and works for transcription and audio/thumbnail extraction.
  - Python sidecar worker (PySceneDetect, faster-whisper, CLIP embeddings): best ML ecosystem. Coordinate it via a `media_jobs` table using `SELECT … FOR UPDATE SKIP LOCKED` (portable, no Redis/RabbitMQ). Results are written back to Postgres, with media in S3/MinIO.
  - `Process.Start` into the Python CLI from a Hangfire job: acceptable for prototypes, but it couples the Python env into the .NET image.
- FFMpegCore requires the ffmpeg binary on PATH in the Worker container (`apt-get install ffmpeg`) and `brew install ffmpeg` on the Mac.

### Gaps
- FFMpegCore's current version and .NET 10 support were not verified (no search results). Nor was Whisper.net's explicit .NET 10 TFM.

---

## Q11. Anthropic/Claude API from C#

### Takeaway
Yes, there is an **official Anthropic C# SDK**: NuGet package **`Anthropic`** (v10+ is official; versions 12.x seen through 2026; **v13.0.0 is the first on API version `2026-10-21`**). It targets .NET Standard 2.0+, reads `ANTHROPIC_API_KEY`, has built-in retries, streaming via `IAsyncEnumerable`, `IChatClient` (Microsoft.Extensions.AI) integration and OTel tracing. Community alternatives: `tryAGI.Anthropic` (formerly owned the `Anthropic` id, ≤3.x) and `Anthropic.SDK` (tghamm, unofficial, 5.x).

### Cited Findings
- "As of version 10+, the `Anthropic` package is now the official Anthropic SDK for C#. Package versions 3.X and below were previously used for the tryAGI community-built SDK, which has moved to `tryAGI.Anthropic`." Install with `dotnet add package Anthropic`. It requires .NET Standard 2.0+ — [Claude Docs: C# SDK](https://platform.claude.com/docs/en/api/sdks/csharp)
- Usage: `AnthropicClient client = new();` (env vars `ANTHROPIC_API_KEY`, `ANTHROPIC_AUTH_TOKEN`, `ANTHROPIC_BASE_URL`), then `await client.Messages.Create(new MessageCreateParams { MaxTokens = 1024, Messages = [new UserMessageParam { Content = "…" }], Model = Model.ClaudeOpus5_5 })`. Streaming uses `client.Messages.CreateStreaming(...)`, which returns `IAsyncEnumerable` — [Claude Docs: C# SDK](https://platform.claude.com/docs/en/api/sdks/csharp)
- Retries: 2 by default (3 attempts in total) on connection errors, 408, 409, 429 and 5xx; honors `retry-after` and `x-should-retry`; configure with `MaxRetries`. Default timeout is 10 min, shorter (down to 30s) when MaxTokens < 20,000. `StreamIdleTimeout` defaults to 5 min — [Claude Docs: C# SDK](https://platform.claude.com/docs/en/api/sdks/csharp)
- `client.AsIChatClient("claude-opus-5-5")` gives a Microsoft.Extensions.AI `IChatClient` that works with the MCP C# SDK tools. Tracing uses `AddSource("com.anthropic.sdk.csharp*")`. Batches pagination: `client.Messages.Batches.List(...).Paginate()` — [Claude Docs: C# SDK](https://platform.claude.com/docs/en/api/sdks/csharp)
- "Version 13.0.0 is the first to use `2026-10-21`" (API version is tied to SDK major version) — [Claude Docs: C# SDK](https://platform.claude.com/docs/en/api/sdks/csharp)
- Separate platform packages: `Anthropic.Bedrock`, `Anthropic.Vertex`, `Anthropic.Foundry`, `Anthropic.Aws` (beta) and `Anthropic.GoogleCloud` (beta) — [Claude Docs: C# SDK](https://platform.claude.com/docs/en/api/sdks/csharp)
- NuGet listings show `Anthropic` at 12.26–12.39 in search snapshots — [NuGet Anthropic](https://www.nuget.org/packages/Anthropic/)
- `Anthropic.SDK` (5.x) states it is "not affiliated with, endorsed by, or sponsored by Anthropic" — [NuGet Anthropic.SDK](https://www.nuget.org/packages/Anthropic.SDK)

### Inferences
- Because the SDK already retries, **don't** wrap it in an additional Polly retry, which would multiply attempts. Do rate-limit concurrency (e.g. a `SemaphoreSlim` or `System.Threading.RateLimiting`) in the Worker.
- For bulk hook classification or tagging of thousands of videos, use the **Message Batches API** via the SDK (`client.Messages.Batches`) from a scheduled job. It is cheaper and avoids rate-limit pressure.
- Register as a singleton: `services.AddSingleton(new AnthropicClient { ApiKey = cfg["Anthropic:ApiKey"] })`.

### Gaps
- I did not confirm the exact latest NuGet version (13.x vs 12.x) as of Dec 11 2026. The docs mention 13.0.0, so it exists.

---

## Q12. What is the recommended simplest-but-scalable stack for a solo or small team?

### Takeaway
**.NET 10 LTS · ASP.NET Core Minimal APIs + Microsoft.AspNetCore.OpenApi + Scalar · separate Worker (Generic Host) running Hangfire 1.8 + Hangfire.PostgreSql 1.21 (or TickerQ) · EF Core 10 + Npgsql 10 (raw Npgsql COPY plus ON CONFLICT for bulk upserts) · jsonb raw payloads · Pgvector.EntityFrameworkCore with HNSW · native PG partitioning + materialized views (no TimescaleDB) · Microsoft.Extensions.Http.Resilience typed clients · AWSSDK.S3 → MinIO/R2/S3 · official `Anthropic` C# SDK · Aspire 13.x AppHost for local dev, OpenTelemetry · EF migration bundles as a one-shot deploy job.** Every piece depends only on vanilla PostgreSQL plus pgvector, which all target managed providers offer.

### Cited Findings
- See the per-topic citations above: .NET 10 LTS through Nov 2028 ([policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)); bundles recommended for automated deploys ([EF docs](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)); pgvector on RDS/Azure/Neon ([AWS](https://aws.amazon.com/about-aws/whats-new/2024/11/amazon-rds-for-postgresql-pgvector-080), [Azure](https://azure.microsoft.com/updates/general-availability-pgvector-051-extension/), [Neon](https://neon.com/docs/changelog/2023-08-29)); TimescaleDB deprecated on Supabase PG17 ([Supabase](https://supabase.com/docs/guides/database/extensions/timescaledb)); official C# SDK ([Claude Docs](https://platform.claude.com/docs/en/api/sdks/csharp)).

### Inferences
- Rejected alternatives and why:
  - .NET 9: out of support since Nov 10 2026.
  - Microservices or a message broker (RabbitMQ/Kafka): unnecessary ops burden. Postgres `SKIP LOCKED` queues and Hangfire suffice.
  - Dapper-only: you lose migrations and the model. EF-only for bulk: too slow, and lacks native upsert ergonomics.
  - EFCore.BulkExtensions: extra dependency and license.
  - TimescaleDB: not portable.
  - pg_cron or pg_partman: not available on every target.
  - Quartz.NET: more setup, weaker dashboard.
  - Bare `BackgroundService` for scheduling: no persistence, retries or dashboard.
  - Controllers plus Swashbuckle: legacy default, with no benefit for a thin JSON API.
  - Running `Migrate()` at startup in multiple replicas: Microsoft discourages it for production.
- Scaling path: (1) one Api plus one Worker container; (2) add Worker replicas, since Hangfire/TickerQ distribute work through Postgres locks; (3) move the media/ML worker to its own GPU-capable host; (4) put PgBouncer or the provider pooler in front of Postgres; (5) add read replicas for the API.

### Gaps
- No independent 2026 survey ranks these stacks for this exact workload. The recommendation is a synthesis.

---

## Q13. Which settings make the Postgres connection swappable (connection string, SSL, pooling, PgBouncer)?

### Takeaway
Use one named connection string (`ConnectionStrings:trends`) supplied by user-secrets or Aspire locally and by an env var (`ConnectionStrings__trends`) or a secret store in prod. Register it through **`NpgsqlDataSource`** (`AddNpgsqlDataSource` / `UseNpgsql(dataSource, o => o.UseVector())`). Locally, use `SSL Mode=Disable` (or `Prefer`); for managed DBs, use `SSL Mode=VerifyFull` with the provider CA as `Root Certificate`. Behind PgBouncer or provider poolers in **transaction mode**, either set `Pooling=false` or keep Npgsql pooling with `No Reset On Close=true`, and leave `Max Auto Prepare=0`.

### Cited Findings
- SSL Modes: `Disable`, `Allow`, `Prefer` (**default**; allows SSL, "does not validate certificates"), `Require` (encrypts, no MITM protection), `VerifyCA`, and `VerifyFull` (encrypts and validates the CA *and* hostname, the only mode protecting against both eavesdropping and MITM). Provide the CA via `Root Certificate=` or `PGSSLROOTCERT` if it is not in the system store — [Npgsql: Security](https://www.npgsql.org/doc/security.html)
- Npgsql 10: when a root CA is supplied, validation uses **only** that CA, not the system store — [Npgsql 10.0 release notes](https://www.npgsql.org/doc/release-notes/10.0.html)
- Token auth (e.g. Azure Managed Identity / cloud IAM tokens): `NpgsqlDataSourceBuilder.UsePeriodicPasswordProvider(...)` caches and refreshes the token (example: every 55 min, retry after 5s on failure); `UsePasswordProvider` runs per physical connection — [Npgsql: Security](https://www.npgsql.org/doc/security.html)
- Pool parameters (defaults): `Pooling=true`, `Minimum Pool Size=0`, `Maximum Pool Size=100`, `Connection Idle Lifetime=300`s, `Connection Lifetime=3600`s (since 9.0), `Timeout=15`s (connect), `Command Timeout=30`s, `Keepalive=0`, `Max Auto Prepare=0`, `No Reset On Close=false`, `Trust Server Certificate=false`. `Server Compatibility Mode` is obsolete in 9.0 (use `ConfigureTypeLoading()`) — [Npgsql: Connection string parameters](https://www.npgsql.org/doc/connection-string-parameters.html)
- PgBouncer: "you often should disable Npgsql's pool with `Pooling=false`". If you keep Npgsql pooling with transaction or statement mode, set **`No Reset On Close=true`** to skip `DISCARD ALL`. PgBouncer < 1.12 lacks SASL (SCRAM) auth — [Npgsql: Compatibility](https://www.npgsql.org/doc/compatibility.html)
- DigitalOcean Managed DB (SSL-required) and Redshift needed `Server Compatibility Mode=Redshift` for an `ssl_renegotiation_limit` error. Redshift is not a target — [Npgsql: Compatibility](https://www.npgsql.org/doc/compatibility.html)
- Npgsql 10 enables GSSAPI encryption by default, which can error with `libgssapi_krb5.so.2` on slim Linux images — [Npgsql 10.0 release notes](https://www.npgsql.org/doc/release-notes/10.0.html)

### Inferences
- Example connection strings (only these change between environments):
  - Local Docker: `Host=localhost;Port=5432;Database=trends;Username=app;Password=…;SSL Mode=Disable;Maximum Pool Size=50`
  - RDS / Azure Flexible: `Host=xxx.rds.amazonaws.com;Port=5432;Database=trends;Username=app;Password=…;SSL Mode=VerifyFull;Root Certificate=/certs/global-bundle.pem;Maximum Pool Size=50;Keepalive=30`
  - Supabase pooler (Supavisor, transaction mode port 6543) or Neon `-pooler` host: `…;SSL Mode=VerifyFull;No Reset On Close=true;Max Auto Prepare=0` (or `Pooling=false`). Use the **direct (non-pooler) endpoint for migrations and Hangfire's distributed locks**, since session-level advisory locks and `LISTEN` don't survive transaction pooling. That means two connection strings: `trends` (app) and `trends_migrations` (direct, schema-owner role).
- Code:
  ```csharp
  builder.AddNpgsqlDataSource("trends", configureDataSourceBuilder: b => b.UseVector()); // Aspire.Npgsql
  // or without Aspire:
  var dsb = new NpgsqlDataSourceBuilder(builder.Configuration.GetConnectionString("trends"));
  dsb.UseVector(); var ds = dsb.Build();
  builder.Services.AddSingleton(ds);
  builder.Services.AddDbContext<TrendsDb>(o => o.UseNpgsql(ds, n => n.UseVector().EnableRetryOnFailure()));
  ```
  Dev secrets: `dotnet user-secrets set "ConnectionStrings:trends" "Host=…"`. Prod: env var `ConnectionStrings__trends`. Never put secrets in appsettings or the efbundle.
- `EnableRetryOnFailure()` (NpgsqlRetryingExecutionStrategy) handles transient failover blips on managed DBs. User-initiated transactions must then run inside `db.Database.CreateExecutionStrategy().ExecuteAsync(...)`. TickerQ docs also note this requirement ([TickerQ NuGet](https://www.nuget.org/packages/TickerQ.EntityFrameworkCore)).
- Avoid provider-specific features (pg_cron, TimescaleDB, Supabase auth schemas) and require only `vector` (plus optional `pg_trgm`). Created via `HasPostgresExtension`, the same migrations then apply to any target. On managed DBs the migration role must be allowed to `CREATE EXTENSION` (RDS: `rds_superuser`; Azure: allow-list `azure.extensions=vector` server parameter; recollection, unverified).

### Gaps
- Provider-specific details were not fetched: RDS CA bundle path, Azure `azure.extensions` allow-listing, Supabase/Neon pooler ports and prepared-statement support (PgBouncer ≥1.21 supports protocol-level prepared statements in transaction mode, which may relax the `Max Auto Prepare=0` advice; unverified).
