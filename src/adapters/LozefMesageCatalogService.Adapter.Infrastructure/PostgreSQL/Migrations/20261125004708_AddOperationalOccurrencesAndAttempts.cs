using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddOperationalOccurrencesAndAttempts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "safe_failure_code",
                table: "dispatches",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "operational_occurrences",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    contact_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false),
                    stage = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    occurred_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    operation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    attempt_id = table.Column<Guid>(type: "uuid", nullable: true),
                    duration_seconds = table.Column<int>(type: "integer", nullable: true),
                    safe_reason_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    trace_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    span_id = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_operational_occurrences", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "processing_attempts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    operation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    attempt_number = table.Column<int>(type: "integer", nullable: false),
                    fencing_token = table.Column<long>(type: "bigint", nullable: false),
                    started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ended_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    error_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    duration_seconds = table.Column<int>(type: "integer", nullable: true),
                    trace_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    span_id = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_processing_attempts", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_operational_occurrences_contact_id_occurred_at",
                table: "operational_occurrences",
                columns: new[] { "contact_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "IX_operational_occurrences_contact_id_sequence",
                table: "operational_occurrences",
                columns: new[] { "contact_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_operational_occurrences_operation_id",
                table: "operational_occurrences",
                column: "operation_id");

            migrationBuilder.CreateIndex(
                name: "IX_processing_attempts_operation_id",
                table: "processing_attempts",
                column: "operation_id");

            migrationBuilder.CreateIndex(
                name: "IX_processing_attempts_operation_id_attempt_number",
                table: "processing_attempts",
                columns: new[] { "operation_id", "attempt_number" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "operational_occurrences");

            migrationBuilder.DropTable(
                name: "processing_attempts");

            migrationBuilder.DropColumn(
                name: "safe_failure_code",
                table: "dispatches");
        }
    }
}
