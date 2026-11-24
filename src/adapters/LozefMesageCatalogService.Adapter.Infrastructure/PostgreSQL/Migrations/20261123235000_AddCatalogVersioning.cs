using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class AddCatalogVersioning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "catalog_version",
                table: "contacts",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "problem_id",
                table: "contacts",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "catalog_problems",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    synonyms = table.Column<string[]>(type: "text[]", nullable: false),
                    positive_examples = table.Column<string[]>(type: "text[]", nullable: false),
                    negative_examples = table.Column<string[]>(type: "text[]", nullable: false),
                    inclusions = table.Column<string[]>(type: "text[]", nullable: false),
                    exclusions = table.Column<string[]>(type: "text[]", nullable: false),
                    product_scopes = table.Column<string[]>(type: "text[]", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    display_order = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_catalog_problems", x => x.id);
                    table.ForeignKey(
                        name: "FK_catalog_problems_categories_category_code",
                        column: x => x.category_code,
                        principalTable: "categories",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "catalog_revisions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    semantic_version = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    state = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    published_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    justification = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    previous_published_revision_id = table.Column<Guid>(type: "uuid", nullable: true),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_catalog_revisions", x => x.id);
                    table.ForeignKey(
                        name: "FK_catalog_revisions_catalog_revisions_previous_published_revi~",
                        column: x => x.previous_published_revision_id,
                        principalTable: "catalog_revisions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_catalog_problems_category_code_enabled_display_order",
                table: "catalog_problems",
                columns: new[] { "category_code", "enabled", "display_order" });

            migrationBuilder.CreateIndex(
                name: "IX_catalog_problems_enabled",
                table: "catalog_problems",
                column: "enabled");

            migrationBuilder.CreateIndex(
                name: "IX_catalog_revisions_previous_published_revision_id",
                table: "catalog_revisions",
                column: "previous_published_revision_id");

            migrationBuilder.CreateIndex(
                name: "IX_catalog_revisions_semantic_version",
                table: "catalog_revisions",
                column: "semantic_version",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_catalog_revisions_state",
                table: "catalog_revisions",
                column: "state",
                filter: "state = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "catalog_problems");

            migrationBuilder.DropTable(
                name: "catalog_revisions");

            migrationBuilder.DropColumn(
                name: "catalog_version",
                table: "contacts");

            migrationBuilder.DropColumn(
                name: "problem_id",
                table: "contacts");
        }
    }
}
