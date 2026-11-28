using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Urbanova.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddModule4EnvironmentalDataFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EnvironmentalDataProviders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ProviderType = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    Description = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EnvironmentalDataProviders", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "EnvironmentalDatasets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProviderId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    DatasetIdentifier = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Version = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    AcquisitionMethod = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    DataClassification = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    SourcePublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ObservationPeriodStart = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ObservationPeriodEnd = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RetrievedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Crs = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    SpatialResolution = table.Column<double>(type: "float", nullable: true),
                    SpatialResolutionUnit = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    TemporalResolution = table.Column<double>(type: "float", nullable: true),
                    TemporalResolutionUnit = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    License = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Attribution = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    QualityStatus = table.Column<int>(type: "int", nullable: false, defaultValue: 1),
                    QualityLimitations = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    SourceReference = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ProcessingNotes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Limitations = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EnvironmentalDatasets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EnvironmentalDatasets_EnvironmentalDataProviders_ProviderId",
                        column: x => x.ProviderId,
                        principalTable: "EnvironmentalDataProviders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EnvironmentalDatasets_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EnvironmentalDatasetVariables",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DatasetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    OriginalUnit = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    DataClassification = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EnvironmentalDatasetVariables", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EnvironmentalDatasetVariables_EnvironmentalDatasets_DatasetId",
                        column: x => x.DatasetId,
                        principalTable: "EnvironmentalDatasets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EnvironmentalDataProviders_Code",
                table: "EnvironmentalDataProviders",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EnvironmentalDatasets_ProjectId",
                table: "EnvironmentalDatasets",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_EnvironmentalDatasets_ProviderId",
                table: "EnvironmentalDatasets",
                column: "ProviderId");

            migrationBuilder.CreateIndex(
                name: "IX_EnvironmentalDatasetVariables_DatasetId_Code",
                table: "EnvironmentalDatasetVariables",
                columns: new[] { "DatasetId", "Code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EnvironmentalDatasetVariables");

            migrationBuilder.DropTable(
                name: "EnvironmentalDatasets");

            migrationBuilder.DropTable(
                name: "EnvironmentalDataProviders");
        }
    }
}
