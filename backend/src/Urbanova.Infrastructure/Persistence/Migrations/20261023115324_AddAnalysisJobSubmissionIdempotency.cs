using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Urbanova.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAnalysisJobSubmissionIdempotency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ActiveIdempotencyKey",
                table: "AnalysisJobs",
                type: "nchar(64)",
                fixedLength: true,
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ClipToBoundary",
                table: "AnalysisJobs",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PipelineMode",
                table: "AnalysisJobs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RequestHash",
                table: "AnalysisJobs",
                type: "nchar(64)",
                fixedLength: true,
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RequestJson",
                table: "AnalysisJobs",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RequestedByUserId",
                table: "AnalysisJobs",
                type: "uniqueidentifier",
                nullable: true);

            // Legacy queued jobs predate durable submission and have no canonical payload. Keep
            // every row (and its message) instead of deleting it: attribute the job to the project
            // owner, store an empty canonical object, and use the all-zero SHA-256 sentinel with
            // Proxy mode. No active idempotency key is assigned, so legacy rows never block a new
            // submission and are never treated as an active duplicate.
            // Executed through dynamic SQL so the idempotent script (which batches this
            // UPDATE with the ALTER TABLE ADD statements above) resolves the new columns at
            // runtime. A direct UPDATE in the same batch fails SQL Server's compile-time
            // column resolution with "Invalid column name 'RequestedByUserId'".
            migrationBuilder.Sql(
                """
                EXEC(N'UPDATE jobs
                SET jobs.[RequestedByUserId] = projects.[OwnerId],
                    jobs.[RequestJson] = N''{}'',
                    jobs.[RequestHash] = N''0000000000000000000000000000000000000000000000000000000000000000'',
                    jobs.[PipelineMode] = 0,
                    jobs.[ClipToBoundary] = 0
                FROM [AnalysisJobs] AS jobs
                INNER JOIN [Projects] AS projects ON projects.[Id] = jobs.[ProjectId];');
                """);

            migrationBuilder.AlterColumn<bool>(
                name: "ClipToBoundary",
                table: "AnalysisJobs",
                type: "bit",
                nullable: false,
                oldClrType: typeof(bool),
                oldType: "bit",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "PipelineMode",
                table: "AnalysisJobs",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "RequestHash",
                table: "AnalysisJobs",
                type: "nchar(64)",
                fixedLength: true,
                maxLength: 64,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nchar(64)",
                oldFixedLength: true,
                oldMaxLength: 64,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "RequestJson",
                table: "AnalysisJobs",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "RequestedByUserId",
                table: "AnalysisJobs",
                type: "uniqueidentifier",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AnalysisJobs_ActiveIdempotencyKey",
                table: "AnalysisJobs",
                column: "ActiveIdempotencyKey",
                unique: true,
                filter: "[ActiveIdempotencyKey] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AnalysisJobs_ActiveIdempotencyKey",
                table: "AnalysisJobs");

            migrationBuilder.DropColumn(
                name: "ActiveIdempotencyKey",
                table: "AnalysisJobs");

            migrationBuilder.DropColumn(
                name: "ClipToBoundary",
                table: "AnalysisJobs");

            migrationBuilder.DropColumn(
                name: "PipelineMode",
                table: "AnalysisJobs");

            migrationBuilder.DropColumn(
                name: "RequestHash",
                table: "AnalysisJobs");

            migrationBuilder.DropColumn(
                name: "RequestJson",
                table: "AnalysisJobs");

            migrationBuilder.DropColumn(
                name: "RequestedByUserId",
                table: "AnalysisJobs");
        }
    }
}
