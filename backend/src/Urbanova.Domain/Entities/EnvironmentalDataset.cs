using Urbanova.Domain.Common;

namespace Urbanova.Domain.Entities;

/// <summary>
/// Provider-neutral environmental dataset catalog metadata (Phase 1 P0 data foundation).
/// Always scoped to a project; optional metadata stays null when the source does not provide
/// it, because missing metadata must never be invented or defaulted to zero (Module 4
/// EDP FR 008/FR 010, BR 03/BR 10).
/// <para>
/// This entity deliberately carries no readiness, validation, coverage or acquisition-operation
/// state, and no stored measurement payload: those belong to later Module 4 milestones and the
/// eventual data contract.
/// </para>
/// </summary>
public sealed class EnvironmentalDataset : EntityBase
{
    /// <summary>Existing project ownership boundary (Module 2).</summary>
    public Guid ProjectId { get; set; }

    public Project? Project { get; set; }

    /// <summary>Optional registry link; null means the source is not registered.</summary>
    public Guid? ProviderId { get; set; }

    public EnvironmentalDataProvider? Provider { get; set; }

    /// <summary>Human-readable dataset/product name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>External dataset or product identifier, when the source publishes one.</summary>
    public string? DatasetIdentifier { get; set; }

    /// <summary>Dataset version or other reproducible source version label.</summary>
    public string? Version { get; set; }

    public EnvironmentalAcquisitionMethod AcquisitionMethod { get; set; } = EnvironmentalAcquisitionMethod.Unknown;

    /// <summary>
    /// Classification declared for the dataset as a whole. It is not authoritative for individual
    /// variables: <see cref="EnvironmentalDatasetVariable.DataClassification"/> is authoritative per
    /// variable, and this value must never be used as a fallback when a variable is
    /// <see cref="EnvironmentalDataClassification.Unknown"/>. A dataset may contain variables with
    /// different classifications, and no scientific meaning may be inferred from the dataset-level
    /// value alone (Module 4 BR 03/BR 04).
    /// </summary>
    public EnvironmentalDataClassification DataClassification { get; set; } = EnvironmentalDataClassification.Unknown;

    /// <summary>Provider publication or last-update date, when available.</summary>
    public DateTimeOffset? SourcePublishedAt { get; set; }

    /// <summary>Observation/reference period start, when available.</summary>
    public DateTimeOffset? ObservationPeriodStart { get; set; }

    /// <summary>Observation/reference period end, when available.</summary>
    public DateTimeOffset? ObservationPeriodEnd { get; set; }

    /// <summary>Time the dataset was retrieved, when applicable.</summary>
    public DateTimeOffset? RetrievedAt { get; set; }

    /// <summary>Coordinate reference system, when the source declares one.</summary>
    public string? Crs { get; set; }

    public double? SpatialResolution { get; set; }

    public string? SpatialResolutionUnit { get; set; }

    public double? TemporalResolution { get; set; }

    public string? TemporalResolutionUnit { get; set; }

    public string? License { get; set; }

    public string? Attribution { get; set; }

    /// <summary>Quality metadata only; never a validation or readiness claim.</summary>
    public EnvironmentalQualityStatus QualityStatus { get; set; } = EnvironmentalQualityStatus.NotAssessed;

    /// <summary>Known quality limitations, when the source or review records them.</summary>
    public string? QualityLimitations { get; set; }

    /// <summary>Reproducible source reference (for example a stable landing-page or citation).</summary>
    public string? SourceReference { get; set; }

    /// <summary>Processing/transformation information applied before storage.</summary>
    public string? ProcessingNotes { get; set; }

    /// <summary>Known limitations that downstream consumers must retain (Module 4 EDP FR 013).</summary>
    public string? Limitations { get; set; }

    public ICollection<EnvironmentalDatasetVariable> Variables { get; set; } = new List<EnvironmentalDatasetVariable>();
}
