using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MindIxDb.Migrations
{
    public partial class AddSavedScripts : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SavedScripts",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OwnerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<long>(type: "bigint", nullable: false),
                    DatabaseId = table.Column<long>(type: "bigint", nullable: false),
                    SqlText = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Visibility = table.Column<int>(type: "integer", nullable: false),
                    Tags = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastExecutedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SavedScripts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SavedScripts_Databases_DatabaseId",
                        column: x => x.DatabaseId,
                        principalTable: "Databases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SavedScripts_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SavedScripts_Users_OwnerUserId",
                        column: x => x.OwnerUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SavedScriptShares",
                columns: table => new
                {
                    SavedScriptId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    AccessLevel = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SavedScriptShares", x => new { x.SavedScriptId, x.UserId });
                    table.ForeignKey(
                        name: "FK_SavedScriptShares_SavedScripts_SavedScriptId",
                        column: x => x.SavedScriptId,
                        principalTable: "SavedScripts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SavedScriptShares_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "saved_script_results",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SavedScriptId = table.Column<long>(type: "bigint", nullable: false),
                    ProjectId = table.Column<long>(type: "bigint", nullable: false),
                    DatabaseId = table.Column<long>(type: "bigint", nullable: false),
                    ColumnsJson = table.Column<string>(type: "text", nullable: false),
                    RowsJson = table.Column<string>(type: "text", nullable: false),
                    RowCount = table.Column<int>(type: "integer", nullable: false),
                    Truncated = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_saved_script_results", x => x.Id);
                    table.ForeignKey(
                        name: "FK_saved_script_results_SavedScripts_SavedScriptId",
                        column: x => x.SavedScriptId,
                        principalTable: "SavedScripts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SavedScripts_DatabaseId",
                table: "SavedScripts",
                column: "DatabaseId");

            migrationBuilder.CreateIndex(
                name: "IX_SavedScripts_Description",
                table: "SavedScripts",
                column: "Description");

            migrationBuilder.CreateIndex(
                name: "IX_SavedScripts_Name",
                table: "SavedScripts",
                column: "Name");

            migrationBuilder.CreateIndex(
                name: "IX_SavedScripts_OwnerUserId_ProjectId",
                table: "SavedScripts",
                columns: new[] { "OwnerUserId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_SavedScripts_ProjectId",
                table: "SavedScripts",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SavedScripts_OwnerUserId",
                table: "SavedScripts",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SavedScriptShares_UserId",
                table: "SavedScriptShares",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_saved_script_results_DatabaseId",
                table: "saved_script_results",
                column: "DatabaseId");

            migrationBuilder.CreateIndex(
                name: "IX_saved_script_results_ProjectId",
                table: "saved_script_results",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_saved_script_results_SavedScriptId",
                table: "saved_script_results",
                column: "SavedScriptId");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SavedScriptShares");

            migrationBuilder.DropTable(
                name: "saved_script_results");

            migrationBuilder.DropTable(
                name: "SavedScripts");
        }
    }
}
