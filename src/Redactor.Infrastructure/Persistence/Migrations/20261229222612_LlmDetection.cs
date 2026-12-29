using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Redactor.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LlmDetection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "AiIncompleteAcknowledgedAtUtc",
                table: "Documents",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AiIncompleteAcknowledgedByUserId",
                table: "Documents",
                type: "nvarchar(450)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CachedChunks",
                table: "DetectionRuns",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ChunkCount",
                table: "DetectionRuns",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "EstimatedCostUsd",
                table: "DetectionRuns",
                type: "decimal(12,6)",
                precision: 12,
                scale: 6,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FailedChunks",
                table: "DetectionRuns",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "FailedPages",
                table: "DetectionRuns",
                type: "varchar(400)",
                unicode: false,
                maxLength: 400,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "InputTokens",
                table: "DetectionRuns",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Model",
                table: "DetectionRuns",
                type: "varchar(100)",
                unicode: false,
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OutputTokens",
                table: "DetectionRuns",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Provider",
                table: "DetectionRuns",
                type: "varchar(50)",
                unicode: false,
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "UnlocatableCount",
                table: "DetectionRuns",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "UnlocatablePages",
                table: "DetectionRuns",
                type: "varchar(400)",
                unicode: false,
                maxLength: 400,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "LlmCacheEntries",
                columns: table => new
                {
                    Key = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                    Reply = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    InputTokens = table.Column<int>(type: "int", nullable: false),
                    OutputTokens = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LlmCacheEntries", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "LlmUsage",
                columns: table => new
                {
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Tokens = table.Column<long>(type: "bigint", nullable: false),
                    Calls = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LlmUsage", x => x.Day);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Documents_AiIncompleteAcknowledgedByUserId",
                table: "Documents",
                column: "AiIncompleteAcknowledgedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LlmCacheEntries_CreatedAtUtc",
                table: "LlmCacheEntries",
                column: "CreatedAtUtc");

            migrationBuilder.AddForeignKey(
                name: "FK_Documents_AspNetUsers_AiIncompleteAcknowledgedByUserId",
                table: "Documents",
                column: "AiIncompleteAcknowledgedByUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Documents_AspNetUsers_AiIncompleteAcknowledgedByUserId",
                table: "Documents");

            migrationBuilder.DropTable(
                name: "LlmCacheEntries");

            migrationBuilder.DropTable(
                name: "LlmUsage");

            migrationBuilder.DropIndex(
                name: "IX_Documents_AiIncompleteAcknowledgedByUserId",
                table: "Documents");

            migrationBuilder.DropColumn(
                name: "AiIncompleteAcknowledgedAtUtc",
                table: "Documents");

            migrationBuilder.DropColumn(
                name: "AiIncompleteAcknowledgedByUserId",
                table: "Documents");

            migrationBuilder.DropColumn(
                name: "CachedChunks",
                table: "DetectionRuns");

            migrationBuilder.DropColumn(
                name: "ChunkCount",
                table: "DetectionRuns");

            migrationBuilder.DropColumn(
                name: "EstimatedCostUsd",
                table: "DetectionRuns");

            migrationBuilder.DropColumn(
                name: "FailedChunks",
                table: "DetectionRuns");

            migrationBuilder.DropColumn(
                name: "FailedPages",
                table: "DetectionRuns");

            migrationBuilder.DropColumn(
                name: "InputTokens",
                table: "DetectionRuns");

            migrationBuilder.DropColumn(
                name: "Model",
                table: "DetectionRuns");

            migrationBuilder.DropColumn(
                name: "OutputTokens",
                table: "DetectionRuns");

            migrationBuilder.DropColumn(
                name: "Provider",
                table: "DetectionRuns");

            migrationBuilder.DropColumn(
                name: "UnlocatableCount",
                table: "DetectionRuns");

            migrationBuilder.DropColumn(
                name: "UnlocatablePages",
                table: "DetectionRuns");
        }
    }
}
