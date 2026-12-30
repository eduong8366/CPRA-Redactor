using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Redactor.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AiFailureReasons : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FailureReasons",
                table: "DetectionRuns",
                type: "varchar(100)",
                unicode: false,
                maxLength: 100,
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FailureReasons",
                table: "DetectionRuns");
        }
    }
}
