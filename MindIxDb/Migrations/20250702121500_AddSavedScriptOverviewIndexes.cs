using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MindIxDb.Migrations
{
    public partial class AddSavedScriptOverviewIndexes : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_SavedScripts_ProjectId_Visibility",
                table: "SavedScripts",
                columns: new[] { "ProjectId", "Visibility" });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SavedScripts_ProjectId_Visibility",
                table: "SavedScripts");
        }
    }
}
