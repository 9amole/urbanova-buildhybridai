using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Urbanova.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RecommendationIdempotencyIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Recommendations_AnalysisRunId",
                table: "Recommendations");

            migrationBuilder.CreateIndex(
                name: "IX_Recommendations_AnalysisRunId_PolygonIndex",
                table: "Recommendations",
                columns: new[] { "AnalysisRunId", "PolygonIndex" },
                unique: true,
                filter: "[AnalysisRunId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Recommendations_AnalysisRunId_PolygonIndex",
                table: "Recommendations");

            migrationBuilder.CreateIndex(
                name: "IX_Recommendations_AnalysisRunId",
                table: "Recommendations",
                column: "AnalysisRunId");
        }
    }
}
