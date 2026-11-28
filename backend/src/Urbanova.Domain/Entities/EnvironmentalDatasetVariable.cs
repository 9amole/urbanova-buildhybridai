using Urbanova.Domain.Common;

namespace Urbanova.Domain.Entities;

/// <summary>
/// Generic dataset-variable metadata (Module 4 EDP FR 005/FR 008). Codes and meanings are
/// supplied by the dataset; no approved scientific variable list is predefined here. Unit
/// conversion, normalization and calculation are out of scope.
/// </summary>
public sealed class EnvironmentalDatasetVariable : EntityBase
{
    public Guid DatasetId { get; set; }

    public EnvironmentalDataset? Dataset { get; set; }

    /// <summary>Variable identity/code supplied by the dataset.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Variable meaning/definition, when the source provides it.</summary>
    public string? Description { get; set; }

    /// <summary>
    /// Native unit for this variable before any future approved conversion; null means unknown.
    /// This is the only unit-metadata authority: there is no dataset-level fallback, and a variable
    /// with an absent unit must never inherit another variable's unit.
    /// </summary>
    public string? OriginalUnit { get; set; }

    /// <summary>
    /// Classification authoritative for this individual variable. When this is
    /// <see cref="EnvironmentalDataClassification.Unknown"/> the dataset's classification must not
    /// be substituted; different variables in one dataset may carry different classifications.
    /// </summary>
    public EnvironmentalDataClassification DataClassification { get; set; } = EnvironmentalDataClassification.Unknown;
}
