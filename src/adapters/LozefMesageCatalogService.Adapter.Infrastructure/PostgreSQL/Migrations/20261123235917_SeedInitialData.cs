using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL.Migrations
{
    /// <inheritdoc />
    public partial class SeedInitialData : Migration
    {
        private static readonly Guid SupportDeptId = new Guid("11111111-1111-1111-1111-111111111111");

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Seed Department
            migrationBuilder.InsertData(
                table: "departments",
                columns: new[] { "id", "code", "name", "active", "version" },
                values: new object[] { SupportDeptId, "SUP", "Support", true, 1UL });

            // Seed Category
            migrationBuilder.InsertData(
                table: "categories",
                columns: new[] { "code", "name", "description", "department_id", "enabled", "version" },
                values: new object[] { "TECH", "Technical Issues", "Technical support requests", SupportDeptId, true, 1UL });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(table: "categories", keyColumn: "code", keyValue: "TECH");
            migrationBuilder.DeleteData(table: "departments", keyColumn: "id", keyValue: SupportDeptId);
        }
    }
}
