using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TrendHub.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DictionaryAndLlmLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "example_key",
                schema: "analytics",
                table: "style_dictionary_entry",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "video_count",
                schema: "analytics",
                table: "style_dictionary_entry",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "written_by",
                schema: "analytics",
                table: "style_dictionary_entry",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "llm_call",
                schema: "raw",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    purpose = table.Column<string>(type: "text", nullable: false),
                    provider = table.Column<string>(type: "text", nullable: false),
                    model = table.Column<string>(type: "text", nullable: false),
                    @ref = table.Column<string>(name: "ref", type: "text", nullable: true),
                    input_tokens = table.Column<long>(type: "bigint", nullable: false),
                    output_tokens = table.Column<long>(type: "bigint", nullable: false),
                    cache_write_tokens = table.Column<long>(type: "bigint", nullable: false),
                    cache_read_tokens = table.Column<long>(type: "bigint", nullable: false),
                    cost_usd = table.Column<decimal>(type: "numeric(12,6)", precision: 12, scale: 6, nullable: false),
                    ok = table.Column<bool>(type: "boolean", nullable: false),
                    error = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_llm_call", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_llm_call_at",
                schema: "raw",
                table: "llm_call",
                column: "at");

            migrationBuilder.CreateIndex(
                name: "ix_llm_call_purpose_at",
                schema: "raw",
                table: "llm_call",
                columns: new[] { "purpose", "at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "llm_call",
                schema: "raw");

            migrationBuilder.DropColumn(
                name: "example_key",
                schema: "analytics",
                table: "style_dictionary_entry");

            migrationBuilder.DropColumn(
                name: "video_count",
                schema: "analytics",
                table: "style_dictionary_entry");

            migrationBuilder.DropColumn(
                name: "written_by",
                schema: "analytics",
                table: "style_dictionary_entry");
        }
    }
}
