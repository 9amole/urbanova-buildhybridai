using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Urbanova.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAnalysisJobLeaseFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AttemptCount",
                table: "AnalysisJobs",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastAttemptStartedAt",
                table: "AnalysisJobs",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LeaseExpiresAt",
                table: "AnalysisJobs",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LeaseOwner",
                table: "AnalysisJobs",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AnalysisJobs_WorkerClaim",
                table: "AnalysisJobs",
                columns: new[] { "Status", "CreatedAt", "Id" },
                filter: "[Status] IN (0, 1) AND [ActiveIdempotencyKey] IS NOT NULL")
                .Annotation("SqlServer:Include", new[] { "LeaseExpiresAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AnalysisJobs_WorkerClaim",
                table: "AnalysisJobs");

            migrationBuilder.DropColumn(
                name: "AttemptCount",
                table: "AnalysisJobs");

            migrationBuilder.DropColumn(
                name: "LastAttemptStartedAt",
                table: "AnalysisJobs");

            migrationBuilder.DropColumn(
                name: "LeaseExpiresAt",
                table: "AnalysisJobs");

            migrationBuilder.DropColumn(
                name: "LeaseOwner",
                table: "AnalysisJobs");
        }
    }
}
