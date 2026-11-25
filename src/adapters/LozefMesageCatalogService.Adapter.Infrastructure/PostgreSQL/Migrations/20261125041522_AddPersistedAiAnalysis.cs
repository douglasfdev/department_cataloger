using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LozefMesageCatalogService.Adapter.Infrastructure.Migrations.CatalogDb
{
    /// <inheritdoc />
    public partial class AddPersistedAiAnalysis : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AiAnalysisJson",
                table: "contacts",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AiAnalysisJson",
                table: "contacts");
        }
    }
}
