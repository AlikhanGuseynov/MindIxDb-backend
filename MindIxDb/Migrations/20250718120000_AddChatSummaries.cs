using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MindIxDb.Migrations
{
    public partial class AddChatSummaries : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "chat_summaries",
                columns: table => new
                {
                    ChatId = table.Column<long>(type: "bigint", nullable: false),
                    SummaryText = table.Column<string>(type: "text", nullable: false),
                    UpToMessageCreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_summaries", x => x.ChatId);
                    table.ForeignKey(
                        name: "FK_chat_summaries_Chats_ChatId",
                        column: x => x.ChatId,
                        principalTable: "Chats",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "chat_summaries");
        }
    }
}
