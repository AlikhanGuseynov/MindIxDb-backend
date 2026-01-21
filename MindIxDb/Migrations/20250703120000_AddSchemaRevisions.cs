using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MindIxDb.Migrations
{
    public partial class AddSchemaRevisions : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SchemaChanges",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DatabaseId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetType = table.Column<int>(type: "integer", nullable: false),
                    TargetKey = table.Column<string>(type: "text", nullable: false),
                    Property = table.Column<int>(type: "integer", nullable: false),
                    OldValueJson = table.Column<string>(type: "text", nullable: true),
                    NewValueJson = table.Column<string>(type: "text", nullable: true),
                    IsPublished = table.Column<bool>(type: "boolean", nullable: false),
                    PublishedVersionNumber = table.Column<int>(type: "integer", nullable: true),
                    IsCanceled = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchemaChanges", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SchemaEntityCheckpoints",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DatabaseId = table.Column<long>(type: "bigint", nullable: false),
                    VersionNumber = table.Column<int>(type: "integer", nullable: false),
                    EntityType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    EntityId = table.Column<long>(type: "bigint", nullable: false),
                    Field = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ValueJson = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchemaEntityCheckpoints", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SchemaPublishedVersions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DatabaseId = table.Column<long>(type: "bigint", nullable: false),
                    VersionNumber = table.Column<int>(type: "integer", nullable: false),
                    PublishedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    PublishedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Comment = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchemaPublishedVersions", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SchemaChanges_DatabaseId_UserId_IsPublished_IsCanceled_CreatedAtUtc",
                table: "SchemaChanges",
                columns: new[] { "DatabaseId", "UserId", "IsPublished", "IsCanceled", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SchemaEntityCheckpoints_DatabaseId_VersionNumber",
                table: "SchemaEntityCheckpoints",
                columns: new[] { "DatabaseId", "VersionNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_SchemaPublishedVersions_DatabaseId_VersionNumber",
                table: "SchemaPublishedVersions",
                columns: new[] { "DatabaseId", "VersionNumber" },
                unique: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SchemaChanges");

            migrationBuilder.DropTable(
                name: "SchemaEntityCheckpoints");

            migrationBuilder.DropTable(
                name: "SchemaPublishedVersions");
        }
    }
}
