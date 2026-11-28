using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CertSprint.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class CertPriority : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Priority",
                table: "Certifications",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Priority",
                table: "Certifications");
        }
    }
}
