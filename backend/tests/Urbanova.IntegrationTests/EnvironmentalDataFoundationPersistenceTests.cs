using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// M4-FND-01 provider-neutral environmental data foundation. Verifies metadata-only
/// persistence for the dataset catalog, dataset variables and provider registry against the
/// real LocalDB test SQL Server: unknown metadata stays unknown, provenance/licence/CRS and
/// variable-level units round-trip, dataset/variable classifications stay independent, the owning
/// ProjectId is preserved, no provider, dataset or variable rows are seeded and no dataset is ever
/// marked validated or ready. No acquisition, validation, reuse, readiness or measurement-value
/// behavior is exercised because none is implemented in this milestone.
/// </summary>
[Collection(IntegrationDbCollection.Name)]
public sealed class EnvironmentalDataFoundationPersistenceTests : IntegrationDbTestBase
{
    private AppDbContext _db = null!;

    public EnvironmentalDataFoundationPersistenceTests(IntegrationDbFixture fixture) : base(fixture)
    {
    }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(TestApp.ConnectionStringFor(TestApp.TestDatabase),
                sql => sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .Options;
        _db = new AppDbContext(options);
        TestApp.AssertResolvedTestDatabase(_db, TestApp.TestDatabase);
    }

    public override async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await base.DisposeAsync();
    }

    private static Project NewProject(Guid? ownerId = null) => new()
    {
        OwnerId = ownerId ?? Guid.NewGuid(),
        Name = "Environmental data project",
        Status = ProjectStatus.Draft,
    };

    private static string NewCode(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

    private static async Task<Project> SeedProjectAsync(AppDbContext db)
    {
        var project = NewProject();
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        return project;
    }

    [Fact]
    public async Task ProviderRegistry_StartsEmpty_AndRoundTripsIdentityTypeMetadataWithoutOperationalState()
    {
        (await _db.EnvironmentalDataProviders.CountAsync()).Should().Be(0,
            "no candidate provider may be seeded; providers remain candidates until OD-SCI-005");

        var provider = new EnvironmentalDataProvider
        {
            Code = NewCode("provider"),
            Name = "Example source",
            ProviderType = EnvironmentalProviderType.AuthorizedLocalSource,
            Description = "Test-only registry metadata",
        };
        _db.EnvironmentalDataProviders.Add(provider);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var loaded = await _db.EnvironmentalDataProviders.SingleAsync(p => p.Id == provider.Id);
        loaded.Code.Should().Be(provider.Code);
        loaded.Name.Should().Be("Example source");
        loaded.ProviderType.Should().Be(EnvironmentalProviderType.AuthorizedLocalSource);
        loaded.Description.Should().Be("Test-only registry metadata");

        // Lifecycle/operational state is unresolved and must not have been invented.
        typeof(EnvironmentalDataProvider).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.Name)
            .Should().NotContain(name =>
                name.Contains("Status", StringComparison.Ordinal)
                || name.Contains("Enabled", StringComparison.Ordinal)
                || name.Contains("Connected", StringComparison.Ordinal)
                || name.Contains("Approved", StringComparison.Ordinal)
                || name.Contains("Configured", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Dataset_WithOnlyRequiredMetadata_PersistsMissingFieldsAsUnknownAndIsNotMarkedReady()
    {
        var project = await SeedProjectAsync(_db);

        var dataset = new EnvironmentalDataset
        {
            ProjectId = project.Id,
            Name = "Unclassified reference dataset",
        };
        _db.EnvironmentalDatasets.Add(dataset);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var loaded = await _db.EnvironmentalDatasets.SingleAsync(d => d.Id == dataset.Id);
        loaded.ProjectId.Should().Be(project.Id);

        // Missing metadata must remain absent, never fabricated and never defaulted to zero.
        loaded.ProviderId.Should().BeNull();
        loaded.DatasetIdentifier.Should().BeNull();
        loaded.Version.Should().BeNull();
        loaded.SourcePublishedAt.Should().BeNull();
        loaded.ObservationPeriodStart.Should().BeNull();
        loaded.ObservationPeriodEnd.Should().BeNull();
        loaded.RetrievedAt.Should().BeNull();
        loaded.Crs.Should().BeNull();
        loaded.SpatialResolution.Should().BeNull();
        loaded.SpatialResolutionUnit.Should().BeNull();
        loaded.TemporalResolution.Should().BeNull();
        loaded.TemporalResolutionUnit.Should().BeNull();
        loaded.License.Should().BeNull();
        loaded.Attribution.Should().BeNull();
        loaded.QualityLimitations.Should().BeNull();
        loaded.SourceReference.Should().BeNull();
        loaded.ProcessingNotes.Should().BeNull();
        loaded.Limitations.Should().BeNull();

        loaded.AcquisitionMethod.Should().Be(EnvironmentalAcquisitionMethod.Unknown);
        loaded.DataClassification.Should().Be(EnvironmentalDataClassification.Unknown);
        loaded.QualityStatus.Should().Be(EnvironmentalQualityStatus.NotAssessed);

        // Quality metadata exposes no validated/ready claim.
        Enum.GetNames<EnvironmentalQualityStatus>()
            .Should().NotContain(name =>
                name.Contains("Valid", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Ready", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Passed", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task DatasetAndVariableMetadata_PreserveCrsUnitsClassificationProvenanceLicenceAndAttribution()
    {
        var project = await SeedProjectAsync(_db);
        var provider = new EnvironmentalDataProvider
        {
            Code = NewCode("provider"),
            Name = "Registered source",
            ProviderType = EnvironmentalProviderType.ExternalProvider,
        };
        _db.EnvironmentalDataProviders.Add(provider);
        await _db.SaveChangesAsync();

        var publishedAt = new DateTimeOffset(2025, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var periodStart = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var periodEnd = new DateTimeOffset(2025, 12, 31, 0, 0, 0, TimeSpan.Zero);
        var retrievedAt = new DateTimeOffset(2026, 1, 15, 8, 30, 0, TimeSpan.Zero);

        var dataset = new EnvironmentalDataset
        {
            ProjectId = project.Id,
            ProviderId = provider.Id,
            Name = "Reference climate product",
            DatasetIdentifier = "product-42",
            Version = "v2025.1",
            AcquisitionMethod = EnvironmentalAcquisitionMethod.ExternalProvider,
            DataClassification = EnvironmentalDataClassification.Modelled,
            SourcePublishedAt = publishedAt,
            ObservationPeriodStart = periodStart,
            ObservationPeriodEnd = periodEnd,
            RetrievedAt = retrievedAt,
            Crs = "EPSG:4326",
            SpatialResolution = 0.25,
            SpatialResolutionUnit = "degrees",
            TemporalResolution = 1,
            TemporalResolutionUnit = "hours",
            License = "CC BY 4.0",
            Attribution = "Example attribution notice",
            QualityStatus = EnvironmentalQualityStatus.SourceReported,
            QualityLimitations = "Cloud masking not provided.",
            SourceReference = "https://example.invalid/dataset/product-42",
            ProcessingNotes = "Stored without transformation.",
            Limitations = "Regional coverage only.",
            Variables =
            {
                new EnvironmentalDatasetVariable
                {
                    Code = "near_surface_air_temperature",
                    Description = "Air temperature at 2 m above ground.",
                    OriginalUnit = "K",
                    DataClassification = EnvironmentalDataClassification.Observed,
                },
                new EnvironmentalDatasetVariable
                {
                    Code = "derived_index",
                    Description = "Dataset-declared derived index.",
                    DataClassification = EnvironmentalDataClassification.Calculated,
                },
            },
        };
        _db.EnvironmentalDatasets.Add(dataset);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var loaded = await _db.EnvironmentalDatasets
            .Include(d => d.Provider)
            .Include(d => d.Variables)
            .SingleAsync(d => d.Id == dataset.Id);

        loaded.ProviderId.Should().Be(provider.Id);
        loaded.Provider!.Code.Should().Be(provider.Code);
        loaded.DatasetIdentifier.Should().Be("product-42");
        loaded.Version.Should().Be("v2025.1");
        loaded.AcquisitionMethod.Should().Be(EnvironmentalAcquisitionMethod.ExternalProvider);
        loaded.DataClassification.Should().Be(EnvironmentalDataClassification.Modelled);
        loaded.SourcePublishedAt.Should().Be(publishedAt);
        loaded.ObservationPeriodStart.Should().Be(periodStart);
        loaded.ObservationPeriodEnd.Should().Be(periodEnd);
        loaded.RetrievedAt.Should().Be(retrievedAt);
        loaded.Crs.Should().Be("EPSG:4326");
        loaded.SpatialResolution.Should().Be(0.25);
        loaded.SpatialResolutionUnit.Should().Be("degrees");
        loaded.TemporalResolution.Should().Be(1);
        loaded.TemporalResolutionUnit.Should().Be("hours");
        loaded.License.Should().Be("CC BY 4.0");
        loaded.Attribution.Should().Be("Example attribution notice");
        loaded.QualityStatus.Should().Be(EnvironmentalQualityStatus.SourceReported);
        loaded.QualityLimitations.Should().Be("Cloud masking not provided.");
        loaded.SourceReference.Should().Be("https://example.invalid/dataset/product-42");
        loaded.ProcessingNotes.Should().Be("Stored without transformation.");
        loaded.Limitations.Should().Be("Regional coverage only.");

        loaded.Variables.Should().HaveCount(2);
        var temperature = loaded.Variables.Single(v => v.Code == "near_surface_air_temperature");
        temperature.Description.Should().Be("Air temperature at 2 m above ground.");
        temperature.OriginalUnit.Should().Be("K");
        temperature.DataClassification.Should().Be(EnvironmentalDataClassification.Observed);
        temperature.DatasetId.Should().Be(dataset.Id);

        var derived = loaded.Variables.Single(v => v.Code == "derived_index");
        derived.OriginalUnit.Should().BeNull("an absent original unit must stay unknown");
        derived.DataClassification.Should().Be(EnvironmentalDataClassification.Calculated);
    }

    [Fact]
    public async Task Dataset_RequiresAnExistingProject()
    {
        _db.EnvironmentalDatasets.Add(new EnvironmentalDataset
        {
            ProjectId = Guid.NewGuid(),
            Name = "Orphan dataset",
        });

        var act = async () => await _db.SaveChangesAsync();

        await act.Should().ThrowAsync<DbUpdateException>(
            "the project ownership foreign key must be enforced");
    }

    [Fact]
    public async Task DatasetVariable_RequiresAnExistingDataset()
    {
        _db.EnvironmentalDatasetVariables.Add(new EnvironmentalDatasetVariable
        {
            DatasetId = Guid.NewGuid(),
            Code = NewCode("variable"),
        });

        var act = async () => await _db.SaveChangesAsync();

        await act.Should().ThrowAsync<DbUpdateException>(
            "a variable cannot exist without its catalog dataset");
    }

    [Fact]
    public async Task DatasetProviderReference_RequiresARegisteredProvider()
    {
        var project = await SeedProjectAsync(_db);
        _db.EnvironmentalDatasets.Add(new EnvironmentalDataset
        {
            ProjectId = project.Id,
            Name = "Dataset with unregistered provider",
            ProviderId = Guid.NewGuid(),
        });

        var act = async () => await _db.SaveChangesAsync();

        await act.Should().ThrowAsync<DbUpdateException>(
            "a provider reference must point at a registered source");
    }

    [Fact]
    public async Task Dataset_PreservesItsOwningProjectId()
    {
        var owner = await SeedProjectAsync(_db);
        var other = await SeedProjectAsync(_db);

        var dataset = new EnvironmentalDataset
        {
            ProjectId = owner.Id,
            Name = "Owner-scoped dataset",
        };
        _db.EnvironmentalDatasets.Add(dataset);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var loaded = await _db.EnvironmentalDatasets.SingleAsync(d => d.Id == dataset.Id);
        loaded.ProjectId.Should().Be(owner.Id,
            "the persisted dataset must retain the exact owning ProjectId it was created with");
        loaded.ProjectId.Should().NotBe(other.Id);

        // This asserts persistence of the ownership key only. Cross-project query isolation is an
        // application/authorization concern enforced elsewhere and is not proven by this test.
    }

    [Fact]
    public async Task DatasetAndVariableClassification_AreIndependent_AndDatasetLevelIsNeverAFallback()
    {
        var project = await SeedProjectAsync(_db);
        var dataset = new EnvironmentalDataset
        {
            ProjectId = project.Id,
            Name = "Mixed-classification dataset",
            DataClassification = EnvironmentalDataClassification.Modelled,
            Variables =
            {
                new EnvironmentalDatasetVariable
                {
                    Code = "declared_observed",
                    DataClassification = EnvironmentalDataClassification.Observed,
                },
                new EnvironmentalDatasetVariable
                {
                    Code = "classification_unknown",
                },
            },
        };
        _db.EnvironmentalDatasets.Add(dataset);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var loaded = await _db.EnvironmentalDatasets
            .Include(d => d.Variables)
            .SingleAsync(d => d.Id == dataset.Id);

        // Dataset-level classification describes the dataset as a whole only.
        loaded.DataClassification.Should().Be(EnvironmentalDataClassification.Modelled);

        // Variable-level classification is authoritative per variable and may differ within a
        // single dataset.
        loaded.Variables.Single(v => v.Code == "declared_observed")
            .DataClassification.Should().Be(EnvironmentalDataClassification.Observed);
        loaded.Variables.Single(v => v.Code == "classification_unknown")
            .DataClassification.Should().Be(EnvironmentalDataClassification.Unknown,
                "the dataset-level classification must never be used as a variable fallback");
    }

    [Fact]
    public async Task EnvironmentalMetadataTables_StartEmpty_WithNoSeededProvidersOrDatasets()
    {
        (await _db.EnvironmentalDataProviders.CountAsync())
            .Should().Be(0, "no provider may be seeded");
        (await _db.EnvironmentalDatasets.CountAsync())
            .Should().Be(0, "no dataset may be seeded");
        (await _db.EnvironmentalDatasetVariables.CountAsync())
            .Should().Be(0, "no dataset variable may be seeded");
    }

    [Fact]
    public void QualityStatus_DistinguishesUnknownNotAssessedAndSourceReportedWithoutPositiveStates()
    {
        Enum.GetNames<EnvironmentalQualityStatus>().Should().BeEquivalentTo(new[]
        {
            "Unknown",
            "NotAssessed",
            "SourceReported",
        });

        // Unknown means the source/metadata does not establish a status; NotAssessed means the
        // application has not assessed it; SourceReported means a source supplied a status that
        // the application has not independently validated.
        Enum.GetNames<EnvironmentalQualityStatus>().Should().NotContain(name =>
            name.Contains("Valid", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Ready", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Passed", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Migration_IsAdditiveAndAddsOnlyTheEnvironmentalMetadataTables()
    {
        var migrator = _db.GetService<IMigrator>();

        // Scope the script to the Module 4 migration itself. Later, unrelated migrations must not
        // change what this test asserts about the Module 4 migration being table-additive only.
        var script = migrator.GenerateScript(
            "AddModule10UserFeedbackAndLearning",
            "AddModule4EnvironmentalDataFoundation",
            MigrationsSqlGenerationOptions.Default);

        script.Should().NotContain("DROP TABLE");
        script.Should().NotContain("DROP COLUMN");
        script.Should().NotContain("sp_rename");
        script.Should().NotContain("ALTER COLUMN");
        // The migration only creates new tables. It must not alter any pre-existing table; the new
        // tables' foreign keys are declared inline inside CREATE TABLE.
        script.Should().NotContain("ALTER TABLE");

        script.Should().Contain(
            "CONSTRAINT [FK_EnvironmentalDatasets_EnvironmentalDataProviders_ProviderId] FOREIGN KEY");
        script.Should().Contain(
            "CONSTRAINT [FK_EnvironmentalDatasets_Projects_ProjectId] FOREIGN KEY");
        script.Should().Contain(
            "CONSTRAINT [FK_EnvironmentalDatasetVariables_EnvironmentalDatasets_DatasetId] FOREIGN KEY");

        // Exactly the three expected metadata tables are created, and nothing else.
        var createdTables = Regex.Matches(script, @"CREATE TABLE \[(?<name>[^\]]+)\]")
            .Select(match => match.Groups["name"].Value)
            .ToList();
        createdTables.Should().BeEquivalentTo(new[]
        {
            "EnvironmentalDataProviders",
            "EnvironmentalDatasets",
            "EnvironmentalDatasetVariables",
        });

        // Exactly the expected indexes exist, with the intended uniqueness.
        var createdIndexes = Regex.Matches(
                script,
                @"CREATE (?<unique>UNIQUE )?INDEX \[(?<name>[^\]]+)\] ON \[(?<table>[^\]]+)\]")
            .Select(match => new
            {
                Name = match.Groups["name"].Value,
                Table = match.Groups["table"].Value,
                IsUnique = match.Groups["unique"].Success,
            })
            .ToList();

        createdIndexes.Should().BeEquivalentTo(new[]
        {
            new
            {
                Name = "IX_EnvironmentalDataProviders_Code",
                Table = "EnvironmentalDataProviders",
                IsUnique = true,
            },
            new
            {
                Name = "IX_EnvironmentalDatasets_ProjectId",
                Table = "EnvironmentalDatasets",
                IsUnique = false,
            },
            new
            {
                Name = "IX_EnvironmentalDatasets_ProviderId",
                Table = "EnvironmentalDatasets",
                IsUnique = false,
            },
            new
            {
                Name = "IX_EnvironmentalDatasetVariables_DatasetId_Code",
                Table = "EnvironmentalDatasetVariables",
                IsUnique = true,
            },
        });
    }
}
