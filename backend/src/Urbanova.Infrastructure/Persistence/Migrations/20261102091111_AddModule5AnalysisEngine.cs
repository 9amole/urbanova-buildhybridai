using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Urbanova.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddModule5AnalysisEngine : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AnalysisType",
                table: "AnalysisRuns",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "HeatAnalysis");

            migrationBuilder.AddColumn<string>(
                name: "AssumptionsJson",
                table: "AnalysisResults",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ThermalZonesJson",
                table: "AnalysisResults",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WarningsJson",
                table: "AnalysisResults",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AnalysisType",
                table: "AnalysisRuns");

            migrationBuilder.DropColumn(
                name: "AssumptionsJson",
                table: "AnalysisResults");

            migrationBuilder.DropColumn(
                name: "ThermalZonesJson",
                table: "AnalysisResults");

            migrationBuilder.DropColumn(
                name: "WarningsJson",
                table: "AnalysisResults");
        }
    }
}
