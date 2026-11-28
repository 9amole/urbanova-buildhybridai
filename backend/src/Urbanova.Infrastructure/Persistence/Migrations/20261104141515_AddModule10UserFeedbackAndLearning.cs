using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Urbanova.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddModule10UserFeedbackAndLearning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FeedbackRecords",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ProjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceModule = table.Column<int>(type: "int", nullable: false),
                    SourceOutputId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SourceOutputType = table.Column<int>(type: "int", nullable: false),
                    SourceVersion = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Category = table.Column<int>(type: "int", nullable: false),
                    Rating = table.Column<int>(type: "int", nullable: false),
                    Comment = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Priority = table.Column<int>(type: "int", nullable: true),
                    ReviewOutcome = table.Column<int>(type: "int", nullable: true),
                    ReviewReason = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    ReviewedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    IsApprovedForEvaluation = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    EvaluationApprovedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    EvaluationApprovedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    EvaluationNotes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    IdempotencyKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    IsOutdatedOutput = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    IsSourceUnavailable = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FeedbackRecords", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FeedbackRecords_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FeedbackRecords_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FeedbackRecords_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FeedbackReviewHistories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FeedbackRecordId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PreviousStatus = table.Column<int>(type: "int", nullable: false),
                    NewStatus = table.Column<int>(type: "int", nullable: false),
                    ReviewerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReviewOutcome = table.Column<int>(type: "int", nullable: true),
                    ReviewReason = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FeedbackReviewHistories", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FeedbackReviewHistories_FeedbackRecords_FeedbackRecordId",
                        column: x => x.FeedbackRecordId,
                        principalTable: "FeedbackRecords",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FeedbackRecords_CompanyId_Status",
                table: "FeedbackRecords",
                columns: new[] { "CompanyId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_FeedbackRecords_ProjectId",
                table: "FeedbackRecords",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_FeedbackRecords_ProjectId_CreatedAt",
                table: "FeedbackRecords",
                columns: new[] { "ProjectId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_FeedbackRecords_ProjectId_IdempotencyKey",
                table: "FeedbackRecords",
                columns: new[] { "ProjectId", "IdempotencyKey" },
                unique: true,
                filter: "[IdempotencyKey] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_FeedbackRecords_SourceModule_SourceOutputId",
                table: "FeedbackRecords",
                columns: new[] { "SourceModule", "SourceOutputId" });

            migrationBuilder.CreateIndex(
                name: "IX_FeedbackRecords_Status_Category",
                table: "FeedbackRecords",
                columns: new[] { "Status", "Category" });

            migrationBuilder.CreateIndex(
                name: "IX_FeedbackRecords_UserId",
                table: "FeedbackRecords",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_FeedbackReviewHistories_FeedbackRecordId",
                table: "FeedbackReviewHistories",
                column: "FeedbackRecordId");

            migrationBuilder.CreateIndex(
                name: "IX_FeedbackReviewHistories_FeedbackRecordId_CreatedAt",
                table: "FeedbackReviewHistories",
                columns: new[] { "FeedbackRecordId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FeedbackReviewHistories");

            migrationBuilder.DropTable(
                name: "FeedbackRecords");
        }
    }
}
