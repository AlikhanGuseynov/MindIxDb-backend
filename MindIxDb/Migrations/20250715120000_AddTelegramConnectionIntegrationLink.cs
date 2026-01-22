using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MindIxDb.Migrations
{
    public partial class AddTelegramConnectionIntegrationLink : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "IntegrationConnectionId",
                table: "TelegramConnections",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TelegramConnections_IntegrationConnectionId",
                table: "TelegramConnections",
                column: "IntegrationConnectionId",
                unique: true,
                filter: "\"IntegrationConnectionId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_TelegramConnections_IntegrationConnections_IntegrationConnectionId",
                table: "TelegramConnections",
                column: "IntegrationConnectionId",
                principalTable: "IntegrationConnections",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TelegramConnections_IntegrationConnections_IntegrationConnectionId",
                table: "TelegramConnections");

            migrationBuilder.DropIndex(
                name: "IX_TelegramConnections_IntegrationConnectionId",
                table: "TelegramConnections");

            migrationBuilder.DropColumn(
                name: "IntegrationConnectionId",
                table: "TelegramConnections");
        }
    }
}
