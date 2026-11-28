namespace Urbanova.Domain;

/// <summary>All domain enums. No hard-coded engineering thresholds here — see Classification options (Phase 7).</summary>
public enum ProjectStatus
{
    Draft = 0,
    Active = 1,
    Archived = 2
}

public enum FileValidationStatus
{
    Pending = 0,
    Valid = 1,
    Invalid = 2,
    Unsupported = 3
}

public enum AnalysisStatus
{
    Queued = 0,
    Running = 1,
    Succeeded = 2,
    Failed = 3
}

/// <summary>
/// Persisted execution mode for an asynchronous AI/Data pipeline job. The mode is a
/// server-owned setting captured at submission time so a queued job keeps the exact execution
/// semantics it was accepted with, even if <c>AiPipeline:Mode</c> changes later.
/// </summary>
public enum AnalysisPipelineMode
{
    /// <summary>Proxy-only analysis: no satellite COG pixel extraction.</summary>
    Proxy = 0,

    /// <summary>Full analysis including satellite COG pixel extraction.</summary>
    Satellite = 1
}

public enum ScenarioKind
{
    Baseline = 0,
    Alternative = 1
}

public enum ProblemClass
{
    Acceptable = 0,
    Moderate = 1,
    ProblemArea = 2
}

/// <summary>
/// Mandatory provenance on every recommendation (PRD §13).
/// Never present Assumption/Estimated/PendingValidation as Validated.
/// </summary>
public enum EvidenceLevel
{
    Validated = 0,
    Calculated = 1,
    Estimated = 2,
    UserProvided = 3,
    PendingValidation = 4,
    Assumption = 5
}

/// <summary>Missing price must surface as Unavailable — never invent a price (PRD §14).</summary>
public enum CostStatus
{
    Calculated = 0,
    Unavailable = 1,
    PendingValidation = 2
}

public enum ReportFormat
{
    Json = 0,
    Html = 1
}

public enum OrganizationRole
{
    Member = 0,
    Admin = 1,
    Owner = 2
}

public enum ProjectRole
{
    Viewer = 0,
    Editor = 1
}

public enum InvitationStatus
{
    Pending = 0,
    Accepted = 1,
    Cancelled = 2,
    Expired = 3
}

public enum AccountStatus
{
    PendingVerification = 0,
    Active = 1,
    Suspended = 2,
    Deactivated = 3
}

/// <summary>
/// Subscription plans are commercial entitlements, never authorization roles.
/// Individual and Professional are personal plans; Business and Enterprise are
/// organization plans. Changing a plan must never change a membership role.
/// </summary>
public enum SubscriptionPlan
{
    Individual = 0,
    Professional = 1,
    Business = 2,
    Enterprise = 3
}

public enum OrganizationStatus
{
    Active = 0,
    Suspended = 1,
    Archived = 2
}

public enum MembershipStatus
{
    Invited = 0,
    Active = 1,
    Revoked = 2
}

public enum OwnershipTransferStatus
{
    Pending = 0,
    Accepted = 1,
    Cancelled = 2,
    Expired = 3
}

/// <summary>
/// Module 4 origin classification for an environmental dataset or variable. Unknown is the
/// explicit default: absent classification metadata must never be presented as Observed or
/// otherwise validated (Module 4 BR 03/BR 05).
/// <para>
/// At dataset level this is the classification declared for the dataset as a whole. At variable
/// level it is authoritative for that variable. The dataset-level value is never a fallback for a
/// variable whose own classification is Unknown, and one dataset may contain variables with
/// different classifications.
/// </para>
/// </summary>
public enum EnvironmentalDataClassification
{
    Unknown = 0,
    Observed = 1,
    Calculated = 2,
    Modelled = 3,
    UserProvided = 4
}

/// <summary>
/// Provider-neutral acquisition-method classification (Module 4 FR 002). Recording a method
/// does not assert that the method is enabled or operational for the MVP.
/// </summary>
public enum EnvironmentalAcquisitionMethod
{
    Unknown = 0,
    ExternalProvider = 1,
    ManualAcquisition = 2,
    InternalDatasetReuse = 3,
    ProjectInputDerived = 4
}

/// <summary>
/// Source-type identity for the provider registry (Module 4 BR 02). Operational/registration
/// states are deliberately absent until canonical provider lifecycle semantics are approved.
/// </summary>
public enum EnvironmentalProviderType
{
    Unknown = 0,
    ExternalProvider = 1,
    InternalDataset = 2,
    AuthorizedLocalSource = 3
}

/// <summary>
/// Dataset-level quality metadata. Deliberately excludes Validated/Ready states: successful
/// acquisition is not validation success (Module 4 BR 05), and readiness is tracked separately.
/// </summary>
public enum EnvironmentalQualityStatus
{
    /// <summary>The source or metadata does not establish a quality status.</summary>
    Unknown = 0,

    /// <summary>The application has not performed a quality assessment.</summary>
    NotAssessed = 1,

    /// <summary>
    /// A source supplied a quality status. This records what the source reported; it does not imply
    /// that the application independently validated or accepted it.
    /// </summary>
    SourceReported = 2
}
