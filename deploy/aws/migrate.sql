IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE TABLE [AspNetRoles] (
        [Id] uniqueidentifier NOT NULL,
        [Name] nvarchar(256) NULL,
        [NormalizedName] nvarchar(256) NULL,
        [ConcurrencyStamp] nvarchar(max) NULL,
        CONSTRAINT [PK_AspNetRoles] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE TABLE [AspNetUsers] (
        [Id] uniqueidentifier NOT NULL,
        [DisplayName] nvarchar(max) NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UserName] nvarchar(256) NULL,
        [NormalizedUserName] nvarchar(256) NULL,
        [Email] nvarchar(256) NULL,
        [NormalizedEmail] nvarchar(256) NULL,
        [EmailConfirmed] bit NOT NULL,
        [PasswordHash] nvarchar(max) NULL,
        [SecurityStamp] nvarchar(max) NULL,
        [ConcurrencyStamp] nvarchar(max) NULL,
        [PhoneNumber] nvarchar(max) NULL,
        [PhoneNumberConfirmed] bit NOT NULL,
        [TwoFactorEnabled] bit NOT NULL,
        [LockoutEnd] datetimeoffset NULL,
        [LockoutEnabled] bit NOT NULL,
        [AccessFailedCount] int NOT NULL,
        CONSTRAINT [PK_AspNetUsers] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE TABLE [Projects] (
        [Id] uniqueidentifier NOT NULL,
        [OwnerId] uniqueidentifier NOT NULL,
        [Name] nvarchar(200) NOT NULL,
        [Description] nvarchar(2000) NULL,
        [Status] int NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_Projects] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE TABLE [Users] (
        [Id] uniqueidentifier NOT NULL,
        [Email] nvarchar(256) NOT NULL,
        [DisplayName] nvarchar(200) NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_Users] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE TABLE [AspNetRoleClaims] (
        [Id] int NOT NULL IDENTITY,
        [RoleId] uniqueidentifier NOT NULL,
        [ClaimType] nvarchar(max) NULL,
        [ClaimValue] nvarchar(max) NULL,
        CONSTRAINT [PK_AspNetRoleClaims] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AspNetRoleClaims_AspNetRoles_RoleId] FOREIGN KEY ([RoleId]) REFERENCES [AspNetRoles] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE TABLE [AspNetUserClaims] (
        [Id] int NOT NULL IDENTITY,
        [UserId] uniqueidentifier NOT NULL,
        [ClaimType] nvarchar(max) NULL,
        [ClaimValue] nvarchar(max) NULL,
        CONSTRAINT [PK_AspNetUserClaims] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AspNetUserClaims_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE TABLE [AspNetUserLogins] (
        [LoginProvider] nvarchar(450) NOT NULL,
        [ProviderKey] nvarchar(450) NOT NULL,
        [ProviderDisplayName] nvarchar(max) NULL,
        [UserId] uniqueidentifier NOT NULL,
        CONSTRAINT [PK_AspNetUserLogins] PRIMARY KEY ([LoginProvider], [ProviderKey]),
        CONSTRAINT [FK_AspNetUserLogins_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE TABLE [AspNetUserRoles] (
        [UserId] uniqueidentifier NOT NULL,
        [RoleId] uniqueidentifier NOT NULL,
        CONSTRAINT [PK_AspNetUserRoles] PRIMARY KEY ([UserId], [RoleId]),
        CONSTRAINT [FK_AspNetUserRoles_AspNetRoles_RoleId] FOREIGN KEY ([RoleId]) REFERENCES [AspNetRoles] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_AspNetUserRoles_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE TABLE [AspNetUserTokens] (
        [UserId] uniqueidentifier NOT NULL,
        [LoginProvider] nvarchar(450) NOT NULL,
        [Name] nvarchar(450) NOT NULL,
        [Value] nvarchar(max) NULL,
        CONSTRAINT [PK_AspNetUserTokens] PRIMARY KEY ([UserId], [LoginProvider], [Name]),
        CONSTRAINT [FK_AspNetUserTokens_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE TABLE [EngineeringFiles] (
        [Id] uniqueidentifier NOT NULL,
        [ProjectId] uniqueidentifier NOT NULL,
        [UploadedBy] uniqueidentifier NOT NULL,
        [FileName] nvarchar(260) NOT NULL,
        [ContentType] nvarchar(200) NOT NULL,
        [SizeBytes] bigint NOT NULL,
        [StoragePath] nvarchar(1000) NOT NULL,
        [FormatDetected] nvarchar(100) NULL,
        [HashSha256] nchar(64) NOT NULL,
        [ValidationStatus] int NOT NULL,
        [ValidationErrorsJson] nvarchar(max) NULL,
        [MetadataJson] nvarchar(max) NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_EngineeringFiles] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_EngineeringFiles_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [Projects] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE TABLE [Reports] (
        [Id] uniqueidentifier NOT NULL,
        [ProjectId] uniqueidentifier NOT NULL,
        [Format] int NOT NULL,
        [StoragePath] nvarchar(1000) NULL,
        [ContentJson] nvarchar(max) NULL,
        [PayloadHash] nchar(64) NULL,
        [Version] int NOT NULL,
        [GeneratedAt] datetimeoffset NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_Reports] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Reports_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [Projects] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE TABLE [Sites] (
        [Id] uniqueidentifier NOT NULL,
        [ProjectId] uniqueidentifier NOT NULL,
        [Address] nvarchar(500) NULL,
        [Latitude] float NULL,
        [Longitude] float NULL,
        [BoundaryGeoJson] nvarchar(max) NULL,
        [Crs] nvarchar(50) NOT NULL DEFAULT N'EPSG:4326',
        [AreaM2] float NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_Sites] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Sites_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [Projects] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE TABLE [AnalysisResults] (
        [Id] uniqueidentifier NOT NULL,
        [AnalysisRunId] uniqueidentifier NOT NULL,
        [Metric] nvarchar(100) NOT NULL,
        [Unit] nvarchar(50) NOT NULL,
        [ValuesJson] nvarchar(max) NOT NULL,
        [ClassificationSummaryJson] nvarchar(max) NULL,
        [IsEstimated] bit NOT NULL,
        [MethodProvenance] nvarchar(500) NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_AnalysisResults] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE TABLE [AnalysisRuns] (
        [Id] uniqueidentifier NOT NULL,
        [ProjectId] uniqueidentifier NOT NULL,
        [EngineeringFileId] uniqueidentifier NULL,
        [ScenarioId] uniqueidentifier NULL,
        [EngineName] nvarchar(100) NOT NULL,
        [EngineVersion] nvarchar(50) NOT NULL,
        [ConfigVersion] nvarchar(50) NOT NULL,
        [ConfigSnapshotJson] nvarchar(max) NOT NULL,
        [InputSnapshotJson] nvarchar(max) NOT NULL,
        [InputHash] nchar(64) NOT NULL,
        [Status] int NOT NULL,
        [ErrorCode] nvarchar(100) NULL,
        [StartedAt] datetimeoffset NULL,
        [CompletedAt] datetimeoffset NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_AnalysisRuns] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AnalysisRuns_EngineeringFiles_EngineeringFileId] FOREIGN KEY ([EngineeringFileId]) REFERENCES [EngineeringFiles] ([Id]) ON DELETE SET NULL,
        CONSTRAINT [FK_AnalysisRuns_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [Projects] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE TABLE [Scenarios] (
        [Id] uniqueidentifier NOT NULL,
        [ProjectId] uniqueidentifier NOT NULL,
        [ParentScenarioId] uniqueidentifier NULL,
        [BaseAnalysisRunId] uniqueidentifier NULL,
        [Kind] int NOT NULL,
        [Name] nvarchar(200) NOT NULL,
        [ParametersJson] nvarchar(max) NOT NULL,
        [IsLocked] bit NOT NULL,
        [Version] int NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_Scenarios] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Scenarios_AnalysisRuns_BaseAnalysisRunId] FOREIGN KEY ([BaseAnalysisRunId]) REFERENCES [AnalysisRuns] ([Id]) ON DELETE SET NULL,
        CONSTRAINT [FK_Scenarios_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [Projects] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Scenarios_Scenarios_ParentScenarioId] FOREIGN KEY ([ParentScenarioId]) REFERENCES [Scenarios] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE TABLE [CostEstimates] (
        [Id] uniqueidentifier NOT NULL,
        [ProjectId] uniqueidentifier NOT NULL,
        [RecommendationId] uniqueidentifier NULL,
        [ScenarioId] uniqueidentifier NULL,
        [Quantity] decimal(18,4) NOT NULL,
        [Unit] nvarchar(50) NOT NULL,
        [UnitPrice] decimal(18,4) NOT NULL,
        [Currency] nvarchar(3) NOT NULL DEFAULT N'USD',
        [PriceSource] nvarchar(500) NULL,
        [Total] decimal(18,4) NOT NULL,
        [Status] int NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_CostEstimates] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_CostEstimates_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [Projects] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_CostEstimates_Scenarios_ScenarioId] FOREIGN KEY ([ScenarioId]) REFERENCES [Scenarios] ([Id]) ON DELETE SET NULL
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE TABLE [Recommendations] (
        [Id] uniqueidentifier NOT NULL,
        [ProjectId] uniqueidentifier NOT NULL,
        [AnalysisRunId] uniqueidentifier NULL,
        [ScenarioId] uniqueidentifier NULL,
        [CostEstimateId] uniqueidentifier NULL,
        [Problem] nvarchar(1000) NOT NULL,
        [Cause] nvarchar(1000) NOT NULL,
        [Intervention] nvarchar(2000) NOT NULL,
        [ExpectedImpactJson] nvarchar(max) NULL,
        [EvidenceSource] nvarchar(500) NULL,
        [EvidenceLevel] int NOT NULL,
        [Feasibility] nvarchar(1000) NULL,
        [Confidence] float NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_Recommendations] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Recommendations_AnalysisRuns_AnalysisRunId] FOREIGN KEY ([AnalysisRunId]) REFERENCES [AnalysisRuns] ([Id]) ON DELETE SET NULL,
        CONSTRAINT [FK_Recommendations_CostEstimates_CostEstimateId] FOREIGN KEY ([CostEstimateId]) REFERENCES [CostEstimates] ([Id]) ON DELETE SET NULL,
        CONSTRAINT [FK_Recommendations_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [Projects] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Recommendations_Scenarios_ScenarioId] FOREIGN KEY ([ScenarioId]) REFERENCES [Scenarios] ([Id]) ON DELETE SET NULL
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_AnalysisResults_AnalysisRunId] ON [AnalysisResults] ([AnalysisRunId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AnalysisRuns_EngineeringFileId] ON [AnalysisRuns] ([EngineeringFileId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AnalysisRuns_ProjectId] ON [AnalysisRuns] ([ProjectId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AnalysisRuns_ProjectId_InputHash] ON [AnalysisRuns] ([ProjectId], [InputHash]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AnalysisRuns_ScenarioId] ON [AnalysisRuns] ([ScenarioId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AspNetRoleClaims_RoleId] ON [AspNetRoleClaims] ([RoleId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [RoleNameIndex] ON [AspNetRoles] ([NormalizedName]) WHERE [NormalizedName] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AspNetUserClaims_UserId] ON [AspNetUserClaims] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AspNetUserLogins_UserId] ON [AspNetUserLogins] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AspNetUserRoles_RoleId] ON [AspNetUserRoles] ([RoleId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [EmailIndex] ON [AspNetUsers] ([NormalizedEmail]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UserNameIndex] ON [AspNetUsers] ([NormalizedUserName]) WHERE [NormalizedUserName] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_CostEstimates_ProjectId] ON [CostEstimates] ([ProjectId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_CostEstimates_RecommendationId] ON [CostEstimates] ([RecommendationId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_CostEstimates_ScenarioId] ON [CostEstimates] ([ScenarioId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_EngineeringFiles_ProjectId] ON [EngineeringFiles] ([ProjectId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_EngineeringFiles_ProjectId_HashSha256] ON [EngineeringFiles] ([ProjectId], [HashSha256]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Projects_OwnerId] ON [Projects] ([OwnerId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Projects_OwnerId_Name] ON [Projects] ([OwnerId], [Name]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Recommendations_AnalysisRunId] ON [Recommendations] ([AnalysisRunId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Recommendations_CostEstimateId] ON [Recommendations] ([CostEstimateId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Recommendations_ProjectId] ON [Recommendations] ([ProjectId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Recommendations_ScenarioId] ON [Recommendations] ([ScenarioId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Reports_ProjectId] ON [Reports] ([ProjectId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Scenarios_BaseAnalysisRunId] ON [Scenarios] ([BaseAnalysisRunId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Scenarios_ParentScenarioId] ON [Scenarios] ([ParentScenarioId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Scenarios_ProjectId] ON [Scenarios] ([ProjectId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Scenarios_ProjectId_Kind] ON [Scenarios] ([ProjectId], [Kind]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Sites_ProjectId] ON [Sites] ([ProjectId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Users_Email] ON [Users] ([Email]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    ALTER TABLE [AnalysisResults] ADD CONSTRAINT [FK_AnalysisResults_AnalysisRuns_AnalysisRunId] FOREIGN KEY ([AnalysisRunId]) REFERENCES [AnalysisRuns] ([Id]) ON DELETE CASCADE;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    ALTER TABLE [AnalysisRuns] ADD CONSTRAINT [FK_AnalysisRuns_Scenarios_ScenarioId] FOREIGN KEY ([ScenarioId]) REFERENCES [Scenarios] ([Id]) ON DELETE SET NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    ALTER TABLE [CostEstimates] ADD CONSTRAINT [FK_CostEstimates_Recommendations_RecommendationId] FOREIGN KEY ([RecommendationId]) REFERENCES [Recommendations] ([Id]) ON DELETE SET NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234226_InitialCreate'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260927234226_InitialCreate', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234645_AuthRefreshTokens'
)
BEGIN
    CREATE TABLE [RefreshTokens] (
        [Id] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [TokenHash] nchar(64) NOT NULL,
        [ExpiresAt] datetimeoffset NOT NULL,
        [RevokedAt] datetimeoffset NULL,
        [ReplacedByTokenHash] nchar(64) NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_RefreshTokens] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234645_AuthRefreshTokens'
)
BEGIN
    CREATE UNIQUE INDEX [IX_RefreshTokens_TokenHash] ON [RefreshTokens] ([TokenHash]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234645_AuthRefreshTokens'
)
BEGIN
    CREATE INDEX [IX_RefreshTokens_UserId] ON [RefreshTokens] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260927234645_AuthRefreshTokens'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260927234645_AuthRefreshTokens', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928002435_RecommendationPolygonIndex'
)
BEGIN
    ALTER TABLE [Recommendations] ADD [PolygonIndex] int NOT NULL DEFAULT 0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928002435_RecommendationPolygonIndex'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260928002435_RecommendationPolygonIndex', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928013113_ConcurrencyGuards'
)
BEGIN
    DROP INDEX [IX_AnalysisRuns_ProjectId_InputHash] ON [AnalysisRuns];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928013113_ConcurrencyGuards'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Reports_ProjectId_Version] ON [Reports] ([ProjectId], [Version]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928013113_ConcurrencyGuards'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_AnalysisRuns_ProjectId_InputHash] ON [AnalysisRuns] ([ProjectId], [InputHash]) WHERE [Status] = 2');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928013113_ConcurrencyGuards'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260928013113_ConcurrencyGuards', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928071027_PrdV02_EvidenceAndQuantity'
)
BEGIN
    ALTER TABLE [Recommendations] ADD [RecommendationRuleId] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928071027_PrdV02_EvidenceAndQuantity'
)
BEGIN
    ALTER TABLE [CostEstimates] ADD [QuantitySource] nvarchar(50) NOT NULL DEFAULT N'UserProvided';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928071027_PrdV02_EvidenceAndQuantity'
)
BEGIN
    CREATE TABLE [RecommendationRules] (
        [Id] uniqueidentifier NOT NULL,
        [Code] nvarchar(50) NOT NULL,
        [Title] nvarchar(300) NOT NULL,
        [Description] nvarchar(2000) NULL,
        [ScientificReferencesJson] nvarchar(max) NULL,
        [ImpactBasis] nvarchar(1000) NULL,
        [EngineName] nvarchar(100) NULL,
        [EngineVersion] nvarchar(50) NULL,
        [IsActive] bit NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_RecommendationRules] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928071027_PrdV02_EvidenceAndQuantity'
)
BEGIN
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'Code', N'CreatedAt', N'CreatedBy', N'Description', N'EngineName', N'EngineVersion', N'ImpactBasis', N'IsActive', N'ScientificReferencesJson', N'Title', N'UpdatedAt') AND [object_id] = OBJECT_ID(N'[RecommendationRules]'))
        SET IDENTITY_INSERT [RecommendationRules] ON;
    EXEC(N'INSERT INTO [RecommendationRules] ([Id], [Code], [CreatedAt], [CreatedBy], [Description], [EngineName], [EngineVersion], [ImpactBasis], [IsActive], [ScientificReferencesJson], [Title], [UpdatedAt])
    VALUES (''b1e0f101-0000-4000-8000-000000000001'', N''HEAT-VEG-001'', ''2026-01-01T00:00:00.0000000+00:00'', NULL, N''Sizes a vegetation-cover increase from HeatV01 cooling sensitivities so the modeled area value falls strictly below the Moderate band edge.'', N''HeatV01'', N''0.1.0-mvp'', N''HeatV01 per-percent vegetation cooling sensitivity (configured).'', CAST(1 AS bit), N''["MVP placeholder reference — pending engineering validation"]'', N''Increase vegetation cover to exit the heat problem band'', ''2026-01-01T00:00:00.0000000+00:00''),
    (''b1e0f101-0000-4000-8000-000000000002'', N''HEAT-PREVENT-001'', ''2026-01-01T00:00:00.0000000+00:00'', NULL, N''Preventive guidance for areas in the moderate band: hold cover, monitor.'', N''HeatV01'', N''0.1.0-mvp'', N''Preventive — no change modeled.'', CAST(1 AS bit), N''["MVP placeholder reference — pending engineering validation"]'', N''Maintain vegetation cover in moderately warm areas'', ''2026-01-01T00:00:00.0000000+00:00'')');
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'Code', N'CreatedAt', N'CreatedBy', N'Description', N'EngineName', N'EngineVersion', N'ImpactBasis', N'IsActive', N'ScientificReferencesJson', N'Title', N'UpdatedAt') AND [object_id] = OBJECT_ID(N'[RecommendationRules]'))
        SET IDENTITY_INSERT [RecommendationRules] OFF;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928071027_PrdV02_EvidenceAndQuantity'
)
BEGIN
    CREATE INDEX [IX_Recommendations_RecommendationRuleId] ON [Recommendations] ([RecommendationRuleId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928071027_PrdV02_EvidenceAndQuantity'
)
BEGIN
    CREATE UNIQUE INDEX [IX_RecommendationRules_Code] ON [RecommendationRules] ([Code]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928071027_PrdV02_EvidenceAndQuantity'
)
BEGIN
    ALTER TABLE [Recommendations] ADD CONSTRAINT [FK_Recommendations_RecommendationRules_RecommendationRuleId] FOREIGN KEY ([RecommendationRuleId]) REFERENCES [RecommendationRules] ([Id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928071027_PrdV02_EvidenceAndQuantity'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260928071027_PrdV02_EvidenceAndQuantity', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928072915_PrdV02_BackfillRuleLinks'
)
BEGIN
    UPDATE dbo.Recommendations
    SET RecommendationRuleId = 'b1e0f101-0000-4000-8000-000000000001'
    WHERE RecommendationRuleId IS NULL AND EvidenceLevel = 1;
    UPDATE dbo.Recommendations
    SET RecommendationRuleId = 'b1e0f101-0000-4000-8000-000000000002'
    WHERE RecommendationRuleId IS NULL AND EvidenceLevel = 2;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260928072915_PrdV02_BackfillRuleLinks'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260928072915_PrdV02_BackfillRuleLinks', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261016160555_CompanyDirectory'
)
BEGIN
    ALTER TABLE [Users] ADD [CompanyId] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261016160555_CompanyDirectory'
)
BEGIN
    CREATE TABLE [Companies] (
        [Id] uniqueidentifier NOT NULL,
        [Name] nvarchar(200) NOT NULL,
        [Description] nvarchar(2000) NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_Companies] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261016160555_CompanyDirectory'
)
BEGIN
    CREATE INDEX [IX_Users_CompanyId] ON [Users] ([CompanyId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261016160555_CompanyDirectory'
)
BEGIN
    CREATE INDEX [IX_Companies_Name] ON [Companies] ([Name]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261016160555_CompanyDirectory'
)
BEGIN
    ALTER TABLE [Users] ADD CONSTRAINT [FK_Users_Companies_CompanyId] FOREIGN KEY ([CompanyId]) REFERENCES [Companies] ([Id]) ON DELETE SET NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261016160555_CompanyDirectory'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261016160555_CompanyDirectory', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017002546_CompanyRegistrationProfile'
)
BEGIN
    ALTER TABLE [Users] ADD [Role] nvarchar(50) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017002546_CompanyRegistrationProfile'
)
BEGIN
    ALTER TABLE [Companies] ADD [Address] nvarchar(500) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017002546_CompanyRegistrationProfile'
)
BEGIN
    ALTER TABLE [Companies] ADD [City] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017002546_CompanyRegistrationProfile'
)
BEGIN
    ALTER TABLE [Companies] ADD [CompanySize] nvarchar(20) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017002546_CompanyRegistrationProfile'
)
BEGIN
    ALTER TABLE [Companies] ADD [CompanyType] nvarchar(50) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017002546_CompanyRegistrationProfile'
)
BEGIN
    ALTER TABLE [Companies] ADD [Country] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017002546_CompanyRegistrationProfile'
)
BEGIN
    ALTER TABLE [Companies] ADD [Industry] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017002546_CompanyRegistrationProfile'
)
BEGIN
    ALTER TABLE [Companies] ADD [Website] nvarchar(500) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017002546_CompanyRegistrationProfile'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261017002546_CompanyRegistrationProfile', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017040223_EmailVerification'
)
BEGIN
    ALTER TABLE [AspNetUsers] ADD [RequiresEmailVerification] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017040223_EmailVerification'
)
BEGIN
    CREATE TABLE [EmailVerificationTokens] (
        [Id] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [TokenHash] nchar(64) NOT NULL,
        [ExpiresAt] datetimeoffset NOT NULL,
        [ConsumedAt] datetimeoffset NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_EmailVerificationTokens] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017040223_EmailVerification'
)
BEGIN
    CREATE UNIQUE INDEX [IX_EmailVerificationTokens_TokenHash] ON [EmailVerificationTokens] ([TokenHash]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017040223_EmailVerification'
)
BEGIN
    CREATE INDEX [IX_EmailVerificationTokens_UserId] ON [EmailVerificationTokens] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017040223_EmailVerification'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261017040223_EmailVerification', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017045112_RecommendationIdempotencyIndex'
)
BEGIN
    DROP INDEX [IX_Recommendations_AnalysisRunId] ON [Recommendations];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017045112_RecommendationIdempotencyIndex'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_Recommendations_AnalysisRunId_PolygonIndex] ON [Recommendations] ([AnalysisRunId], [PolygonIndex]) WHERE [AnalysisRunId] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017045112_RecommendationIdempotencyIndex'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261017045112_RecommendationIdempotencyIndex', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261018194901_AddAsyncAnalysisJobPersistence'
)
BEGIN
    CREATE TABLE [AnalysisJobs] (
        [Id] uniqueidentifier NOT NULL,
        [ProjectId] uniqueidentifier NOT NULL,
        [Status] int NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_AnalysisJobs] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AnalysisJobs_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [Projects] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261018194901_AddAsyncAnalysisJobPersistence'
)
BEGIN
    CREATE TABLE [AnalysisJobResults] (
        [JobId] uniqueidentifier NOT NULL,
        [PayloadJson] nvarchar(max) NOT NULL,
        [PayloadHash] nchar(64) NOT NULL,
        [SizeBytes] bigint NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        CONSTRAINT [PK_AnalysisJobResults] PRIMARY KEY ([JobId]),
        CONSTRAINT [FK_AnalysisJobResults_AnalysisJobs_JobId] FOREIGN KEY ([JobId]) REFERENCES [AnalysisJobs] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261018194901_AddAsyncAnalysisJobPersistence'
)
BEGIN
    CREATE INDEX [IX_AnalysisJobs_ProjectId] ON [AnalysisJobs] ([ProjectId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261018194901_AddAsyncAnalysisJobPersistence'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261018194901_AddAsyncAnalysisJobPersistence', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261019190827_AddUserLinkedInProfile'
)
BEGIN
    ALTER TABLE [Users] ADD [LinkedInUrl] nvarchar(500) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261019190827_AddUserLinkedInProfile'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261019190827_AddUserLinkedInProfile', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261020044232_AddEmailOtpChallenges'
)
BEGIN
    CREATE TABLE [EmailOtpChallenges] (
        [Id] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [CodeHash] nchar(64) NOT NULL,
        [ExpiresAt] datetimeoffset NOT NULL,
        [AttemptCount] int NOT NULL DEFAULT 0,
        [ConsumedAt] datetimeoffset NULL,
        [InvalidatedAt] datetimeoffset NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_EmailOtpChallenges] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261020044232_AddEmailOtpChallenges'
)
BEGIN
    CREATE INDEX [IX_EmailOtpChallenges_UserId_CreatedAt] ON [EmailOtpChallenges] ([UserId], [CreatedAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261020044232_AddEmailOtpChallenges'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UX_EmailOtpChallenges_UserId_Active] ON [EmailOtpChallenges] ([UserId]) WHERE [ConsumedAt] IS NULL AND [InvalidatedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261020044232_AddEmailOtpChallenges'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261020044232_AddEmailOtpChallenges', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261020184055_AddPasswordResetTokens'
)
BEGIN
    CREATE TABLE [PasswordResetTokens] (
        [Id] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [TokenHash] nchar(64) NOT NULL,
        [ExpiresAt] datetimeoffset NOT NULL,
        [ConsumedAt] datetimeoffset NULL,
        [InvalidatedAt] datetimeoffset NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_PasswordResetTokens] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261020184055_AddPasswordResetTokens'
)
BEGIN
    CREATE UNIQUE INDEX [IX_PasswordResetTokens_TokenHash] ON [PasswordResetTokens] ([TokenHash]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261020184055_AddPasswordResetTokens'
)
BEGIN
    CREATE INDEX [IX_PasswordResetTokens_UserId_CreatedAt] ON [PasswordResetTokens] ([UserId], [CreatedAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261020184055_AddPasswordResetTokens'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UX_PasswordResetTokens_UserId_Active] ON [PasswordResetTokens] ([UserId]) WHERE [ConsumedAt] IS NULL AND [InvalidatedAt] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261020184055_AddPasswordResetTokens'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261020184055_AddPasswordResetTokens', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261023115324_AddAnalysisJobSubmissionIdempotency'
)
BEGIN
    ALTER TABLE [AnalysisJobs] ADD [ActiveIdempotencyKey] nchar(64) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261023115324_AddAnalysisJobSubmissionIdempotency'
)
BEGIN
    ALTER TABLE [AnalysisJobs] ADD [ClipToBoundary] bit NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261023115324_AddAnalysisJobSubmissionIdempotency'
)
BEGIN
    ALTER TABLE [AnalysisJobs] ADD [PipelineMode] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261023115324_AddAnalysisJobSubmissionIdempotency'
)
BEGIN
    ALTER TABLE [AnalysisJobs] ADD [RequestHash] nchar(64) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261023115324_AddAnalysisJobSubmissionIdempotency'
)
BEGIN
    ALTER TABLE [AnalysisJobs] ADD [RequestJson] nvarchar(max) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261023115324_AddAnalysisJobSubmissionIdempotency'
)
BEGIN
    ALTER TABLE [AnalysisJobs] ADD [RequestedByUserId] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261023115324_AddAnalysisJobSubmissionIdempotency'
)
BEGIN
    EXEC(N'UPDATE jobs
    SET jobs.[RequestedByUserId] = projects.[OwnerId],
        jobs.[RequestJson] = N''{}'',
        jobs.[RequestHash] = N''0000000000000000000000000000000000000000000000000000000000000000'',
        jobs.[PipelineMode] = 0,
        jobs.[ClipToBoundary] = 0
    FROM [AnalysisJobs] AS jobs
    INNER JOIN [Projects] AS projects ON projects.[Id] = jobs.[ProjectId];');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261023115324_AddAnalysisJobSubmissionIdempotency'
)
BEGIN
    DECLARE @var nvarchar(max);
    SELECT @var = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[AnalysisJobs]') AND [c].[name] = N'ClipToBoundary');
    IF @var IS NOT NULL EXEC(N'ALTER TABLE [AnalysisJobs] DROP CONSTRAINT ' + @var + ';');
    ALTER TABLE [AnalysisJobs] ALTER COLUMN [ClipToBoundary] bit NOT NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261023115324_AddAnalysisJobSubmissionIdempotency'
)
BEGIN
    DECLARE @var1 nvarchar(max);
    SELECT @var1 = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[AnalysisJobs]') AND [c].[name] = N'PipelineMode');
    IF @var1 IS NOT NULL EXEC(N'ALTER TABLE [AnalysisJobs] DROP CONSTRAINT ' + @var1 + ';');
    ALTER TABLE [AnalysisJobs] ALTER COLUMN [PipelineMode] int NOT NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261023115324_AddAnalysisJobSubmissionIdempotency'
)
BEGIN
    DECLARE @var2 nvarchar(max);
    SELECT @var2 = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[AnalysisJobs]') AND [c].[name] = N'RequestHash');
    IF @var2 IS NOT NULL EXEC(N'ALTER TABLE [AnalysisJobs] DROP CONSTRAINT ' + @var2 + ';');
    ALTER TABLE [AnalysisJobs] ALTER COLUMN [RequestHash] nchar(64) NOT NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261023115324_AddAnalysisJobSubmissionIdempotency'
)
BEGIN
    DECLARE @var3 nvarchar(max);
    SELECT @var3 = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[AnalysisJobs]') AND [c].[name] = N'RequestJson');
    IF @var3 IS NOT NULL EXEC(N'ALTER TABLE [AnalysisJobs] DROP CONSTRAINT ' + @var3 + ';');
    ALTER TABLE [AnalysisJobs] ALTER COLUMN [RequestJson] nvarchar(max) NOT NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261023115324_AddAnalysisJobSubmissionIdempotency'
)
BEGIN
    DECLARE @var4 nvarchar(max);
    SELECT @var4 = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[AnalysisJobs]') AND [c].[name] = N'RequestedByUserId');
    IF @var4 IS NOT NULL EXEC(N'ALTER TABLE [AnalysisJobs] DROP CONSTRAINT ' + @var4 + ';');
    ALTER TABLE [AnalysisJobs] ALTER COLUMN [RequestedByUserId] uniqueidentifier NOT NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261023115324_AddAnalysisJobSubmissionIdempotency'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_AnalysisJobs_ActiveIdempotencyKey] ON [AnalysisJobs] ([ActiveIdempotencyKey]) WHERE [ActiveIdempotencyKey] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261023115324_AddAnalysisJobSubmissionIdempotency'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261023115324_AddAnalysisJobSubmissionIdempotency', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261024041405_AddUserSettings'
)
BEGIN
    CREATE TABLE [UserSettings] (
        [Id] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [PreferencesJson] nvarchar(4000) NULL,
        [NotificationsJson] nvarchar(4000) NULL,
        [ProfileJson] nvarchar(4000) NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_UserSettings] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261024041405_AddUserSettings'
)
BEGIN
    CREATE UNIQUE INDEX [IX_UserSettings_UserId] ON [UserSettings] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261024041405_AddUserSettings'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261024041405_AddUserSettings', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026173240_AddAnalysisJobLeaseFoundation'
)
BEGIN
    ALTER TABLE [AnalysisJobs] ADD [AttemptCount] int NOT NULL DEFAULT 0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026173240_AddAnalysisJobLeaseFoundation'
)
BEGIN
    ALTER TABLE [AnalysisJobs] ADD [LastAttemptStartedAt] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026173240_AddAnalysisJobLeaseFoundation'
)
BEGIN
    ALTER TABLE [AnalysisJobs] ADD [LeaseExpiresAt] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026173240_AddAnalysisJobLeaseFoundation'
)
BEGIN
    ALTER TABLE [AnalysisJobs] ADD [LeaseOwner] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026173240_AddAnalysisJobLeaseFoundation'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_AnalysisJobs_WorkerClaim] ON [AnalysisJobs] ([Status], [CreatedAt], [Id]) INCLUDE ([LeaseExpiresAt]) WHERE [Status] IN (0, 1) AND [ActiveIdempotencyKey] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026173240_AddAnalysisJobLeaseFoundation'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261026173240_AddAnalysisJobLeaseFoundation', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261027162104_AddOrganizationAndProjectRbac'
)
BEGIN
    ALTER TABLE [Users] ADD [Status] int NOT NULL DEFAULT 1;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261027162104_AddOrganizationAndProjectRbac'
)
BEGIN
    ALTER TABLE [Projects] ADD [CompanyId] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261027162104_AddOrganizationAndProjectRbac'
)
BEGIN
    ALTER TABLE [Companies] ADD [OwnerId] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261027162104_AddOrganizationAndProjectRbac'
)
BEGIN
    ALTER TABLE [AspNetUsers] ADD [Status] int NOT NULL DEFAULT 1;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261027162104_AddOrganizationAndProjectRbac'
)
BEGIN
    CREATE TABLE [AuditLogs] (
        [Id] uniqueidentifier NOT NULL,
        [ActorId] uniqueidentifier NULL,
        [CompanyId] uniqueidentifier NULL,
        [TargetResourceId] uniqueidentifier NULL,
        [Action] nvarchar(100) NOT NULL,
        [TargetType] nvarchar(100) NOT NULL,
        [MetadataJson] nvarchar(max) NULL,
        [TraceId] nvarchar(100) NULL,
        [IpAddress] nvarchar(50) NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_AuditLogs] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261027162104_AddOrganizationAndProjectRbac'
)
BEGIN
    CREATE TABLE [OrganizationInvitations] (
        [Id] uniqueidentifier NOT NULL,
        [CompanyId] uniqueidentifier NOT NULL,
        [InviteeEmail] nvarchar(256) NOT NULL,
        [Role] int NOT NULL,
        [TokenHash] nchar(64) NOT NULL,
        [Status] int NOT NULL,
        [ExpiresAt] datetimeoffset NOT NULL,
        [InvitedById] uniqueidentifier NOT NULL,
        [AcceptedAt] datetimeoffset NULL,
        [CancelledAt] datetimeoffset NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_OrganizationInvitations] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_OrganizationInvitations_Companies_CompanyId] FOREIGN KEY ([CompanyId]) REFERENCES [Companies] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261027162104_AddOrganizationAndProjectRbac'
)
BEGIN
    CREATE TABLE [OrganizationMemberships] (
        [Id] uniqueidentifier NOT NULL,
        [CompanyId] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [Role] int NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_OrganizationMemberships] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_OrganizationMemberships_Companies_CompanyId] FOREIGN KEY ([CompanyId]) REFERENCES [Companies] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_OrganizationMemberships_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261027162104_AddOrganizationAndProjectRbac'
)
BEGIN
    CREATE TABLE [ProjectMemberships] (
        [Id] uniqueidentifier NOT NULL,
        [ProjectId] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [Role] int NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_ProjectMemberships] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ProjectMemberships_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [Projects] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_ProjectMemberships_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261027162104_AddOrganizationAndProjectRbac'
)
BEGIN
    CREATE INDEX [IX_Projects_CompanyId] ON [Projects] ([CompanyId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261027162104_AddOrganizationAndProjectRbac'
)
BEGIN
    CREATE INDEX [IX_Companies_OwnerId] ON [Companies] ([OwnerId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261027162104_AddOrganizationAndProjectRbac'
)
BEGIN
    CREATE INDEX [IX_AuditLogs_ActorId_CreatedAt] ON [AuditLogs] ([ActorId], [CreatedAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261027162104_AddOrganizationAndProjectRbac'
)
BEGIN
    CREATE INDEX [IX_AuditLogs_CompanyId_CreatedAt] ON [AuditLogs] ([CompanyId], [CreatedAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261027162104_AddOrganizationAndProjectRbac'
)
BEGIN
    CREATE INDEX [IX_OrganizationInvitations_CompanyId_InviteeEmail] ON [OrganizationInvitations] ([CompanyId], [InviteeEmail]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261027162104_AddOrganizationAndProjectRbac'
)
BEGIN
    CREATE UNIQUE INDEX [IX_OrganizationInvitations_TokenHash] ON [OrganizationInvitations] ([TokenHash]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261027162104_AddOrganizationAndProjectRbac'
)
BEGIN
    CREATE UNIQUE INDEX [IX_OrganizationMemberships_CompanyId_UserId] ON [OrganizationMemberships] ([CompanyId], [UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261027162104_AddOrganizationAndProjectRbac'
)
BEGIN
    CREATE INDEX [IX_OrganizationMemberships_UserId] ON [OrganizationMemberships] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261027162104_AddOrganizationAndProjectRbac'
)
BEGIN
    CREATE UNIQUE INDEX [IX_ProjectMemberships_ProjectId_UserId] ON [ProjectMemberships] ([ProjectId], [UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261027162104_AddOrganizationAndProjectRbac'
)
BEGIN
    CREATE INDEX [IX_ProjectMemberships_UserId] ON [ProjectMemberships] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261027162104_AddOrganizationAndProjectRbac'
)
BEGIN
    ALTER TABLE [Projects] ADD CONSTRAINT [FK_Projects_Companies_CompanyId] FOREIGN KEY ([CompanyId]) REFERENCES [Companies] ([Id]) ON DELETE SET NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261027162104_AddOrganizationAndProjectRbac'
)
BEGIN
    EXEC(N'UPDATE Companies
    SET OwnerId = CreatedBy
    WHERE OwnerId IS NULL
      AND CreatedBy IS NOT NULL
      AND EXISTS (
          SELECT 1 FROM Users
          WHERE Users.Id = Companies.CreatedBy
            AND Users.CompanyId = Companies.Id);

    INSERT INTO OrganizationMemberships
        (Id, CompanyId, UserId, Role, CreatedAt, UpdatedAt, CreatedBy)
    SELECT NEWID(), c.Id, c.OwnerId, 2,
           SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET(), c.OwnerId
    FROM Companies c
    WHERE c.OwnerId IS NOT NULL
      AND NOT EXISTS (
          SELECT 1 FROM OrganizationMemberships m
          WHERE m.CompanyId = c.Id AND m.UserId = c.OwnerId);

    -- Every other pre-existing member of a company becomes an organization Member.
    -- Without this every legacy colleague would disappear from Team and could not
    -- be assigned to projects (project assignment requires organization membership).
    INSERT INTO OrganizationMemberships
        (Id, CompanyId, UserId, Role, CreatedAt, UpdatedAt, CreatedBy)
    SELECT NEWID(), u.CompanyId, u.Id, 0,
           SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET(), u.Id
    FROM Users u
    WHERE u.CompanyId IS NOT NULL
      AND NOT EXISTS (
          SELECT 1 FROM OrganizationMemberships m
          WHERE m.CompanyId = u.CompanyId AND m.UserId = u.Id);');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261027162104_AddOrganizationAndProjectRbac'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261027162104_AddOrganizationAndProjectRbac', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261030061350_CompleteModule1Authentication'
)
BEGIN
    ALTER TABLE [Users] ADD [EmailVerifiedAt] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261030061350_CompleteModule1Authentication'
)
BEGIN
    ALTER TABLE [Users] ADD [IsPlatformAdmin] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261030061350_CompleteModule1Authentication'
)
BEGIN
    ALTER TABLE [Users] ADD [LastLoginAt] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261030061350_CompleteModule1Authentication'
)
BEGIN
    ALTER TABLE [OrganizationMemberships] ADD [InvitedAt] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261030061350_CompleteModule1Authentication'
)
BEGIN
    ALTER TABLE [OrganizationMemberships] ADD [JoinedAt] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261030061350_CompleteModule1Authentication'
)
BEGIN
    ALTER TABLE [OrganizationMemberships] ADD [RevokedAt] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261030061350_CompleteModule1Authentication'
)
BEGIN
    ALTER TABLE [OrganizationMemberships] ADD [Status] int NOT NULL DEFAULT 1;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261030061350_CompleteModule1Authentication'
)
BEGIN
    ALTER TABLE [Companies] ADD [Status] int NOT NULL DEFAULT 0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261030061350_CompleteModule1Authentication'
)
BEGIN
    ALTER TABLE [Companies] ADD [SubscriptionPlan] int NOT NULL DEFAULT 2;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261030061350_CompleteModule1Authentication'
)
BEGIN
    ALTER TABLE [AuditLogs] ADD [Outcome] nvarchar(50) NOT NULL DEFAULT N'Success';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261030061350_CompleteModule1Authentication'
)
BEGIN
    ALTER TABLE [AspNetUsers] ADD [EmailVerifiedAt] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261030061350_CompleteModule1Authentication'
)
BEGIN
    ALTER TABLE [AspNetUsers] ADD [IsPlatformAdmin] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261030061350_CompleteModule1Authentication'
)
BEGIN
    ALTER TABLE [AspNetUsers] ADD [LastLoginAt] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261030061350_CompleteModule1Authentication'
)
BEGIN
    CREATE TABLE [OwnershipTransfers] (
        [Id] uniqueidentifier NOT NULL,
        [CompanyId] uniqueidentifier NOT NULL,
        [FromOwnerId] uniqueidentifier NOT NULL,
        [ToOwnerId] uniqueidentifier NOT NULL,
        [Status] int NOT NULL,
        [ExpiresAt] datetimeoffset NOT NULL,
        [CompletedAt] datetimeoffset NULL,
        [CancelledAt] datetimeoffset NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_OwnershipTransfers] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_OwnershipTransfers_Companies_CompanyId] FOREIGN KEY ([CompanyId]) REFERENCES [Companies] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261030061350_CompleteModule1Authentication'
)
BEGIN
    CREATE INDEX [IX_OrganizationMemberships_CompanyId_Status] ON [OrganizationMemberships] ([CompanyId], [Status]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261030061350_CompleteModule1Authentication'
)
BEGIN
    CREATE INDEX [IX_OwnershipTransfers_CompanyId_Status] ON [OwnershipTransfers] ([CompanyId], [Status]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261030061350_CompleteModule1Authentication'
)
BEGIN
    CREATE INDEX [IX_OwnershipTransfers_ToOwnerId] ON [OwnershipTransfers] ([ToOwnerId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261030061350_CompleteModule1Authentication'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261030061350_CompleteModule1Authentication', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261102063421_AddModule2ProjectManagement'
)
BEGIN
    ALTER TABLE [Sites] ADD [City] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261102063421_AddModule2ProjectManagement'
)
BEGIN
    ALTER TABLE [Sites] ADD [Country] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261102063421_AddModule2ProjectManagement'
)
BEGIN
    ALTER TABLE [Projects] ADD [AnalysisObjective] nvarchar(500) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261102063421_AddModule2ProjectManagement'
)
BEGIN
    ALTER TABLE [Projects] ADD [ProjectType] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261102063421_AddModule2ProjectManagement'
)
BEGIN
    ALTER TABLE [AnalysisRuns] ADD [IsCurrent] bit NOT NULL DEFAULT CAST(1 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261102063421_AddModule2ProjectManagement'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261102063421_AddModule2ProjectManagement', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261102091111_AddModule5AnalysisEngine'
)
BEGIN
    ALTER TABLE [AnalysisRuns] ADD [AnalysisType] nvarchar(100) NOT NULL DEFAULT N'HeatAnalysis';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261102091111_AddModule5AnalysisEngine'
)
BEGIN
    ALTER TABLE [AnalysisResults] ADD [AssumptionsJson] nvarchar(max) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261102091111_AddModule5AnalysisEngine'
)
BEGIN
    ALTER TABLE [AnalysisResults] ADD [ThermalZonesJson] nvarchar(max) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261102091111_AddModule5AnalysisEngine'
)
BEGIN
    ALTER TABLE [AnalysisResults] ADD [WarningsJson] nvarchar(max) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261102091111_AddModule5AnalysisEngine'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261102091111_AddModule5AnalysisEngine', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104141515_AddModule10UserFeedbackAndLearning'
)
BEGIN
    CREATE TABLE [FeedbackRecords] (
        [Id] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [CompanyId] uniqueidentifier NULL,
        [ProjectId] uniqueidentifier NOT NULL,
        [SourceModule] int NOT NULL,
        [SourceOutputId] nvarchar(100) NOT NULL,
        [SourceOutputType] int NOT NULL,
        [SourceVersion] nvarchar(100) NULL,
        [Category] int NOT NULL,
        [Rating] int NOT NULL,
        [Comment] nvarchar(2000) NULL,
        [Status] int NOT NULL,
        [Priority] int NULL,
        [ReviewOutcome] int NULL,
        [ReviewReason] nvarchar(2000) NULL,
        [ReviewedBy] uniqueidentifier NULL,
        [ReviewedAt] datetimeoffset NULL,
        [IsApprovedForEvaluation] bit NOT NULL DEFAULT CAST(0 AS bit),
        [EvaluationApprovedBy] uniqueidentifier NULL,
        [EvaluationApprovedAt] datetimeoffset NULL,
        [EvaluationNotes] nvarchar(2000) NULL,
        [IdempotencyKey] nvarchar(100) NULL,
        [IsOutdatedOutput] bit NOT NULL DEFAULT CAST(0 AS bit),
        [IsSourceUnavailable] bit NOT NULL DEFAULT CAST(0 AS bit),
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_FeedbackRecords] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_FeedbackRecords_Companies_CompanyId] FOREIGN KEY ([CompanyId]) REFERENCES [Companies] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_FeedbackRecords_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [Projects] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_FeedbackRecords_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104141515_AddModule10UserFeedbackAndLearning'
)
BEGIN
    CREATE TABLE [FeedbackReviewHistories] (
        [Id] uniqueidentifier NOT NULL,
        [FeedbackRecordId] uniqueidentifier NOT NULL,
        [PreviousStatus] int NOT NULL,
        [NewStatus] int NOT NULL,
        [ReviewerId] uniqueidentifier NOT NULL,
        [ReviewOutcome] int NULL,
        [ReviewReason] nvarchar(2000) NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_FeedbackReviewHistories] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_FeedbackReviewHistories_FeedbackRecords_FeedbackRecordId] FOREIGN KEY ([FeedbackRecordId]) REFERENCES [FeedbackRecords] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104141515_AddModule10UserFeedbackAndLearning'
)
BEGIN
    CREATE INDEX [IX_FeedbackRecords_CompanyId_Status] ON [FeedbackRecords] ([CompanyId], [Status]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104141515_AddModule10UserFeedbackAndLearning'
)
BEGIN
    CREATE INDEX [IX_FeedbackRecords_ProjectId] ON [FeedbackRecords] ([ProjectId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104141515_AddModule10UserFeedbackAndLearning'
)
BEGIN
    CREATE INDEX [IX_FeedbackRecords_ProjectId_CreatedAt] ON [FeedbackRecords] ([ProjectId], [CreatedAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104141515_AddModule10UserFeedbackAndLearning'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_FeedbackRecords_ProjectId_IdempotencyKey] ON [FeedbackRecords] ([ProjectId], [IdempotencyKey]) WHERE [IdempotencyKey] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104141515_AddModule10UserFeedbackAndLearning'
)
BEGIN
    CREATE INDEX [IX_FeedbackRecords_SourceModule_SourceOutputId] ON [FeedbackRecords] ([SourceModule], [SourceOutputId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104141515_AddModule10UserFeedbackAndLearning'
)
BEGIN
    CREATE INDEX [IX_FeedbackRecords_Status_Category] ON [FeedbackRecords] ([Status], [Category]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104141515_AddModule10UserFeedbackAndLearning'
)
BEGIN
    CREATE INDEX [IX_FeedbackRecords_UserId] ON [FeedbackRecords] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104141515_AddModule10UserFeedbackAndLearning'
)
BEGIN
    CREATE INDEX [IX_FeedbackReviewHistories_FeedbackRecordId] ON [FeedbackReviewHistories] ([FeedbackRecordId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104141515_AddModule10UserFeedbackAndLearning'
)
BEGIN
    CREATE INDEX [IX_FeedbackReviewHistories_FeedbackRecordId_CreatedAt] ON [FeedbackReviewHistories] ([FeedbackRecordId], [CreatedAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104141515_AddModule10UserFeedbackAndLearning'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261104141515_AddModule10UserFeedbackAndLearning', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261105034113_AddModule4EnvironmentalDataFoundation'
)
BEGIN
    CREATE TABLE [EnvironmentalDataProviders] (
        [Id] uniqueidentifier NOT NULL,
        [Code] nvarchar(100) NOT NULL,
        [Name] nvarchar(200) NOT NULL,
        [ProviderType] int NOT NULL DEFAULT 0,
        [Description] nvarchar(2000) NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_EnvironmentalDataProviders] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261105034113_AddModule4EnvironmentalDataFoundation'
)
BEGIN
    CREATE TABLE [EnvironmentalDatasets] (
        [Id] uniqueidentifier NOT NULL,
        [ProjectId] uniqueidentifier NOT NULL,
        [ProviderId] uniqueidentifier NULL,
        [Name] nvarchar(200) NOT NULL,
        [DatasetIdentifier] nvarchar(200) NULL,
        [Version] nvarchar(100) NULL,
        [AcquisitionMethod] int NOT NULL DEFAULT 0,
        [DataClassification] int NOT NULL DEFAULT 0,
        [SourcePublishedAt] datetimeoffset NULL,
        [ObservationPeriodStart] datetimeoffset NULL,
        [ObservationPeriodEnd] datetimeoffset NULL,
        [RetrievedAt] datetimeoffset NULL,
        [Crs] nvarchar(50) NULL,
        [SpatialResolution] float NULL,
        [SpatialResolutionUnit] nvarchar(50) NULL,
        [TemporalResolution] float NULL,
        [TemporalResolutionUnit] nvarchar(50) NULL,
        [License] nvarchar(500) NULL,
        [Attribution] nvarchar(1000) NULL,
        [QualityStatus] int NOT NULL DEFAULT 1,
        [QualityLimitations] nvarchar(2000) NULL,
        [SourceReference] nvarchar(500) NULL,
        [ProcessingNotes] nvarchar(2000) NULL,
        [Limitations] nvarchar(2000) NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_EnvironmentalDatasets] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_EnvironmentalDatasets_EnvironmentalDataProviders_ProviderId] FOREIGN KEY ([ProviderId]) REFERENCES [EnvironmentalDataProviders] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_EnvironmentalDatasets_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [Projects] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261105034113_AddModule4EnvironmentalDataFoundation'
)
BEGIN
    CREATE TABLE [EnvironmentalDatasetVariables] (
        [Id] uniqueidentifier NOT NULL,
        [DatasetId] uniqueidentifier NOT NULL,
        [Code] nvarchar(100) NOT NULL,
        [Description] nvarchar(2000) NULL,
        [OriginalUnit] nvarchar(100) NULL,
        [DataClassification] int NOT NULL DEFAULT 0,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_EnvironmentalDatasetVariables] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_EnvironmentalDatasetVariables_EnvironmentalDatasets_DatasetId] FOREIGN KEY ([DatasetId]) REFERENCES [EnvironmentalDatasets] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261105034113_AddModule4EnvironmentalDataFoundation'
)
BEGIN
    CREATE UNIQUE INDEX [IX_EnvironmentalDataProviders_Code] ON [EnvironmentalDataProviders] ([Code]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261105034113_AddModule4EnvironmentalDataFoundation'
)
BEGIN
    CREATE INDEX [IX_EnvironmentalDatasets_ProjectId] ON [EnvironmentalDatasets] ([ProjectId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261105034113_AddModule4EnvironmentalDataFoundation'
)
BEGIN
    CREATE INDEX [IX_EnvironmentalDatasets_ProviderId] ON [EnvironmentalDatasets] ([ProviderId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261105034113_AddModule4EnvironmentalDataFoundation'
)
BEGIN
    CREATE UNIQUE INDEX [IX_EnvironmentalDatasetVariables_DatasetId_Code] ON [EnvironmentalDatasetVariables] ([DatasetId], [Code]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261105034113_AddModule4EnvironmentalDataFoundation'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261105034113_AddModule4EnvironmentalDataFoundation', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261106170600_EnforceCurrentSuccessfulAnalysisRunUniqueness'
)
BEGIN
    DROP INDEX [IX_AnalysisRuns_ProjectId_InputHash] ON [AnalysisRuns];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261106170600_EnforceCurrentSuccessfulAnalysisRunUniqueness'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_AnalysisRuns_ProjectId_InputHash] ON [AnalysisRuns] ([ProjectId], [InputHash]) WHERE [Status] = 2 AND [IsCurrent] = 1');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261106170600_EnforceCurrentSuccessfulAnalysisRunUniqueness'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261106170600_EnforceCurrentSuccessfulAnalysisRunUniqueness', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261114022556_AddScientificProjectLink'
)
BEGIN
    ALTER TABLE [Projects] ADD [ScientificProjectId] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261114022556_AddScientificProjectLink'
)
BEGIN
    ALTER TABLE [Projects] ADD [SyntheticData] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261114022556_AddScientificProjectLink'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261114022556_AddScientificProjectLink', N'10.0.14');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128232428_EngineWorkspace'
)
BEGIN
    CREATE TABLE [EngineWorkspaces] (
        [Id] uniqueidentifier NOT NULL,
        [ProjectId] uniqueidentifier NOT NULL,
        [DesignsJson] nvarchar(max) NULL,
        [RulesJson] nvarchar(max) NULL,
        [RulesExtractionJson] nvarchar(max) NULL,
        [LastRunJson] nvarchar(max) NULL,
        [LastRunAt] datetimeoffset NULL,
        [ReportsJson] nvarchar(max) NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [CreatedBy] uniqueidentifier NULL,
        [RowVersion] rowversion NULL,
        CONSTRAINT [PK_EngineWorkspaces] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_EngineWorkspaces_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [Projects] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128232428_EngineWorkspace'
)
BEGIN
    CREATE UNIQUE INDEX [IX_EngineWorkspaces_ProjectId] ON [EngineWorkspaces] ([ProjectId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128232428_EngineWorkspace'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261128232428_EngineWorkspace', N'10.0.14');
END;

COMMIT;
GO

