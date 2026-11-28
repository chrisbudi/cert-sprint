using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CertSprint.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class PlanIsManual : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsManual",
                table: "MonthlyPlans",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsManual",
                table: "MonthlyPlans");
        }
    }
}
