using System;
using System.Collections.Generic;
using LozefMessageCatalogService.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class CreateDlqReprocessTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "dlq_reprocess_audit_log",
                columns: table => new
                {
                    BatchId = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TotalMessages = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    MovedPerQueue = table.Column<Dictionary<string, int>>(type: "jsonb", nullable: false),
                    Errors = table.Column<List<DlqReprocessError>>(type: "jsonb", nullable: false),
                    WorkerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<int>(type: "integer", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dlq_reprocess_audit_log", x => x.BatchId);
                    table.CheckConstraint("ck_dlq_audit_status", "\"Status\" IN (0,1,2)");
                });

            migrationBuilder.CreateTable(
                name: "dlq_reprocess_config",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    BatchSize = table.Column<int>(type: "integer", nullable: false, defaultValue: 50),
                    PollingIntervalSeconds = table.Column<int>(type: "integer", nullable: false, defaultValue: 30),
                    OriginalQueues = table.Column<string>(type: "jsonb", nullable: true),
                    MinAgeMinutes = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dlq_reprocess_config", x => x.Id);
                    table.CheckConstraint("ck_dlq_reprocess_config_batch_size", "\"BatchSize\" BETWEEN 1 AND 1000");
                    table.CheckConstraint("ck_dlq_reprocess_config_min_age", "\"MinAgeMinutes\" BETWEEN 0 AND 10080");
                    table.CheckConstraint("ck_dlq_reprocess_config_polling", "\"PollingIntervalSeconds\" BETWEEN 10 AND 3600");
                    table.CheckConstraint("ck_dlq_reprocess_config_singleton", "\"Id\" = 1");
                });

            migrationBuilder.CreateIndex(
                name: "ix_dlq_audit_started_at",
                table: "dlq_reprocess_audit_log",
                column: "StartedAt",
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "ix_dlq_audit_status",
                table: "dlq_reprocess_audit_log",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "ix_dlq_audit_worker_id",
                table: "dlq_reprocess_audit_log",
                column: "WorkerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "dlq_reprocess_audit_log");

            migrationBuilder.DropTable(
                name: "dlq_reprocess_config");
        }
    }
}
