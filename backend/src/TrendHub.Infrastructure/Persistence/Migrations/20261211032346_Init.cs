using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using Pgvector;

#nullable disable

namespace TrendHub.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Init : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "core");

            migrationBuilder.EnsureSchema(
                name: "analytics");

            migrationBuilder.EnsureSchema(
                name: "raw");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,")
                .Annotation("Npgsql:PostgresExtension:vector", ",,");

            migrationBuilder.CreateTable(
                name: "author",
                schema: "core",
                columns: table => new
                {
                    id = table.Column<string>(type: "text", nullable: false),
                    unique_id = table.Column<string>(type: "text", nullable: true),
                    nickname = table.Column<string>(type: "text", nullable: true),
                    follower_count = table.Column<long>(type: "bigint", nullable: true),
                    verified = table.Column<bool>(type: "boolean", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_author", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "hook_cluster",
                schema: "analytics",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    week = table.Column<DateOnly>(type: "date", nullable: false),
                    label = table.Column<string>(type: "text", nullable: true),
                    description = table.Column<string>(type: "text", nullable: true),
                    template = table.Column<string>(type: "text", nullable: true),
                    size = table.Column<int>(type: "integer", nullable: false),
                    trend_score = table.Column<double>(type: "double precision", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_hook_cluster", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "ingest_run",
                schema: "raw",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    source = table.Column<string>(type: "text", nullable: false),
                    actor = table.Column<string>(type: "text", nullable: true),
                    trigger = table.Column<string>(type: "text", nullable: false),
                    params_json = table.Column<string>(type: "jsonb", nullable: true),
                    apify_run_id = table.Column<string>(type: "text", nullable: true),
                    dataset_id = table.Column<string>(type: "text", nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    item_count = table.Column<int>(type: "integer", nullable: false),
                    cost_usd = table.Column<decimal>(type: "numeric(12,6)", precision: 12, scale: 6, nullable: false),
                    error = table.Column<string>(type: "text", nullable: true),
                    requested_by = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ingest_run", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "seed",
                schema: "core",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    kind = table.Column<string>(type: "text", nullable: false),
                    value = table.Column<string>(type: "text", nullable: false),
                    source = table.Column<string>(type: "text", nullable: false),
                    rank = table.Column<int>(type: "integer", nullable: true),
                    first_seen = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_used = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_seed", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "sound",
                schema: "core",
                columns: table => new
                {
                    music_id = table.Column<string>(type: "text", nullable: false),
                    title = table.Column<string>(type: "text", nullable: true),
                    author_name = table.Column<string>(type: "text", nullable: true),
                    is_original = table.Column<bool>(type: "boolean", nullable: true),
                    is_commerce_music = table.Column<bool>(type: "boolean", nullable: true),
                    has_commerce_right = table.Column<bool>(type: "boolean", nullable: true),
                    duration_s = table.Column<int>(type: "integer", nullable: true),
                    cover_url = table.Column<string>(type: "text", nullable: true),
                    cover_key = table.Column<string>(type: "text", nullable: true),
                    spotify_id = table.Column<string>(type: "text", nullable: true),
                    apple_id = table.Column<string>(type: "text", nullable: true),
                    first_seen = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_seen = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sound", x => x.music_id);
                });

            migrationBuilder.CreateTable(
                name: "style_dictionary_entry",
                schema: "analytics",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    kind = table.Column<string>(type: "text", nullable: false),
                    slug = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    definition_vi = table.Column<string>(type: "text", nullable: true),
                    template = table.Column<string>(type: "text", nullable: true),
                    do_list = table.Column<string[]>(type: "text[]", nullable: false),
                    dont_list = table.Column<string[]>(type: "text[]", nullable: false),
                    example_video_ids = table.Column<string[]>(type: "text[]", nullable: false),
                    suggested_music_ids = table.Column<string[]>(type: "text[]", nullable: false),
                    trend_score = table.Column<double>(type: "double precision", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_style_dictionary_entry", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "video",
                schema: "core",
                columns: table => new
                {
                    video_id = table.Column<string>(type: "text", nullable: false),
                    url = table.Column<string>(type: "text", nullable: false),
                    author_id = table.Column<string>(type: "text", nullable: true),
                    caption = table.Column<string>(type: "text", nullable: true),
                    duration_s = table.Column<int>(type: "integer", nullable: true),
                    created_at_tiktok = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    music_id = table.Column<string>(type: "text", nullable: true),
                    language = table.Column<string>(type: "text", nullable: true),
                    is_ad = table.Column<bool>(type: "boolean", nullable: false),
                    is_photo = table.Column<bool>(type: "boolean", nullable: false),
                    us_confidence = table.Column<string>(type: "text", nullable: false),
                    cover_url = table.Column<string>(type: "text", nullable: true),
                    cover_key = table.Column<string>(type: "text", nullable: true),
                    first_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_video", x => x.video_id);
                });

            migrationBuilder.CreateTable(
                name: "weekly_hot_sound",
                schema: "analytics",
                columns: table => new
                {
                    week = table.Column<DateOnly>(type: "date", nullable: false),
                    rank = table.Column<int>(type: "integer", nullable: false),
                    music_id = table.Column<string>(type: "text", nullable: false),
                    sound_score = table.Column<double>(type: "double precision", nullable: false),
                    sources = table.Column<string[]>(type: "text[]", nullable: false),
                    best_chart_rank = table.Column<int>(type: "integer", nullable: true),
                    us_video_count = table.Column<int>(type: "integer", nullable: false),
                    is_commerce_music = table.Column<bool>(type: "boolean", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_weekly_hot_sound", x => new { x.week, x.rank });
                });

            migrationBuilder.CreateTable(
                name: "hook_cluster_member",
                schema: "analytics",
                columns: table => new
                {
                    cluster_id = table.Column<long>(type: "bigint", nullable: false),
                    video_id = table.Column<string>(type: "text", nullable: false),
                    umap_x = table.Column<float>(type: "real", nullable: true),
                    umap_y = table.Column<float>(type: "real", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_hook_cluster_member", x => new { x.cluster_id, x.video_id });
                    table.ForeignKey(
                        name: "fk_hook_cluster_member_hook_cluster_cluster_id",
                        column: x => x.cluster_id,
                        principalSchema: "analytics",
                        principalTable: "hook_cluster",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "vendor_payload",
                schema: "raw",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    run_id = table.Column<long>(type: "bigint", nullable: false),
                    source = table.Column<string>(type: "text", nullable: false),
                    payload_json = table.Column<string>(type: "jsonb", nullable: false),
                    observed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vendor_payload", x => x.id);
                    table.ForeignKey(
                        name: "fk_vendor_payload_ingest_run_run_id",
                        column: x => x.run_id,
                        principalSchema: "raw",
                        principalTable: "ingest_run",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "sound_chart_entry",
                schema: "core",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    chart = table.Column<string>(type: "text", nullable: false),
                    observed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    rank = table.Column<int>(type: "integer", nullable: false),
                    prev_rank = table.Column<int>(type: "integer", nullable: true),
                    rank_change = table.Column<int>(type: "integer", nullable: true),
                    is_new = table.Column<bool>(type: "boolean", nullable: false),
                    usage_count = table.Column<long>(type: "bigint", nullable: true),
                    usage_gain = table.Column<long>(type: "bigint", nullable: true),
                    music_id = table.Column<string>(type: "text", nullable: false),
                    run_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sound_chart_entry", x => x.id);
                    table.ForeignKey(
                        name: "fk_sound_chart_entry_sound_music_id",
                        column: x => x.music_id,
                        principalSchema: "core",
                        principalTable: "sound",
                        principalColumn: "music_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "hook_embedding",
                schema: "analytics",
                columns: table => new
                {
                    video_id = table.Column<string>(type: "text", nullable: false),
                    model = table.Column<string>(type: "text", nullable: false),
                    embedding = table.Column<Vector>(type: "vector(384)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_hook_embedding", x => new { x.video_id, x.model });
                    table.ForeignKey(
                        name: "fk_hook_embedding_videos_video_id",
                        column: x => x.video_id,
                        principalSchema: "core",
                        principalTable: "video",
                        principalColumn: "video_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "media_asset",
                schema: "core",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    video_id = table.Column<string>(type: "text", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    storage_key = table.Column<string>(type: "text", nullable: false),
                    bytes = table.Column<long>(type: "bigint", nullable: false),
                    sha256 = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    delete_after = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_media_asset", x => x.id);
                    table.ForeignKey(
                        name: "fk_media_asset_videos_video_id",
                        column: x => x.video_id,
                        principalSchema: "core",
                        principalTable: "video",
                        principalColumn: "video_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "video_analysis",
                schema: "analytics",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    video_id = table.Column<string>(type: "text", nullable: false),
                    depth = table.Column<string>(type: "text", nullable: false),
                    model = table.Column<string>(type: "text", nullable: false),
                    prompt_version = table.Column<string>(type: "text", nullable: false),
                    hook_type_primary = table.Column<string>(type: "text", nullable: true),
                    hook_types_secondary = table.Column<string[]>(type: "text[]", nullable: false),
                    hook_text = table.Column<string>(type: "text", nullable: true),
                    hook_template = table.Column<string>(type: "text", nullable: true),
                    hook_modality = table.Column<string>(type: "text", nullable: true),
                    format = table.Column<string>(type: "text", nullable: true),
                    shot_scale = table.Column<string>(type: "text", nullable: true),
                    pov = table.Column<string>(type: "text", nullable: true),
                    music_role = table.Column<string>(type: "text", nullable: true),
                    emotion = table.Column<string>(type: "text", nullable: true),
                    cta_type = table.Column<string>(type: "text", nullable: true),
                    product_category = table.Column<string>(type: "text", nullable: true),
                    on_screen_text = table.Column<string>(type: "text", nullable: true),
                    transcript03s = table.Column<string>(type: "text", nullable: true),
                    cuts_per_sec = table.Column<double>(type: "double precision", nullable: true),
                    speech_ratio = table.Column<double>(type: "double precision", nullable: true),
                    confidence = table.Column<double>(type: "double precision", nullable: true),
                    raw_json = table.Column<string>(type: "jsonb", nullable: true),
                    analyzed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_video_analysis", x => x.id);
                    table.ForeignKey(
                        name: "fk_video_analysis_videos_video_id",
                        column: x => x.video_id,
                        principalSchema: "core",
                        principalTable: "video",
                        principalColumn: "video_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "video_hashtag",
                schema: "core",
                columns: table => new
                {
                    video_id = table.Column<string>(type: "text", nullable: false),
                    tag = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_video_hashtag", x => new { x.video_id, x.tag });
                    table.ForeignKey(
                        name: "fk_video_hashtag_video_video_id",
                        column: x => x.video_id,
                        principalSchema: "core",
                        principalTable: "video",
                        principalColumn: "video_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "video_snapshot",
                schema: "core",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    video_id = table.Column<string>(type: "text", nullable: false),
                    observed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    plays = table.Column<long>(type: "bigint", nullable: true),
                    likes = table.Column<long>(type: "bigint", nullable: true),
                    comments = table.Column<long>(type: "bigint", nullable: true),
                    shares = table.Column<long>(type: "bigint", nullable: true),
                    saves = table.Column<long>(type: "bigint", nullable: true),
                    run_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_video_snapshot", x => x.id);
                    table.ForeignKey(
                        name: "fk_video_snapshot_video_video_id",
                        column: x => x.video_id,
                        principalSchema: "core",
                        principalTable: "video",
                        principalColumn: "video_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "video_source",
                schema: "core",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    video_id = table.Column<string>(type: "text", nullable: false),
                    source = table.Column<string>(type: "text", nullable: false),
                    seed_id = table.Column<long>(type: "bigint", nullable: true),
                    run_id = table.Column<long>(type: "bigint", nullable: false),
                    observed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_video_source", x => x.id);
                    table.ForeignKey(
                        name: "fk_video_source_ingest_run_run_id",
                        column: x => x.run_id,
                        principalSchema: "raw",
                        principalTable: "ingest_run",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_video_source_video_video_id",
                        column: x => x.video_id,
                        principalSchema: "core",
                        principalTable: "video",
                        principalColumn: "video_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_author_unique_id",
                schema: "core",
                table: "author",
                column: "unique_id");

            migrationBuilder.CreateIndex(
                name: "ix_hook_cluster_week",
                schema: "analytics",
                table: "hook_cluster",
                column: "week");

            migrationBuilder.CreateIndex(
                name: "ix_hook_embedding_embedding",
                schema: "analytics",
                table: "hook_embedding",
                column: "embedding")
                .Annotation("Npgsql:IndexMethod", "hnsw")
                .Annotation("Npgsql:IndexOperators", new[] { "vector_cosine_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_ingest_run_actor_trigger_started_at",
                schema: "raw",
                table: "ingest_run",
                columns: new[] { "actor", "trigger", "started_at" });

            migrationBuilder.CreateIndex(
                name: "ix_ingest_run_started_at",
                schema: "raw",
                table: "ingest_run",
                column: "started_at");

            migrationBuilder.CreateIndex(
                name: "ix_media_asset_delete_after",
                schema: "core",
                table: "media_asset",
                column: "delete_after");

            migrationBuilder.CreateIndex(
                name: "ix_media_asset_storage_key",
                schema: "core",
                table: "media_asset",
                column: "storage_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_media_asset_video_id_kind",
                schema: "core",
                table: "media_asset",
                columns: new[] { "video_id", "kind" });

            migrationBuilder.CreateIndex(
                name: "ix_seed_kind_value",
                schema: "core",
                table: "seed",
                columns: new[] { "kind", "value" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_sound_title",
                schema: "core",
                table: "sound",
                column: "title")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_sound_chart_entry_chart_observed_at",
                schema: "core",
                table: "sound_chart_entry",
                columns: new[] { "chart", "observed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_sound_chart_entry_music_id_observed_at",
                schema: "core",
                table: "sound_chart_entry",
                columns: new[] { "music_id", "observed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_style_dictionary_entry_kind",
                schema: "analytics",
                table: "style_dictionary_entry",
                column: "kind");

            migrationBuilder.CreateIndex(
                name: "ix_style_dictionary_entry_slug",
                schema: "analytics",
                table: "style_dictionary_entry",
                column: "slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vendor_payload_observed_at",
                schema: "raw",
                table: "vendor_payload",
                column: "observed_at");

            migrationBuilder.CreateIndex(
                name: "ix_vendor_payload_run_id",
                schema: "raw",
                table: "vendor_payload",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "ix_video_author_id",
                schema: "core",
                table: "video",
                column: "author_id");

            migrationBuilder.CreateIndex(
                name: "ix_video_caption",
                schema: "core",
                table: "video",
                column: "caption")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_video_created_at_tiktok",
                schema: "core",
                table: "video",
                column: "created_at_tiktok");

            migrationBuilder.CreateIndex(
                name: "ix_video_first_seen_at",
                schema: "core",
                table: "video",
                column: "first_seen_at");

            migrationBuilder.CreateIndex(
                name: "ix_video_music_id",
                schema: "core",
                table: "video",
                column: "music_id");

            migrationBuilder.CreateIndex(
                name: "ix_video_analysis_format",
                schema: "analytics",
                table: "video_analysis",
                column: "format");

            migrationBuilder.CreateIndex(
                name: "ix_video_analysis_hook_type_primary",
                schema: "analytics",
                table: "video_analysis",
                column: "hook_type_primary");

            migrationBuilder.CreateIndex(
                name: "ix_video_analysis_video_id_depth_prompt_version",
                schema: "analytics",
                table: "video_analysis",
                columns: new[] { "video_id", "depth", "prompt_version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_video_hashtag_tag",
                schema: "core",
                table: "video_hashtag",
                column: "tag");

            migrationBuilder.CreateIndex(
                name: "ix_video_snapshot_video_id_observed_at",
                schema: "core",
                table: "video_snapshot",
                columns: new[] { "video_id", "observed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_video_source_run_id",
                schema: "core",
                table: "video_source",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "ix_video_source_seed_id",
                schema: "core",
                table: "video_source",
                column: "seed_id");

            migrationBuilder.CreateIndex(
                name: "ix_video_source_video_id_run_id",
                schema: "core",
                table: "video_source",
                columns: new[] { "video_id", "run_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_weekly_hot_sound_week_music_id",
                schema: "analytics",
                table: "weekly_hot_sound",
                columns: new[] { "week", "music_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "author",
                schema: "core");

            migrationBuilder.DropTable(
                name: "hook_cluster_member",
                schema: "analytics");

            migrationBuilder.DropTable(
                name: "hook_embedding",
                schema: "analytics");

            migrationBuilder.DropTable(
                name: "media_asset",
                schema: "core");

            migrationBuilder.DropTable(
                name: "seed",
                schema: "core");

            migrationBuilder.DropTable(
                name: "sound_chart_entry",
                schema: "core");

            migrationBuilder.DropTable(
                name: "style_dictionary_entry",
                schema: "analytics");

            migrationBuilder.DropTable(
                name: "vendor_payload",
                schema: "raw");

            migrationBuilder.DropTable(
                name: "video_analysis",
                schema: "analytics");

            migrationBuilder.DropTable(
                name: "video_hashtag",
                schema: "core");

            migrationBuilder.DropTable(
                name: "video_snapshot",
                schema: "core");

            migrationBuilder.DropTable(
                name: "video_source",
                schema: "core");

            migrationBuilder.DropTable(
                name: "weekly_hot_sound",
                schema: "analytics");

            migrationBuilder.DropTable(
                name: "hook_cluster",
                schema: "analytics");

            migrationBuilder.DropTable(
                name: "sound",
                schema: "core");

            migrationBuilder.DropTable(
                name: "ingest_run",
                schema: "raw");

            migrationBuilder.DropTable(
                name: "video",
                schema: "core");
        }
    }
}
