using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class HardenCatalogConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_catalog_problems_categories_category_code",
                table: "catalog_problems");

            migrationBuilder.DropIndex(
                name: "IX_catalog_revisions_state",
                table: "catalog_revisions");

            migrationBuilder.CreateIndex(
                name: "IX_catalog_revisions_state",
                table: "catalog_revisions",
                column: "state",
                unique: true,
                filter: "state = 1");

            migrationBuilder.AddForeignKey(
                name: "FK_catalog_problems_categories_category_code",
                table: "catalog_problems",
                column: "category_code",
                principalTable: "categories",
                principalColumn: "code",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_catalog_problems_categories_category_code",
                table: "catalog_problems");

            migrationBuilder.DropIndex(
                name: "IX_catalog_revisions_state",
                table: "catalog_revisions");

            migrationBuilder.CreateIndex(
                name: "IX_catalog_revisions_state",
                table: "catalog_revisions",
                column: "state",
                filter: "state = 1");

            migrationBuilder.AddForeignKey(
                name: "FK_catalog_problems_categories_category_code",
                table: "catalog_problems",
                column: "category_code",
                principalTable: "categories",
                principalColumn: "code",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
