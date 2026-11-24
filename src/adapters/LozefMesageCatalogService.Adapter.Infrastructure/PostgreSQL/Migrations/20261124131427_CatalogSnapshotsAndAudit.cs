using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class CatalogSnapshotsAndAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "published_by",
                table: "catalog_revisions",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "catalog_audits",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    actor = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    occurred_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    justification = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    before = table.Column<string>(type: "jsonb", nullable: true),
                    after = table.Column<string>(type: "jsonb", nullable: true),
                    revision_version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_catalog_audits", x => x.id);
                    table.ForeignKey(
                        name: "FK_catalog_audits_catalog_revisions_revision_id",
                        column: x => x.revision_id,
                        principalTable: "catalog_revisions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "catalog_draft_contents",
                columns: table => new
                {
                    revision_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_catalog_draft_contents", x => x.revision_id);
                    table.ForeignKey(
                        name: "FK_catalog_draft_contents_catalog_revisions_revision_id",
                        column: x => x.revision_id,
                        principalTable: "catalog_revisions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "catalog_publication",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    revision_id = table.Column<Guid>(type: "uuid", nullable: true),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_catalog_publication", x => x.id);
                    table.CheckConstraint("CK_catalog_publication_singleton", "id = 1");
                    table.ForeignKey(
                        name: "FK_catalog_publication_catalog_revisions_revision_id",
                        column: x => x.revision_id,
                        principalTable: "catalog_revisions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "catalog_revision_snapshots",
                columns: table => new
                {
                    revision_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    payload_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_catalog_revision_snapshots", x => x.revision_id);
                    table.ForeignKey(
                        name: "FK_catalog_revision_snapshots_catalog_revisions_revision_id",
                        column: x => x.revision_id,
                        principalTable: "catalog_revisions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_catalog_audits_revision_id_occurred_at",
                table: "catalog_audits",
                columns: new[] { "revision_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "IX_catalog_publication_revision_id",
                table: "catalog_publication",
                column: "revision_id");

            // Conservative backfill: never invent approval or frozen content.
            // Existing published revisions require an explicitly reviewed successor;
            // their content cannot be reconstructed reliably from mutable tables.
            migrationBuilder.Sql("""
                INSERT INTO catalog_publication (id, revision_id, version)
                VALUES (1, NULL, 1)
                ON CONFLICT (id) DO NOTHING;
                """);
            migrationBuilder.Sql("""
                INSERT INTO catalog_draft_contents (revision_id, payload, version)
                SELECT id, '{"categories":[],"problems":[]}'::jsonb, 1
                FROM catalog_revisions WHERE state = 0
                ON CONFLICT (revision_id) DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "catalog_audits");

            migrationBuilder.DropTable(
                name: "catalog_draft_contents");

            migrationBuilder.DropTable(
                name: "catalog_publication");

            migrationBuilder.DropTable(
                name: "catalog_revision_snapshots");

            migrationBuilder.DropColumn(
                name: "published_by",
                table: "catalog_revisions");
        }
    }
}
