using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Urbanova.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EnforceCurrentSuccessfulAnalysisRunUniqueness : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AnalysisRuns_ProjectId_InputHash",
                table: "AnalysisRuns");

            migrationBuilder.CreateIndex(
                name: "IX_AnalysisRuns_ProjectId_InputHash",
                table: "AnalysisRuns",
                columns: new[] { "ProjectId", "InputHash" },
                unique: true,
                filter: "[Status] = 2 AND [IsCurrent] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The previous constraint allowed at most one successful run per (project, hash).
            // Recovery intentionally keeps an older stale success beside the new current
            // success, so a rollback cannot recreate that constraint without losing history.
            // Detect the unsafe state and fail loudly instead of deleting or rewriting rows.
            migrationBuilder.Sql("""
                IF EXISTS (
                    SELECT 1
                    FROM [AnalysisRuns]
                    WHERE [Status] = 2
                    GROUP BY [ProjectId], [InputHash]
                    HAVING COUNT(*) > 1
                )
                BEGIN
                    THROW 50000, 'Cannot roll back EnforceCurrentSuccessfulAnalysisRunUniqueness: historical successful analysis runs share an (ProjectId, InputHash) identity. Resolve the duplicate history manually; this migration never deletes data.', 1;
                END
                """);

            migrationBuilder.DropIndex(
                name: "IX_AnalysisRuns_ProjectId_InputHash",
                table: "AnalysisRuns");

            migrationBuilder.CreateIndex(
                name: "IX_AnalysisRuns_ProjectId_InputHash",
                table: "AnalysisRuns",
                columns: new[] { "ProjectId", "InputHash" },
                unique: true,
                filter: "[Status] = 2");
        }
    }
}
